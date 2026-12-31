using DbCompare.Core;
using Npgsql;
using System.Data;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Narrow writer contract for the one-table schema. This does not expose a
    // writer route: native transaction validation and the existing qualification
    // gate are still required before dispatch can call these observations.
    internal sealed record SingleTableSchemaAbsence(string Host,int Port,string Database,string SystemId,long DatabaseOid,
        string Schema,int ServerVersion);
    internal sealed record SingleTableSchemaContract(ObjectKey Table,ObjectKey Column,string Owner,string PlanSha256,
        string SourceFingerprint,string TargetFingerprint,string ExpectedTargetFingerprint,
        SingleTableSchemaWitness Source,SingleTableSchemaAbsence Target)
    {
        internal bool MatchesBefore(CatalogSnapshot source,CatalogSnapshot target,SingleTableSchemaWitness? sourceWitness,
            SingleTableSchemaAbsence? targetWitness,string writerOwner)=>
            source.Engine==Engine.PostgreSql&&target.Engine==Engine.PostgreSql&&
            source.Fingerprint==SourceFingerprint&&target.Fingerprint==TargetFingerprint&&
            SameSingleTableSchemaWitness(Source,sourceWitness)&&Target==targetWitness&&writerOwner==Owner;

        internal bool MatchesTargetBefore(CatalogSnapshot target,SingleTableSchemaAbsence? targetWitness,string writerOwner)=>
            target.Engine==Engine.PostgreSql&&target.Fingerprint==TargetFingerprint&&Target==targetWitness&&writerOwner==Owner;

        internal bool MatchesAfter(CatalogSnapshot source,CatalogSnapshot target,SingleTableSchemaWitness? sourceWitness,
            SingleTableSchemaWitness? created,string writerOwner,bool? newHeapEmpty)=>
            newHeapEmpty==true&&MatchesAfterCatalog(source,target,sourceWitness,created,writerOwner);

        internal bool MatchesAfterCatalog(CatalogSnapshot source,CatalogSnapshot target,SingleTableSchemaWitness? sourceWitness,
            SingleTableSchemaWitness? created,string writerOwner)=>
            source.Engine==Engine.PostgreSql&&target.Engine==Engine.PostgreSql&&
            source.Fingerprint==SourceFingerprint&&target.Fingerprint==ExpectedTargetFingerprint&&
            SameSingleTableSchemaWitness(Source,sourceWitness)&&writerOwner==Owner&&
            created is not null&&ValidSchemaWitness(created)&&
            Target==new SingleTableSchemaAbsence(created.Host,created.Port,created.Database,created.SystemId,created.DatabaseOid,created.Schema,created.ServerVersion)&&
            MatchesCandidateNames(created,Table,Column);
    }

    private static bool ValidSchemaDatabase(string host,int port,string database,string systemId,long databaseOid,int version)=>
        !string.IsNullOrWhiteSpace(host)&&port is >0 and <=65535&&!string.IsNullOrWhiteSpace(database)&&
        ulong.TryParse(systemId,out var cluster)&&cluster>0&&databaseOid>0&&version==170012;
    private static bool ValidSchemaWitness(SingleTableSchemaWitness w)=>
        ValidSchemaDatabase(w.Host,w.Port,w.Database,w.SystemId,w.DatabaseOid,w.ServerVersion)&&
        w.NamespaceOid>0&&w.TableOid>0&&w.AttributeNumber==1&&w.RowTypeOid>0&&w.ArrayTypeOid>0&&
        w.RowTypeOid!=w.ArrayTypeOid&&w.FileNode>0&&w.AttributeVersion>0;
    private static bool MatchesCandidateNames(SingleTableSchemaWitness w,ObjectKey table,ObjectKey column)=>
        w.Schema==table.Schema&&w.Table==table.Name&&w.Column==column.Name&&w.ArrayName=="_"+table.Name;

    // The contract binds only the canonical reviewed typed selection and full
    // expected catalog, including implicit row/array types and other objects.
    // The review and final observation must not infer equality of physical
    // object identifiers across databases. No arbitrary SQL is accepted.
    internal static SingleTableSchemaContract? BindSingleTableSchemaContract(ExportPlan plan,ComparisonReport report,
        SingleTableSchemaWitness? source,SingleTableSchemaAbsence? target)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||source is null||target is null||
           report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
           !ValidSchemaWitness(source)||!ValidSchemaDatabase(target.Host,target.Port,target.Database,target.SystemId,target.DatabaseOid,target.ServerVersion)||
           report.SourceEndpoint!=new EndpointIdentity(source.Host+":"+source.Port,source.Database)||
           report.TargetEndpoint!=new EndpointIdentity(target.Host+":"+target.Port,target.Database)||
           (source.SystemId==target.SystemId&&source.DatabaseOid==target.DatabaseOid)||
           (source.Host==target.Host&&source.Port==target.Port&&source.Database==target.Database)||plan.Requested.Length!=1)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,
                plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var canonical=SingleTableSchemaPlan(report,request,Planning.CloseSelection(report,request),allowDraft:true);
            var requested=report.Differences.SingleOrDefault(d=>d.Id==plan.Requested[0]);
            if(canonical is null||canonical.PlanSha256!=plan.PlanSha256||requested is null||TrySingleTableSchema(report,requested.Key) is not { } candidate||
                !MatchesCandidateNames(source,candidate.Table,candidate.Column)||target.Schema!=candidate.Schema.Name||
                DescribeSingleTableSchemaPostcondition(report,candidate.Table) is not { } expected)return null;
            return new(candidate.Table,candidate.Column,candidate.Owner,canonical.PlanSha256,report.SourceFingerprint,
                report.TargetFingerprint,expected.Fingerprint,source,target);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    // Future dispatcher must use a separate fresh source observation at each
    // boundary. These routines read metadata and the newly created destination
    // heap only; they never send the creation SQL or change transaction state.
    private static bool CreationSessions(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx)=>
        !ReferenceEquals(source,writer)&&ReferenceEquals(sourceTx.Connection,source)&&ReferenceEquals(writerTx.Connection,writer)&&
        (sourceTx.IsolationLevel is IsolationLevel.RepeatableRead or IsolationLevel.Serializable)&&writerTx.IsolationLevel==IsolationLevel.Serializable;
    private static async Task<string?> CurrentSchemaCreationOwner(NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT CASE WHEN session_user=current_user AND pg_catalog.has_database_privilege(current_database(),'CREATE') THEN current_user::text END",writer,tx){CommandTimeout=10};
        return await q.ExecuteScalarAsync(token) as string;
    }
    internal static async Task<bool> VerifySingleTableSchemaBefore(SingleTableSchemaContract contract,
        NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CancellationToken token)
    {
        if(!CreationSessions(source,sourceTx,writer,writerTx))return false;
        var owner=await CurrentSchemaCreationOwner(writer,writerTx,token);
        if(owner!=contract.Owner)return false;
        var a=await CatalogInTransaction(source,sourceTx,token);var b=await CatalogInTransaction(writer,writerTx,token);
        return contract.MatchesBefore(a,b,await ObserveSingleTableSchemaWitness(source,sourceTx,contract.Table,token),
            await ObserveSingleTableSchemaAbsence(writer,writerTx,contract.Table.Schema,token),owner);
    }
    internal static async Task<bool> VerifySingleTableSchemaAfter(SingleTableSchemaContract contract,
        NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CancellationToken token)
    {
        if(!CreationSessions(source,sourceTx,writer,writerTx))return false;
        var owner=await CurrentSchemaCreationOwner(writer,writerTx,token);
        if(owner!=contract.Owner)return false;
        var a=await CatalogInTransaction(source,sourceTx,token);var b=await CatalogInTransaction(writer,writerTx,token);
        var sourceWitness=await ObserveSingleTableSchemaWitness(source,sourceTx,contract.Table,token);
        var created=await ObserveSingleTableSchemaWitness(writer,writerTx,contract.Table,token);
        // Do not inspect rows unless the exact new catalog is established.
        // A schema-only creation must not copy the source table's rows.
        if(!contract.MatchesAfterCatalog(a,b,sourceWitness,created,owner))return false;
        await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM "+Name(contract.Table)+");",writer,writerTx){CommandTimeout=10};
        return await q.ExecuteScalarAsync(token) is true;
    }

    internal static async Task<bool> VerifyCurrentSingleTableSchemaTarget(SingleTableSchemaContract contract,
        NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.RepeatableRead)return false;
        await using(var q=new NpgsqlCommand("SELECT current_setting('transaction_read_only')='on'",db,tx){CommandTimeout=10})
            if(await q.ExecuteScalarAsync(token) is not true)return false;
        var owner=await CurrentSchemaCreationOwner(db,tx,token);
        if(owner!=contract.Owner)return false;
        return contract.MatchesTargetBefore(await CatalogInTransaction(db,tx,token),
            await ObserveSingleTableSchemaAbsence(db,tx,contract.Table.Schema,token),owner);
    }

    // A normal catalog read cannot distinguish absent namespace from an
    // unavailable observation. Demand complete native namespace visibility and
    // the same pinned server capability used by the source witness.
    internal static async Task<SingleTableSchemaAbsence?> ObserveSingleTableSchemaAbsence(
        NpgsqlConnection db,NpgsqlTransaction tx,string schema,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel is not(IsolationLevel.RepeatableRead or IsolationLevel.Serializable)||
           !PlainViewName(schema)||schema.StartsWith("pg_",StringComparison.Ordinal)||schema is "public" or "information_schema")return null;
        await using(var gate=new NpgsqlCommand("SELECT pg_catalog.has_function_privilege('pg_catalog.pg_control_system()','EXECUTE') AND pg_catalog.has_table_privilege('pg_catalog.pg_namespace','SELECT') AND pg_catalog.has_table_privilege('pg_catalog.pg_database','SELECT') AND pg_catalog.current_setting('server_version_num')::int=170012",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        await using var q=new NpgsqlCommand("""
SELECT current_database(),d.oid::bigint,c.system_identifier::text,pg_catalog.current_setting('server_version_num')::int
FROM pg_catalog.pg_database d CROSS JOIN pg_catalog.pg_control_system() c
WHERE d.datname=current_database() AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_namespace n WHERE n.nspname=@schema)
""",db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("schema",schema);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||db.Host is not {Length:>0} host)return null;
        var observed=new SingleTableSchemaAbsence(host,db.Port,r.GetString(0),r.GetString(2),r.GetInt64(1),schema,r.GetInt32(3));
        return ValidSchemaDatabase(observed.Host,observed.Port,observed.Database,observed.SystemId,observed.DatabaseOid,observed.ServerVersion)&&!await r.ReadAsync(token)?observed:null;
    }
}
