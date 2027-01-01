using System.Collections.Immutable;

namespace DbCompare.Core;

// A provider supplies this only from a freshly observed, typed native draft.
// HTTP clients never supply graph nodes, SQL, fingerprints or native evidence.
public sealed record OrdinarySchemaCommandStep(ImmutableArray<string> NodeIds,string Sql);
public sealed record OrdinarySchemaProviderPreview(OrdinarySchemaGraphPlan Graph,
    ImmutableArray<OrdinarySchemaCommandStep> Commands,string NativeEvidenceSha256,ImmutableArray<string> Warnings,bool CanReviewExecution=false,bool RequiresTargetOwnerRead=false);

// Preview admission is independent of writer admission. A provider cannot gain
// generic Apply or executable export by implementing this read-only interface.
public interface IOrdinarySchemaReviewProvider
{
    bool OrdinarySchemaPreviewQualified {get;}
    Task<OrdinarySchemaProviderPreview> PrepareOrdinarySchemaPreviewAsync(Endpoint source, Endpoint target,
        ComparisonReport report,string catalogId,CancellationToken cancellationToken);
}

public sealed record OrdinarySchemaReviewedNode(string Id,OrdinarySchemaKind Kind,ObjectKey Key,
    OrdinarySchemaState State,string DefinitionSha256,ImmutableArray<string> Dependencies);
public sealed record OrdinarySchemaReviewedCommand(int Order,ImmutableArray<string> NodeIds,string Sql);
public sealed record OrdinarySchemaReviewedGroup(string CatalogId,ObjectKey Schema,Engine Engine,
    EndpointIdentity Source,EndpointIdentity Target,string SourceFingerprint,string TargetFingerprint,
    string GraphSha256,string NativeEvidenceSha256,string ReviewSha256,ImmutableArray<string> Requested,
    ImmutableArray<string> AddedDependencies,ImmutableArray<OrdinarySchemaReviewedNode> Ordered,
    ImmutableArray<OrdinarySchemaReviewedCommand> Commands,ImmutableArray<string> Warnings,bool CanReviewExecution=false,bool RequiresTargetOwnerRead=false)
{
    public string Mode=>"ordinary_schema_group";
    public bool CanApply=>false;
    public bool CanExport=>false;
}

