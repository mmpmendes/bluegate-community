using System.Collections.Immutable;
using System.Data;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Server-owned witness; it cannot be constructed from API input. The public
// preparation gate and DdlApply's independent refusal are still both closed.
public sealed class SqlServerAddRequiredDefaultExecution
{
    private readonly SqlServerAddRequiredDefaultEvidence.Review review;
    private readonly string planHash;
    public string ExistingRowsEffect { get; }
    internal SqlServerAddRequiredDefaultExecution(SqlServerAddRequiredDefaultEvidence.Review review,string planHash,string effect)
    {this.review=review;this.planHash=planHash;ExistingRowsEffect=effect;}
    public string EvidenceSha256=>review.Digest;
    public string SqlSha256=>ModelJson.Hash(Sql);
    public string PlanSha256=>planHash;
    public string EffectSha256=>ModelJson.Hash(ExistingRowsEffect);
    public bool MatchesFreshPlan(ExportPlan plan)=>plan.Engine==Engine.SqlServer&&plan.PlanSha256==planHash&&plan.Changes.Length==1&&
        plan.Changes[0].Key==review.Proposal.Column&&plan.Changes[0].Action==ChangeAction.Add&&plan.Changes[0].SelectionGranularity==SqlServerAddRequiredDefaultApply.GranularityFor(review.Proposal.ValueType)&&
        SqlServerAddRequiredDefaultApply.ExecutionQualifiedFor(review.Proposal.ValueType)&&
        plan.Requested.SequenceEqual([review.Proposal.Column.Id])&&plan.Included.SequenceEqual(plan.Requested)&&plan.AddedDependencies.IsEmpty&&!plan.DestructiveAllowed&&
        plan.Script.Contains("-- Native evidence SHA-256: "+EvidenceSha256+"\n",StringComparison.Ordinal)&&plan.Script.Contains("-- Actual command SHA-256: "+SqlSha256+"\n",StringComparison.Ordinal);
    // One ordinary review contract shared by preparation, approval and the
    // writer. The approved effect is the operator-facing reviewed value, not
    // just the existence of a confirmation checkbox.
    public bool MatchesReviewedExecution(ExportPlan plan,string sql,string? evidenceHash,string? effectHash,string? effect)=>
        MatchesFreshPlan(plan)&&sql==Sql&&ModelJson.Hash(sql)==SqlSha256&&evidenceHash==EvidenceSha256&&
        effect is not null&&effect==ExistingRowsEffect&&effectHash==EffectSha256&&ModelJson.Hash(effect)==effectHash;
    [JsonIgnore] public string Sql=>review.Proposal.Sql;
    [JsonIgnore] public ObjectKey Table=>review.Proposal.Table;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>review.Proposal.ExpectedSelected;
    public sealed class Witness
    {
        internal readonly SqlServerRequiredDefaultRows.Snapshot Rows;
        internal readonly string EvidenceSha256,PlanSha256,SqlSha256,EffectSha256;
        internal Witness(SqlServerRequiredDefaultRows.Snapshot rows,string evidence,string plan,string sql,string effect)
        {Rows=rows;EvidenceSha256=evidence;PlanSha256=plan;SqlSha256=sql;EffectSha256=effect;}
    }
    private static void WriterTransaction(SqlConnection db,SqlTransaction tx)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("required_default_transaction","An active serializable writer transaction is required.");
    }
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    public async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        WriterTransaction(db,tx);
        if(!SqlServerAddRequiredDefaultApply.ExecutionQualifiedFor(review.Proposal.ValueType))throw new PlanBlockedException("required_default_not_validated","Required DEFAULT type is not independently qualified.");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND OBJECT_ID(@table,'U')=@table_id AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1 AND HAS_PERMS_BY_NAME('sys.security_predicates','OBJECT','SELECT')=1 AND NOT EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=@table_id) THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(Table.Schema)+"."+Q(Table.Name);
        q.Parameters.Add("@table_id",SqlDbType.Int).Value=review.Target.Shape.TableId;
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)
            throw new PlanBlockedException("required_default_writer","Complete metadata and existing ordinary writer ALTER, SELECT and UPDATE permissions are required.");
    }
    public async Task<Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        WriterTransaction(writer,writerTx);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("required_default_identity","Distinct active source and writer observations required.");
        // The generic writer takes its lock first. The bounded scan itself
        // also requires TABLOCKX,HOLDLOCK and is tied to this transaction.
        await CheckWriter(writer,writerTx,token);
        var p=review.Proposal;
        var a=await SqlServerAddNullableDefaultEvidence.Read(source,sourceTx,p.Table,p.Seed,p.Column,p.Constraint,true,token);
        var b=await SqlServerAddNullableDefaultEvidence.Read(writer,writerTx,p.Table,p.Seed,p.Column,p.Constraint,false,token);
        if(!SqlServerAddNullableDefaultEvidence.MatchesBefore(review.Source,a,p.Table)||!SqlServerAddNullableDefaultEvidence.MatchesBefore(review.Target,b,p.Table))
            throw new PlanBlockedException("stale_required_default_review","Reviewed catalog or table identity changed before ADD DEFAULT.");
        var rows=await SqlServerRequiredDefaultRows.Before(writer,writerTx,review,token);
        await CheckWriter(writer,writerTx,token);
        var locked=await SqlServerAddNullableDefaultEvidence.Read(writer,writerTx,p.Table,p.Seed,p.Column,p.Constraint,false,token);
        if(!SqlServerAddNullableDefaultEvidence.MatchesBefore(review.Target,locked,p.Table))
            throw new PlanBlockedException("stale_required_default_review","Reviewed catalog or table identity changed while retaining the bounded locked row witness.");
        return new(rows,EvidenceSha256,planHash,SqlSha256,EffectSha256);
    }
    public async Task VerifyAfter(Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        WriterTransaction(writer,writerTx);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer)||witness.EvidenceSha256!=EvidenceSha256||witness.PlanSha256!=planHash||witness.SqlSha256!=SqlSha256||witness.EffectSha256!=EffectSha256)
            throw new PlanBlockedException("required_default_review","Required DEFAULT witness or source is not bound to the review.");
        await CheckWriter(writer,writerTx,token);
        await SqlServerRequiredDefaultRows.VerifyAfter(writer,writerTx,review,witness.Rows,token);
        var p=review.Proposal;
        var a=await SqlServerAddNullableDefaultEvidence.Read(source,sourceTx,p.Table,p.Seed,p.Column,p.Constraint,true,token);
        var b=await SqlServerAddNullableDefaultEvidence.Read(writer,writerTx,p.Table,p.Seed,p.Column,p.Constraint,true,token);
        if(!SqlServerAddRequiredDefaultEvidence.MatchesAfter(review,a,b))
            throw new PlanBlockedException("required_default_postcondition","Selected or unselected catalog or physical metadata changed.");
    }
}
