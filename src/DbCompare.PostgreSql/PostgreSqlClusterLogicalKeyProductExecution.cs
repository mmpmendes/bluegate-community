using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Separate native logical creation admission. Never enables physical
    // CLUSTER, generic key apply, or historical draft gates.
    // Independently qualified bounded native transaction; normal Web tests
    // mandatory on this isolated candidate before publication.
    public static bool ClusterLogicalKeyNativeWriterQualified=>true;
    public sealed record ClusterLogicalKeyNativeProductExecutionPreview(ClusterKeyKind KeyKind,ObjectKey Constraint,
        string Command,string ReviewSha256,int SourceRows,int TargetRows,ImmutableArray<Risk> Risks,ImmutableArray<string> Warnings,
        string TargetDatabase,string RestoredDatabase,bool ReplicaIdentityRequired)
    {
        public string Mode=>"postgresql_cluster_logical_key";
        public string Action=>"CreateLogicalKey";
        public string CatalogId=>Constraint.Id;
        public bool CanApply=>ClusterLogicalKeyNativeWriterQualified;
        public bool CanExport=>false;
        public bool SpaceRequired=>false;
        public bool PhysicalRewriteRequired=>false;
    }
    public sealed class ClusterLogicalKeyNativeProductExecutionHandle
    {
        internal ClusterLogicalKeyNativeProductExecutionHandle(ClusterMissingKeyNativeReview actual)
        {
            Actual=actual;var d=actual.Draft;
            Preview=new(d.KeyKind,d.Constraint,d.Command,actual.Hash,actual.Source.Observation.Rows.Length,actual.Target.Observation.Rows.Length,
                [Risk.Locking,Risk.Dependency,Risk.Unknown],
                ["Creates only the reviewed logical constraint with its own ordinary btree index. Does not set CLUSTER preference or rewrite the destination heap.",
                 d.KeyKind==ClusterKeyKind.PrimaryKey?"Creating a PRIMARY KEY changes the effective DEFAULT replica identity to that primary key; explicit acknowledgement required.":"Creates UNIQUE only; no PRIMARY KEY or change to DEFAULT replica identity.",
                 "Destination values must already be unique and NOT NULL. No rows are copied. Recompare after commit before a separate CLUSTER operation."],
                actual.Report.TargetEndpoint!.Database,actual.RestoreEndpoint.Database,d.KeyKind==ClusterKeyKind.PrimaryKey);
        }
        internal ClusterMissingKeyNativeReview Actual{get;}
        public ClusterLogicalKeyNativeProductExecutionPreview Preview{get;}
        public override string ToString()=>"Native PostgreSQL logical key reviewed execution (redacted)";
    }
    public static async Task<ClusterLogicalKeyNativeProductExecutionHandle> PrepareClusterLogicalKeyNativeProductExecutionAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string catalogId,CancellationToken token)
    {
        if(!ClusterLogicalKeyNativeWriterQualified)throw new PlanBlockedException("cluster_logical_key_writer_pending","Native logical key writer qualification is pending.");
        if(ClusterMissingCatalogSelection(report,catalogId) is not {} key)throw new PlanBlockedException("cluster_logical_key_selection","Select one missing native logical key.");
        var sourceKey=report.Source.Objects.Single(x=>x.Key==key);var definition=Parse<ConstraintDef>(sourceKey.Definition);
        var kind=definition.Type=="p"?ClusterKeyKind.PrimaryKey:ClusterKeyKind.UniqueConstraint;
        return new(await PrepareClusterMissingKeyNativeReviewAsync(source,target,restored,report,catalogId,kind,token));
    }
    public static async Task<ClusterNativeProductExecutionResult> ExecuteClusterLogicalKeyNativeProductAsync(ClusterLogicalKeyNativeProductExecutionHandle handle,string reviewSha256,
        bool reviewed,bool backupConfirmed,bool maintenanceConfirmed,bool replicaIdentityAcknowledged,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,CancellationToken token)
    {
        if(!ClusterLogicalKeyNativeWriterQualified)return new("rejected","cluster_logical_key_writer_pending");
        var actual=handle.Actual;
        var approval=new ClusterMissingKeyExecutionApproval(reviewSha256,new ClusterMissingKeyApproval(actual.Draft.ReviewSha256,
            reviewed,backupConfirmed,maintenanceConfirmed,replicaIdentityAcknowledged));
        var result=await ExecuteClusterMissingKeyNativeTransactionAsync(actual,approval,source,target,restored,writer,false,token);
        return new(result.State,result.Code);
    }
}
