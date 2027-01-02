using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

public static class SqlServerModuloCheckApply
{
    // No runtime or environment override. Enable only in a separately reviewed
    // change after native/product validation.
    public static bool NativeGatePassed=>true;
    internal const string Granularity="Independent reviewed named modulo CHECK creation (application only)";
    internal static void Remember(ComparisonReport report,SqlServerModuloCheckCandidate candidate)=>SqlServerScopedLegacyReview.Remember(report,candidate.Proposal.Constraint.Id,candidate);
    internal static SqlServerModuloCheckCandidate? For(ComparisonReport report,string id)=>SqlServerScopedLegacyReview.For<SqlServerModuloCheckCandidate>(report,id);
    internal static string Artifact(SqlServerModuloCheckCandidate c)=>
        "-- Bluegate application-only SQL Server modulo CHECK creation; NOT a standalone executable export.\n-- Review SHA-256: "+c.ReviewSha256+
        "\n-- Actual command SHA-256: "+c.SqlSha256+"\nTHROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+c.Proposal.Sql+"\n";
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,SqlServerModuloCheckCandidate candidate)
    {
        Planning.ValidateFingerprints(report,request);var id=candidate.Proposal.Constraint.Id;
        if(report.Engine!=Engine.SqlServer||selected.Length!=1||request.ObjectIds.Length!=1||selected[0]!=id||request.ObjectIds[0]!=id||
            request.AllowDestructive||request.IncludeDependencies||!ReferenceEquals(For(report,candidate.Proposal.Constraint.Id),candidate))
            throw new PlanBlockedException("modulo_check_selection","Review a single modulo CHECK creation without destructive or mixed selection.");
        var d=report.Differences.SingleOrDefault(x=>x.Id==id);
        if(d is not {Action:ChangeAction.Add,ExportSupported:true}||d.SelectionGranularity!=Granularity||!d.Dependencies.IsEmpty||
            d.Risks.Contains(Risk.PossibleDataLoss)||d.SourceDefinition!=Artifact(candidate)||d.TargetDefinition is not null)
            throw new PlanBlockedException("modulo_check_review","The exact typed modulo CHECK creation review is unavailable.");
        return Planning.CreatePlan(report,request,selected,Artifact(candidate),[
            "Application-only review; the standalone artifact stops without mutation.",
            "Adds ONE explicitly named enabled, trusted, validated parity CHECK to an independent SQL Server 2022 native bigint NULL column. Even values and NULL satisfy the constraint; odd values reject. WITH CHECK validates existing rows; no data changes or disabled/untrusted constraint.",
            "Distinct ordinary writer with existing SELECT and ALTER, exclusive maintenance approval and table lock, complete metadata, no enabled DDL triggers, fresh native identity, and catalog/row multiset postconditions. No permissions are granted. Scan is limited to 100000 existing rows."]);
    }
    public static bool IsScope(ExportPlan plan)=>plan.Engine==Engine.SqlServer&&plan.Changes.Any(c=>c.SelectionGranularity==Granularity);
    public static SqlServerModuloCheckExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!NativeGatePassed||SqlServerScopedLegacyReview.ForSelection<SqlServerModuloCheckCandidate>(report,plan) is not { } c||plan.Engine!=Engine.SqlServer||plan.Changes.Length!=1||
            plan.Changes[0].Key!=c.Proposal.Constraint||plan.Changes[0].Action!=ChangeAction.Add||!plan.AddedDependencies.IsEmpty)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var rebuilt=Plan(report,request,plan.Included,c);
            return rebuilt.PlanSha256==plan.PlanSha256&&rebuilt.Script==plan.Script?new(c):null;
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
}
public sealed class SqlServerModuloCheckExecution
{
    private readonly SqlServerModuloCheckCandidate candidate;
    internal SqlServerModuloCheckExecution(SqlServerModuloCheckCandidate candidate)=>this.candidate=candidate;
    public string ReviewSha256=>candidate.ReviewSha256;
    public string SqlSha256=>candidate.SqlSha256;
    [JsonIgnore] public string Sql=>candidate.Proposal.Sql;
    [JsonIgnore] public ObjectKey Table=>candidate.Proposal.Table;
    [JsonIgnore] public ObjectKey Constraint=>candidate.Proposal.Constraint;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>candidate.Proposal.ExpectedSelected;
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static void Transaction(SqlConnection db,SqlTransaction tx)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("modulo_check_transaction","modulo CHECK creation requires the reviewed serializable writer transaction.");
    }
    public async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Transaction(db,tx);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 THEN 1 ELSE 0 END;";
        q.Parameters.AddWithValue("@table",Q(Table.Schema)+"."+Q(Table.Name));
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)
            throw new PlanBlockedException("modulo_check_writer","Distinct ordinary writer with already effective ALTER and SELECT required.");
    }
    // Complete bounded canonical multiset of the sole native bigint NULL column. Only
    // a digest stays in memory; no row content is returned or logged.
    private async Task<string> Rows(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Transaction(db,tx);
        var col=Q(candidate.Proposal.Column.Name);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="SELECT TOP (100001) "+col+" FROM "+Q(Table.Schema)+"."+Q(Table.Name)+" ORDER BY "+col+";";
        await using var r=await q.ExecuteReaderAsync(token);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes=new byte[9];int rows=0;
        while(await r.ReadAsync(token))
        {
            if(++rows>100000)throw new PlanBlockedException("modulo_check_row_limit","Row proof limit exceeded; no mutation may be committed.");
            Array.Clear(bytes);if(!r.IsDBNull(0)){bytes[0]=1;var value=r.GetInt64(0);if(value%2!=0)throw new PlanBlockedException("modulo_check_rows","Existing value violates the reviewed parity CHECK.");BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(1),value);}
            hash.AppendData(bytes);
        }
        return rows.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+Convert.ToHexString(hash.GetHashAndReset());
    }
    private async Task<(SqlServerModuloCheckEvidence.Bound?,SqlServerModuloCheckEvidence.Bound?)> Observe(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,bool after,CancellationToken token)
    {
        Transaction(writer,writerTx);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("modulo_check_identity","Distinct active source and writer observations required.");
        var p=candidate.Proposal;
        var a=await SqlServerModuloCheckEvidence.Read(source,sourceTx,p.Constraint,p.Column,true,token);
        var b=await SqlServerModuloCheckEvidence.Read(writer,writerTx,p.Constraint,p.Column,after,token);
        return(a,b);
    }
    public async Task<string> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        var (a,b)=await Observe(source,sourceTx,writer,writerTx,false,token);
        if(!SqlServerModuloCheckEvidence.MatchesBefore(candidate.Evidence,a,b))throw new PlanBlockedException("stale_modulo_check_review","Catalog or physical identity changed before CHECK creation.");
        return await Rows(writer,writerTx,token);
    }
    public async Task VerifyAfter(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,string reviewedRows,CancellationToken token)
    {
        if(await Rows(writer,writerTx,token)!=reviewedRows)throw new PlanBlockedException("modulo_check_rows","Existing row multiset changed.");
        var (a,b)=await Observe(source,sourceTx,writer,writerTx,true,token);
        if(!SqlServerModuloCheckEvidence.MatchesAfter(candidate.Evidence,a,b))throw new PlanBlockedException("modulo_check_postcondition","Catalog or native identity differs after modulo CHECK creation.");
    }
}
