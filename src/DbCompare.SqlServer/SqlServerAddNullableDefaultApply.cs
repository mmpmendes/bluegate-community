using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Draft implementation of the normal approval/transaction path. Closed until
// exact native and product-level evidence is recorded, never a runtime override.
public static class SqlServerAddNullableDefaultApply
{
    // Native same-transaction proof 104af0a: 6/6, receipt SHA18b0fa28e26f5a66b78de8a9d1a7ded35589c12b66cd618dea16a1a128c013db. Local candidate only; full product and regression pending.
    public static bool NativeGatePassed=>true;
    public const string Granularity="Independent reviewed atomic ADD nullable column with named DEFAULT (application only)";
    internal static void Remember(ComparisonReport report,SqlServerAddNullableDefaultEvidence.Review review)=>SqlServerScopedLegacyReview.Remember(report,review.Proposal.Column.Id,review);
    internal static SqlServerAddNullableDefaultEvidence.Review? For(ComparisonReport report,string id)=>SqlServerScopedLegacyReview.For<SqlServerAddNullableDefaultEvidence.Review>(report,id);
    internal static string Artifact(SqlServerAddNullableDefaultEvidence.Review review)=>
        "-- Bluegate application-only SQL Server ADD DEFAULT review; NOT a standalone executable export.\n-- Review SHA-256: "+review.Digest+"\n-- Actual command SHA-256: "+ModelJson.Hash(review.Proposal.Sql)+"\nTHROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+review.Proposal.Sql+"\n";
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,SqlServerAddNullableDefaultEvidence.Review review)
    {
        Planning.ValidateFingerprints(report,request);var p=review.Proposal;
        if(report.Engine!=Engine.SqlServer||selected.Length!=1||request.ObjectIds.Length!=1||selected[0]!=p.Column.Id||request.ObjectIds[0]!=p.Column.Id||request.AllowDestructive||For(report,p.Column.Id)!=review)
            throw new PlanBlockedException("add_default_selection","Review one atomic column and named DEFAULT separately.");
        var d=report.Differences.SingleOrDefault(x=>x.Id==p.Column.Id);
        if(d is not {Action:ChangeAction.Add,ExportSupported:true}||d.SelectionGranularity!=Granularity||d.SourceDefinition!=Artifact(review)||!d.Dependencies.IsEmpty)
            throw new PlanBlockedException("add_default_review","The exact typed ADD DEFAULT review is unavailable.");
        return Planning.CreatePlan(report,request,selected,Artifact(review),["Application-only review. Do not execute this standalone artifact.","SQL Server 2022 independent heap, append one nullable bigint and named positive integer DEFAULT atomically. Existing rows get NULL; future omitted values use the literal. No WITH VALUES.","Requires a distinct authorized writer, complete metadata, exclusive table lock, fresh observations, no triggers, exact catalog/row-count checks and backup/exclusive maintenance."]);
    }
    public static SqlServerAddNullableDefaultExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!NativeGatePassed||SqlServerScopedLegacyReview.ForSelection<SqlServerAddNullableDefaultEvidence.Review>(report,plan) is not { } review||plan.Engine!=Engine.SqlServer||plan.Changes.Length!=1||plan.Changes[0].Key!=review.Proposal.Column||!plan.AddedDependencies.IsEmpty)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var fresh=Plan(report,request,plan.Included,review);
            return fresh.PlanSha256==plan.PlanSha256&&fresh.Script==plan.Script?new(review):null;
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
}
public sealed class SqlServerAddNullableDefaultExecution
{
    private readonly SqlServerAddNullableDefaultEvidence.Review review;
    internal SqlServerAddNullableDefaultExecution(SqlServerAddNullableDefaultEvidence.Review review)=>this.review=review;
    public string EvidenceSha256=>review.Digest;
    public string SqlSha256=>ModelJson.Hash(Sql);
    [JsonIgnore] public string Sql=>review.Proposal.Sql;
    [JsonIgnore] public ObjectKey Table=>review.Proposal.Table;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>review.Proposal.ExpectedSelected;
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static void WriterTransaction(SqlConnection db,SqlTransaction tx)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("add_default_transaction","ADD DEFAULT requires the reviewed serializable writer transaction.");
    }
    public async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        WriterTransaction(db,tx);await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1 THEN 1 ELSE 0 END;";
        q.Parameters.AddWithValue("@table",Q(Table.Schema)+"."+Q(Table.Name));
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("add_default_writer","Existing ordinary writer with effective ALTER, SELECT and UPDATE required; no rights granted.");
    }
    public async Task<long> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        WriterTransaction(writer,writerTx);if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("add_default_identity","Distinct active source and writer observations required.");
        var p=review.Proposal;var a=await SqlServerAddNullableDefaultEvidence.Read(source,sourceTx,p.Table,p.Seed,p.Column,p.Constraint,true,token);var b=await SqlServerAddNullableDefaultEvidence.Read(writer,writerTx,p.Table,p.Seed,p.Column,p.Constraint,false,token);
        if(!SqlServerAddNullableDefaultEvidence.MatchesBefore(review.Source,a,p.Table)||!SqlServerAddNullableDefaultEvidence.MatchesBefore(review.Target,b,p.Table))throw new PlanBlockedException("stale_add_default_review","Reviewed catalog or table identity changed before ADD DEFAULT.");
        await using var q=writer.CreateCommand();q.Transaction=writerTx;q.CommandTimeout=30;q.CommandText="SELECT COUNT_BIG(*) FROM "+Q(Table.Schema)+"."+Q(Table.Name)+";";
        if(await q.ExecuteScalarAsync(token) is not long count||count<0)throw new PlanBlockedException("add_default_rows","Unable to observe existing row count.");return count;
    }
    public async Task VerifyAfter(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,long expectedRows,CancellationToken token)
    {
        WriterTransaction(writer,writerTx);if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("add_default_identity","Distinct active source and writer observations required.");
        var p=review.Proposal;await using(var q=writer.CreateCommand())
        {
            q.Transaction=writerTx;q.CommandTimeout=30;q.CommandText="SELECT COUNT_BIG(*),COUNT_BIG("+Q(p.Column.Name)+") FROM "+Q(Table.Schema)+"."+Q(Table.Name)+";";
            await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token)||r.GetInt64(0)!=expectedRows||r.GetInt64(1)!=0||await r.ReadAsync(token))throw new PlanBlockedException("add_default_rows","Existing rows must remain present with NULL in the new column.");
        }
        var a=await SqlServerAddNullableDefaultEvidence.Read(source,sourceTx,p.Table,p.Seed,p.Column,p.Constraint,true,token);var b=await SqlServerAddNullableDefaultEvidence.Read(writer,writerTx,p.Table,p.Seed,p.Column,p.Constraint,true,token);
        if(!SqlServerAddNullableDefaultEvidence.MatchesAfter(review,a,b))throw new PlanBlockedException("add_default_postcondition","Selected/unselected catalog or physical metadata differs after ADD DEFAULT.");
    }
}
