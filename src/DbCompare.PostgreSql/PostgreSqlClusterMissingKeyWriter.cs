using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // An internal native witness, not a product route. The legacy key
    // creation planner and generic Apply remain unchanged. Only the
    // explicitly qualified local rollback lab may invoke this at present.
    internal sealed record ClusterMissingKeyApproval(string ReviewSha256,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,
        bool ReplicaIdentityAcknowledged);
    internal enum ClusterMissingKeyOutcome { Rejected,Unknown,RolledBack }
    internal sealed record ClusterMissingKeyReceipt(ClusterMissingKeyOutcome Outcome,string Code);
    internal static bool ClusterMissingKeyApprovalMatches(ClusterKeyCreationDraft draft,ClusterMissingKeyApproval approval)=>
        approval.ReviewSha256==draft.ReviewSha256&&approval.Reviewed&&approval.BackupConfirmed&&approval.MaintenanceConfirmed&&
        (draft.KeyKind!=ClusterKeyKind.PrimaryKey||approval.ReplicaIdentityAcknowledged);

    private static bool SameMissingClusterHeap(ClusterMissingHeapObservation a,ClusterMissingHeapObservation b)=>
        a.Table==b.Table&&a.Column==b.Column&&a.Owner==b.Owner&&a.SystemIdentifier==b.SystemIdentifier&&
        a.DatabaseOid==b.DatabaseOid&&a.TableOid==b.TableOid&&a.TableFile==b.TableFile&&
        a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.Rows.SequenceEqual(b.Rows);
    private static bool SameClusterKeyWitness(ClusterPreferenceObservation a,ClusterPreferenceObservation b)=>
        a.Table==b.Table&&a.Constraint==b.Constraint&&a.Column==b.Column&&a.Owner==b.Owner&&a.KeyKind==b.KeyKind&&
        a.ConstraintSql==b.ConstraintSql&&a.IndexSql==b.IndexSql&&a.Clustered==b.Clustered&&a.Physical==b.Physical&&
        a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.Rows.SequenceEqual(b.Rows);

    // In addition to checking the configured target, prove the actual
    // server, database, heap OID, ordinary session owner and own live lock.
    // A replaced same-name relation cannot satisfy the reviewed identity.
    private static async Task<bool> CheckMissingClusterWriterIdentity(NpgsqlConnection db,NpgsqlTransaction tx,
        ClusterMissingHeapObservation expected,bool lockRequired,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.ReadCommitted)return false;
        await using var q=new NpgsqlCommand("""
SELECT current_user=session_user AND current_user=@owner AND current_user=pg_get_userbyid(t.relowner)
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
 AND current_setting('transaction_read_only')='off' AND current_setting('search_path')='pg_catalog'
 AND current_setting('standard_conforming_strings')='on'
 AND s.system_identifier::text=@system AND d.oid::bigint=@database AND t.oid::bigint=@tableoid
 AND t.relfilenode::bigint=@tablefile
 AND (NOT @locked OR EXISTS(SELECT 1 FROM pg_locks l WHERE l.pid=pg_backend_pid() AND l.locktype='relation'
   AND l.database=d.oid AND l.relation=t.oid AND l.granted AND l.mode='AccessExclusiveLock'))
FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace JOIN pg_roles r ON r.rolname=current_user
 CROSS JOIN pg_control_system() s CROSS JOIN pg_database d
WHERE d.datname=current_database() AND n.nspname=@schema AND t.relname=@table
""",db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("owner",expected.Owner); q.Parameters.AddWithValue("system",expected.SystemIdentifier);
        q.Parameters.AddWithValue("database",expected.DatabaseOid); q.Parameters.AddWithValue("tableoid",expected.TableOid);
        q.Parameters.AddWithValue("tablefile",expected.TableFile); q.Parameters.AddWithValue("locked",lockRequired);
        q.Parameters.AddWithValue("schema",expected.Table.Schema); q.Parameters.AddWithValue("table",expected.Table.Name);
        await using var r=await q.ExecuteReaderAsync(token);
        return await r.ReadAsync(token)&&r.GetBoolean(0)&&!await r.ReadAsync(token);
    }

    // Read actual newly generated constraint/index OIDs from the same
    // protected transaction. The name alone never becomes the new physical
    // identity, and the ordinary shared observer independently validates the
    // full key/heap/index/ownership/row/catalog delta.
    private static async Task<ClusterPhysicalIdentity?> ObserveNewClusterKeyPhysical(NpgsqlConnection db,NpgsqlTransaction tx,
        ClusterKeyCreationDraft draft,ClusterMissingHeapObservation before,CancellationToken token)
    {
        if(!await CheckMissingClusterWriterIdentity(db,tx,before,true,token))return null;
        await using var q=new NpgsqlCommand("""
SELECT t.oid::bigint,c.oid::bigint,x.oid::bigint,t.relfilenode::bigint,x.relfilenode::bigint
FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace
 JOIN pg_index i ON i.indrelid=t.oid AND i.indexrelid=c.conindid JOIN pg_class x ON x.oid=i.indexrelid
WHERE n.nspname=@schema AND t.relname=@table AND c.conname=@constraint AND x.relname=c.conname
 AND c.contype=CAST(@kind AS "char") AND t.oid::bigint=@tableoid AND NOT i.indisclustered
 AND c.convalidated AND i.indisvalid AND i.indisready AND x.relfilenode>0
""",db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("schema",draft.Table.Schema);q.Parameters.AddWithValue("table",draft.Table.Name);
        q.Parameters.AddWithValue("constraint",draft.Constraint.Name);q.Parameters.AddWithValue("kind",draft.KeyKind==ClusterKeyKind.PrimaryKey?"p":"u");
        q.Parameters.AddWithValue("tableoid",before.TableOid);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token))return null;
        var result=new ClusterPhysicalIdentity(before.SystemIdentifier,before.DatabaseOid,r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetInt64(4));
        return await r.ReadAsync(token)?null:result;
    }

    private static EndpointIdentity ClusterMissingConfigured(Endpoint endpoint)
    {
        var b=new NpgsqlConnectionStringBuilder(SecretConnection(endpoint));
        return new(b.Host+":"+b.Port,b.Database!);
    }
    private static async Task<string?> ClusterMissingSessionReader(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        await using var c=new NpgsqlCommand("SELECT session_user::text WHERE session_user=current_user",db,tx){CommandTimeout=8};
        return await c.ExecuteScalarAsync(token) as string;
    }
    private static async Task<(ClusterPreferenceObservation Observation,string Reader)?> ReadClusterMissingSource(Endpoint endpoint,ObjectKey key,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(SecretConnection(endpoint));await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var c=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx){CommandTimeout=8})
            await c.ExecuteNonQueryAsync(token);
        var reader=await ClusterMissingSessionReader(db,tx,token);
        var observed=await ObserveClusterPreference(db,tx,key,token);
        if(observed is null||string.IsNullOrEmpty(reader)||reader==observed.Owner)return null;
        await tx.CommitAsync(token);return(observed,reader);
    }
    private static async Task<(ClusterMissingHeapObservation Observation,string Reader)?> ReadClusterMissingDestination(
        Endpoint endpoint,ObjectKey key,string column,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(SecretConnection(endpoint));await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var c=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx){CommandTimeout=8})
            await c.ExecuteNonQueryAsync(token);
        var reader=await ClusterMissingSessionReader(db,tx,token);
        var observed=await ObserveClusterMissingHeap(db,tx,key,column,token);
        if(observed is null||string.IsNullOrEmpty(reader)||reader==observed.Owner)return null;
        await tx.CommitAsync(token);return(observed,reader);
    }

    // No path accepts arbitrary SQL: rebuild the review solely from fresh
    // independently acquired native observations and the selected catalog key.
    // This mode *always rolls back*. Even positive native evidence does not
    // turn this into a public or commit-capable product entry point.
    internal static async Task<ClusterMissingKeyReceipt> RunClusterMissingKeyRollbackLab(
        Endpoint sourceReader,Endpoint targetReader,Endpoint targetWriter,ComparisonReport report,ObjectKey constraint,
        string column,ClusterKeyKind kind,ClusterMissingKeyApproval approval,CancellationToken token)
    {
        if(!sourceReader.AllowInsecureLocalLab||!targetReader.AllowInsecureLocalLab||!targetWriter.AllowInsecureLocalLab||
            report.SourceEndpoint!=ClusterMissingConfigured(sourceReader)||report.TargetEndpoint!=ClusterMissingConfigured(targetReader)||
            report.TargetEndpoint!=ClusterMissingConfigured(targetWriter)||report.SourceEndpoint==report.TargetEndpoint)
            return new(ClusterMissingKeyOutcome.Rejected,"cluster_missing_key_lab_endpoint");
        var startedMutation=false;
        try
        {
            var source=await ReadClusterMissingSource(sourceReader,constraint,token);
            var target=await ReadClusterMissingDestination(targetReader,constraint,column,token);
            if(source is null||target is null||
                PrepareClusterKeyCreationDraft(report,source.Value.Observation,target.Value.Observation,kind) is not { } draft||
                !ClusterMissingKeyApprovalMatches(draft,approval))return new(ClusterMissingKeyOutcome.Rejected,"cluster_missing_key_review_changed");
            await using var writer=new NpgsqlConnection(SecretConnection(targetWriter));await writer.OpenAsync(token);
            await using var tx=await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted,token);
            await using(var settings=new NpgsqlCommand("SET LOCAL search_path TO pg_catalog; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='45s';",writer,tx){CommandTimeout=8})
                await settings.ExecuteNonQueryAsync(token);
            if(!await CheckMissingClusterWriterIdentity(writer,tx,target.Value.Observation,false,token))
                return new(ClusterMissingKeyOutcome.Rejected,"cluster_missing_key_writer");
            await using(var gate=new NpgsqlCommand("LOCK TABLE ONLY "+Name(draft.Table)+" IN ACCESS EXCLUSIVE MODE;",writer,tx){CommandTimeout=8})
                await gate.ExecuteNonQueryAsync(token);
            var locked=await ObserveClusterMissingHeapCore(writer,tx,draft.Constraint,draft.Column,target.Value.Observation,token);
            var sourceNow=await ReadClusterMissingSource(sourceReader,draft.Constraint,token);
            if(locked is null||sourceNow is null||source.Value.Reader!=sourceNow.Value.Reader||
                !SameClusterKeyWitness(source.Value.Observation,sourceNow.Value.Observation))
                return new(ClusterMissingKeyOutcome.Rejected,"cluster_missing_key_preflight");
            // Never call an isolated draft's SQL string without reconstructing
            // it from the approved typed plan and fresh native witness.
            if(PrepareClusterKeyCreationDraft(report,sourceNow.Value.Observation,locked,kind) is not { } current||
                current.ReviewSha256!=draft.ReviewSha256||!ClusterMissingKeyApprovalMatches(current,approval))
                return new(ClusterMissingKeyOutcome.Rejected,"cluster_missing_key_review_changed");
            startedMutation=true;
            await using(var ddl=new NpgsqlCommand(current.Command,writer,tx){CommandTimeout=45})
                await ddl.ExecuteNonQueryAsync(token);
            var physical=await ObserveNewClusterKeyPhysical(writer,tx,current,locked,token);
            var after=physical is null?null:await ObserveClusterPreferenceUnderWriterLock(writer,tx,current.Constraint,physical,token);
            var projected=after is not null&&CheckClusterKeyCreated(current,locked,after);
            await tx.RollbackAsync(CancellationToken.None);
            var finalSource=await ReadClusterMissingSource(sourceReader,constraint,token);
            var finalTarget=await ReadClusterMissingDestination(targetReader,constraint,column,token);
            if(finalSource is null||finalTarget is null||finalSource.Value.Reader!=source.Value.Reader||finalTarget.Value.Reader!=target.Value.Reader||
                !SameClusterKeyWitness(source.Value.Observation,finalSource.Value.Observation)||
                !SameMissingClusterHeap(target.Value.Observation,finalTarget.Value.Observation))
                return new(ClusterMissingKeyOutcome.Unknown,"cluster_missing_key_rollback_unverified");
            return new(ClusterMissingKeyOutcome.RolledBack,projected?"cluster_missing_key_rollback_verified":"cluster_missing_key_projection_failed");
        }
        catch(Exception e) when(e is NpgsqlException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            // No acknowledgement/known final state after possible dispatch is
            // always unknown, never a claimed success or automatic retry.
            return new(startedMutation?ClusterMissingKeyOutcome.Unknown:ClusterMissingKeyOutcome.Rejected,
                startedMutation?"cluster_missing_key_outcome_unknown":"cluster_missing_key_preflight_failed");
        }
    }
}
