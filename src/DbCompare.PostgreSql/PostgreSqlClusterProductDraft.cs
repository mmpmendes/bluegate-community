using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

// Distinct PostgreSQL-native operation, not a portable clustered index or DDL
// difference. No writer, apply method, executable export or generic SQL path.
public sealed partial class PostgreSqlAdapter
{
    public sealed record ClusterProductCapability(string Mode,bool NativeValidated,bool CanPreview,bool CanApply,bool CanExport,
        int MaxRowsPerEndpoint,ImmutableArray<ClusterPreferenceAction> Actions,ImmutableArray<string> Warnings)
    {
        public bool CanPreviewLogicalKey=>ClusterLogicalKeyReaderQualified;
        public bool CanPreviewExecution=>ClusterNativeProductWriterQualified;
        public bool CanPreviewLogicalExecution=>ClusterLogicalKeyNativeWriterQualified;
        public bool CanApplyLogicalKey=>ClusterLogicalKeyNativeWriterQualified;
        public string LogicalKeyAction=>"CreateLogicalKey";
    }
    public sealed record ClusterProductPreview(string Mode,ClusterPreferenceAction Action,ClusterKeyKind KeyKind,ObjectKey Constraint,
        string Command,string ReviewSha256,int SourceRows,int TargetRows,ImmutableArray<Risk> Risks,ImmutableArray<string> Warnings)
    {
        public bool CanApply=>false;
        public bool CanExport=>false;
        public string CatalogId=>Constraint.Id;
    }
    // Separately qualified bounded reader, by actual PG17.12 source/target
    // observations and native typed review. This is not writer admission.
    public static bool ClusterProductReaderQualified=>true;
    public static ClusterProductCapability ClusterCapability()=>new("postgresql_cluster",ClusterProductReaderQualified,
        ClusterProductReaderQualified,ClusterNativeProductWriterQualified,false,ClusterObservationRowLimit,[ClusterPreferenceAction.MarkPreference,ClusterPreferenceAction.RewriteHeapOnce],
        ["PostgreSQL CLUSTER is not a maintained clustered index like SQL Server; later writes do not preserve physical order.",
         "MarkPreference stores an index preference without reordering; the draft writer requires an ACCESS EXCLUSIVE witness for both modes. RewriteHeapOnce physically rewrites the heap and index, can change CTIDs, and requires a verified maintenance window and free space.",
         ClusterNativeProductWriterQualified?"Native physical Apply requires a separate restored-backup review and explicit operation-specific confirmation. No executable export.":"Native bounded reader review only; physical Apply unavailable. No executable export.",
         ClusterLogicalKeyNativeWriterQualified?"Missing logical key Apply has its own separate approval and restored backup; no implicit CLUSTER.":"Missing logical key execution requires its own independent qualification; no implicit CLUSTER.",
         "Select a constraint-owned PRIMARY KEY or ordinary UNIQUE index."]);

    // Resolve an explicit catalog ID in the existing same-engine comparison.
    // The request cannot supply SQL, an identifier list, or a standalone index.
    internal static ObjectKey? ClusterCatalogSelection(ComparisonReport report,string id)
    {
        if(report.Engine!=Engine.PostgreSql||string.IsNullOrWhiteSpace(id)||id.Length>128)return null;
        try
        {
            var source=report.Source.Objects.SingleOrDefault(x=>x.Id==id);
            var target=report.Target.Objects.SingleOrDefault(x=>x.Id==id);
            if(source is not {Supported:true}||target is not {Supported:true}||source.Key!=target.Key||
                source.Key.Kind!=ObjectKind.Constraint||source.Key.Parent is null||source.Definition!=target.Definition||
                !source.Dependencies.SequenceEqual(target.Dependencies))return null;
            var def=Parse<ConstraintDef>(source.Definition);
            if(!def.Valid||def.Type is not ("p" or "u"))return null;
            return source.Key;
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return null;}
    }

    internal static ClusterProductPreview? ClusterProductReview(ComparisonReport report,ClusterPreferenceObservation source,
        ClusterPreferenceObservation target,ClusterPreferenceAction action)
    {
        if(ClusterCatalogSelection(report,target.Constraint.Id)!=target.Constraint)return null;
        var draft=PrepareClusterPreferenceDraft(report,source,target,action);
        if(draft is null)return null;
        // The digest binds the full physical endpoint and exact row snapshots
        // via PrepareClusterPreferenceDraft. Only counts and redacted risk
        // metadata reach the client; raw observed rows never reach HTTP.
        return new("postgresql_cluster",draft.Action,draft.KeyKind,draft.Constraint,draft.Command,draft.ReviewSha256,
            source.Rows.Length,target.Rows.Length,draft.Risks,draft.Warnings);
    }

    private static async Task<ClusterPreferenceObservation?> ReadClusterProductObservation(Endpoint endpoint,ObjectKey key,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(SecretConnection(endpoint));await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var c=db.CreateCommand())
        {
            c.Transaction=tx;c.CommandText="SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;";
            c.CommandTimeout=15;await c.ExecuteNonQueryAsync(token);
        }
        var result=await ObserveClusterPreference(db,tx,key,token);
        await tx.CommitAsync(token);return result;
    }

    // Reader-only admission checked BEFORE connection strings or catalog observation.
    // Independently qualified read-only observation remains an isolated review.
    // CheckClusterResult remains the exact intended before/after predicate for
    // future native proof; no mutation/commit is available through this route.
    public static async Task<ClusterProductPreview> PrepareClusterProductPreviewAsync(Endpoint source,Endpoint target,
        ComparisonReport report,string catalogId,ClusterPreferenceAction action,CancellationToken token)
    {
        if(!ClusterProductReaderQualified)
            throw new PlanBlockedException("cluster_native_validation_pending","PostgreSQL native CLUSTER reader is not qualified.");
        if(!System.Enum.IsDefined(action)||ClusterCatalogSelection(report,catalogId) is not { } key)
            throw new PlanBlockedException("cluster_selection","Select one identical pre-existing PostgreSQL PK or UNIQUE constraint from the current catalog.");
        Planning.ValidateEndpoints(Engine.PostgreSql,source,target);
        EndpointIdentity Configured(Endpoint endpoint)
        {
            var b=new NpgsqlConnectionStringBuilder(SecretConnection(endpoint));return new(b.Host+":"+b.Port,b.Database!);
        }
        if(Configured(source)!=report.SourceEndpoint||Configured(target)!=report.TargetEndpoint)
            throw new PlanBlockedException("cluster_endpoint_changed","Recompare before native CLUSTER preview.");
        var a=await ReadClusterProductObservation(source,key,token);
        var b=await ReadClusterProductObservation(target,key,token);
        if(a is null||b is null||ClusterProductReview(report,a,b,action) is not { } preview)
            throw new PlanBlockedException("cluster_observation_ineligible","Native identity, bounded rows, metadata or selected constraint are not eligible; no command executed.");
        return preview;
    }
}
