using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Independent, opaque single-use internal native logical creation review.
    // The historical automatic-apply gates, generic route and old rollback lab
    // remain closed. Physical marker/rewrite requires a separate fresh review.
    internal sealed record ClusterMissingKeyExecutionApproval(string ExecutionHash,ClusterMissingKeyApproval Operation);
    internal sealed record ClusterMissingKeyExecutionResult(string State,string Code);
    internal sealed record ClusterMissingKeyReadState(ClusterMissingHeapObservation Observation,string Reader,string Raw);
    internal sealed record ClusterMissingKeySourceState(ClusterPreferenceObservation Observation,string Reader,string Raw);
    internal sealed class ClusterMissingKeyNativeReview
    {
        private int consumed;
        internal ClusterMissingKeyNativeReview(ComparisonReport report,ClusterKeyCreationDraft draft,ClusterMissingKeySourceState source,
            ClusterMissingKeyReadState target,ClusterMissingKeyReadState restored,EndpointIdentity restoreEndpoint)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restored=restored;RestoreEndpoint=restoreEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_cluster_missing_key_native_review_v1",draft.ReviewSha256,
                Source=source.Raw,Target=target.Raw,Restored=restored.Raw,source.Reader,TargetReader=target.Reader,RestoreReader=restored.Reader,
                restoreEndpoint,restored.Observation.SystemIdentifier,restored.Observation.DatabaseOid,restored.Observation.TableOid,restored.Observation.TableFile}));
        }
        internal ComparisonReport Report {get;}
        internal ClusterKeyCreationDraft Draft {get;}
        internal ClusterMissingKeySourceState Source {get;}
        internal ClusterMissingKeyReadState Target {get;}
        internal ClusterMissingKeyReadState Restored {get;}
        internal EndpointIdentity RestoreEndpoint {get;}
        internal string Hash {get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"Native logical clustered-key execution review (redacted)";
    }

    private static void MissingKeyRequire(bool state,string code)
    {
        if(!state)throw new PlanBlockedException(code,"Native logical key creation could not be qualified. Recompare the selected constraint.");
    }
    private static NpgsqlConnectionStringBuilder ClusterMissingNativeConnection(Endpoint ep)
    {
        var b=new NpgsqlConnectionStringBuilder(SecretConnection(ep));
        MissingKeyRequire(!string.IsNullOrWhiteSpace(b.Host)&&!b.Host.Contains(',')&&!b.Host.StartsWith('/')&&
            !string.IsNullOrWhiteSpace(b.Username)&&!b.Multiplexing&&string.IsNullOrEmpty(b.Options),"cluster_missing_key_endpoint");
        b.Pooling=false;b.CommandTimeout=45;b.Timeout=8;return b;
    }
    private static EndpointIdentity ClusterMissingNativeEndpoint(NpgsqlConnectionStringBuilder b)=>new(b.Host+":"+b.Port,b.Database!);
    private static async Task MissingKeySetup(NpgsqlConnection db,NpgsqlTransaction tx,bool readOnly,CancellationToken token)
    {
        await using var q=new NpgsqlCommand((readOnly?"SET TRANSACTION READ ONLY; ":"")+
          "SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='45s';",db,tx){CommandTimeout=8};
        await q.ExecuteNonQueryAsync(token);
    }
    private static async Task<ClusterMissingKeySourceState> MissingKeyReadExisting(NpgsqlConnectionStringBuilder b,ObjectKey key,bool postCreate,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await MissingKeySetup(db,tx,true,token);
        var observed=await ObserveClusterPreference(db,tx,key,token);
        MissingKeyRequire(observed is not null,"cluster_missing_key_read_existing");
        var o=observed!;
        var reader=await ClusterMissingSessionReader(db,tx,o.Table,o.Owner,o.Physical.TableOid,token);
        var raw=await ReadMissingClusterRawDigest(db,tx,o.Physical.TableOid,postCreate?o.Physical:null,token,postCreate);
        MissingKeyRequire(reader==b.Username&&raw is not null,"cluster_missing_key_read_principal_or_raw");
        await tx.CommitAsync(token);
        return new(o,reader!,raw!);
    }
    private static async Task<ClusterMissingKeyReadState> MissingKeyReadHeap(NpgsqlConnectionStringBuilder b,ObjectKey key,string column,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await MissingKeySetup(db,tx,true,token);
        var observed=await ObserveClusterMissingHeap(db,tx,key,column,token);
        MissingKeyRequire(observed is not null,"cluster_missing_key_read_heap");
        var o=observed!;
        var reader=await ClusterMissingSessionReader(db,tx,o.Table,o.Owner,o.TableOid,token);
        var raw=await ReadMissingClusterRawDigest(db,tx,o.TableOid,null,token);
        MissingKeyRequire(reader==b.Username&&raw is not null,"cluster_missing_key_read_principal_or_raw");
        await tx.CommitAsync(token);
        return new(o,reader!,raw!);
    }
    private static bool SameMissingKeyState(ClusterMissingKeyReadState a,ClusterMissingKeyReadState b)=>
        a.Reader==b.Reader&&a.Raw==b.Raw&&SameMissingClusterHeap(a.Observation,b.Observation);
    private static bool SameMissingKeySource(ClusterMissingKeySourceState a,ClusterMissingKeySourceState b)=>
        a.Reader==b.Reader&&a.Raw==b.Raw&&SameClusterKeyWitness(a.Observation,b.Observation);

    // Reader metadata-only check under target's exclusive lock. The reader
    // does not SELECT the locked heap. Its raw catalog is still the committed
    // original state until the writer's verified completion.
    private static async Task<bool> MissingKeyCommittedRaw(NpgsqlConnectionStringBuilder b,ClusterMissingKeyReadState expected,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await MissingKeySetup(db,tx,true,token);
        var o=expected.Observation;
        await using var q=new NpgsqlCommand("SELECT s.system_identifier::text,d.oid::bigint FROM pg_control_system() s CROSS JOIN pg_database d WHERE d.datname=current_database()",db,tx){CommandTimeout=8};
        await using(var reader=await q.ExecuteReaderAsync(token))
        {
            if(!await reader.ReadAsync(token)||reader.GetString(0)!=o.SystemIdentifier||reader.GetInt64(1)!=o.DatabaseOid||await reader.ReadAsync(token))return false;
        }
        var principal=await ClusterMissingSessionReader(db,tx,o.Table,o.Owner,o.TableOid,token);
        var raw=await ReadMissingClusterRawDigest(db,tx,o.TableOid,null,token);
        await tx.CommitAsync(token);
        return principal==expected.Reader&&raw==expected.Raw;
    }
    private static async Task<(int Pid,string Xid)> MissingKeyTransaction(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT pg_backend_pid(),pg_current_xact_id()::text",db,tx){CommandTimeout=8};
        await using var r=await q.ExecuteReaderAsync(token);
        MissingKeyRequire(await r.ReadAsync(token),"cluster_missing_key_transaction");
        var result=(r.GetInt32(0),r.GetString(1));
        MissingKeyRequire(!await r.ReadAsync(token),"cluster_missing_key_transaction");
        return result;
    }
    private static bool MissingKeySameDb(ClusterMissingHeapObservation a,ClusterMissingHeapObservation b)=>
        a.SystemIdentifier==b.SystemIdentifier&&a.DatabaseOid==b.DatabaseOid;

    internal static async Task<ClusterMissingKeyNativeReview> PrepareClusterMissingKeyNativeReviewAsync(Endpoint source,Endpoint target,
        Endpoint restored,ComparisonReport report,string constraintId,ClusterKeyKind kind,CancellationToken token)
    {
        var s=ClusterMissingNativeConnection(source);var t=ClusterMissingNativeConnection(target);var r=ClusterMissingNativeConnection(restored);
        var se=ClusterMissingNativeEndpoint(s);var te=ClusterMissingNativeEndpoint(t);var re=ClusterMissingNativeEndpoint(r);
        MissingKeyRequire(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&
            System.Enum.IsDefined(kind)&&constraintId.Length<=128,"cluster_missing_key_endpoint");
        var key=report.Source.Objects.SingleOrDefault(x=>x.Id==constraintId)?.Key;
        MissingKeyRequire(key is {Kind:ObjectKind.Constraint,Parent:not null},"cluster_missing_key_selection");
        var src=await MissingKeyReadExisting(s,key!,false,token);
        var dst=await MissingKeyReadHeap(t,key!,src.Observation.Column,token);
        var backup=await MissingKeyReadHeap(r,key!,src.Observation.Column,token);
        var a=src.Observation;var b=dst.Observation;var c=backup.Observation;
        var draft=PrepareClusterKeyCreationDraft(report,a,b,kind);
        MissingKeyRequire(draft is not null&&!MissingKeySameDb(b,c)&&
            (a.Physical.SystemIdentifier!=c.SystemIdentifier||a.Physical.DatabaseOid!=c.DatabaseOid)&&
            c.Table==b.Table&&c.Column==b.Column&&c.Owner==b.Owner&&c.Catalog.Fingerprint==b.Catalog.Fingerprint&&c.Rows.SequenceEqual(b.Rows),
            "cluster_missing_key_review_or_restore");
        return new(report,draft!,src,dst,backup,re);
    }

    internal static async Task<ClusterMissingKeyExecutionResult> ExecuteClusterMissingKeyNativeTransactionAsync(ClusterMissingKeyNativeReview review,
        ClusterMissingKeyExecutionApproval approval,Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,
        CancellationToken token)
    {
        var d=review.Draft;var b=review.Target.Observation;var key=d.Constraint;var sent=false;
        if(!review.Consume()||approval.ExecutionHash!=review.Hash||!ClusterMissingKeyApprovalMatches(d,approval.Operation))
            return new("rejected","cluster_missing_key_review_consumed_or_confirmation");
        try
        {
            var s=ClusterMissingNativeConnection(source);var t=ClusterMissingNativeConnection(target);var r=ClusterMissingNativeConnection(restored);var w=ClusterMissingNativeConnection(writer);
            MissingKeyRequire(ClusterMissingNativeEndpoint(s)==review.Report.SourceEndpoint&&ClusterMissingNativeEndpoint(t)==review.Report.TargetEndpoint&&
                ClusterMissingNativeEndpoint(r)==review.RestoreEndpoint&&ClusterMissingNativeEndpoint(w)==ClusterMissingNativeEndpoint(t)&&w.Username==d.RequiredOwner&&
                w.Username!=s.Username&&w.Username!=t.Username&&w.Username!=r.Username,"cluster_missing_key_writer_endpoint");
            async Task<bool> OtherEndpoints(CancellationToken ct)=>SameMissingKeySource(review.Source,await MissingKeyReadExisting(s,key,false,ct))&&
                SameMissingKeyState(review.Restored,await MissingKeyReadHeap(r,key,d.Column,ct));
            async Task<bool> OriginalTarget(CancellationToken ct)=>SameMissingKeyState(review.Target,await MissingKeyReadHeap(t,key,d.Column,ct));
            if(!await OtherEndpoints(token)||!await OriginalTarget(token))return new("rejected","cluster_missing_key_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(token);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,token);
            var completion=new TransactionCompletion();var stage="setup";
            try
            {
                await MissingKeySetup(db,tx,false,token);
                MissingKeyRequire(await CheckMissingClusterWriterIdentity(db,tx,b,false,token),"cluster_missing_key_writer_identity");
                stage="lock";
                await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(d.Table)+" IN ACCESS EXCLUSIVE MODE;",db,tx){CommandTimeout=8})
                    await q.ExecuteNonQueryAsync(token);
                var witness=await MissingKeyTransaction(db,tx,token);
                var locked=await ObserveClusterMissingHeapCore(db,tx,key,d.Column,b,token);
                MissingKeyRequire(locked is not null&&await ReadMissingClusterRawDigest(db,tx,b.TableOid,null,token)==review.Target.Raw&&
                    await MissingKeyCommittedRaw(t,review.Target,token)&&await OtherEndpoints(token),"cluster_missing_key_locked_review");
                var current=PrepareClusterKeyCreationDraft(review.Report,review.Source.Observation,locked!,d.KeyKind);
                MissingKeyRequire(current is not null&&current.ReviewSha256==d.ReviewSha256&&ClusterMissingKeyApprovalMatches(current,approval.Operation)&&
                    await MissingKeyTransaction(db,tx,token)==witness&&await CheckMissingClusterWriterIdentity(db,tx,b,true,token),"cluster_missing_key_final_preflight");
                stage="native";sent=true;
                await using(var q=new NpgsqlCommand(current!.Command,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(token);
                stage="postcondition";
                var physical=await ObserveNewClusterKeyPhysical(db,tx,current!,b,token);
                var post=physical is null?null:await ObserveClusterPreferenceUnderWriterLock(db,tx,key,physical,token);
                MissingKeyRequire(post is not null&&CheckClusterKeyCreated(current!,locked!,post),"cluster_missing_key_postcondition");
                stage="postcondition_raw";
                MissingKeyRequire(await ReadMissingClusterRawDigest(db,tx,b.TableOid,physical,token)==review.Target.Raw,"cluster_missing_key_postcondition_raw");
                stage="postcondition_committed_raw";
                MissingKeyRequire(await MissingKeyCommittedRaw(t,review.Target,token),"cluster_missing_key_postcondition_committed_raw");
                stage="postcondition_other_endpoints";
                MissingKeyRequire(await OtherEndpoints(token),"cluster_missing_key_postcondition_other_endpoints");
                stage="postcondition_lock";
                MissingKeyRequire(await MissingKeyTransaction(db,tx,token)==witness&&await CheckMissingClusterWriterIdentity(db,tx,b,true,token),
                    "cluster_missing_key_postcondition_lock");
                token.ThrowIfCancellationRequested();
                if(rollbackForQualification)
                {
                    stage="qualification_rollback";
                    MissingKeyRequire(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"cluster_missing_key_rollback_unconfirmed");
                }
                else
                {
                    stage="commit";await completion.Commit(tx.CommitAsync);
                }
                stage="readback";
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=deadline.Token;
                if(!await OtherEndpoints(ct))return new("unknown","cluster_missing_key_other_readback");
                if(rollbackForQualification)
                    return await OriginalTarget(ct)?new("rolled_back","cluster_missing_key_rollback_verified"):new("unknown","cluster_missing_key_rollback_readback");
                var actual=await MissingKeyReadExisting(t,key,true,ct);
                return actual.Reader==review.Target.Reader&&actual.Raw==review.Target.Raw&&
                    CheckClusterKeyCreated(current!,locked!,actual.Observation)&&SameClusterKeyWitness(post!,actual.Observation)?
                    new("committed","cluster_missing_key_commit_verified"):new("unknown","cluster_missing_key_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)
                    return new("unknown","cluster_missing_key_completion_unconfirmed:"+stage);
                try
                {
                    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=deadline.Token;
                    if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("unknown","cluster_missing_key_rollback_readback:"+stage);
                    return sent?new("rolled_back","cluster_missing_key_rollback_verified:"+stage):new("rejected","cluster_missing_key_preflight:"+stage);
                }
                catch{return new("unknown","cluster_missing_key_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","cluster_missing_key_completion_unconfirmed"):new("rejected","cluster_missing_key_preflight");}
    }
}
