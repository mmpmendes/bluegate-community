using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Existing ordinary empty namespace is a distinct proof. Its native
    // namespace OID and owner/ACL are retained; CREATE SCHEMA is never sent.
    public static bool ExistingComposedSchemaReaderQualified=>false;
    public static bool ExistingComposedSchemaWriterQualified=>false;
    internal sealed record ExistingComposedSchemaState(CatalogSnapshot Catalog,IdentityEnvironment Namespace,string Reader,string RawDigest);
    internal sealed record ExistingComposedSchemaApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record ExistingComposedSchemaResult(string State,string Code);
    internal sealed class ExistingComposedSchemaExecutionReview
    {
        private int consumed;
        internal ExistingComposedSchemaExecutionReview(ComparisonReport report,ComposedSchemaClosedDraft draft,ComposedSchemaRead source,
            ExistingComposedSchemaState target,ExistingComposedSchemaState restore,EndpointIdentity restoreEndpoint)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restore=restore;RestoreEndpoint=restoreEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_existing_composed_schema_native_v1",draft.Digest,source.Reader,TargetReader=target.Reader,RestoreReader=restore.Reader,
                SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,RestoreRaw=restore.RawDigest,OriginalNamespace=target.Namespace,Restored=restore.Namespace,RestoreEndpoint}));
        }
        internal ComparisonReport Report{get;}
        internal ComposedSchemaClosedDraft Draft{get;}
        internal ComposedSchemaRead Source{get;}
        internal ExistingComposedSchemaState Target{get;}
        internal ExistingComposedSchemaState Restore{get;}
        internal EndpointIdentity RestoreEndpoint{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"Existing PostgreSQL ordinary namespace execution review (redacted)";
    }
    private static bool SameExistingComposedSchemaState(ExistingComposedSchemaState a,ExistingComposedSchemaState b)=>a.Namespace==b.Namespace&&
        a.Reader==b.Reader&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.RawDigest==b.RawDigest;
    private static async Task<string?> ExistingComposedSchemaWriterPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,IdentityEnvironment expected,string schema,CancellationToken ct)
    {
        // Existing namespace owner can create tables without CREATE DATABASE or
        // CREATE ON DATABASE; demand only the legitimate native schema right.
        const string sql="""
SELECT r.rolname::text FROM pg_roles r JOIN pg_namespace n ON n.nspname=@schema AND n.oid::bigint=@namespace
WHERE r.rolname=current_user AND current_user=session_user AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls
AND NOT EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid)
AND n.nspowner=r.oid AND has_schema_privilege(n.oid,'CREATE') AND current_setting('transaction_read_only')='off'
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=10};q.Parameters.AddWithValue("schema",schema);q.Parameters.AddWithValue("namespace",expected.NamespaceOid);
        return await q.ExecuteScalarAsync(ct) as string;
    }
    // The actual existing namespace & ACL stay in the raw digest. Only exact
    // newly created table/type IDs and their proven outgoing edges are removed.
    private static async Task<string> ExistingComposedSchemaRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,ComposedSchemaScope? exclude,CancellationToken ct)
    {
        var tables=exclude?.Heaps.Select(h=>h.Witness.TableOid).ToArray()??Array.Empty<long>();
        var types=exclude?.Heaps.SelectMany(h=>new[]{h.Witness.RowTypeOid,h.Witness.ArrayTypeOid}).ToArray()??Array.Empty<long>();
        var hashes=new List<string>();int count=0;long bytes=0;
        foreach(var sql in ComposedSchemaRawQueries)
        {
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=12};
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",tables);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",types);
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {RequireComposed(!r.IsDBNull(0)&&++count<=65536,"pg_existing_composed_schema_raw_scope");var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);RequireComposed(bytes<=16*1024*1024,"pg_existing_composed_schema_raw_scope");rows.Add(ModelJson.Hash(value));}
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
    private static async Task<ExistingComposedSchemaState> ReadExistingEmptyComposedSchema(NpgsqlConnectionStringBuilder b,string schema,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await ComposedSchemaPrincipal(db,tx,false,ct);RequireComposed(principal==b.Username,"pg_existing_composed_schema_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var ns=await ReadIdentityEnvironment(db,tx,schema,ct);
        var key=new ObjectKey(ObjectKind.Schema,schema,schema);
        RequireComposed(ns is not null&&catalog.CoverageLimits.Count(e=>e==EmptySchemaEvidence(key.Id))==1,"pg_existing_composed_schema_empty");
        var raw=await ExistingComposedSchemaRawDigest(db,tx,null,ct);await tx.CommitAsync(ct);return new(catalog,ns!,principal!,raw);
    }
    private static bool MatchExistingComposedCreated(ComposedSchemaScope source,ComposedSchemaScope? actual,IdentityEnvironment original)=>actual is not null&&actual.Environment==original&&
        actual.Heaps.Length==source.Heaps.Length&&actual.Heaps.Zip(source.Heaps).All(x=>x.First.Witness.Schema==x.Second.Witness.Schema&&x.First.Witness.Table==x.Second.Witness.Table&&x.First.Witness.Column==x.Second.Witness.Column&&x.First.NotNull==x.Second.NotNull);
    internal static async Task<ExistingComposedSchemaExecutionReview> PrepareExistingComposedSchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string schemaId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);
        var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        RequireComposed(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&schemaId.Length<=128,"pg_existing_composed_schema_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==schemaId)?.Key;RequireComposed(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Schema==key.Name,"pg_existing_composed_schema_selection");
        var a=await ReadComposedSchema(s,key!.Name,true,false,ct);var b=await ReadExistingEmptyComposedSchema(t,key.Name,ct);var backup=await ReadExistingEmptyComposedSchema(r,key.Name,ct);
        var draft=BindExistingEmptyComposedSchemaDraft(report,a.Scope,b.Namespace,te);
        RequireComposed(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&draft is not null&&backup.Catalog.Fingerprint==b.Catalog.Fingerprint&&
            (b.Namespace.Database.Cluster!=backup.Namespace.Database.Cluster||b.Namespace.Database.Oid!=backup.Namespace.Database.Oid)&&
            (a.Scope!.Environment.Database.Cluster!=backup.Namespace.Database.Cluster||a.Scope.Environment.Database.Oid!=backup.Namespace.Database.Oid),"pg_existing_composed_schema_review_or_restore");
        return new(report,draft!,a,b,backup,re);
    }
    internal static async Task<ExistingComposedSchemaResult> ExecuteExistingComposedSchemaNativeAsync(ExistingComposedSchemaExecutionReview review,ExistingComposedSchemaApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)return new("rejected","pg_existing_composed_schema_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
            RequireComposed(ClusterEndpoint(s)==review.Report.SourceEndpoint&&ClusterEndpoint(t)==review.Report.TargetEndpoint&&ClusterEndpoint(r)==review.RestoreEndpoint&&
                ClusterEndpoint(w)==ClusterEndpoint(t)&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username&&w.Username!=r.Username,"pg_existing_composed_schema_writer_endpoint");
            var schema=d.Schema.Name;var original=review.Target.Namespace;
            async Task<bool> OtherEndpoints(CancellationToken token)=>SameComposedRead(review.Source,await ReadComposedSchema(s,schema,true,false,token))&&SameExistingComposedSchemaState(review.Restore,await ReadExistingEmptyComposedSchema(r,schema,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameExistingComposedSchemaState(review.Target,await ReadExistingEmptyComposedSchema(t,schema,token));
            if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("rejected","pg_existing_composed_schema_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                RequireComposed(await ExistingComposedSchemaWriterPrincipal(db,tx,original,schema,ct)==d.Owner&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==d.TargetFingerprint&&await ReadIdentityEnvironment(db,tx,schema,ct)==original&&
                    await ExistingComposedSchemaRawDigest(db,tx,null,ct)==review.Target.RawDigest,"pg_existing_composed_schema_writer_before");
                var canonical=BindExistingEmptyComposedSchemaDraft(review.Report,review.Source.Scope,original,ClusterEndpoint(t));
                RequireComposed(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands)&&canonical.Commands.All(q=>q.StartsWith("CREATE TABLE ",StringComparison.Ordinal))&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_existing_composed_schema_final_preflight");
                var transaction=await MissingKeyTransaction(db,tx,ct);stage="native";
                foreach(var command in canonical!.Commands){sent=true;await using var q=new NpgsqlCommand(command,db,tx){CommandTimeout=30};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition";var created=await ObserveComposedSchema(db,tx,schema,ct);
                RequireComposed(MatchExistingComposedCreated(review.Source.Scope!,created,original)&&(await CatalogInTransaction(db,tx,ct)).Fingerprint==d.ExpectedTarget.Fingerprint&&
                    await ExistingComposedSchemaRawDigest(db,tx,created,ct)==review.Target.RawDigest&&await EmptyComposedSchema(db,tx,d,ct)&&
                    await ExistingComposedSchemaWriterPrincipal(db,tx,original,schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_existing_composed_schema_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireComposed(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_existing_composed_schema_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await OtherEndpoints(token))return new("unknown","pg_existing_composed_schema_other_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_existing_composed_schema_rollback_verified"):new("unknown","pg_existing_composed_schema_rollback_readback");
                await using var read=new NpgsqlConnection(t.ConnectionString);await read.OpenAsync(token);await using var rt=await read.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await ClusterExecSetup(read,rt,true,token);
                var principal=await ComposedSchemaPrincipal(read,rt,false,token);var actual=await ObserveComposedSchema(read,rt,schema,token);var catalog=await CatalogInTransaction(read,rt,token);
                var raw=await ExistingComposedSchemaRawDigest(read,rt,actual,token);await rt.CommitAsync(token);
                return principal==review.Target.Reader&&catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&raw==review.Target.RawDigest&&SameComposedScope(created,actual)?new("committed","pg_existing_composed_schema_commit_verified"):new("unknown","pg_existing_composed_schema_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_existing_composed_schema_completion_unconfirmed:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));if(!await OtherEndpoints(deadline.Token)||!await OriginalTarget(deadline.Token))return new("unknown","pg_existing_composed_schema_rollback_readback:"+stage);
                    return sent?new("rolled_back","pg_existing_composed_schema_rollback_verified:"+stage):new("rejected","pg_existing_composed_schema_preflight:"+stage);}
                catch{return new("unknown","pg_existing_composed_schema_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_existing_composed_schema_completion_unconfirmed"):new("rejected","pg_existing_composed_schema_preflight");}
    }
}