public static class OrdinarySchemaReview
{
    private static PlanBlockedException Block(string message)=>new("schema_group_review_invalid",message);
    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    // Internal providers must bind a whole schema review to the exact compared
    // catalog ID. This validates orchestration only; SQL provenance comes from
    // the native provider's reviewed typed draft, never from this pure binder.
    public static OrdinarySchemaReviewedGroup Bind(ComparisonReport report,string catalogId,OrdinarySchemaProviderPreview candidate)
    {
        var g=candidate.Graph;
        if(g.Engine!=report.Engine||g.Schema.Kind!=ObjectKind.Schema||g.Schema.Id!=catalogId||!g.WholeSchema||
            report.SourceEndpoint is null||report.TargetEndpoint is null||g.SourceEndpoint!=report.SourceEndpoint||
            g.TargetEndpoint!=report.TargetEndpoint||g.SourceFingerprint!=report.SourceFingerprint||g.TargetFingerprint!=report.TargetFingerprint||
            g.Requested.IsDefaultOrEmpty||g.Requested.Length!=1||g.Requested[0]!=catalogId||
            g.Closure.IsDefaultOrEmpty||g.Closure.Length>4096||g.Inventory.IsDefaultOrEmpty||g.Inventory.Length>4096||g.AddedDependencies.IsDefault||g.AllowDestructive||
            g.Ordered.IsDefaultOrEmpty||g.Ordered.Length!=g.Closure.Length||
            !Digest(g.ReviewSha256)||!Digest(candidate.NativeEvidenceSha256)||g.CanApply||
            candidate.Commands.IsDefaultOrEmpty||candidate.Commands.Length>4096||candidate.Warnings.IsDefault||
            candidate.RequiresTargetOwnerRead&&g.Engine!=Engine.PostgreSql||candidate.Warnings.Length>128||candidate.Warnings.Any(w=>w is null||w.Length>4096))
            throw Block("Recompare and select one complete qualified ordinary schema group.");
        // Rebuild the neutral graph from the exact selected report and the typed
        // member edges. Mismatched projections, stale comparison metadata and
        // omitted members cannot pass by reusing a provider's arbitrary digest.
        var rebuilt=OrdinarySchemaGraph.Build(report,new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,
            g.Requested,g.IncludeDependencies,false,report.SourceEndpoint,report.TargetEndpoint),g.Schema,
            g.Inventory.Select(n=>new OrdinarySchemaMember(n.Kind,n.Key,n.Dependencies)),true);
        if(rebuilt.ReviewSha256!=g.ReviewSha256)throw Block("Schema graph does not match the exact current comparison.");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var nodes=new Dictionary<string,OrdinarySchemaReviewedNode>(StringComparer.Ordinal);
        var ordered=ImmutableArray.CreateBuilder<OrdinarySchemaReviewedNode>();
        foreach(var n in g.Ordered)
        {
            if(n.Key.Schema!=g.Schema.Schema||!Enum.IsDefined(n.Kind)||!Enum.IsDefined(n.State)||
                n.State==OrdinarySchemaState.Collision||!Digest(n.DefinitionSha256)||!seen.Add(n.Key.Id)||n.Dependencies.IsDefault||
                n.Dependencies.Distinct(StringComparer.Ordinal).Count()!=n.Dependencies.Length||
                n.Dependencies.Any(d=>d==n.Key.Id||!seen.Contains(d)))
                throw Block("Schema group contains a collision, duplicate, unresolved dependency or invalid order.");
            var row=new OrdinarySchemaReviewedNode(n.Key.Id,n.Kind,n.Key,n.State,n.DefinitionSha256,n.Dependencies);
            nodes.Add(row.Id,row);ordered.Add(row);
        }
        if(!nodes.ContainsKey(catalogId)||!seen.SetEquals(g.Closure)||g.Closure.Distinct(StringComparer.Ordinal).Count()!=g.Closure.Length||
            !g.AddedDependencies.ToHashSet(StringComparer.Ordinal).SetEquals(seen.Except(g.Requested,StringComparer.Ordinal))||
            g.AddedDependencies.Distinct(StringComparer.Ordinal).Count()!=g.AddedDependencies.Length)
            throw Block("Schema selection and dependency closure differ from the reviewed graph.");
        var completed=nodes.Values.Where(n=>n.State==OrdinarySchemaState.Equivalent).Select(n=>n.Id).ToHashSet(StringComparer.Ordinal);
        var absent=nodes.Values.Where(n=>n.State==OrdinarySchemaState.Absent).Select(n=>n.Id).ToHashSet(StringComparer.Ordinal);
        if(absent.Count==0)throw Block("There are no missing nodes in the selected ordinary schema group.");
        long sqlLength=0;
        var commands=ImmutableArray.CreateBuilder<OrdinarySchemaReviewedCommand>();
        foreach(var step in candidate.Commands)
        {
            if(step.NodeIds.IsDefaultOrEmpty||step.NodeIds.Distinct(StringComparer.Ordinal).Count()!=step.NodeIds.Length||
                string.IsNullOrWhiteSpace(step.Sql)||step.Sql.Length>65536||(sqlLength+=step.Sql.Length)>1048576)
                throw Block("Invalid or excessive reviewed schema command batch.");
            var group=step.NodeIds.ToHashSet(StringComparer.Ordinal);
            if(group.Any(id=>!absent.Contains(id)||completed.Contains(id)))
                throw Block("A command covers an existing, unselected or already assigned schema node.");
            if(group.Any(id=>nodes[id].Dependencies.Any(d=>!completed.Contains(d)&&!group.Contains(d))))
                throw Block("A command precedes a required schema dependency.");
            completed.UnionWith(group);commands.Add(new(commands.Count+1,step.NodeIds,step.Sql));
        }
        if(!completed.SetEquals(seen))throw Block("The reviewed command list omits missing schema nodes.");
        var rows=ordered.ToImmutable();var steps=commands.ToImmutable();
        var digest=ModelJson.Hash(ModelJson.Serialize(new {Scope="ordinary_schema_group_review_v1",catalogId,g.Engine,g.Schema,
            g.SourceEndpoint,g.TargetEndpoint,g.SourceFingerprint,g.TargetFingerprint,g.ReviewSha256,candidate.NativeEvidenceSha256,
            g.Requested,g.AddedDependencies,Ordered=rows,Commands=steps,candidate.Warnings,candidate.CanReviewExecution,candidate.RequiresTargetOwnerRead}));
        return new(catalogId,g.Schema,g.Engine,report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,
            g.ReviewSha256,candidate.NativeEvidenceSha256,digest,g.Requested,g.AddedDependencies,rows,steps,candidate.Warnings,candidate.CanReviewExecution,candidate.RequiresTargetOwnerRead);
    }
}
