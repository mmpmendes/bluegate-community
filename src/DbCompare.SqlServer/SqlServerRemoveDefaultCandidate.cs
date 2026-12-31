using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

internal enum RemoveDefaultValueType { Int64, Int32 }

internal sealed record RemoveDefaultProposal(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,string Definition,
    ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget,RemoveDefaultValueType ValueType=RemoveDefaultValueType.Int64)
{
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    internal string Sql=>"ALTER TABLE "+Q(Table.Schema)+"."+Q(Table.Name)+" DROP CONSTRAINT "+Q(Constraint.Name)+";";
}

internal static partial class SqlServerExistingDefaultReview
{
    // Reuses the exact existing DEFAULT shape/feature checks; only an explicitly
    // named positive canonical integer DEFAULT on one ordinary bigint NULL
    // or independently qualified int NULL column may be removed. A separate
    // physical review and exact writer native row type remain mandatory.
    internal static RemoveDefaultProposal? AnalyzeRemoval(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||key.Kind!=ObjectKind.Constraint||key.Parent is null||
                key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                !target.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                source.Objects.Any(x=>x.Id==key.Id||x.Key.Schema.Equals(key.Schema,StringComparison.OrdinalIgnoreCase)&&
                    x.Key.Name.Equals(key.Name,StringComparison.OrdinalIgnoreCase)&&x.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)))return null;
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
            var a=source.Objects.SingleOrDefault(x=>x.Id==table.Id);var b=target.Objects.SingleOrDefault(x=>x.Id==table.Id);
            var dc=target.Objects.SingleOrDefault(x=>x.Id==key.Id);
            if(a is not {Supported:true}||b is not {Supported:true}||dc is not {Supported:true}||
                JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||JsonNode.Parse(dc.Definition) is not JsonObject def||
                !OrdinaryTable(st)||!OrdinaryTable(tt)||!Empty(st,"children")||tt["children"] is not JsonArray {Count:1} children||
                !JsonNode.DeepEquals(children[0],def)||S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"name")!=key.Name||
                S(def,"constraintColumn") is not {Length:>0} name||S(def,"definition") is not { } text||
                !Literal(text,"bigint",out var value)||value<1||value>int.MaxValue||text!="(("+value.ToString(CultureInfo.InvariantCulture)+"))"||
                st["columns"] is not JsonArray {Count:1} sc||tt["columns"] is not JsonArray {Count:1} tc||
                sc[0] is not JsonObject scol||tc[0] is not JsonObject tcol||S(scol,"name")!=name||S(tcol,"name")!=name||
                S(scol,"typeName") is not ("bigint" or "int")||S(scol,"typeName") is not { } type||
                !OrdinaryColumn(scol,type)||!OrdinaryColumn(tcol,type)||!Flag(scol,"is_nullable",true)||!Flag(tcol,"is_nullable",true)||
                !Null(scol,"defaultDefinition")||S(tcol,"defaultDefinition")!=text)return null;
            var valueType=type=="int"?RemoveDefaultValueType.Int32:RemoveDefaultValueType.Int64;
            if(!SqlServerRemoveDefaultApply.Qualified(valueType))return null;
            var column=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
            if(new[]{table.Schema,table.Name,column.Name,key.Name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl)))return null;
            var left=source.Objects.SingleOrDefault(x=>x.Id==column.Id);var right=target.Objects.SingleOrDefault(x=>x.Id==column.Id);
            if(left is not {Supported:true}||right is not {Supported:true}||!JsonNode.DeepEquals(JsonNode.Parse(left.Definition),scol)||
                !JsonNode.DeepEquals(JsonNode.Parse(right.Definition),tcol)||!dc.Dependencies.SequenceEqual([table.Id])||
                !left.Dependencies.SequenceEqual([table.Id])||!right.Dependencies.SequenceEqual([table.Id])||!a.Dependencies.SequenceEqual(b.Dependencies))return null;
            bool Child(CatalogObject o)=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name;
            if(!source.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id])||
                !target.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id,key.Id]))return null;
            tcol["defaultDefinition"]=null;tt["children"]=st["children"]?.DeepClone();
            if(!JsonNode.DeepEquals(scol,tcol)||!JsonNode.DeepEquals(st,tt))return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Where(x=>x.Id!=key.Id)
                .Select(x=>x.Id==a.Id?a:x.Id==left.Id?left:x),target.CoverageLimits);
            return new(table,column,key,text,[a,left],expected,valueType);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }
}

internal sealed class SqlServerRemoveDefaultCandidate
{
    internal RemoveDefaultProposal Proposal{get;}
    internal SqlServerRemoveDefaultEvidence.Review Evidence{get;}
    internal string ReviewSha256{get;}
    internal string SqlSha256=>ModelJson.Hash(Proposal.Sql);
    private SqlServerRemoveDefaultCandidate(RemoveDefaultProposal p,SqlServerRemoveDefaultEvidence.Review e,SelectionRequest request)
    {
        Proposal=p;Evidence=e;
        ReviewSha256=ModelJson.Hash(ModelJson.Serialize(new {Kind=p.ValueType==RemoveDefaultValueType.Int32?"sqlserver-remove-default-int-v1":"sqlserver-remove-default-draft-v1",request.SourceEndpoint,request.TargetEndpoint,
            request.SourceFingerprint,request.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
            Evidence=e.Digest,Expected=p.ExpectedTarget.Fingerprint,SqlSha256}));
    }
    internal static SqlServerRemoveDefaultCandidate? Prepare(ComparisonReport report,SelectionRequest request,SqlServerRemoveDefaultEvidence.Review? evidence)
    {
        if(evidence is null||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
            request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
            request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||
            request.ObjectIds.Length!=1||request.IncludeDependencies||!request.AllowDestructive)return null;
        var d=report.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);
        var p=evidence.Proposal;
        if(d is null||d.Key!=p.Constraint||d.Action!=ChangeAction.Remove||d.ExportSupported||!d.Dependencies.IsEmpty||
            d.SourceDefinition is not null||d.TargetDefinition!=report.Target.Objects.SingleOrDefault(x=>x.Id==p.Constraint.Id)?.Definition||
            report.SourceFingerprint!=evidence.Source.Catalog.Fingerprint||report.TargetFingerprint!=evidence.Target.Catalog.Fingerprint)return null;
        var checkedReview=SqlServerRemoveDefaultEvidence.Bind(evidence.Source,evidence.Target,p.Constraint);
        return checkedReview is not null&&checkedReview.Digest==evidence.Digest?new(checkedReview.Proposal,checkedReview,request):null;
    }
}
