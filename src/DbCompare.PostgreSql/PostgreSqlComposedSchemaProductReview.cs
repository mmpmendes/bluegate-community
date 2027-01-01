using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter:IOrdinarySchemaExecutionProvider,IOrdinarySchemaOwnerReadReviewProvider
{
    // Independent bounded native read-only preview admission. Historical
    // single-table and empty schema paths are not changed. No generic Apply.
    public static bool ComposedSchemaNativeReaderQualified=>true;
    public bool OrdinarySchemaPreviewQualified=>ComposedSchemaNativeReaderQualified||RelatedSchemaNativeReaderQualified||ExistingComposedSchemaReaderQualified||PopulatedRelatedSchemaReaderQualified;
    private static bool RelatedSelection(ComparisonReport report,string catalogId)
    {
        var schema=report.Source.Objects.SingleOrDefault(o=>o.Id==catalogId)?.Key;
        return schema is {Kind:ObjectKind.Schema,Parent:null}&&schema.Schema==schema.Name&&report.Source.Objects.Any(o=>o.Key.Schema==schema.Name&&o.Key.Kind is ObjectKind.Constraint or ObjectKind.Index);
    }
    public Task<OrdinarySchemaProviderPreview> PrepareOrdinarySchemaPreviewAsync(Endpoint source,Endpoint target,ComparisonReport report,
        string catalogId,CancellationToken cancellationToken)
    {
        if(ExistingSchemaSelection(report,catalogId))
        {
            if(RelatedSelection(report,catalogId))
            {
                if(!PopulatedRelatedSchemaReaderQualified)throw new PlanBlockedException("pg_populated_related_reader_pending","Native populated schema review qualification pending.");
                return PreparePopulatedRelatedSchemaReadOnlyAsync(source,target,report,catalogId,cancellationToken);
            }
            if(!ExistingComposedSchemaReaderQualified)throw new PlanBlockedException("pg_existing_composed_schema_reader_pending","Native existing empty schema review qualification pending.");
            return PrepareExistingComposedSchemaReadOnlyAsync(source,target,report,catalogId,cancellationToken);
        }
        if(RelatedSelection(report,catalogId))
        {
            if(!RelatedSchemaNativeReaderQualified)throw new PlanBlockedException("pg_related_schema_reader_pending","Native related schema review qualification is pending.");
            return PrepareRelatedSchemaReadOnlyAsync(source,target,report,catalogId,cancellationToken);
        }
        if(!ComposedSchemaNativeReaderQualified)throw new PlanBlockedException("pg_composed_schema_reader_pending","Native multi-table schema review qualification is pending.");
        return PrepareComposedSchemaReadOnlyAsync(source,target,report,catalogId,cancellationToken);
    }
    internal static async Task<OrdinarySchemaProviderPreview> PrepareComposedSchemaReadOnlyAsync(Endpoint source,Endpoint target,ComparisonReport report,
        string catalogId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireComposed(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&catalogId.Length<=128,"pg_composed_schema_endpoint");
        var key=report.Source.Objects.SingleOrDefault(x=>x.Id==catalogId)?.Key;
        RequireComposed(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Schema==key.Name,"pg_composed_schema_selection");
        var a=await ReadComposedSchema(s,key!.Name,true,false,ct);var b=await ReadComposedSchema(t,key.Name,false,false,ct);
        var draft=BindComposedSchemaClosedDraft(report,a.Scope,b.Absence);
        RequireComposed(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&draft is not null,"pg_composed_schema_review");
        return BuildComposedSchemaPreview(draft!,a,b);
    }
    private static OrdinarySchemaProviderPreview BuildComposedSchemaPreview(ComposedSchemaClosedDraft draft,ComposedSchemaRead a,ComposedSchemaRead b)
    {
        var steps=ImmutableArray.CreateBuilder<OrdinarySchemaCommandStep>();
        var nodes=draft!.Graph.Ordered.Where(n=>n.Kind is OrdinarySchemaKind.Schema or OrdinarySchemaKind.Table).ToArray();
        for(var i=0;i<nodes.Length;i++)
        {
            var n=nodes[i];var ids=n.Kind==OrdinarySchemaKind.Schema?[n.Id]:draft.Graph.Ordered.Where(x=>x.Kind==OrdinarySchemaKind.Column&&x.Key.Parent==n.Key.Name).Select(x=>x.Id).Prepend(n.Id).ToImmutableArray();
            steps.Add(new(ids,draft.Commands[i]));
        }
        return new(draft.Graph,steps.ToImmutable(),ModelJson.Hash(ModelJson.Serialize(new{draft.Digest,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest,a.Reader,TargetReader=b.Reader})),
            ["Creates one new schema and every selected independent ordinary integer heap. No rows are copied and no ownership or grants are changed.",
             "Requires the actual authorized ordinary owner, an independently restored target backup and exclusive maintenance for execution.",
             "Current review covers 2 to 32 one-column int4 heaps, with independently verified namespace and metadata. Related tables with keys/indexes or other objects remain outside this recorte."],CanReviewExecution:ComposedSchemaNativeProductWriterQualified);
    }
}
