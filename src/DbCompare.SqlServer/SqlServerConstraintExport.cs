using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Only source-only, explicitly named constraints with exact ordinary parent
// metadata. SQL is typed and parser verified, never inferred from arbitrary SQL.
internal static partial class SqlServerConstraintExport
{
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string Qualified(ObjectKey k)=>Q(k.Schema)+"."+Q(k.Parent??k.Name);
    private static string? Text(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool False(JsonNode? n,string p)=>n?[p] is JsonValue v&&v.TryGetValue<bool>(out var b)&&!b;
    private static bool Ordinary(CatalogObject o,JsonObject p)=>o.Supported&&Text(p,"objectType")=="USER_TABLE"&&False(p,"has_explicit_owner")&&False(p,"has_security_policy");
    // SQL Server JSON_QUERY(FOR JSON PATH) encodes a known empty result as null.
    // Missing property is still unknown metadata, never treated as empty.
    private static JsonArray? KnownArray(JsonObject o,string p)=>!o.ContainsKey(p)?null:o[p] is null?new JsonArray():o[p] as JsonArray;
    private static bool SameTargetSubset(JsonArray a,JsonArray b)=>b.All(x=>a.Any(y=>JsonNode.DeepEquals(x,y)));
    private static bool NameAvailable(CatalogSnapshot target,ObjectKey key)=>
        !target.Objects.Any(x=>x.Key.Schema.Equals(key.Schema,StringComparison.OrdinalIgnoreCase)&&x.Key.Name.Equals(key.Name,StringComparison.OrdinalIgnoreCase)&&x.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal));
    private static bool OrdinaryColumn(JsonObject c)
    {
        // Treat default metadata separately; SafeColumnDefinition is reused
        // only as a type/feature validation, not as a generated ALTER.
        var clone=(JsonObject)c.DeepClone();clone["defaultDefinition"]=null;
        var name=Text(clone,"name");
        return name is not null&&SqlServerAdapter.SafeColumnDefinition(new(new(ObjectKind.Column,"probe",name,"probe"),clone.ToJsonString(),true,null,[]),false) is not null;
    }
    internal static bool LiteralOnly(ScalarExpression e)=>e switch
    {
        IntegerLiteral or NumericLiteral or BinaryLiteral or NullLiteral=>true,
        StringLiteral s=>s.IsNational||s.Value.All(c=>c<=127),
        ParenthesisExpression p=>LiteralOnly(p.Expression),
        UnaryExpression u when u.UnaryExpressionType is UnaryExpressionType.Positive or UnaryExpressionType.Negative=>u.Expression is IntegerLiteral or NumericLiteral,
        _=>false
    };
    private static bool Scalar(ScalarExpression e,IReadOnlySet<string> columns)=>e switch
    {
        ColumnReferenceExpression c=>c.ColumnType==ColumnType.Regular&&c.MultiPartIdentifier?.Identifiers.Count==1&&columns.Contains(c.MultiPartIdentifier.Identifiers[0].Value),
        ParenthesisExpression p=>Scalar(p.Expression,columns),
        _=>LiteralOnly(e)
    };
    internal static bool Predicate(BooleanExpression e,IReadOnlySet<string> columns)=>e switch
    {
        BooleanParenthesisExpression p=>Predicate(p.Expression,columns),
        BooleanBinaryExpression b when b.BinaryExpressionType is BooleanBinaryExpressionType.And or BooleanBinaryExpressionType.Or=>Predicate(b.FirstExpression,columns)&&Predicate(b.SecondExpression,columns),
        BooleanNotExpression n=>Predicate(n.Expression,columns),
        BooleanIsNullExpression n=>Scalar(n.Expression,columns),
        BooleanComparisonExpression b when b.ComparisonType is BooleanComparisonType.Equals or BooleanComparisonType.GreaterThan or BooleanComparisonType.LessThan or BooleanComparisonType.GreaterThanOrEqualTo or BooleanComparisonType.LessThanOrEqualTo or BooleanComparisonType.NotEqualToBrackets or BooleanComparisonType.NotEqualToExclamation=>Scalar(b.FirstExpression,columns)&&Scalar(b.SecondExpression,columns),
        _=>false
    };
    private sealed class ColumnRefs:TSqlFragmentVisitor
    {
        public readonly HashSet<string> Names=new(StringComparer.Ordinal);
        public override void ExplicitVisit(ColumnReferenceExpression c)
        {if(c.MultiPartIdentifier?.Identifiers.Count==1)Names.Add(c.MultiPartIdentifier.Identifiers[0].Value);base.ExplicitVisit(c);}
    }
    private static ConstraintDefinition? ParseConstraint(string sql,string name)
    {
        using var r=new StringReader(sql);var p=new TSql160Parser(true);var f=p.Parse(r,out var errors);
        if(errors.Count!=0||f is not TSqlScript s||s.Batches.Count!=1||s.Batches[0].Statements.Count!=1||
            s.Batches[0].Statements[0] is not AlterTableAddTableElementStatement add||add.Definition.ColumnDefinitions.Count!=0||add.Definition.TableConstraints.Count!=1)return null;
        var constraint=add.Definition.TableConstraints[0];
        return constraint.ConstraintIdentifier?.Value==name?constraint:null;
    }
    private static string? Candidate(CatalogObject o,CatalogObject sourceTable,CatalogObject targetTable,CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=JsonNode.Parse(sourceTable.Definition)?.AsObject();var b=JsonNode.Parse(targetTable.Definition)?.AsObject();var c=JsonNode.Parse(o.Definition)?.AsObject();
        if(a is null||b is null||c is null||!Ordinary(sourceTable,a)||!Ordinary(targetTable,b)||
            a["columns"] is not JsonArray ac||b["columns"] is not JsonArray bc||
            KnownArray(a,"children") is not JsonArray ach||KnownArray(b,"children") is not JsonArray bch||
            KnownArray(a,"indexes") is not JsonArray ai||KnownArray(b,"indexes") is not JsonArray bi||
            !SameTargetSubset(ach,bch)||!SameTargetSubset(ai,bi))return null;
        var kind=Text(c,"type_desc");var definition=Text(c,"definition");
        if(o.Key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||definition is null||Text(c,"name")!=o.Key.Name)return null;
        var cols=ac.OfType<JsonObject>().Where(OrdinaryColumn).Select(x=>Text(x,"name")!).ToHashSet(StringComparer.Ordinal);
        if(kind=="DEFAULT_CONSTRAINT")
        {
            var column=Text(c,"constraintColumn");
            if(column is null||!cols.Contains(column))return null;
            var sc=ac.OfType<JsonObject>().SingleOrDefault(x=>Text(x,"name")==column);
            var tc=bc.OfType<JsonObject>().SingleOrDefault(x=>Text(x,"name")==column);
            if(sc is null||tc is null||Text(sc,"defaultDefinition")!=definition||tc["defaultDefinition"] is not null)return null;
            sc["defaultDefinition"]=null;
            if(!JsonNode.DeepEquals(ac,bc))return null;
            var sql="ALTER TABLE "+Qualified(o.Key)+" ADD CONSTRAINT "+Q(o.Key.Name)+" DEFAULT "+definition+" FOR "+Q(column)+";";
            if(ParseConstraint(sql,o.Key.Name) is not DefaultConstraintDefinition d||d.WithValues||d.Column?.Value!=column||!LiteralOnly(d.Expression))return null;
            a.Remove("columns");b.Remove("columns");a.Remove("children");b.Remove("children");a.Remove("indexes");b.Remove("indexes");
            return JsonNode.DeepEquals(a,b)?sql:null;
        }
        if(kind=="CHECK_CONSTRAINT")
        {
            // SQL Server can associate even a CREATE TABLE table-syntax CHECK
            // with its single column and records database collation dependency.
            // Require the actual collation and referenced column identity, not
            // a guessed table-level or collation-independent definition.
            if(!c.ContainsKey("constraintColumn")||!False(c,"check_disabled")||!False(c,"check_not_trusted")||
                !False(c,"check_not_for_replication")||c["check_uses_database_collation"] is not JsonValue collFlag||!collFlag.TryGetValue<bool>(out _)||
                string.IsNullOrEmpty(Text(a,"databaseCollation"))||Text(a,"databaseCollation")!=Text(b,"databaseCollation")||!JsonNode.DeepEquals(ac,bc))return null;
            var sql="ALTER TABLE "+Qualified(o.Key)+" WITH CHECK ADD CONSTRAINT "+Q(o.Key.Name)+" CHECK "+definition+";";
            if(ParseConstraint(sql,o.Key.Name) is not CheckConstraintDefinition check||check.NotForReplication||(!Predicate(check.CheckCondition,cols)&&!ArithmeticCheckAdmission(source,target,o,sourceTable,targetTable,a,b,c,check)))return null;
            var refs=new ColumnRefs();check.CheckCondition.Accept(refs);
            if(Text(c,"constraintColumn") is { } associated?(refs.Names.Count!=1||!refs.Names.Contains(associated)):refs.Names.Count==1)return null;
            a.Remove("columns");b.Remove("columns");a.Remove("children");b.Remove("children");a.Remove("indexes");b.Remove("indexes");
            return JsonNode.DeepEquals(a,b)?sql:null;
        }
        return null;
    }
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var output=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        foreach(var o in a.Values.Where(x=>x.Key.Kind==ObjectKind.Constraint&&x.Supported&&x.Key.Parent is not null&&!b.ContainsKey(x.Id)))
        {
            if(!NameAvailable(target,o.Key))continue;
            var tid=new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent!).Id;
            var sid=new ObjectKey(ObjectKind.Schema,o.Key.Schema,o.Key.Schema).Id;
            if(!a.TryGetValue(tid,out var src)||!b.TryGetValue(tid,out var dst)||!a.TryGetValue(sid,out var ss)||!b.TryGetValue(sid,out var ts)||ss.Definition!=ts.Definition||!ss.Supported||!ts.Supported)continue;
            try
            {
                if(Candidate(o,src,dst,source,target) is { } constraint)output.Add(o.Id,new(constraint,[],AutoConstraintTable:src.Key));
                else if(KeyOrForeign(o,src,dst,source,target) is { } key)output.Add(o.Id,new(key,[],AutoConstraintTable:AutoKeyOrForeign(o,src)?src.Key:null));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { /* Unknown metadata: no script. */ }
        }
        return output;
    }
}
