using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal sealed record DateDefaultProposal(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,string Definition,string Sql,DateOnly Value,
    ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget);

internal static partial class SqlServerConstraintExport
{
    // A tiny lexical allowlist complements the parsed AST. No schema/UDF,
    // comments, parameters, identifiers, strings, arithmetic, or additional
    // grammar can be smuggled into the approved command. Keep the exact
    // observed native expression, rather than guessing its normalization.
    internal static (string Sql,DateOnly Value)? DateFromParts(ObjectKey constraint,ObjectKey column,string expression)
    {
        if(expression.Length>120||!Regex.IsMatch(expression,@"\A[() ,0-9A-Za-z]+\z",RegexOptions.CultureInvariant)||
           !expression.Contains("datefromparts",StringComparison.OrdinalIgnoreCase))return null;
        var sql="ALTER TABLE "+Qualified(constraint)+" ADD CONSTRAINT "+Q(constraint.Name)+" DEFAULT "+expression+" FOR "+Q(column.Name)+";";
        if(ParseConstraint(sql,constraint.Name) is not DefaultConstraintDefinition dc||dc.WithValues||dc.Column?.Value!=column.Name)return null;
        static ScalarExpression Unwrap(ScalarExpression e)
        {while(e is ParenthesisExpression p)e=p.Expression;return e;}
        if(Unwrap(dc.Expression) is not FunctionCall f||f.CallTarget is not null||
            f.FunctionName.QuoteType!=QuoteType.NotQuoted||!f.FunctionName.Value.Equals("DATEFROMPARTS",StringComparison.OrdinalIgnoreCase)||
            f.Parameters.Count!=3||f.OverClause is not null||f.WithinGroupClause is not null||f.UniqueRowFilter!=UniqueRowFilter.NotSpecified)return null;
        var ints=new List<int>();
        foreach(var parameter in f.Parameters)
        {
            if(Unwrap(parameter) is not IntegerLiteral i||!Regex.IsMatch(i.Value,@"\A[1-9][0-9]{0,3}\z",RegexOptions.CultureInvariant)||
                !int.TryParse(i.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var n))return null;
            ints.Add(n);
        }
        try{return (sql,new DateOnly(ints[0],ints[1],ints[2]));}
        catch(ArgumentOutOfRangeException){return null;}
    }
}

