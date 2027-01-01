using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // A distinct, closed writer protocol. Neither this flag nor the native
    // observer flag is configurable by the caller. The actual transaction
    // witness is not qualified yet; do not expose a writer endpoint.
    internal static bool ClusterPreferenceWriterNativeGatePassed=>false;

    internal sealed class ClusterWriterDraft
    {
        internal ClusterWriterDraft(ComparisonReport report,ClusterPreferenceObservation source,ClusterPreferenceObservation target,
            ClusterPreferenceDraft operation,string lockCommand,string approvalHash)
        {
            Report=report;Source=source;Target=target;Operation=operation;LockCommand=lockCommand;ApprovalHash=approvalHash;
        }
        internal ComparisonReport Report { get; }
        internal ClusterPreferenceObservation Source { get; }
        internal ClusterPreferenceObservation Target { get; }
        internal ClusterPreferenceDraft Operation { get; }
        internal string LockCommand { get; }
        internal string ApprovalHash { get; }
        internal bool RequiresSpaceConfirmation=>Operation.Action==ClusterPreferenceAction.RewriteHeapOnce;
        internal bool RequiresPhysicalRewriteConfirmation=>Operation.Action==ClusterPreferenceAction.RewriteHeapOnce;
        internal bool CanApply=>false;
        public override string ToString()=> "PostgreSQL native CLUSTER writer draft (disabled)";
    }

    internal sealed record ClusterWriterApproval(string ReviewSha256,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool SpaceConfirmed,bool PhysicalRewriteConfirmed);

    // Intended mode-specific protocol, not a database observation. Only a native
    // transaction witness may supply fresh snapshots and lock/identity evidence
    // later; values supplied by an HTTP request must never become this evidence.
    internal sealed record ClusterWriterObservation(
        ClusterPreferenceObservation Source,ClusterPreferenceObservation Target,
        string TargetReader,string SourceReader,string SessionUser,string CurrentUser,
        string TargetServer,string TargetDatabase,bool WriterOrdinaryOwner,
        bool OwnExclusiveTableLock,bool FreshUnderLock,int BackendPid,string TransactionWitness)
    {
        public override string ToString()=> "PostgreSQL CLUSTER transaction witness (redacted)";
    }

    internal static ClusterWriterDraft? PrepareClusterWriterDraft(ComparisonReport report,ClusterPreferenceObservation source,
        ClusterPreferenceObservation target,ClusterPreferenceAction action)
    {
        if(report.SourceEndpoint is not { } a||report.TargetEndpoint is not { } b||a==b||
            string.IsNullOrWhiteSpace(a.Server)||string.IsNullOrWhiteSpace(a.Database)||
            string.IsNullOrWhiteSpace(b.Server)||string.IsNullOrWhiteSpace(b.Database))return null;
        if(ClusterCatalogSelection(report,target.Constraint.Id)!=target.Constraint||
            PrepareClusterPreferenceDraft(report,source,target,action) is not { } operation)return null;

        // Stronger than ALTER TABLE CLUSTER ON itself needs. An exclusive
        // relation lock in both modes is the conservative witness requirement;
        // it must be obtained and independently proved against the reviewed OID.
        var lockCommand="LOCK TABLE ONLY "+Name(operation.Table)+" IN ACCESS EXCLUSIVE MODE;";
        var approvalHash=ModelJson.Hash(ModelJson.Serialize(new
        {
            Scope="pg_cluster_writer_draft_v2",operation.ReviewSha256,sourceEndpoint=a,targetEndpoint=b,
            operation.Action,operation.KeyKind,operation.Command,LockCommand=lockCommand,
            BackupRequired=true,MaintenanceRequired=true,SpaceRequired=action==ClusterPreferenceAction.RewriteHeapOnce,
            PhysicalRewriteAcknowledgementRequired=action==ClusterPreferenceAction.RewriteHeapOnce
        }));
        return new(report,source,target,operation,lockCommand,approvalHash);
    }

    // Rebuild the entire scope to reject a fabricated or altered in-memory draft.
    // Request values may only confirm this independently produced review.
    private static bool SameClusterWriterDraft(ClusterWriterDraft draft)
    {
        var rebuilt=PrepareClusterWriterDraft(draft.Report,draft.Source,draft.Target,draft.Operation.Action);
        return rebuilt is not null&&rebuilt.Operation.Command==draft.Operation.Command&&rebuilt.Operation.Table==draft.Operation.Table&&
            rebuilt.Operation.Constraint==draft.Operation.Constraint&&rebuilt.Operation.RequiredOwner==draft.Operation.RequiredOwner&&
            rebuilt.Operation.KeyKind==draft.Operation.KeyKind&&rebuilt.Operation.ReviewSha256==draft.Operation.ReviewSha256&&
            rebuilt.Operation.Risks.SequenceEqual(draft.Operation.Risks)&&rebuilt.Operation.Warnings.SequenceEqual(draft.Operation.Warnings)&&
            rebuilt.LockCommand==draft.LockCommand&&rebuilt.ApprovalHash==draft.ApprovalHash;
    }

    internal static bool ClusterWriterApprovalMatches(ClusterWriterDraft draft,ClusterWriterApproval approval)=>
        SameClusterWriterDraft(draft)&&approval.ReviewSha256==draft.ApprovalHash&&approval.Reviewed&&approval.BackupConfirmed&&
        approval.MaintenanceConfirmed&&(!draft.RequiresSpaceConfirmation||approval.SpaceConfirmed)&&
        (!draft.RequiresPhysicalRewriteConfirmation||approval.PhysicalRewriteConfirmed);

    private static bool SameClusterObservation(ClusterPreferenceObservation original,ClusterPreferenceObservation current)=>
        WellFormedClusterObservation(original)&&WellFormedClusterObservation(current)&&
        original.Table==current.Table&&original.Constraint==current.Constraint&&original.KeyKind==current.KeyKind&&
        original.Column==current.Column&&original.Owner==current.Owner&&original.ConstraintSql==current.ConstraintSql&&
        original.IndexSql==current.IndexSql&&original.Clustered==current.Clustered&&original.Physical==current.Physical&&
        original.Catalog.Fingerprint==current.Catalog.Fingerprint&&original.Rows.SequenceEqual(current.Rows);

    private static bool ClusterWriterWitnessMatches(ClusterWriterDraft draft,ClusterWriterObservation witness)=>
        draft.Report.TargetEndpoint is { } target&&witness.TargetServer==target.Server&&witness.TargetDatabase==target.Database&&
        !string.IsNullOrWhiteSpace(witness.SourceReader)&&!string.IsNullOrWhiteSpace(witness.TargetReader)&&
        witness.SessionUser==draft.Operation.RequiredOwner&&witness.CurrentUser==witness.SessionUser&&
        witness.SessionUser!=witness.SourceReader&&witness.SessionUser!=witness.TargetReader&&
        witness.WriterOrdinaryOwner&&witness.OwnExclusiveTableLock&&witness.FreshUnderLock&&witness.BackendPid>0&&
        !string.IsNullOrWhiteSpace(witness.TransactionWitness)&&witness.TransactionWitness.Length<=128&&
        SameClusterObservation(draft.Source,witness.Source);

    internal static bool CheckClusterWriterBefore(ClusterWriterDraft draft,ClusterWriterApproval approval,ClusterWriterObservation witness)=>
        ClusterWriterApprovalMatches(draft,approval)&&ClusterWriterWitnessMatches(draft,witness)&&SameClusterObservation(draft.Target,witness.Target);

    // This postcondition is intended inside the protected transaction before
    // COMMIT. A valid candidate outcome says nothing about actual durability.
    internal static bool CheckClusterWriterBeforeCommit(ClusterWriterDraft draft,ClusterWriterApproval approval,
        ClusterWriterObservation before,ClusterWriterObservation after)=>
        CheckClusterWriterBefore(draft,approval,before)&&ClusterWriterWitnessMatches(draft,after)&&
        before.BackendPid==after.BackendPid&&before.TransactionWitness==after.TransactionWitness&&
        before.SourceReader==after.SourceReader&&before.TargetReader==after.TargetReader&&
        CheckClusterResult(draft.Target,after.Target,draft.Operation.Action,ClusterPreferenceOutcome.Committed);

    // Separate rollback/commit outcome classification. A driver may not claim
    // either outcome merely because a command returned or a connection closed.
    // A later independent observation must agree with the confirmed transaction
    // result. The unknown case stays unknown even if the snapshot looks right.
    internal enum ClusterWriterResult { Unknown,Committed,RolledBack }
    internal static ClusterWriterResult ClassifyClusterWriterResult(ClusterWriterDraft draft,ClusterWriterApproval approval,
        ClusterWriterObservation before,ClusterWriterObservation? beforeCommit,bool commitAcknowledged,bool rollbackAcknowledged,
        ClusterPreferenceObservation? source,ClusterPreferenceObservation? target)
    {
        if(!CheckClusterWriterBefore(draft,approval,before)||commitAcknowledged==rollbackAcknowledged||source is null||target is null||
            !SameClusterObservation(draft.Source,source))return ClusterWriterResult.Unknown;
        if(commitAcknowledged&&beforeCommit is not null&&CheckClusterWriterBeforeCommit(draft,approval,before,beforeCommit)&&
            SameClusterObservation(beforeCommit.Target,target)&&CheckClusterResult(draft.Target,target,draft.Operation.Action,ClusterPreferenceOutcome.Committed))
            return ClusterWriterResult.Committed;
        if(rollbackAcknowledged&&CheckClusterResult(draft.Target,target,draft.Operation.Action,ClusterPreferenceOutcome.RolledBack))
            return ClusterWriterResult.RolledBack;
        return ClusterWriterResult.Unknown;
    }

    // Fixed hard block BEFORE reading endpoint credentials or dispatching any
    // lock, mutation, commit, or rollback. The read-only observer does not
    // supply a provably fresh writer snapshot under lock. This entry can never
    // issue a command, even if the observer gate alone is changed.
    internal static void RequireClusterWriterNativeQualification()
    {
        if(!ClusterPreferenceNativeGatePassed||!ClusterPreferenceWriterNativeGatePassed)
            throw new PlanBlockedException("cluster_writer_validation_pending","Native CLUSTER writer transaction witness is not qualified.");
        throw new PlanBlockedException("cluster_writer_transaction_unproved","No native CLUSTER transaction witness has been implemented.");
    }
}
