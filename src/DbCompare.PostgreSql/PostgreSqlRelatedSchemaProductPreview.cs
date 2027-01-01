using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Distinct related-table scope; never dispatched as independent heaps or
    // legacy one-table creation. Root must qualify independently before public use.
    public static bool RelatedSchemaNativeReaderQualified=>true;
    public static bool RelatedSchemaNativeWriterQualified=>true;
    internal static async Task<OrdinarySchemaProviderPreview> PrepareRelatedSchemaReadOnlyAsync(Endpoint source,Endpoint target,ComparisonReport report,
        string catalogId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireRelated(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t)&&catalogId.Length<=128,"pg_related_schema_endpoint");
        var key=report.Source.Objects.SingleOrDefault(x=>x.Id==catalogId)?.Key;
        RequireRelated(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Schema==key.Name,"pg_related_schema_selection");
        var a=await ReadRelatedSchema(s,key!.Name,true,false,ct);var b=await ReadRelatedSchema(t,key.Name,false,false,ct);
        var draft=BindRelatedSchemaClosedDraft(report,key,a.Scope,b.Absence,ClusterEndpoint(s));
        RequireRelated(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&draft is not null,"pg_related_schema_review");
        return BuildRelatedSchemaPreview(draft!,a,b);
    }
    private static OrdinarySchemaProviderPreview BuildRelatedSchemaPreview(RelatedSchemaClosedDraft draft,RelatedSchemaRead a,RelatedSchemaRead b)
    {
        var steps=ImmutableArray.CreateBuilder<OrdinarySchemaCommandStep>();var nodes=draft.Graph.Ordered.Where(n=>n.Kind!=OrdinarySchemaKind.Column).ToArray();
        RequireRelated(nodes.Length==draft.Commands.Length,"pg_related_schema_steps");
        for(var i=0;i<nodes.Length;i++)
        {
            var n=nodes[i];var ids=n.Kind==OrdinarySchemaKind.Table?draft.Graph.Ordered.Where(x=>x.Kind==OrdinarySchemaKind.Column&&x.Key.Parent==n.Key.Name).Select(x=>x.Id).Prepend(n.Id).ToImmutableArray():[n.Id];
            steps.Add(new(ids,draft.Commands[i]));
        }
        return new(draft.Graph,steps.ToImmutable(),ModelJson.Hash(ModelJson.Serialize(new{draft.Digest,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest,a.Reader,TargetReader=b.Reader})),
            ["Creates one new ordinary schema, heaps, named PK/UNIQUE, ordinary index and immediate NO ACTION foreign keys in exact dependency order. No rows copied.",
             "Requires the actual authorized ordinary owner, independent restored target backup, maintenance and explicit whole group consent.",
             "Bounded native scope: 2 to 32 int4 heaps, simple keys/indexes/FK; no unrelated permission or special-object changes."],CanReviewExecution:RelatedSchemaNativeWriterQualified);
    }
}
