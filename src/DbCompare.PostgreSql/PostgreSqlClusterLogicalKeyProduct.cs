using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Logical creation of a missing marked source key is separate from the
    // two physical operations. No implicit physical preference or rewrite.
    // Independently qualified native read-only marker/missing-heap reviews
    // for both key kinds; this distinct gate never authorizes mutation.
    public static bool ClusterLogicalKeyReaderQualified=>true;
    public sealed record ClusterLogicalKeyProductPreview(ClusterKeyKind KeyKind,ObjectKey Constraint,string Command,string ReviewSha256,
        int SourceRows,int TargetRows,ImmutableArray<Risk> Risks,ImmutableArray<string> Warnings)
    {
        public string Mode=>"postgresql_cluster_logical_key";
        public string Action=>"CreateLogicalKey";
        public bool CanApply=>false;
        public bool CanExport=>false;
        public string CatalogId=>Constraint.Id;
    }
    internal static ObjectKey? ClusterMissingCatalogSelection(ComparisonReport report,string catalogId)
    {
        if(report.Engine!=Engine.PostgreSql||string.IsNullOrWhiteSpace(catalogId)||catalogId.Length>128)return null;
        try
        {
            var source=report.Source.Objects.SingleOrDefault(o=>o.Id==catalogId);
            if(source is not {Supported:true}||source.Key.Kind!=ObjectKind.Constraint||source.Key.Parent is null||report.Target.Objects.Any(o=>o.Id==catalogId))return null;
            var definition=Parse<ConstraintDef>(source.Definition);
            var diff=report.Differences.SingleOrDefault(d=>d.Id==catalogId);
            return definition.Valid&&definition.Type is "p" or "u"&&diff is {Action:ChangeAction.Add,TargetDefinition:null}&&diff.Key==source.Key&&diff.SourceDefinition==source.Definition?source.Key:null;
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return null;}
    }
    internal static ClusterLogicalKeyProductPreview? ClusterLogicalKeyProductReview(ComparisonReport report,ClusterPreferenceObservation source,ClusterMissingHeapObservation target)
    {
        if(ClusterMissingCatalogSelection(report,source.Constraint.Id)!=source.Constraint||PrepareClusterKeyCreationDraft(report,source,target,source.KeyKind) is not {} draft)return null;
        return new(draft.KeyKind,draft.Constraint,draft.Command,draft.ReviewSha256,source.Rows.Length,target.Rows.Length,
            [Risk.Locking,Risk.Dependency,Risk.Unknown],
            ["Creates only the reviewed logical PRIMARY KEY or UNIQUE constraint and its native backing index. Does not set CLUSTER preference or rewrite the heap.",
            "Destination rows must already be unique and NOT NULL; origin rows are not copied. Perform a fresh comparison before any distinct preference/rewrite review.",
            "Review only. No executable export or apply before independent transaction qualification."]);
    }
    internal static async Task<ClusterMissingHeapObservation?> ReadClusterMissingProductObservation(Endpoint endpoint,ObjectKey key,string column,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(SecretConnection(endpoint));await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var command=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx){CommandTimeout=15})await command.ExecuteNonQueryAsync(token);
        var observation=await ObserveClusterMissingHeap(db,tx,key,column,token);
        await tx.CommitAsync(token);return observation;
    }
    public static async Task<ClusterLogicalKeyProductPreview> PrepareClusterLogicalKeyProductPreviewAsync(Endpoint source,Endpoint target,
        ComparisonReport report,string catalogId,CancellationToken token)
    {
        if(!ClusterLogicalKeyReaderQualified)throw new PlanBlockedException("cluster_logical_key_reader_pending","Native logical key review is awaiting independent qualification.");
        if(ClusterMissingCatalogSelection(report,catalogId) is not {} key)throw new PlanBlockedException("cluster_logical_key_selection","Select one missing marked-source logical PostgreSQL PK or UNIQUE from the current catalog.");
        Planning.ValidateEndpoints(Engine.PostgreSql,source,target);
        EndpointIdentity Configured(Endpoint endpoint)
        {
            var b=new NpgsqlConnectionStringBuilder(SecretConnection(endpoint));return new(b.Host+":"+b.Port,b.Database!);
        }
        if(Configured(source)!=report.SourceEndpoint||Configured(target)!=report.TargetEndpoint)throw new PlanBlockedException("cluster_endpoint_changed","Recompare before native logical key review.");
        var a=await ReadClusterProductObservation(source,key,token);
        var b=a is null?null:await ReadClusterMissingProductObservation(target,key,a.Column,token);
        if(a is null||b is null||ClusterLogicalKeyProductReview(report,a,b) is not {} preview)throw new PlanBlockedException("cluster_logical_key_ineligible","Native source key, missing target heap, bounded rows, identity or metadata are not eligible; no command executed.");
        return preview;
    }
}
