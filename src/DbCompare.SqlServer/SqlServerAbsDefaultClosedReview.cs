using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Separate closed research contract; no product dispatch, coverage or UI.
internal sealed record AbsDefaultProposal(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,string Definition,string Sql,int Value,
    ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget);

internal static partial class SqlServerConstraintExport
{
    internal static (string Sql,int Value)? FixedAbsDefault(ObjectKey constraint,ObjectKey column,string expression)
    {
        if(constraint.Kind!=ObjectKind.Constraint||constraint.Parent is null||column.Kind!=ObjectKind.Column||column.Schema!=constraint.Schema||column.Parent!=constraint.Parent||
            new[]{constraint.Schema,constraint.Parent,constraint.Name,column.Name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl))||
            expression.Length>80||!Regex.IsMatch(expression,@"\A[() 7AaBbSs-]+\z",RegexOptions.CultureInvariant)||expression.Count(c=>c=='-')!=1)return null;
        var sql="ALTER TABLE "+Qualified(constraint)+" ADD CONSTRAINT "+Q(constraint.Name)+" DEFAULT "+expression+" FOR "+Q(column.Name)+";";
        if(ParseConstraint(sql,constraint.Name) is not DefaultConstraintDefinition dc||dc.WithValues||dc.Column?.Value!=column.Name)return null;
        static ScalarExpression Unwrap(ScalarExpression e){while(e is ParenthesisExpression p)e=p.Expression;return e;}
        if(Unwrap(dc.Expression) is not FunctionCall f||f.CallTarget is not null||f.FunctionName.QuoteType!=QuoteType.NotQuoted||
           !f.FunctionName.Value.Equals("ABS",StringComparison.OrdinalIgnoreCase)||f.Parameters.Count!=1||
           f.OverClause is not null||f.WithinGroupClause is not null||f.UniqueRowFilter!=UniqueRowFilter.NotSpecified||
           Unwrap(f.Parameters[0]) is not UnaryExpression {UnaryExpressionType:UnaryExpressionType.Negative} unary||
           Unwrap(unary.Expression) is not IntegerLiteral {Value:"7"})return null;
        return (sql,7);
    }
}

internal static partial class SqlServerExistingDefaultReview
{
    internal static AbsDefaultProposal? AnalyzeAbsDefault(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key)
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
                !OrdinaryColumn(scol,"int")||!OrdinaryColumn(tcol,"int")||!Flag(scol,"is_nullable",true)||!Flag(tcol,"is_nullable",true)||!Null(tcol,"defaultDefinition")||S(scol,"defaultDefinition")!=text)return null;
            var column=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
            if(new[]{table.Schema,table.Name,column.Name,key.Name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl))||
                SqlServerConstraintExport.FixedAbsDefault(key,column,text) is not { } parsed)return null;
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

internal static class SqlServerAbsDefaultClosedReview
{
    // This is deliberately not configurable by callers and not used by Apply.
    internal static bool NativeGatePassed=>false;
    internal sealed record Review(SqlServerDateDefaultEvidence.Bound Source,SqlServerDateDefaultEvidence.Bound Target,AbsDefaultProposal Proposal,string Digest);
    private static bool Physical(SqlServerDateDefaultEvidence.Bound b,ObjectKey table,int id,int schema)=>
        b.Physical.Identity is not null&&b.Physical.DdlSafe&&id>0&&schema>0&&SqlServerWideningStatistics.Empty(b.Statistics,table)&&b.Statistics.ObjectId==id&&
        b.Physical.Objects.TryGetValue(table.Id,out var row)&&row.ObjectId==id&&row.SchemaId==schema&&row.Type=="U"&&!string.IsNullOrWhiteSpace(row.Modified);
    internal static Review? Bind(SqlServerDateDefaultEvidence.Bound? source,SqlServerDateDefaultEvidence.Bound? target,ObjectKey key)
    {
        if(NativeGatePassed||source is null||target is null||!SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity))return null;
        var p=SqlServerExistingDefaultReview.AnalyzeAbsDefault(source.Catalog,target.Catalog,key);
        if(p is null||source.Present is not { } e||source.Absent is not null||target.Absent is not { } absent||target.Present is not null||
            e.Constraint!=p.Constraint||e.Column!=p.Column||e.ColumnId!=1||e.ConstraintId<=0||e.Owner!="dbo"||e.Definition!=p.Definition||
            string.IsNullOrWhiteSpace(e.TableCreated)||string.IsNullOrWhiteSpace(e.ConstraintCreated)||!e.MetadataVisible||!e.DependenciesAbsent||!e.UnpreservedMetadataAbsent||
            !Physical(source,p.Table,e.TableId,e.SchemaId)||absent.Constraint!=p.Constraint||absent.Column!=p.Column||absent.ColumnId!=1||
            string.IsNullOrWhiteSpace(absent.TableCreated)||!Physical(target,p.Table,absent.TableId,absent.SchemaId))return null;
        object Side(SqlServerDateDefaultEvidence.Bound x)=>new{Fingerprint=x.Catalog.Fingerprint,x.Physical.Identity,x.Physical.DdlSafe,
            Objects=x.Physical.Objects.OrderBy(o=>o.Key,StringComparer.Ordinal).Select(o=>o.Value).ToArray(),x.Statistics,x.Present,x.Absent};
        return new(source,target,p,ModelJson.Hash(ModelJson.Serialize(new{Version=1,Scope="fixed_abs_closed",Source=Side(source),Target=Side(target),p.Constraint,p.Column,p.Sql,Expected=p.ExpectedTarget.Fingerprint})));
    }
}
