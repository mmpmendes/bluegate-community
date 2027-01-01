using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Native physical application admission is independent of the historical
    // draft flag and the already qualified bounded read-only preview. It remains
    // The independently proven bounded owner transaction admits this isolated
    // Web candidate; normal Web qualification must pass before publication.
    public static bool ClusterNativeProductWriterQualified=>true;
    public sealed record ClusterNativeProductExecutionPreview(ClusterPreferenceAction Action,ClusterKeyKind KeyKind,ObjectKey Constraint,
        string Command,string ReviewSha256,int SourceRows,int TargetRows,ImmutableArray<Risk> Risks,ImmutableArray<string> Warnings,
        string TargetDatabase,string RestoredDatabase,bool SpaceRequired,bool PhysicalRewriteRequired)
    {
        public string Mode=>"postgresql_cluster";
        public bool CanApply=>ClusterNativeProductWriterQualified;
        public bool CanExport=>false;
        public string CatalogId=>Constraint.Id;
    }
    public sealed class ClusterNativeProductExecutionHandle
    {
        internal ClusterNativeProductExecutionHandle(ClusterNativeExecutionReview actual)
        {
            Actual=actual;var draft=actual.Draft;
            Preview=new(draft.Operation.Action,draft.Operation.KeyKind,draft.Operation.Constraint,draft.Operation.Command,
                actual.Hash,actual.Source.Observation.Rows.Length,actual.Target.Observation.Rows.Length,draft.Operation.Risks,draft.Operation.Warnings,
                draft.Report.TargetEndpoint!.Database,actual.RestoredEndpoint.Database,draft.RequiresSpaceConfirmation,draft.RequiresPhysicalRewriteConfirmation);
        }
        internal ClusterNativeExecutionReview Actual {get;}
        public ClusterNativeProductExecutionPreview Preview {get;}
        public override string ToString()=>"Native PostgreSQL clustering reviewed execution (redacted)";
    }
    public sealed record ClusterNativeProductExecutionResult(string State,string Code);
    public static async Task<ClusterNativeProductExecutionHandle> PrepareClusterNativeProductExecutionAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string catalogId,ClusterPreferenceAction action,CancellationToken token)
    {
        if(!ClusterNativeProductWriterQualified)throw new PlanBlockedException("cluster_native_writer_pending","Native PostgreSQL CLUSTER writer qualification is pending.");
        if(!System.Enum.IsDefined(action)||ClusterCatalogSelection(report,catalogId) is null)throw new PlanBlockedException("cluster_selection","Select one matching pre-existing native key.");
        return new(await PrepareClusterNativeExecutionReviewAsync(source,target,restored,report,catalogId,action,token));
    }
    public static async Task<ClusterNativeProductExecutionResult> ExecuteClusterNativeProductAsync(ClusterNativeProductExecutionHandle handle,string reviewSha256,
        bool reviewed,bool backupConfirmed,bool maintenanceConfirmed,bool spaceConfirmed,bool physicalRewriteConfirmed,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,CancellationToken token)
    {
        if(!ClusterNativeProductWriterQualified)return new("rejected","cluster_native_writer_pending");
        var actual=handle.Actual;
        var approval=new ClusterExecutionApproval(reviewSha256,new ClusterWriterApproval(actual.Draft.ApprovalHash,reviewed,backupConfirmed,maintenanceConfirmed,spaceConfirmed,physicalRewriteConfirmed));
        var result=await ExecuteClusterNativeTransactionAsync(actual,approval,source,target,restored,writer,false,token);
        return new(result.State,result.Code);
    }
}
