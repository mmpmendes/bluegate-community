using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal sealed record ModuloCheckProposal(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,string Definition,string Sql,bool UsesDatabaseCollation,
    ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget);

internal static partial class SqlServerConstraintExport
{
    // This is outside the existing LiteralOnly/Scalar CHECK grammar: the
    // left-hand operand must be a native modulo expression. Only parity
    // with positive fixed divisor 2 is permitted; no overflow/division by zero.
    internal static string? ModuloIsEven(ObjectKey constraint,ObjectKey column,string expression)
    {
        if(expression.Length>512||!Regex.IsMatch(column.Name,@"\A[A-Za-z_][A-Za-z0-9_]{0,127}\z",RegexOptions.CultureInvariant)||
            !Regex.IsMatch(expression,@"\A[()\[\]%= A-Za-z0-9_]+\z",RegexOptions.CultureInvariant))return null;
        var sql="ALTER TABLE "+Qualified(constraint)+" WITH CHECK ADD CONSTRAINT "+Q(constraint.Name)+" CHECK "+expression+";";
        if(ParseConstraint(sql,constraint.Name) is not CheckConstraintDefinition check||check.NotForReplication)return null;
        static ScalarExpression ScalarUnwrap(ScalarExpression e)
        {while(e is ParenthesisExpression p)e=p.Expression;return e;}
        static BooleanExpression BoolUnwrap(BooleanExpression e)
        {while(e is BooleanParenthesisExpression p)e=p.Expression;return e;}
        if(BoolUnwrap(check.CheckCondition) is not BooleanComparisonExpression cmp||cmp.ComparisonType!=BooleanComparisonType.Equals||
           ScalarUnwrap(cmp.SecondExpression) is not IntegerLiteral {Value:"0"}||
           ScalarUnwrap(cmp.FirstExpression) is not BinaryExpression binary||binary.BinaryExpressionType!=BinaryExpressionType.Modulo||
           ScalarUnwrap(binary.SecondExpression) is not IntegerLiteral {Value:"2"}||
           ScalarUnwrap(binary.FirstExpression) is not ColumnReferenceExpression col||col.ColumnType!=ColumnType.Regular||
           col.MultiPartIdentifier?.Identifiers.Count!=1||col.MultiPartIdentifier.Identifiers[0].Value!=column.Name)return null;
        var refs=new ColumnRefs();check.CheckCondition.Accept(refs);
        return refs.Names.SetEquals([column.Name])?sql:null;
    }
}

