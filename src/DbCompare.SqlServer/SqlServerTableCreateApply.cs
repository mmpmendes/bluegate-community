using System.Collections.Immutable;
using System.Data;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Server-owned review; never deserialize a caller-provided capability.
public sealed class SqlServerTableCreateExecution
{
    private readonly ExportPlan plan;
    private readonly ComparisonReport report;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected { get; }
    public string Sql { get; }
    public string EvidenceSha256 { get; }
    internal SqlServerTableCreateExecution(ExportPlan plan,ComparisonReport report,string sql,ImmutableArray<CatalogObject> expected)
    {
        this.plan=plan;this.report=report;Sql=sql;Expected=expected;
        EvidenceSha256=ModelJson.Hash(ModelJson.Serialize(new {plan.PlanSha256,plan.SourceFingerprint,plan.TargetFingerprint,SqlSha256=ModelJson.Hash(sql),Expected=expected}));
    }
    public bool MatchesFreshPlan(ExportPlan fresh)=>fresh.PlanSha256==plan.PlanSha256&&fresh.Script==plan.Script;
    public sealed class Witness
    {
        internal readonly TableCreateObservationScope Scope;
        internal readonly TableCreateObservation Source,Before;
        internal readonly SqlConnection Writer;
        internal readonly SqlTransaction WriterTx;
        internal Witness(TableCreateObservationScope scope,TableCreateObservation source,TableCreateObservation before,SqlConnection writer,SqlTransaction writerTx)
        {Scope=scope;Source=source;Before=before;Writer=writer;WriterTx=writerTx;}
    }
    public async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("table_create_transaction","The reviewed serializable writer transaction is not active");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 AND HAS_PERMS_BY_NAME('dbo','SCHEMA','ALTER')=1 THEN 1 ELSE 0 END;";
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("table_create_permission","The distinct ordinary writer needs complete metadata and existing CREATE TABLE and dbo ALTER permissions; no rights granted.");
    }
    public async Task<Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("table_create_identity","Distinct active source and writer transactions required");
        await CheckWriter(writer,writerTx,token);
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(source,sourceTx,token);
        var b=await SqlServerAdapter.ObserveCatalogInTransaction(writer,writerTx,token);
        var prepared=SqlServerTableCreatePrepared.Prepare(plan,report,a.Drop.Identity,b.Drop.Identity);
        if(prepared is null||prepared.GuardedBody!=Sql||!prepared.Scope.Expected.SequenceEqual(Expected))throw new PlanBlockedException("table_create_review","The typed CREATE review or database identity changed");
        var left=await SqlServerTableCreateObserver.Read(source,sourceTx,prepared.Scope,TableCreateObservationPhase.Source,token);
        var before=await SqlServerTableCreateObserver.Read(writer,writerTx,prepared.Scope,TableCreateObservationPhase.TargetAbsent,token);
        if(left?.Object is null||before is not {Object:null,Empty:null})throw new PlanBlockedException("table_create_precondition","Source or target namespace evidence unavailable");
        return new(prepared.Scope,left,before,writer,writerTx);
    }
    public async Task VerifyAfter(Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer)||!ReferenceEquals(witness.Writer,writer)||!ReferenceEquals(witness.WriterTx,writerTx)||writerTx.Connection!=writer||writerTx.IsolationLevel!=IsolationLevel.Serializable||witness.Scope.Plan.PlanSha256!=plan.PlanSha256||!witness.Scope.Expected.SequenceEqual(Expected))throw new PlanBlockedException("table_create_review","CREATE witness does not match review");
        await CheckWriter(writer,writerTx,token);
        var left=await SqlServerTableCreateObserver.Read(source,sourceTx,witness.Scope,TableCreateObservationPhase.Source,token);
        var after=await SqlServerTableCreateObserver.Read(writer,writerTx,witness.Scope,TableCreateObservationPhase.TargetCreated,token,witness.Before);
        if(left!=witness.Source||after is not {Object:not null,Empty:true})throw new PlanBlockedException("table_create_postcondition","Source or created object evidence changed");
    }
}

public static class SqlServerTableCreateApply
{
    // Do not change until concurrency and the normal-route native gate pass.
    public static bool NativeGatePassed=>true;
    public static bool ExecutionQualified=>NativeGatePassed&&SqlServerTableCreatePrepared.ApplyEnabled;
    public static SqlServerTableCreateExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        var identity=SqlServerIdentityTableCandidate.Prepare(plan,report);
        var namedDefault=SqlServerNamedDefaultTableCandidate.Prepare(plan,report);
        if((identity is null)==(namedDefault is null))return null;
        return new(plan,report,identity?.GuardedBody??namedDefault!.GuardedBody,identity?.Expected??namedDefault!.Expected);
    }
}
