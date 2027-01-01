using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// F1-03 closed structural proposal. It is deliberately neither an export
// nor an executable plan. Provider/native evidence must independently prove
// actual literal conversion/deparser, permissions, dependencies, locking,
// catalog completeness and row effects before admitting any new range.
internal static class SqlServerIntegerDefaultContract
{
    internal enum Operation { ExistingColumn, AppendNullable, AppendRequired }
    internal enum HistoricalEffect { PreserveExistingValues, NewColumnNull, NewColumnLiteral }
    internal sealed record Literal(OrdinaryIntegerType Type,long Value,string ObservedDefinitionSha256)
    {
        internal string Sql=>"("+Value.ToString(CultureInfo.InvariantCulture)+")";
    }
    internal sealed record Proposal(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,ObjectKey? Seed,
        Operation Operation,HistoricalEffect Historical,Literal Literal,bool Nullable,string Sql,
        ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget)
    {
        internal bool CanApply=>false;
        internal bool RequiresExistingRowsConfirmation=>Historical==HistoricalEffect.NewColumnLiteral;
        internal long? HistoricalNewValue=>Historical==HistoricalEffect.NewColumnLiteral?Literal.Value:null;
    }
    internal sealed record Review(Proposal Proposal,string ReviewSha256)
    {
        internal bool CanApply=>false;
    }
    // For ExistingColumn, Old is the selected historical value (possibly NULL)
    // and New is absent. For appending a column, Old is the original non-null
    // bigint seed and New is absent in the before image. Preserve duplicates.
    internal sealed record Row(long? Old,long? New=null);
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static bool ValidName(string? s)
    {
        if(string.IsNullOrWhiteSpace(s)||s.Length>128||s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029')||
            s.StartsWith("<system-generated:",StringComparison.Ordinal))return false;
        try{_ = new UTF8Encoding(false,true).GetByteCount(s);return true;}
        catch(EncoderFallbackException){return false;}
    }
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool expected)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b==expected;
    private static bool Null(JsonObject n,string key)=>n.ContainsKey(key)&&n[key] is null;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray{Count:0});
    private static bool Within(OrdinaryIntegerType type,long value)=>type switch
    {
        OrdinaryIntegerType.Int=>value is >= int.MinValue and <= int.MaxValue,
        OrdinaryIntegerType.BigInt=>true,
        _=>false
    };

    internal static Literal? Parse(string? observedDefinition,OrdinaryIntegerType type)
    {
        // Closed lexical vocabulary excludes comments, statement separators,
        // strings, casts and arbitrary provider expressions. ScriptDom then
        // proves a single native literal AST, not an arbitrary expression tree.
        if(type is not (OrdinaryIntegerType.Int or OrdinaryIntegerType.BigInt)||observedDefinition is not {Length:>0 and <=128} text||
            !Regex.IsMatch(text,@"\A[0-9+\-.() ]+\z",RegexOptions.CultureInvariant))return null;
        using var reader=new StringReader("ALTER TABLE [probe].[probe] ADD CONSTRAINT [probe] DEFAULT "+text+" FOR [probe];");
        var ast=new TSql160Parser(true).Parse(reader,out var errors);
        if(errors.Count!=0||ast is not TSqlScript{Batches:[var batch]}||
            batch.Statements is not [AlterTableAddTableElementStatement add]||
            add.Definition.ColumnDefinitions.Count!=0||
            add.Definition.TableConstraints is not [DefaultConstraintDefinition{WithValues:false,Column.Value:"probe"} d]||
            d.ConstraintIdentifier?.Value!="probe")return null;
        ScalarExpression expression=d.Expression;
        while(expression is ParenthesisExpression p)expression=p.Expression;
        var sign=1;
        if(expression is UnaryExpression u&&u.UnaryExpressionType is UnaryExpressionType.Positive or UnaryExpressionType.Negative)
        {
            sign=u.UnaryExpressionType==UnaryExpressionType.Negative?-1:1;
            expression=u.Expression;
            while(expression is ParenthesisExpression p)expression=p.Expression;
        }
        var token=expression switch{IntegerLiteral i=>i.Value,NumericLiteral n=>n.Value,_=>null};
        if(token is null||!Regex.IsMatch(token,@"\A(?:0|[1-9][0-9]{0,18})\.?\z",RegexOptions.CultureInvariant))return null;
        bool dot=token.EndsWith(".",StringComparison.Ordinal);
        if(!BigInteger.TryParse(dot?token[..^1]:token,NumberStyles.None,CultureInfo.InvariantCulture,out var magnitude)||
            dot&&magnitude<=int.MaxValue)return null;
        // The observed canonical SQL Server deparser uses a trailing dot for
        // large integral numeric literals. No fractional or exponential value.
        var number=sign*magnitude;
        if(number<long.MinValue||number>long.MaxValue||!Within(type,(long)number))return null;
        return new(type,(long)number,ModelJson.Hash(text));
    }

    private static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    private static CatalogObject? One(CatalogSnapshot s,ObjectKey key)=>s.Objects.SingleOrDefault(x=>x.Key==key);
    private static bool SameChild(CatalogObject? observed,JsonObject shape,ObjectKey parent)=>
        observed is {Supported:true}&&observed.Dependencies.SequenceEqual([parent.Id])&&JsonNode.DeepEquals(JsonNode.Parse(observed.Definition),shape);
    private static bool Local(CatalogObject o,ObjectKey t)=>Fold.Equals(o.Key.Schema,t.Schema)&&Fold.Equals(o.Key.Parent,t.Name);
    private static bool Inventory(CatalogSnapshot s,ObjectKey table,params ObjectKey[] children)
    {
        var actual=s.Objects.Where(o=>Local(o,table)).ToArray();
        return actual.Length==children.Length&&actual.Select(o=>o.Key).ToHashSet().SetEquals(children)&&
            !s.Objects.Any(o=>o.Key!=table&&!actual.Contains(o)&&o.Dependencies.Any(d=>d==table.Id||children.Any(c=>c.Id==d)));
    }

    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint,Operation operation,bool withValues=false)
    {
        // Catalog DEFAULT does not encode historical backfill intent. WITH
        // VALUES is not inferred or silently upgraded into ADD DEFAULT.
        if(withValues||!Enum.IsDefined(operation)||source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||
            column.Kind!=ObjectKind.Column||constraint.Kind!=ObjectKind.Constraint||column.Schema!="dbo"||constraint.Schema!=column.Schema||
            column.Parent is null||constraint.Parent!=column.Parent||!ValidName(column.Name)||!ValidName(column.Parent)||!ValidName(constraint.Name)||
            !source.CoverageLimits.Contains("SQL Server catalog major version: 16",Ordinal)||!target.CoverageLimits.Contains("SQL Server catalog major version: 16",Ordinal))return null;
        try
        {
            var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent);
            var schema=new ObjectKey(ObjectKind.Schema,column.Schema,column.Schema);
            var a=One(source,table);var b=One(target,table);var ss=One(source,schema);var ts=One(target,schema);
            var newCol=One(source,column);var newDef=One(source,constraint);
            if(a is not {Supported:true}||b is not {Supported:true}||ss is not {Supported:true}||ts is not {Supported:true}||
                !Same(ss,ts)||!SqlServerNullabilityExport.DboSchema(ss)||!ss.Dependencies.IsEmpty||
                !a.Dependencies.SequenceEqual([schema.Id])||!b.Dependencies.SequenceEqual([schema.Id])||
                newCol is not {Supported:true}||newDef is not {Supported:true}||
                source.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=source.Objects.Length||
                target.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=target.Objects.Length||
                source.Objects.Concat(target.Objects).Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,table.Name))||
                source.Objects.Any(o=>o.Key!=constraint&&Fold.Equals(o.Key.Schema,constraint.Schema)&&Fold.Equals(o.Key.Name,constraint.Name)&&
                    o.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal))||
                target.Objects.Any(o=>Fold.Equals(o.Key.Schema,constraint.Schema)&&Fold.Equals(o.Key.Name,constraint.Name)&&
                    o.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal))||
                JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||
                !SqlServerExistingDefaultReview.OrdinaryTable(st)||!SqlServerExistingDefaultReview.OrdinaryTable(tt)||
                st["columns"] is not JsonArray sc||tt["columns"] is not JsonArray tc||tc.Count!=1||
                st["children"] is not JsonArray{Count:1} dc||dc[0] is not JsonObject def||!Empty(tt,"children")||
                S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"name")!=constraint.Name||S(def,"constraintColumn")!=column.Name||
                S(def,"definition") is not {} expression||!SameChild(newDef,def,table))return null;
            var existing=operation==Operation.ExistingColumn;
            if(sc.Count!=(existing?1:2)||sc[existing?0:1] is not JsonObject nc||tc[0] is not JsonObject old||
                S(nc,"name")!=column.Name||S(nc,"defaultDefinition")!=expression||
                S(nc,"typeName") is not ("int" or "bigint")||!SqlServerExistingDefaultReview.OrdinaryColumn(nc,S(nc,"typeName")!,existing?1:2)||
                !SameChild(newCol,nc,table))return null;
            var type=S(nc,"typeName")=="int"?OrdinaryIntegerType.Int:OrdinaryIntegerType.BigInt;
            if(Parse(expression,type) is not {} literal)return null;
            var nullable=Flag(nc,"is_nullable",true);
            if(!nullable&&!Flag(nc,"is_nullable",false))return null;
            ObjectKey? seed=null;
            CatalogObject[] replacements;
            if(existing)
            {
                var oldCol=One(target,column);
                if(!SameChild(oldCol,old,table)||!Null(old,"defaultDefinition")||
                    !Inventory(source,table,column,constraint)||!Inventory(target,table,column))return null;
                var plain=(JsonObject)nc.DeepClone();plain["defaultDefinition"]=null;
                if(!JsonNode.DeepEquals(plain,old))return null;
                replacements=[a,newCol,newDef];
            }
            else
            {
                if(nullable!=(operation==Operation.AppendNullable)||sc[0] is not JsonObject srcSeed||
                    S(srcSeed,"name") is not {} seedName||!ValidName(seedName)||Fold.Equals(seedName,column.Name)||
                    !SqlServerExistingDefaultReview.OrdinaryColumn(srcSeed,"bigint")||!Flag(srcSeed,"is_nullable",false)||
                    !Null(srcSeed,"defaultDefinition")||!JsonNode.DeepEquals(srcSeed,old))return null;
                seed=new ObjectKey(ObjectKind.Column,table.Schema,seedName,table.Name);
                if(!SameChild(One(source,seed),srcSeed,table)||!SameChild(One(target,seed),old,table)||
                    !Inventory(source,table,seed,column,constraint)||!Inventory(target,table,seed))return null;
                replacements=[a,newCol,newDef];
            }
            st.Remove("columns");tt.Remove("columns");st.Remove("children");tt.Remove("children");
            if(!JsonNode.DeepEquals(st,tt))return null;
            var changed=replacements.ToDictionary(o=>o.Id,Ordinal);
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>changed.GetValueOrDefault(o.Id)??o)
                .Concat(replacements.Where(o=>!target.Objects.Any(t=>t.Id==o.Id))),target.CoverageLimits);
            var qualified=Q(table.Schema)+"."+Q(table.Name);
            var sql=existing?"ALTER TABLE "+qualified+" ADD CONSTRAINT "+Q(constraint.Name)+" DEFAULT "+literal.Sql+" FOR "+Q(column.Name)+";":
                "ALTER TABLE "+qualified+" ADD "+Q(column.Name)+" "+(type==OrdinaryIntegerType.Int?"int":"bigint")+
                (nullable?" NULL":" NOT NULL")+" CONSTRAINT "+Q(constraint.Name)+" DEFAULT "+literal.Sql+";";
            var effect=existing?HistoricalEffect.PreserveExistingValues:nullable?HistoricalEffect.NewColumnNull:HistoricalEffect.NewColumnLiteral;
            return new(table,column,constraint,seed,operation,effect,literal,nullable,sql,replacements.ToImmutableArray(),expected);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }

    internal static Review? Bind(ComparisonReport report,SelectionRequest request,ObjectKey column,ObjectKey constraint,Operation operation)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
                report.SourceEndpoint==report.TargetEndpoint||request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
                request.AllowDestructive||!request.ObjectIds.SequenceEqual([operation==Operation.ExistingColumn?constraint.Id:column.Id]))return null;
            var p=Analyze(report.Source,report.Target,column,constraint,operation);
            var d=report.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);
            if(p is null||d is not {Action:ChangeAction.Add,TargetDefinition:null}||d.Key!=(operation==Operation.ExistingColumn?constraint:column)||
                !d.Dependencies.IsEmpty||d.Risks.IsDefault||d.Risks.Contains(Risk.PossibleDataLoss))return null;
            return new(p,ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_integer_default_closed_v1",report.SourceEndpoint,report.TargetEndpoint,
                report.SourceFingerprint,report.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
                p.Operation,p.Historical,p.RequiresExistingRowsConfirmation,p.Literal,p.Sql,Expected=p.ExpectedTarget.Fingerprint,Difference=d})));
        }
        catch(Exception e) when(e is InvalidOperationException or PlanBlockedException or ArgumentException){return null;}
    }

    internal static bool HistoricalRowsMatch(Proposal p,ImmutableArray<Row> before,ImmutableArray<Row> after)
    {
        if(!Within(p.Literal.Type,p.Literal.Value)||
            (p.Operation switch
            {
                Operation.ExistingColumn=>p.Historical!=HistoricalEffect.PreserveExistingValues||p.Seed is not null,
                Operation.AppendNullable=>p.Historical!=HistoricalEffect.NewColumnNull||!p.Nullable||p.Seed is null,
                Operation.AppendRequired=>p.Historical!=HistoricalEffect.NewColumnLiteral||p.Nullable||p.Seed is null,
                _=>true
            }))return false;
        if(before.IsDefault||after.IsDefault||before.Length>10000||after.Length!=before.Length||
            before.Any(r=>r is null||r.New is not null)||after.Any(r=>r is null))return false;
        if(p.Operation==Operation.ExistingColumn)
        {
            if(before.Concat(after).Any(r=>r.New is not null||r.Old is null&&!p.Nullable||r.Old is long v&&!Within(p.Literal.Type,v)))return false;
        }
        else if(before.Any(r=>r.Old is null)||after.Any(r=>r.Old is null||r.New!=p.HistoricalNewValue))return false;
        // Sorting preserves multiplicity; neither equality of count nor
        // equality of sets is enough to prove historical row preservation.
        return before.Select(r=>r.Old).Order().SequenceEqual(after.Select(r=>r.Old).Order());
    }
}