internal static partial class SqlServerExistingDefaultReview
{
    internal static ModuloCheckProposal? AnalyzeModuloCheck(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||key.Kind!=ObjectKind.Constraint||key.Parent is null||
                key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                !target.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                target.Objects.Any(x=>x.Id==key.Id||x.Key.Schema.Equals(key.Schema,StringComparison.OrdinalIgnoreCase)&&
                    x.Key.Name.Equals(key.Name,StringComparison.OrdinalIgnoreCase)&&x.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)))return null;
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);var schema=new ObjectKey(ObjectKind.Schema,key.Schema,key.Schema);
            var schemaSource=source.Objects.SingleOrDefault(x=>x.Id==schema.Id);var schemaTarget=target.Objects.SingleOrDefault(x=>x.Id==schema.Id);
            if(schemaSource is not {Supported:true}||schemaTarget is not {Supported:true}||schemaSource.Definition!=schemaTarget.Definition)return null;
            var a=source.Objects.SingleOrDefault(x=>x.Id==table.Id);var b=target.Objects.SingleOrDefault(x=>x.Id==table.Id);
            var ck=source.Objects.SingleOrDefault(x=>x.Id==key.Id);
            if(a is not {Supported:true}||b is not {Supported:true}||ck is not {Supported:true}||
                JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||JsonNode.Parse(ck.Definition) is not JsonObject def||
                !OrdinaryTable(st)||!OrdinaryTable(tt)||!Empty(tt,"children")||st["children"] is not JsonArray {Count:1} children||
                !JsonNode.DeepEquals(children[0],def)||S(def,"type_desc")!="CHECK_CONSTRAINT"||S(def,"name")!=key.Name||
                !Flag(def,"check_disabled",false)||!Flag(def,"check_not_trusted",false)||!Flag(def,"check_not_for_replication",false)||
                def["check_uses_database_collation"] is not JsonValue coll||!coll.TryGetValue<bool>(out var usesCollation)||
                S(def,"constraintColumn") is not {Length:>0} name||S(def,"definition") is not { } text||
                st["columns"] is not JsonArray {Count:1} sc||tt["columns"] is not JsonArray {Count:1} tc||
                sc[0] is not JsonObject scol||tc[0] is not JsonObject tcol||S(scol,"name")!=name||S(tcol,"name")!=name||
                !OrdinaryColumn(scol,"bigint")||!OrdinaryColumn(tcol,"bigint")||!Flag(scol,"is_nullable",true)||!Flag(tcol,"is_nullable",true)||
                !Null(scol,"defaultDefinition")||!Null(tcol,"defaultDefinition")||!JsonNode.DeepEquals(scol,tcol))return null;
            var column=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
            if(new[]{table.Schema,table.Name,column.Name,key.Name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl))||
                SqlServerConstraintExport.ModuloIsEven(key,column,text) is not { } sql)return null;
            var left=source.Objects.SingleOrDefault(x=>x.Id==column.Id);var right=target.Objects.SingleOrDefault(x=>x.Id==column.Id);
            if(left is not {Supported:true}||right is not {Supported:true}||!JsonNode.DeepEquals(JsonNode.Parse(left.Definition),scol)||
                !JsonNode.DeepEquals(JsonNode.Parse(right.Definition),tcol)||!ck.Dependencies.SequenceEqual([table.Id])||
                !left.Dependencies.SequenceEqual([table.Id])||!right.Dependencies.SequenceEqual([table.Id])||!a.Dependencies.SequenceEqual(b.Dependencies))return null;
            bool Child(CatalogObject o)=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name;
            if(!source.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id,key.Id])||
                !target.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id]))return null;
            tt["children"]=st["children"]?.DeepClone();if(!JsonNode.DeepEquals(st,tt))return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(x=>x.Id==a.Id?a:x).Append(ck),target.CoverageLimits);
            return new(table,column,key,text,sql,usesCollation,[a,ck],expected);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }
}

internal sealed class SqlServerModuloCheckCandidate
{
    internal ModuloCheckProposal Proposal{get;}
    internal SqlServerModuloCheckEvidence.Review Evidence{get;}
    internal string ReviewSha256{get;}
    internal string SqlSha256=>ModelJson.Hash(Proposal.Sql);
    private SqlServerModuloCheckCandidate(ModuloCheckProposal p,SqlServerModuloCheckEvidence.Review e,SelectionRequest request)
    {
        Proposal=p;Evidence=e;
        ReviewSha256=ModelJson.Hash(ModelJson.Serialize(new {Kind="sqlserver-modulo-check-draft-v1",request.SourceEndpoint,request.TargetEndpoint,
            request.SourceFingerprint,request.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
            Evidence=e.Digest,Expected=p.ExpectedTarget.Fingerprint,SqlSha256}));
    }
    internal static SqlServerModuloCheckCandidate? Prepare(ComparisonReport report,SelectionRequest request,SqlServerModuloCheckEvidence.Review? evidence)
    {
        if(evidence is null||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
            request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
            request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||
            request.ObjectIds.Length!=1||request.IncludeDependencies||request.AllowDestructive)return null;
        var d=report.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);var p=evidence.Proposal;
        if(d is null||d.Key!=p.Constraint||d.Action!=ChangeAction.Add||d.ExportSupported||!d.Dependencies.IsEmpty||
            d.TargetDefinition is not null||d.SourceDefinition!=report.Source.Objects.SingleOrDefault(x=>x.Id==p.Constraint.Id)?.Definition||
            report.SourceFingerprint!=evidence.Source.Catalog.Fingerprint||report.TargetFingerprint!=evidence.Target.Catalog.Fingerprint)return null;
        var checkedReview=SqlServerModuloCheckEvidence.Bind(evidence.Source,evidence.Target,p.Constraint);
        return checkedReview is not null&&checkedReview.Digest==evidence.Digest?new(checkedReview.Proposal,checkedReview,request):null;
    }
}
