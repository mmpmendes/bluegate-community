using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private static bool ExistingSchemaSelection(ComparisonReport report,string catalogId)=>report.Target.Objects.Any(o=>o.Id==catalogId&&o.Key.Kind==ObjectKind.Schema);
    internal static async Task<OrdinarySchemaProviderPreview> PrepareExistingComposedSchemaReadOnlyAsync(Endpoint source,Endpoint target,ComparisonReport report,string catalogId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);
        RequireComposed(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&catalogId.Length<=128,"pg_existing_composed_schema_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==catalogId)?.Key;RequireComposed(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Name==key.Schema,"pg_existing_composed_schema_selection");
        var a=await ReadComposedSchema(s,key!.Name,true,false,ct);var b=await ReadExistingEmptyComposedSchema(t,key.Name,ct);
        var d=BindExistingEmptyComposedSchemaDraft(report,a.Scope,b.Namespace,te);
        RequireComposed(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&d is not null,"pg_existing_composed_schema_review");
        return BuildExistingComposedSchemaPreview(d!,a,b);
    }
    private static OrdinarySchemaProviderPreview BuildExistingComposedSchemaPreview(ComposedSchemaClosedDraft d,ComposedSchemaRead a,ExistingComposedSchemaState b)
    {
        var steps=ImmutableArray.CreateBuilder<OrdinarySchemaCommandStep>();
        var tables=d.Graph.Ordered.Where(n=>n.Kind==OrdinarySchemaKind.Table&&n.State==OrdinarySchemaState.Absent).ToArray();
        RequireComposed(tables.Length==d.Commands.Length,"pg_existing_composed_schema_steps");
        for(int i=0;i<tables.Length;i++)
        {
            var n=tables[i];var ids=d.Graph.Ordered.Where(x=>x.Kind==OrdinarySchemaKind.Column&&x.Key.Parent==n.Key.Name&&x.State==OrdinarySchemaState.Absent).Select(x=>x.Id).Prepend(n.Id).ToImmutableArray();
            steps.Add(new(ids,d.Commands[i]));
        }
        return new(d.Graph,steps.ToImmutable(),ModelJson.Hash(ModelJson.Serialize(new{d.Digest,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest,a.Reader,TargetReader=b.Reader,OriginalNamespace=b.Namespace})),
            ["Retains existing empty ordinary schema and its exact native identity/owner/ACL; creates selected independent integer heaps only.",
            "Requires the ordinary schema owner, independently restored target backup, exclusive maintenance and explicit whole-group consent. Restored catalog and physical identity are checked; confirm backup contents.",
            "Bounded native scope: 2 to 32 independent single-column int4 heaps. Database CREATE is not required. No rows copied."],CanReviewExecution:ExistingComposedSchemaWriterQualified);
    }
    internal static async Task<OrdinarySchemaProviderPreview> PreparePopulatedRelatedSchemaReadOnlyAsync(Endpoint source,Endpoint target,ComparisonReport report,string catalogId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);
        RequireRelated(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&catalogId.Length<=128,"pg_populated_related_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==catalogId)?.Key;RequireRelated(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Name==key.Schema,"pg_populated_related_selection");
        var a=await ReadRelatedSchema(s,key!.Name,true,false,ct);var b=await ReadPopulatedRelated(t,key.Name,ct);
        var d=BindExistingRelatedSchemaClosedDraft(report,key,a.Scope,b.Scope,se,te);
        RequireRelated(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&d is not null,"pg_populated_related_review");
        return BuildPopulatedRelatedSchemaPreview(d!,a,b);
    }
    private static OrdinarySchemaProviderPreview BuildPopulatedRelatedSchemaPreview(RelatedSchemaClosedDraft d,RelatedSchemaRead a,RelatedSchemaRead b)
    {
        var steps=ImmutableArray.CreateBuilder<OrdinarySchemaCommandStep>();
        var nodes=d.Graph.Ordered.Where(n=>n.Kind!=OrdinarySchemaKind.Column&&n.State==OrdinarySchemaState.Absent).ToArray();
        RequireRelated(nodes.Length==d.Commands.Length,"pg_populated_related_steps");
        for(int i=0;i<nodes.Length;i++)
        {
            var n=nodes[i];var ids=n.Kind==OrdinarySchemaKind.Table?d.Graph.Ordered.Where(x=>x.Kind==OrdinarySchemaKind.Column&&x.Key.Parent==n.Key.Name&&x.State==OrdinarySchemaState.Absent).Select(x=>x.Id).Prepend(n.Id).ToImmutableArray():[n.Id];
            steps.Add(new(ids,d.Commands[i]));
        }
        return new(d.Graph,steps.ToImmutable(),ModelJson.Hash(ModelJson.Serialize(new{d.Digest,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest,a.Reader,TargetReader=b.Reader,ExistingParent=b.Scope})),
            ["Retains existing ordinary schema and parent table, its data, columns, index/PK/UNIQUE identity and owner/ACL. Creates only new child graph.",
            "New native RI triggers on the existing parent are a proven consequence of the reviewed NO ACTION FK. No existing rows copied or modified.",
            "Requires the ordinary schema/table owner, independently restored target backup, exclusive maintenance and parent lock. Restored catalog, native identity and bounded parent row witness are checked; confirm the entire backup separately. Database CREATE not required. Parent rows are streamed and verified up to 1,000,000 rows and 128 MiB."],CanReviewExecution:PopulatedRelatedSchemaWriterQualified,RequiresTargetOwnerRead:true);
    }
}
