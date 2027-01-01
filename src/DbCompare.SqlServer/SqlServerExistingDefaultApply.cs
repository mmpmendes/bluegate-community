using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A server-owned, ephemeral typed review. No caller-supplied SQL or proof
// object is deserialized into this capability. DdlApply owns authority, locks,
// exclusive maintenance approval, trigger checks, transaction and outcome.
public sealed class SqlServerExistingDefaultExecution
{
    private readonly SqlServerExistingDefaultReplacementCandidate candidate;
    internal SqlServerExistingDefaultExecution(SqlServerExistingDefaultReplacementCandidate candidate)=>this.candidate=candidate;
    public string ReviewSha256=>candidate.ReviewSha256;
    public string SqlSha256=>candidate.SqlSha256;
    [JsonIgnore] public string Sql=>candidate.ReviewedSql;
    [JsonIgnore] public ObjectKey Table=>candidate.Table;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>candidate.ExpectedSelected;
    private static void WriterTransaction(SqlConnection writer,SqlTransaction tx)
    {
        if(tx.IsolationLevel!=IsolationLevel.Serializable||!ReferenceEquals(tx.Connection,writer))
            throw new PlanBlockedException("default_transaction","Existing DEFAULT requires an active serializable writer transaction");
    }
    public async Task CheckWriter(SqlConnection writer,SqlTransaction tx,CancellationToken token)
    {
        WriterTransaction(writer,tx);
        await using var q=writer.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="""
SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0
 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1
 THEN 1 ELSE 0 END;
""";
        static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
        q.Parameters.AddWithValue("@table",Q(Table.Schema)+"."+Q(Table.Name));
        if(await q.ExecuteScalarAsync(token) is not int value||value!=1)
            throw new PlanBlockedException("default_writer_permissions","Existing DEFAULT requires a distinct ordinary writer with existing effective ALTER and SELECT permissions; no privileges will be granted");
    }
    public async Task VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        await Verify(source,sourceTx,writer,writerTx,false,token);
    public async Task VerifyAfter(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        await Verify(source,sourceTx,writer,writerTx,true,token);
    private async Task Verify(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,bool after,CancellationToken token)
    {
        WriterTransaction(writer,writerTx);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))
            throw new PlanBlockedException("default_identity","Existing DEFAULT requires distinct active source and destination observations");
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(source,sourceTx,token,candidate.Constraint);
        var b=await SqlServerAdapter.ObserveCatalogInTransaction(writer,writerTx,token,candidate.Constraint);
        if(a.DefaultEvidence is null||b.DefaultEvidence is null)throw new PlanBlockedException("default_metadata","Existing DEFAULT native association, permissions or dependency evidence unavailable");
        var evidence=new ExistingDefaultReviewEvidence(a.Snapshot.Fingerprint,b.Snapshot.Fingerprint,a.Drop,b.Drop,a.DefaultEvidence,b.DefaultEvidence);
        if(after?!candidate.MatchesAfter(a.Snapshot,b.Snapshot,evidence):!candidate.MatchesBefore(a.Snapshot,b.Snapshot,evidence))
            throw new PlanBlockedException(after?"default_postcondition":"stale_default_review",after?"Existing DEFAULT replacement identity or selected/unselected catalog differs from the review":"Existing DEFAULT catalog or physical identity changed after review or lock");
    }
}

public static class SqlServerExistingDefaultApply
{
    internal const string Granularity="Independent reviewed existing named DEFAULT replacement (application only)";
    internal static void Remember(ComparisonReport report,SqlServerExistingDefaultReplacementCandidate candidate)=>SqlServerScopedLegacyReview.Remember(report,candidate.Constraint.Id,candidate);
    internal static SqlServerExistingDefaultReplacementCandidate? For(ComparisonReport report,string id)=>SqlServerScopedLegacyReview.For<SqlServerExistingDefaultReplacementCandidate>(report,id);

    // Deliberately fail-closed standalone artifact. The exact mutation pair
    // remains visible and hash-bound in the preview and in the Commands tab;
    // only the approved application can perform remote-source re-observation.
    internal static string ReviewArtifact(SqlServerExistingDefaultReplacementCandidate candidate)=>
        "-- Bluegate application-only SQL Server DEFAULT review; NOT a standalone executable export.\n"+
        "-- Review SHA-256: "+candidate.ReviewSha256+"\n-- Actual command pair SHA-256: "+candidate.SqlSha256+"\n"+
        "THROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+
        candidate.ReviewedSql+"\n";
    private static readonly string[] Warnings=[
        "Application-only review. The SQL artifact deliberately stops if run standalone; the Commands tab shows the exact two statements sent together in the approved transaction.",
        "SQL Server 2022 independent named DEFAULT on one ordinary bigint NULL column; canonical positive integer literals only. DROP/ADD creates a new physical constraint identity, preserving the name and association. Existing rows are not backfilled; future DEFAULT inserts use the new literal.",
        "Separate ordinary writer with existing effective ALTER and SELECT, complete metadata, no enabled DDL triggers, exclusive table lock, fresh physical source/destination and native constraint observations, full selected/unselected catalog postconditions. Confirm backup and an exclusive maintenance window; external callers remain operator responsibility."
    ];
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,SqlServerExistingDefaultReplacementCandidate candidate)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||selected.Length!=1||request.ObjectIds.Length!=1||selected[0]!=candidate.Constraint.Id||request.ObjectIds[0]!=selected[0]||request.AllowDestructive||
            !ReferenceEquals(For(report,candidate.Constraint.Id),candidate))
            throw new PlanBlockedException("default_selection","Review one existing DEFAULT replacement separately; no mixed, destructive or additional dependency operation");
        var diff=report.Differences.SingleOrDefault(x=>x.Id==selected[0]);
        if(diff is null||diff.Key!=candidate.Constraint||diff.Action!=ChangeAction.Change||!diff.ExportSupported||!diff.Dependencies.IsEmpty||diff.SelectionGranularity!=Granularity||diff.SourceDefinition!=ReviewArtifact(candidate))
            throw new PlanBlockedException("default_review","Existing DEFAULT typed review unavailable");
        return Planning.CreatePlan(report,request,selected,ReviewArtifact(candidate),Warnings);
    }
    public static SqlServerExistingDefaultExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||SqlServerScopedLegacyReview.ForSelection<SqlServerExistingDefaultReplacementCandidate>(report,plan) is not { } candidate||
            plan.Changes.Length!=1||plan.Changes[0].Key!=candidate.Constraint||plan.Changes[0].Action!=ChangeAction.Change||
            plan.Included.Length!=1||plan.Requested.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var rebuilt=Plan(report,request,plan.Included,candidate);
            if(rebuilt.PlanSha256!=plan.PlanSha256||rebuilt.Script!=plan.Script||!candidate.MatchesReview(candidate.ReviewSha256,ModelJson.Hash(candidate.ReviewedSql)))return null;
            return new(candidate);
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
}
