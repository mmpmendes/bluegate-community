using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Pure component recognition for a later ordinary-table composer. This is
// deliberately not a table eligibility, catalog completeness, execution or
// SQL generation API. In particular arithmetic recognition does not relax its
// separately qualified single-column native scope.
internal static class SqlServerNewTableComponentContract
{
    internal enum CheckForm { Comparison, Arithmetic }
    internal enum IndexForm { PrimaryKey, UniqueConstraint, OrdinaryIndex }
    internal sealed record DefaultPart(ObjectKey Key,ObjectKey Column,int Value,string ObservedDefinition)
    { internal bool CanApply=>false; }
    internal sealed record CheckPart(ObjectKey Key,ObjectKey Column,CheckForm Form,BooleanComparisonType Comparison,int Operand,
        BinaryExpressionType? ArithmeticOperator,int? ArithmeticOperand,string ObservedDefinition,bool UsesDatabaseCollation)
    { internal bool CanApply=>false; }
    internal sealed record IndexColumn(ObjectKey Column,bool Descending);
    internal sealed record IndexPart(ObjectKey Key,IndexForm Form,ImmutableArray<IndexColumn> Columns,string Filegroup,bool Unique)
    { internal bool CanApply=>false; }

    private static string? Text(JsonNode? n,string name)=>n?[name]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string name,bool expected)=>n?[name] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==expected;
    private static bool Num(JsonNode? n,string name,int expected)=>n?[name] is JsonValue v&&v.TryGetValue<int>(out var x)&&x==expected;
    private static bool SameTable(ObjectKey a,ObjectKey b)=>a.Schema==b.Schema&&a.Parent is not null&&a.Parent==b.Parent;
    private static bool PlainInt(CatalogObject c,JsonObject json)=>c.Supported&&c.Key.Kind==ObjectKind.Column&&c.Key.Parent is not null&&
        Text(json,"name")==c.Key.Name&&Text(json,"typeSchema")=="sys"&&Text(json,"typeName")=="int"&&
        Num(json,"max_length",4)&&Num(json,"precision",10)&&Num(json,"scale",0)&&Flag(json,"is_identity",false)&&
        json.ContainsKey("collation_name")&&json["collation_name"] is null&&json["is_nullable"] is JsonValue n&&n.TryGetValue<bool>(out _)&&
        c.Dependencies.SequenceEqual([new ObjectKey(ObjectKind.Table,c.Key.Schema,c.Key.Parent).Id]);
    // Index keys may refer to the separately typed identity column; this
    // recognises only the ordinary integer shape, not native eligibility.
    private static bool OrdinaryIndexColumn(CatalogObject column,JsonObject j)=>
        column.Supported&&column.Key.Kind==ObjectKind.Column&&column.Key.Parent is not null&&
        Text(j,"name")==column.Key.Name&&Text(j,"typeSchema")=="sys"&&
        SqlServerCompoundIdentity.Shape(Text(j,"typeName")) is {} shape&&
        Num(j,"max_length",shape.Length)&&Num(j,"precision",shape.Precision)&&Num(j,"scale",0)&&
        j.ContainsKey("collation_name")&&j["collation_name"] is null&&
        j["is_nullable"] is JsonValue n&&n.TryGetValue<bool>(out _)&&
        j["is_identity"] is JsonValue id&&id.TryGetValue<bool>(out _)&&
        column.Dependencies.SequenceEqual([new ObjectKey(ObjectKind.Table,column.Key.Schema,column.Key.Parent).Id]);
    private static bool Named(CatalogObject c,CatalogObject col,JsonObject j)=>c.Supported&&c.Key.Kind==ObjectKind.Constraint&&SameTable(c.Key,col.Key)&&
        !string.IsNullOrWhiteSpace(c.Key.Name)&&!c.Key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)&&
        Text(j,"name")==c.Key.Name&&Text(j,"constraintColumn")==col.Key.Name&&
        c.Dependencies.SequenceEqual([new ObjectKey(ObjectKind.Table,c.Key.Schema,c.Key.Parent!).Id]);
    private static ConstraintDefinition? Parse(string body)
    {
        using var r=new StringReader("ALTER TABLE [probe].[t] ADD CONSTRAINT [probe] "+body+";");
        var parsed=new TSql160Parser(true).Parse(r,out var errors);
        if(errors.Count!=0||parsed is not TSqlScript {Batches:[var batch]}||batch.Statements is not [AlterTableAddTableElementStatement add]||
            add.Definition.ColumnDefinitions.Count!=0||add.Definition.TableConstraints is not [var c]||c.ConstraintIdentifier?.Value!="probe")return null;
        return c;
    }
    private static int? SignedInteger(ScalarExpression e)
    {
        while(e is ParenthesisExpression p)e=p.Expression;
        var sign=1;
        if(e is UnaryExpression u&&u.UnaryExpressionType is UnaryExpressionType.Positive or UnaryExpressionType.Negative)
        {sign=u.UnaryExpressionType==UnaryExpressionType.Negative?-1:1;e=u.Expression;while(e is ParenthesisExpression p)e=p.Expression;}
        return e is IntegerLiteral i&&int.TryParse(i.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var value)&&value<=1_000_000?sign*value:null;
    }
    internal static DefaultPart? Default(CatalogObject constraint,CatalogObject column)
    {
        try
        {
            var c=JsonNode.Parse(constraint.Definition)?.AsObject();var col=JsonNode.Parse(column.Definition)?.AsObject();
            if(c is null||col is null||!PlainInt(column,col)||!Named(constraint,column,c)||Text(c,"type_desc")!="DEFAULT_CONSTRAINT"||
                Text(c,"definition") is not {Length:>0 and <=4096} definition||Text(col,"defaultDefinition")!=definition||
                Parse("DEFAULT "+definition+" FOR [probe]") is not DefaultConstraintDefinition {WithValues:false,Column.Value:"probe"} d||
                !SqlServerConstraintExport.LiteralOnly(d.Expression)||SignedInteger(d.Expression) is not int value)return null;
            return new(constraint.Key,column.Key,value,definition);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException){return null;}
    }
    private sealed class Refs:TSqlFragmentVisitor
    {
        internal readonly List<string> Names=[];
        public override void ExplicitVisit(ColumnReferenceExpression c)
        {if(c.ColumnType==ColumnType.Regular&&c.MultiPartIdentifier?.Identifiers is [var x])Names.Add(x.Value);else Names.Add("");base.ExplicitVisit(c);}
    }
    private static ScalarExpression Unwrap(ScalarExpression e){while(e is ParenthesisExpression p)e=p.Expression;return e;}
    private static BooleanExpression UnwrapBoolean(BooleanExpression e){while(e is BooleanParenthesisExpression p)e=p.Expression;return e;}
    internal static CheckPart? Check(CatalogObject constraint,CatalogObject column)
    {
        try
        {
            var c=JsonNode.Parse(constraint.Definition)?.AsObject();var col=JsonNode.Parse(column.Definition)?.AsObject();
            if(c is null||col is null||!PlainInt(column,col)||!Named(constraint,column,c)||Text(c,"type_desc")!="CHECK_CONSTRAINT"||
                !Flag(c,"check_disabled",false)||!Flag(c,"check_not_trusted",false)||!Flag(c,"check_not_for_replication",false)||
                c["check_uses_database_collation"] is not JsonValue cv||!cv.TryGetValue<bool>(out var uses)||
                Text(c,"definition") is not {Length:>0 and <=4096} definition||Parse("CHECK "+definition) is not CheckConstraintDefinition {NotForReplication:false} check)return null;
            var refs=new Refs();check.CheckCondition.Accept(refs);
            if(refs.Names.Count==0||refs.Names.Any(n=>n!=column.Key.Name))return null;
            var simple=SqlServerConstraintExport.Predicate(check.CheckCondition,new HashSet<string>(StringComparer.Ordinal){column.Key.Name});
            var arithmetic=SqlServerConstraintExport.ArithmeticPredicate(check.CheckCondition,column.Key.Name);
            if(UnwrapBoolean(check.CheckCondition) is not BooleanComparisonExpression cmp||SignedInteger(cmp.SecondExpression) is not int operand)return null;
            if(arithmetic&&Unwrap(cmp.FirstExpression) is BinaryExpression arith&&SignedInteger(arith.SecondExpression) is int term)
                return new(constraint.Key,column.Key,CheckForm.Arithmetic,cmp.ComparisonType,operand,arith.BinaryExpressionType,term,definition,uses);
            if(!simple||Unwrap(cmp.FirstExpression) is not ColumnReferenceExpression {ColumnType:ColumnType.Regular,MultiPartIdentifier.Identifiers:[var name]}||name.Value!=column.Key.Name)return null;
            return new(constraint.Key,column.Key,CheckForm.Comparison,cmp.ComparisonType,operand,null,null,definition,uses);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException){return null;}
    }
    internal static IndexPart? Index(CatalogObject index,CatalogObject? constraint,IReadOnlyList<CatalogObject> columns)
    {
        try
        {
            if(!index.Supported||index.Key.Kind!=ObjectKind.Index||index.Key.Parent is null||columns.Count is <1 or >32)return null;
            var j=JsonNode.Parse(index.Definition)?.AsObject();if(j is null||Text(j,"name")!=index.Key.Name||Text(j,"type_desc")!="NONCLUSTERED"||
                !Flag(j,"is_disabled",false)||!Flag(j,"has_filter",false)||!j.ContainsKey("filter_definition")||j["filter_definition"] is not null||
                !Num(j,"serverDefaultFillFactor",0)||Text(j,"defaultFilegroup") is not {Length:>0} fg)return null;
            using var raw=JsonDocument.Parse(j.ToJsonString());if(!SqlServerIndexExport.DefaultOptions(raw.RootElement))return null;
            var pk=Flag(j,"is_primary_key",true);var uq=Flag(j,"is_unique_constraint",true);var unique=Flag(j,"is_unique",true);
            if(!pk&&!Flag(j,"is_primary_key",false)||!uq&&!Flag(j,"is_unique_constraint",false)||!unique&&!Flag(j,"is_unique",false)||pk&&uq)return null;
            var form=pk?IndexForm.PrimaryKey:uq?IndexForm.UniqueConstraint:IndexForm.OrdinaryIndex;
            if(form!=IndexForm.OrdinaryIndex)
            {
                if(!unique||constraint is null||!constraint.Supported||constraint.Key.Kind!=ObjectKind.Constraint||!SameTable(index.Key,constraint.Key)||constraint.Key.Name!=index.Key.Name||
                    !constraint.Dependencies.SequenceEqual([new ObjectKey(ObjectKind.Table,index.Key.Schema,index.Key.Parent).Id]))return null;
                var cj=JsonNode.Parse(constraint.Definition)?.AsObject();
                if(Text(cj,"name")!=constraint.Key.Name||Text(cj,"type_desc")!=(pk?"PRIMARY_KEY_CONSTRAINT":"UNIQUE_CONSTRAINT"))return null;
            }
            else if(constraint is not null)return null;
            var keys=SqlServerConstraintExport.OrderedKeys(j);if(keys is null||keys.Length!=columns.Count)return null;
            var output=ImmutableArray.CreateBuilder<IndexColumn>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int n=0;n<keys.Length;n++)
            {
                var col=columns[n];var v=JsonNode.Parse(col.Definition)?.AsObject();var key=keys[n];
                if(v is null||!SameTable(index.Key,col.Key)||!OrdinaryIndexColumn(col,v)||Text(key,"name")!=col.Key.Name||!seen.Add(col.Key.Name)||
                    key["is_descending_key"] is not JsonValue dir||!dir.TryGetValue<bool>(out var desc)||desc||pk&&!Flag(v,"is_nullable",false))return null;
                output.Add(new(col.Key,desc));
            }
            if(!index.Dependencies.SequenceEqual([new ObjectKey(ObjectKind.Table,index.Key.Schema,index.Key.Parent).Id]))return null;
            return new(index.Key,form,output.ToImmutable(),fg,unique);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException){return null;}
    }
    // Composition is a closed projection of the complete supplied observed
    // table-local inventory, not a native completeness or executable plan.
    // The identity binder supplies the typed columns independently; their
    // native catalog values must agree. No arbitrary SQL is emitted.
    internal sealed record Composition(OrdinaryTableSpec Spec,string SpecSha256,string ObservedSha256,
        ImmutableArray<CatalogObject> Observed)
    { internal bool CanApply=>false; }

    private static OrdinaryIntegerComparison? CoreComparison(BooleanComparisonType comparison)=>comparison switch
    {
        BooleanComparisonType.Equals=>OrdinaryIntegerComparison.Equal,
        BooleanComparisonType.NotEqualToBrackets or BooleanComparisonType.NotEqualToExclamation=>OrdinaryIntegerComparison.NotEqual,
        BooleanComparisonType.LessThan=>OrdinaryIntegerComparison.Less,
        BooleanComparisonType.LessThanOrEqualTo=>OrdinaryIntegerComparison.LessOrEqual,
        BooleanComparisonType.GreaterThan=>OrdinaryIntegerComparison.Greater,
        BooleanComparisonType.GreaterThanOrEqualTo=>OrdinaryIntegerComparison.GreaterOrEqual,
        _=>null
    };
    private static bool ColumnMatches(OrdinaryTableColumn c,CatalogObject observed,JsonObject j)
    {
        if(c.Key!=observed.Key||!OrdinaryIndexColumn(observed,j)||!Num(j,"ordinal",c.Ordinal)||
            !Flag(j,"is_nullable",c.Nullable)||c.Default is not null||
            Text(j,"typeName")!=(c.Type switch{OrdinaryIntegerType.TinyInt=>"tinyint",OrdinaryIntegerType.SmallInt=>"smallint",
                OrdinaryIntegerType.Int=>"int",OrdinaryIntegerType.BigInt=>"bigint",_=>null})||
            !Flag(j,"is_identity",c.Identity is not null)||!j.ContainsKey("defaultDefinition"))return false;
        if(c.Identity is {} identity&&(!Flag(j,"identityNotForReplication",false)||j["defaultDefinition"] is not null||
            SqlServerCompoundIdentity.Canonical(Text(j,"identitySeed"))!=identity.Start||
            SqlServerCompoundIdentity.Canonical(Text(j,"identityIncrement"))!=identity.Increment))return false;
        var ordinary=(JsonObject)j.DeepClone();
        if(c.Identity is not null)
        {
            ordinary["is_identity"]=false;
            ordinary["identitySeed"]=null;
            ordinary["identityIncrement"]=null;
            ordinary["identityNotForReplication"]=null;
        }
        // Default is separately matched and parsed later. Strip this sole
        // explicit feature to reuse strict ordinary-column shape admission.
        ordinary["defaultDefinition"]=null;
        return SqlServerNullabilityExport.OrdinaryColumn(ordinary);
    }
    private static bool ExactInventory(JsonObject table,string field,IReadOnlyList<CatalogObject> children,ObjectKind kind)
    {
        if(!table.ContainsKey(field))return false;
        var array=table[field] is null?new JsonArray():table[field] as JsonArray;
        if(array is null||array.Count!=children.Count(o=>o.Key.Kind==kind))return false;
        var matched=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in array)
        {
            if(item is not JsonObject j||Text(j,"name") is not {} name)return false;
            var child=children.SingleOrDefault(o=>o.Key.Kind==kind&&o.Key.Name==name);
            if(child is null||!matched.Add(child.Id)||!JsonNode.DeepEquals(j,JsonNode.Parse(child.Definition)))return false;
        }
        return true;
    }
    internal static Composition? Compose(CatalogObject table,IReadOnlyList<CatalogObject> observedChildren,OrdinaryTableSpec identityBasis)
    {
        try
        {
            var basis=OrdinaryTableContract.Validate(identityBasis);
            if(basis.Engine!=Engine.SqlServer||basis.Table!=table.Key||!table.Supported||table.Key.Kind!=ObjectKind.Table||
                !basis.Keys.IsEmpty||!basis.Checks.IsEmpty||!basis.Indexes.IsEmpty||basis.Columns.Any(c=>c.Default is not null)||
                observedChildren.Count>1024+128*4||observedChildren.Any(o=>o is null||!o.Supported||o.Key.Schema!=table.Key.Schema||
                    o.Key.Parent!=table.Key.Name||o.Key.Kind is not (ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index)||
                    !o.Dependencies.SequenceEqual([table.Id]))||
                observedChildren.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=observedChildren.Count||
                JsonNode.Parse(table.Definition) is not JsonObject root||Text(root,"objectType")!="USER_TABLE"||
                Text(root,"defaultTableFilegroup") is not {Length:>0} filegroup||
                !ExactInventory(root,"columns",observedChildren,ObjectKind.Column)||
                !ExactInventory(root,"children",observedChildren,ObjectKind.Constraint)||
                !ExactInventory(root,"indexes",observedChildren,ObjectKind.Index)||
                basis.Columns.Length!=observedChildren.Count(o=>o.Key.Kind==ObjectKind.Column))return null;
            var byColumn=observedChildren.Where(o=>o.Key.Kind==ObjectKind.Column)
                .ToDictionary(o=>o.Key.Name,StringComparer.Ordinal);
            var defaults=new Dictionary<string,OrdinaryTableDefault>(StringComparer.Ordinal);
            var checks=ImmutableArray.CreateBuilder<OrdinaryTableCheck>();
            var keys=ImmutableArray.CreateBuilder<OrdinaryTableKey>();
            var indexes=ImmutableArray.CreateBuilder<OrdinaryTableIndex>();
            var consumedConstraints=new HashSet<string>(StringComparer.Ordinal);
            foreach(var c in basis.Columns)
                if(!byColumn.TryGetValue(c.Key.Name,out var actual)||JsonNode.Parse(actual.Definition) is not JsonObject j||
                    !ColumnMatches(c,actual,j))return null;
            var constraints=observedChildren.Where(o=>o.Key.Kind==ObjectKind.Constraint).ToArray();
            foreach(var constraint in constraints)
            {
                var j=JsonNode.Parse(constraint.Definition)?.AsObject();
                switch(Text(j,"type_desc"))
                {
                    case "DEFAULT_CONSTRAINT":
                        if(Text(j,"constraintColumn") is not {} dc||!byColumn.TryGetValue(dc,out var defaultColumn)||
                            Default(constraint,defaultColumn) is not {} d||!defaults.TryAdd(d.Column.Id,new(d.Key,d.Value)))return null;
                        consumedConstraints.Add(constraint.Id);
                        break;
                    case "CHECK_CONSTRAINT":
                        // Arithmetic is recognised separately but never flattened
                        // into a simple comparison or silently dropped.
                        if(Text(j,"constraintColumn") is not {} cc||!byColumn.TryGetValue(cc,out var checkColumn)||
                            Check(constraint,checkColumn) is not {Form:CheckForm.Comparison} ck||
                            CoreComparison(ck.Comparison) is not {} op)return null;
                        checks.Add(new(ck.Key,ck.Column.Id,op,ck.Operand));
                        consumedConstraints.Add(constraint.Id);
                        break;
                    case "PRIMARY_KEY_CONSTRAINT":
                    case "UNIQUE_CONSTRAINT":
                        // Resolved only via the same-name observed backing index.
                        break;
                    default:return null;
                }
            }
            foreach(var c in basis.Columns)
            {
                var j=JsonNode.Parse(byColumn[c.Key.Name].Definition)!.AsObject();
                if((j["defaultDefinition"] is not null)!=defaults.ContainsKey(c.Key.Id))return null;
            }
            foreach(var index in observedChildren.Where(o=>o.Key.Kind==ObjectKind.Index))
            {
                var j=JsonNode.Parse(index.Definition)?.AsObject();
                var ordered=j is null?null:SqlServerConstraintExport.OrderedKeys(j);
                if(ordered is null)return null;
                var columns=new List<CatalogObject>();
                foreach(var key in ordered)
                    if(Text(key,"name") is not {} n||!byColumn.TryGetValue(n,out var c))return null;else columns.Add(c);
                var constraint=constraints.SingleOrDefault(c=>c.Key.Name==index.Key.Name&&
                    Text(JsonNode.Parse(c.Definition),"type_desc") is "PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT");
                if(Index(index,constraint,columns) is not {} part||part.Filegroup!=filegroup)return null;
                var ids=part.Columns.Select(c=>c.Column.Id).ToImmutableArray();
                if(part.Form==IndexForm.OrdinaryIndex)indexes.Add(new(part.Key,ids,part.Unique));
                else
                {
                    if(constraint is null||!consumedConstraints.Add(constraint.Id))return null;
                    keys.Add(new(constraint.Key,part.Form==IndexForm.PrimaryKey,ids,part.Key));
                }
            }
            if(consumedConstraints.Count!=constraints.Length)return null;
            // Only after inventory/component recognition, reuse the existing
            // strict ordinary-heap predicate with the proven explicit features
            // stripped from a temporary copy. No alteration to actual metadata.
            var ordinaryRoot=(JsonObject)root.DeepClone();
            ordinaryRoot["children"]=null;
            ordinaryRoot["indexes"]=null;
            foreach(var entry in ordinaryRoot["columns"]!.AsArray())
            {
                if(entry is not JsonObject col)return null;
                col["defaultDefinition"]=null;
                if(Flag(col,"is_identity",true))
                {
                    col["is_identity"]=false;col["identitySeed"]=null;
                    col["identityIncrement"]=null;col["identityNotForReplication"]=null;
                }
            }
            if(!SqlServerNullabilityExport.OrdinaryTable(table,ordinaryRoot))return null;
            var spec=OrdinaryTableContract.Validate(basis with
            {
                Columns=basis.Columns.Select(c=>c with{Default=defaults.GetValueOrDefault(c.Key.Id)}).ToImmutableArray(),
                Keys=keys.ToImmutable(),Checks=checks.ToImmutable(),Indexes=indexes.ToImmutable()
            });
            // Retain exact observed definitions and dependency information in
            // addition to normalized typed semantics (e.g. CHECK collation).
            var observed=observedChildren.Prepend(table).OrderBy(o=>o.Id,StringComparer.Ordinal).ToImmutableArray();
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_new_table_components_closed_v1",Spec=OrdinaryTableContract.Digest(spec),Observed=observed}));
            return new(spec,OrdinaryTableContract.Digest(spec),digest,observed);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException or PlanBlockedException){return null;}
    }

}
