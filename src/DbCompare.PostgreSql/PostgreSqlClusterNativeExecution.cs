using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed internal qualification path: no Web route, generic Apply, export,
    // or activation of the historical gates. Only the reviewed native operation
    // may be sent. Every review is a single-use in-memory server-side artifact.
    internal sealed record ClusterExecutionApproval(string ExecutionHash,ClusterWriterApproval Operation);
    internal sealed record ClusterExecutionResult(string State,string Code);
    internal sealed record ClusterReadState(ClusterPreferenceObservation Observation,string Reader,string RawDigest);
    internal sealed class ClusterNativeExecutionReview
    {
        private int consumed;
        internal ClusterNativeExecutionReview(ClusterWriterDraft draft,ClusterReadState source,ClusterReadState target,ClusterReadState restored,
            EndpointIdentity restoredEndpoint)
        {
            Draft=draft;Source=source;Target=target;Restored=restored;RestoredEndpoint=restoredEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg17_cluster_native_execution_v1",draft.ApprovalHash,
                Source=source.RawDigest,Target=target.RawDigest,Restore=restored.RawDigest,SourceReader=source.Reader,TargetReader=target.Reader,
                RestoredReader=restored.Reader,RestoredEndpoint,RestorePhysical=restored.Observation.Physical,RestoreRows=ModelJson.Hash(ModelJson.Serialize(restored.Observation.Rows))}));
        }
        internal ClusterWriterDraft Draft {get;}
        internal ClusterReadState Source {get;}
        internal ClusterReadState Target {get;}
        internal ClusterReadState Restored {get;}
        internal EndpointIdentity RestoredEndpoint {get;}
        internal string Hash {get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"Closed native CLUSTER execution review (redacted)";
    }

    private static void ClusterRequire(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Native PostgreSQL CLUSTER qualification failed; recompare.");}

    private static NpgsqlConnectionStringBuilder ClusterConnection(Endpoint ep)
    {
        var b=new NpgsqlConnectionStringBuilder(SecretConnection(ep));
        ClusterRequire(!string.IsNullOrWhiteSpace(b.Username)&&!string.IsNullOrWhiteSpace(b.Host)&&!b.Host.Contains(',')&&!b.Host.StartsWith('/')&&!b.Multiplexing&&string.IsNullOrEmpty(b.Options),
            "cluster_explicit_identity");
        b.Pooling=false;b.CommandTimeout=45;b.Timeout=8;
        return b;
    }
    private static EndpointIdentity ClusterEndpoint(NpgsqlConnectionStringBuilder b)=>new(b.Host+":"+b.Port,b.Database!);
    private static bool ClusterSameDatabase(ClusterPhysicalIdentity a,ClusterPhysicalIdentity b)
        =>a.SystemIdentifier==b.SystemIdentifier&&a.DatabaseOid==b.DatabaseOid;
    private static bool ClusterSameRead(ClusterReadState a,ClusterReadState b)
        =>a.Reader==b.Reader&&a.RawDigest==b.RawDigest&&SameClusterObservation(a.Observation,b.Observation);

    private static async Task ClusterExecSetup(NpgsqlConnection db,NpgsqlTransaction tx,bool readOnly,CancellationToken token)
    {
        await using var q=new NpgsqlCommand((readOnly?"SET TRANSACTION READ ONLY; ":"")+
            "SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='45s';",db,tx){CommandTimeout=8};
        await q.ExecuteNonQueryAsync(token);
    }

    // All readers and the writer authenticate directly. No SET ROLE or privilege
    // adjustment, elevated role membership, inferred capabilities or fallback.
    private static async Task<string?> ClusterActualPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,ClusterPreferenceObservation selected,
        bool writer,CancellationToken token)
    {
        const string sql="""
SELECT r.rolname::text FROM pg_roles r JOIN pg_class t ON t.oid::bigint=@tableoid
 JOIN pg_namespace n ON n.oid=t.relnamespace
 WHERE r.rolname=current_user AND current_user=session_user AND r.rolcanlogin
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
 AND NOT EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid)
 AND pg_get_userbyid(t.relowner)=@owner AND n.nspname::text=@schema AND t.relname::text=@table
 AND current_setting('transaction_read_only')=CASE WHEN @writer THEN 'off' ELSE 'on' END
 AND has_schema_privilege(n.oid,'USAGE') AND has_table_privilege(t.oid,'SELECT')
 AND CASE WHEN @writer THEN r.oid=t.relowner AND has_table_privilege(t.oid,'MAINTAIN')
 ELSE r.oid<>t.relowner AND n.nspowner<>r.oid AND NOT has_schema_privilege(n.oid,'CREATE')
 AND NOT has_table_privilege(t.oid,'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN') END
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=8};
        q.Parameters.AddWithValue("tableoid",selected.Physical.TableOid);q.Parameters.AddWithValue("owner",selected.Owner);
        q.Parameters.AddWithValue("schema",selected.Table.Schema);q.Parameters.AddWithValue("table",selected.Table.Name);q.Parameters.AddWithValue("writer",writer);
        await using var reader=await q.ExecuteReaderAsync(token);
        if(!await reader.ReadAsync(token))return null;
        var principal=reader.GetString(0);
        return await reader.ReadAsync(token)?null:principal;
    }

    // Read-only fixed native metadata; no selected/unselected application rows
    // are returned to callers. Compare local snapshots, never OIDs across DBs.
    // Only the selected index marker and (rewrite mode only) selected physical
    // file/maintenance statistics are normalized. The operation predicate
    // separately verifies all exact OIDs/files and the expected marker delta.
    private static readonly string[] ClusterRawQueries=
    [
        """
SELECT CASE WHEN @rewrite AND c.oid::bigint IN (@tableoid,@indexoid)
 THEN (to_jsonb(c)-ARRAY['relfilenode','relpages','reltuples','relallvisible','relallfrozen','relfrozenxid','relminmxid'])::text
 ELSE to_jsonb(c)::text END
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",
        """
SELECT CASE WHEN i.indexrelid::bigint=@indexoid THEN (to_jsonb(i)-'indisclustered')::text ELSE to_jsonb(i)::text END
 FROM pg_index i JOIN pg_class c ON c.oid=i.indrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",
        """
SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",
        """
SELECT to_jsonb(c)::text FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",
        """
SELECT to_jsonb(t)::text FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",
        "SELECT (to_jsonb(r)-'rolpassword')::text FROM pg_roles r",
        "SELECT to_jsonb(m)::text FROM pg_auth_members m",
        "SELECT to_jsonb(n)::text FROM pg_namespace n WHERE n.nspname !~ '^pg_temp_' AND n.nspname !~ '^pg_toast_temp_'",
        "SELECT to_jsonb(a)::text FROM pg_default_acl a",
        "SELECT to_jsonb(d)::text FROM pg_depend d",
        "SELECT to_jsonb(s)::text FROM pg_shdepend s WHERE s.dbid=0 OR s.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())",
        "SELECT to_jsonb(e)::text FROM pg_event_trigger e",
        "SELECT to_jsonb(p)::text FROM pg_publication p",
        "SELECT to_jsonb(i)::text FROM pg_inherits i",
        "SELECT to_jsonb(p)::text FROM pg_policy p",
        "SELECT to_jsonb(t)::text FROM pg_trigger t",
        "SELECT to_jsonb(d)::text FROM pg_description d WHERE d.objoid>=16384",
        "SELECT to_jsonb(s)::text FROM pg_seclabel s",
        "SELECT (to_jsonb(d)-ARRAY['datfrozenxid','datminmxid'])::text FROM pg_database d WHERE d.datname=current_database()"
    ];
    private static async Task<string> ClusterRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,ClusterPreferenceObservation selected,
        ClusterPreferenceAction normalization,CancellationToken token)
    {
        var hashes=new List<string>();int totalRows=0;long totalBytes=0;
        foreach(var sql in ClusterRawQueries)
        {
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=12};
            if(sql.Contains("@tableoid",StringComparison.Ordinal))q.Parameters.AddWithValue("tableoid",selected.Physical.TableOid);
            if(sql.Contains("@indexoid",StringComparison.Ordinal))q.Parameters.AddWithValue("indexoid",selected.Physical.IndexOid);
            if(sql.Contains("@rewrite",StringComparison.Ordinal))q.Parameters.AddWithValue("rewrite",normalization==ClusterPreferenceAction.RewriteHeapOnce);
            var rows=new List<string>();
            await using var r=await q.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token))
            {
                ClusterRequire(r.FieldCount==1&&!r.IsDBNull(0)&&++totalRows<=65536,"cluster_raw_scope");
                var value=r.GetString(0);totalBytes+=Encoding.UTF8.GetByteCount(value);
                ClusterRequire(totalBytes<=16*1024*1024,"cluster_raw_scope");
                rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }

    private static async Task<ClusterReadState> ClusterIndependentRead(NpgsqlConnectionStringBuilder builder,ObjectKey key,
        ClusterPreferenceAction normalization,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(builder.ConnectionString);await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await ClusterExecSetup(db,tx,true,token);
        var native=await ObserveClusterPreference(db,tx,key,token);
        ClusterRequire(native is not null,"cluster_reader_observation");
        var principal=await ClusterActualPrincipal(db,tx,native!,false,token);
        ClusterRequire(principal==builder.Username,"cluster_reader_principal");
        var raw=await ClusterRawDigest(db,tx,native!,normalization,token);
        await tx.CommitAsync(token);
        return new(native!,principal!,raw);
    }

    // Committed target metadata only during the selected relation's exclusive
    // lock. No independent reader attempts a SELECT on the locked relation.
    private static async Task<bool> ClusterCommittedTargetRaw(NpgsqlConnectionStringBuilder builder,ClusterReadState expected,
        ClusterPreferenceAction normalization,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(builder.ConnectionString);await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await ClusterExecSetup(db,tx,true,token);
        var identity=await ClusterDbIdentity(db,tx,token);
        var principal=await ClusterActualPrincipal(db,tx,expected.Observation,false,token);
        var good=identity==(expected.Observation.Physical.SystemIdentifier,expected.Observation.Physical.DatabaseOid)&&
            principal==expected.Reader&&await ClusterRawDigest(db,tx,expected.Observation,normalization,token)==expected.RawDigest;
        await tx.CommitAsync(token);
        return good;
    }

    private static async Task<(string System,long Database)> ClusterDbIdentity(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT s.system_identifier::text,d.oid::bigint FROM pg_control_system() s CROSS JOIN pg_database d WHERE d.datname=current_database()",db,tx){CommandTimeout=8};
        await using var r=await q.ExecuteReaderAsync(token);
        ClusterRequire(await r.ReadAsync(token),"cluster_db_identity");
        var result=(r.GetString(0),r.GetInt64(1));ClusterRequire(!await r.ReadAsync(token),"cluster_db_identity");
        return result;
    }

    private static async Task<bool> ClusterFinalDispatchGuard(NpgsqlConnection db,NpgsqlTransaction tx,
        ClusterWriterObservation witness,CancellationToken token)
    {
        var o=witness.Target;
        if(!await ClusterWriterLock(db,tx,o.Constraint,o.Physical,token)||
            await ClusterActualPrincipal(db,tx,o,true,token)!=witness.SessionUser)return false;
        const string sql="""
SELECT pg_backend_pid()=@pid AND pg_current_xact_id()::text=@xid
 AND t.relfilenode::bigint=@tablefile AND i.relfilenode::bigint=@indexfile AND x.indisclustered=@marked
 AND current_setting('wal_level') IN ('minimal','replica') AND current_setting('session_replication_role')='origin'
 AND NOT EXISTS(SELECT 1 FROM pg_publication) AND NOT EXISTS(SELECT 1 FROM pg_event_trigger WHERE evtenabled<>'D')
FROM pg_class t JOIN pg_index x ON x.indrelid=t.oid JOIN pg_class i ON i.oid=x.indexrelid
WHERE t.oid::bigint=@tableoid AND i.oid::bigint=@indexoid
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=8};
        q.Parameters.AddWithValue("pid",witness.BackendPid);q.Parameters.AddWithValue("xid",witness.TransactionWitness);
        q.Parameters.AddWithValue("tablefile",o.Physical.TableFile);q.Parameters.AddWithValue("indexfile",o.Physical.IndexFile);
        q.Parameters.AddWithValue("tableoid",o.Physical.TableOid);q.Parameters.AddWithValue("indexoid",o.Physical.IndexOid);
        q.Parameters.AddWithValue("marked",o.Clustered);
        await using var r=await q.ExecuteReaderAsync(token);
        return await r.ReadAsync(token)&&r.GetBoolean(0)&&!await r.ReadAsync(token);
    }

    internal static async Task<ClusterNativeExecutionReview> PrepareClusterNativeExecutionReviewAsync(Endpoint source,Endpoint target,
        Endpoint restored,ComparisonReport report,string constraintId,ClusterPreferenceAction action,CancellationToken token)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);
        var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        ClusterRequire(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te,"cluster_review_endpoint");
        var key=ClusterCatalogSelection(report,constraintId);
        ClusterRequire(key is not null&&System.Enum.IsDefined(action),"cluster_review_selection");
        var a=await ClusterIndependentRead(s,key!,action,token);var b=await ClusterIndependentRead(t,key!,action,token);
        var backup=await ClusterIndependentRead(r,key!,action,token);
        var draft=PrepareClusterWriterDraft(report,a.Observation,b.Observation,action);
        ClusterRequire(draft is not null&&!ClusterSameDatabase(a.Observation.Physical,backup.Observation.Physical)&&
            !ClusterSameDatabase(b.Observation.Physical,backup.Observation.Physical)&&
            backup.Observation.Catalog.Fingerprint==b.Observation.Catalog.Fingerprint&&backup.Observation.Clustered==b.Observation.Clustered&&
            backup.Observation.Constraint==b.Observation.Constraint&&backup.Observation.KeyKind==b.Observation.KeyKind&&
            backup.Observation.ConstraintSql==b.Observation.ConstraintSql&&backup.Observation.IndexSql==b.Observation.IndexSql&&
            backup.Observation.Owner==b.Observation.Owner&&backup.Observation.Rows.SequenceEqual(b.Observation.Rows),
            "cluster_review_or_restore");
        return new(draft!,a,b,backup,re);
    }

    // Internal typed qualification. Caller may choose rollback only in the
    // isolated lab harness. No generic-sql argument or configurable admission.
    // A confirmed rollback/commit must pass fresh independent readback; once
    // COMMIT dispatch starts, all uncertain outcomes remain unknown.
    internal static async Task<ClusterExecutionResult> ExecuteClusterNativeTransactionAsync(ClusterNativeExecutionReview review,
        ClusterExecutionApproval approval,Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,
        bool rollbackForQualification,CancellationToken token)
    {
        var d=review.Draft;var action=d.Operation.Action;var key=d.Operation.Constraint;
        if(!review.Consume()||approval.ExecutionHash!=review.Hash||!ClusterWriterApprovalMatches(d,approval.Operation))
            return new("rejected","cluster_review_consumed_or_confirmation");
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
        if(ClusterEndpoint(s)!=d.Report.SourceEndpoint||ClusterEndpoint(t)!=d.Report.TargetEndpoint||
            ClusterEndpoint(r)!=review.RestoredEndpoint||ClusterEndpoint(w)!=ClusterEndpoint(t)||w.Username!=d.Operation.RequiredOwner||
            w.Username==s.Username||w.Username==t.Username||w.Username==r.Username)
            return new("rejected","cluster_writer_endpoint");
        async Task<ClusterReadState> FreshSource(CancellationToken ct)=>await ClusterIndependentRead(s,key,action,ct);
        async Task<ClusterReadState> FreshTarget(CancellationToken ct)=>await ClusterIndependentRead(t,key,action,ct);
        async Task<bool> OtherEndpoints(CancellationToken ct)=>ClusterSameRead(review.Source,await FreshSource(ct))&&
            ClusterSameRead(review.Restored,await ClusterIndependentRead(r,key,action,ct));
        bool sent=false;
        try
        {
            if(!await OtherEndpoints(token)||!ClusterSameRead(review.Target,await FreshTarget(token)))
                return new("rejected","cluster_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(token);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,token);
            var completion=new TransactionCompletion();
            ClusterWriterObservation? before=null,after=null;

            var stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,token);
                var physical=review.Target.Observation.Physical;
                ClusterRequire(await ClusterDbIdentity(db,tx,token)==(physical.SystemIdentifier,physical.DatabaseOid)&&
                    await ClusterActualPrincipal(db,tx,review.Target.Observation,true,token)==w.Username,"cluster_writer_identity");
                stage="lock";
                // Rebuild exact native statements; never execute caller-supplied SQL.
                var lockSql="LOCK TABLE ONLY "+Name(d.Operation.Table)+" IN ACCESS EXCLUSIVE MODE;";
                var command=action==ClusterPreferenceAction.MarkPreference?
                    "ALTER TABLE "+Name(d.Operation.Table)+" CLUSTER ON "+Q(key.Name)+";":
                    "CLUSTER "+Name(d.Operation.Table)+" USING "+Q(key.Name)+";";
                ClusterRequire(lockSql==d.LockCommand&&command==d.Operation.Command,"cluster_command_identity");
                await using(var q=new NpgsqlCommand(lockSql,db,tx){CommandTimeout=8})await q.ExecuteNonQueryAsync(token);

                async Task<(ClusterWriterObservation Witness,ClusterReadState State)> Witness(CancellationToken ct)
                {
                    var native=await ObserveClusterPreferenceUnderWriterLock(db,tx,key,physical,ct);
                    ClusterRequire(native is not null,"cluster_locked_observation");
                    var principal=await ClusterActualPrincipal(db,tx,native!,true,ct);
                    ClusterRequire(principal==w.Username,"cluster_writer_principal");
                    var raw=await ClusterRawDigest(db,tx,native!,action,ct);
                    ClusterRequire(raw==review.Target.RawDigest&&await ClusterCommittedTargetRaw(t,review.Target,action,ct),"cluster_locked_raw");
                    var src=await FreshSource(ct);
                    ClusterRequire(ClusterSameRead(review.Source,src)&&ClusterSameRead(review.Restored,await ClusterIndependentRead(r,key,action,ct)),"cluster_source_or_restore_stale");
                    await using var p=new NpgsqlCommand("SELECT pg_backend_pid(),pg_current_xact_id()::text",db,tx){CommandTimeout=8};
                    await using var reader=await p.ExecuteReaderAsync(ct);
                    ClusterRequire(await reader.ReadAsync(ct),"cluster_transaction_identity");
                    var pid=reader.GetInt32(0);var xid=reader.GetString(1);
                    ClusterRequire(!await reader.ReadAsync(ct),"cluster_transaction_identity");
                    var ep=ClusterEndpoint(w);
                    return (new(src.Observation,native!,review.Target.Reader,src.Reader,principal!,principal!,ep.Server,ep.Database,true,true,true,pid,xid),
                        new(native!,principal!,raw));
                }
                stage="locked";
                (before,_)=await Witness(token);
                ClusterRequire(CheckClusterWriterBefore(d,approval.Operation,before)&&await ClusterFinalDispatchGuard(db,tx,before,token),"cluster_locked_review");
                stage="native";sent=true;
                await using(var q=new NpgsqlCommand(command,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(token);
                stage="postcondition";
                (after,_)=await Witness(token);
                ClusterRequire(CheckClusterWriterBeforeCommit(d,approval.Operation,before,after)&&await ClusterFinalDispatchGuard(db,tx,after,token),"cluster_writer_postcondition");
                token.ThrowIfCancellationRequested();
                if(rollbackForQualification)
                {
                    stage="qualification_rollback";
                    ClusterRequire(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"cluster_rollback_unconfirmed");
                }
                else
                {
                    stage="commit";await completion.Commit(tx.CommitAsync);
                }
                stage="readback";
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=deadline.Token;
                var actual=await FreshTarget(ct);var srcFinal=await FreshSource(ct);
                if(actual.RawDigest!=review.Target.RawDigest||!await OtherEndpoints(ct)||
                    ClassifyClusterWriterResult(d,approval.Operation,before,after,!rollbackForQualification,rollbackForQualification,srcFinal.Observation,actual.Observation)
                    !=(rollbackForQualification?ClusterWriterResult.RolledBack:ClusterWriterResult.Committed))
                    return new("unknown","cluster_independent_readback");
                return rollbackForQualification?new("rolled_back","cluster_rollback_verified"):new("committed","cluster_commit_verified");
            }
            catch
            {
                var disposition=await completion.OnFailure(tx.RollbackAsync);
                if(disposition!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","cluster_completion_unconfirmed:"+stage);
                try
                {
                    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=deadline.Token;
                    if(!ClusterSameRead(review.Target,await FreshTarget(ct))||!await OtherEndpoints(ct))
                        return new("unknown","cluster_rollback_readback:"+stage);
                    return sent?new("rolled_back","cluster_rollback_verified:"+stage):new("rejected","cluster_preflight:"+stage);
                }
                catch{return new("unknown","cluster_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","cluster_completion_unconfirmed"):new("rejected","cluster_preflight");}
    }
}