internal static partial class SqlServerExistingDefaultReview
{
    private static bool OrdinaryDateColumn(JsonObject c)=>S(c,"typeSchema")=="sys"&&S(c,"typeName")=="date"&&
        c["ordinal"]?.GetValue<int>()==1&&c["max_length"]?.GetValue<int>()==3&&c["precision"]?.GetValue<int>()==10&&Zero(c,"scale")&&
        Flag(c,"is_nullable",true)&&(Flag(c,"is_ansi_padded",true)||Flag(c,"is_ansi_padded",false))&&
        new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"}.All(x=>Flag(c,x,false))&&
        Zero(c,"generated_always_type")&&Zero(c,"xml_collection_id")&&
        new[]{"encryption_type","collation_name","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"}.All(x=>Null(c,x));
    internal static DateDefaultProposal? AnalyzeDateDefault(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||key.Kind!=ObjectKind.Constraint||key.Parent is null||
                key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                !target.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                target.Objects.Any(x=>x.Id==key.Id||x.Key.Schema.Equals(key.Schema,StringComparison.OrdinalIgnoreCase)&&
                    x.Key.Name.Equals(key.Name,StringComparison.OrdinalIgnoreCase)&&x.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)))return null;
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
            var schema=new ObjectKey(ObjectKind.Schema,key.Schema,key.Schema);
            var schemaSource=source.Objects.SingleOrDefault(x=>x.Id==schema.Id);var schemaTarget=target.Objects.SingleOrDefault(x=>x.Id==schema.Id);
            if(schemaSource is not {Supported:true}||schemaTarget is not {Supported:true}||schemaSource.Definition!=schemaTarget.Definition)return null;
            var a=source.Objects.SingleOrDefault(x=>x.Id==table.Id);var b=target.Objects.SingleOrDefault(x=>x.Id==table.Id);
            var dc=source.Objects.SingleOrDefault(x=>x.Id==key.Id);
            if(a is not {Supported:true}||b is not {Supported:true}||dc is not {Supported:true}||
                JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||JsonNode.Parse(dc.Definition) is not JsonObject def||
                !OrdinaryTable(st)||!OrdinaryTable(tt)||!Empty(tt,"children")||st["children"] is not JsonArray {Count:1} children||
                !JsonNode.DeepEquals(children[0],def)||S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"name")!=key.Name||
                S(def,"constraintColumn") is not {Length:>0} name||S(def,"definition") is not { } text||
                st["columns"] is not JsonArray {Count:1} sc||tt["columns"] is not JsonArray {Count:1} tc||
                sc[0] is not JsonObject scol||tc[0] is not JsonObject tcol||S(scol,"name")!=name||S(tcol,"name")!=name||
                !OrdinaryDateColumn(scol)||!OrdinaryDateColumn(tcol)||!Null(tcol,"defaultDefinition")||S(scol,"defaultDefinition")!=text)return null;
            var column=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
            if(new[]{table.Schema,table.Name,column.Name,key.Name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl))||
                SqlServerConstraintExport.DateFromParts(key,column,text) is not { } parsed)return null;
            var left=source.Objects.SingleOrDefault(x=>x.Id==column.Id);var right=target.Objects.SingleOrDefault(x=>x.Id==column.Id);
            if(left is not {Supported:true}||right is not {Supported:true}||!JsonNode.DeepEquals(JsonNode.Parse(left.Definition),scol)||
                !JsonNode.DeepEquals(JsonNode.Parse(right.Definition),tcol)||!dc.Dependencies.SequenceEqual([table.Id])||
                !left.Dependencies.SequenceEqual([table.Id])||!right.Dependencies.SequenceEqual([table.Id])||!a.Dependencies.SequenceEqual(b.Dependencies))return null;
            bool Child(CatalogObject o)=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name;
            if(!source.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id,key.Id])||
                !target.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id]))return null;
            tcol["defaultDefinition"]=text;tt["children"]=st["children"]?.DeepClone();
            if(!JsonNode.DeepEquals(scol,tcol)||!JsonNode.DeepEquals(st,tt))return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(x=>x.Id==a.Id?a:x.Id==left.Id?left:x).Append(dc),target.CoverageLimits);
            return new(table,column,key,text,parsed.Sql,parsed.Value,[a,left,dc],expected);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }
}
internal sealed class SqlServerDateDefaultCandidate
{
    internal DateDefaultProposal Proposal{get;}
    internal SqlServerDateDefaultEvidence.Review Evidence{get;}
    internal string ReviewSha256{get;}
    internal string SqlSha256=>ModelJson.Hash(Proposal.Sql);
    private SqlServerDateDefaultCandidate(DateDefaultProposal p,SqlServerDateDefaultEvidence.Review e,SelectionRequest request)
    {
        Proposal=p;Evidence=e;
        ReviewSha256=ModelJson.Hash(ModelJson.Serialize(new {Kind="sqlserver-datefromparts-default-draft-v1",request.SourceEndpoint,request.TargetEndpoint,
            request.SourceFingerprint,request.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
            Evidence=e.Digest,Expected=p.ExpectedTarget.Fingerprint,SqlSha256}));
    }
    internal static SqlServerDateDefaultCandidate? Prepare(ComparisonReport report,SelectionRequest request,SqlServerDateDefaultEvidence.Review? evidence)
    {
        if(evidence is null||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
            request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
            request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||
            request.ObjectIds.Length!=1||request.IncludeDependencies||request.AllowDestructive)return null;
        var d=report.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);var p=evidence.Proposal;
        if(d is null||d.Key!=p.Constraint||d.Action!=ChangeAction.Add||d.ExportSupported||!d.Dependencies.IsEmpty||
            d.TargetDefinition is not null||d.SourceDefinition!=report.Source.Objects.SingleOrDefault(x=>x.Id==p.Constraint.Id)?.Definition||
            report.SourceFingerprint!=evidence.Source.Catalog.Fingerprint||report.TargetFingerprint!=evidence.Target.Catalog.Fingerprint)return null;
        var checkedReview=SqlServerDateDefaultEvidence.Bind(evidence.Source,evidence.Target,p.Constraint);
        return checkedReview is not null&&checkedReview.Digest==evidence.Digest?new(checkedReview.Proposal,checkedReview,request):null;
    }
}
