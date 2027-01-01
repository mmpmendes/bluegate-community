using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Independent qualified writer candidate. No public admission, arbitrary SQL,
    // or caller-provided native observations. Namespace creation is protected by
    // PostgreSQL's atomic uniqueness; exclusive maintenance remains prescribed.
    internal sealed record ComposedSchemaRead(CatalogSnapshot Catalog,ComposedSchemaScope? Scope,
        SingleTableSchemaAbsence? Absence,string Reader,string RawDigest);
    internal sealed record ComposedSchemaApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record ComposedSchemaResult(string State,string Code);
    internal sealed class ComposedSchemaExecutionReview
    {
        private int consumed;
        internal ComposedSchemaExecutionReview(ComparisonReport report,ComposedSchemaClosedDraft draft,
            ComposedSchemaRead source,ComposedSchemaRead target,ComposedSchemaRead restore,EndpointIdentity restoreEndpoint)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restore=restore;RestoreEndpoint=restoreEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_composed_schema_native_v1",draft.Digest,source.Reader,TargetReader=target.Reader,
                RestoreReader=restore.Reader,SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,RestoreRaw=restore.RawDigest,
                RestoredEndpoint=restoreEndpoint,restore.Absence}));
        }
        internal ComparisonReport Report{get;}
        internal ComposedSchemaClosedDraft Draft{get;}
        internal ComposedSchemaRead Source{get;}
        internal ComposedSchemaRead Target{get;}
        internal ComposedSchemaRead Restore{get;}
        internal EndpointIdentity RestoreEndpoint{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL composed schema execution review (redacted)";
    }
    private static void RequireComposed(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Native composed schema proof failed. Recompare.");}

    private static async Task<string?> ComposedSchemaPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,bool writer,CancellationToken ct)
    {
        const string sql="""
SELECT r.rolname::text FROM pg_catalog.pg_roles r WHERE r.rolname=current_user AND current_user=session_user AND r.rolcanlogin
AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members m WHERE m.member=r.oid)
AND current_setting('transaction_read_only')=CASE WHEN @writer THEN 'off' ELSE 'on' END
AND (NOT @writer OR has_database_privilege(current_database(),'CREATE'))
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=10};q.Parameters.AddWithValue("writer",writer);
        return await q.ExecuteScalarAsync(ct) as string;
    }
    private static bool SameComposedScope(ComposedSchemaScope? a,ComposedSchemaScope? b)=>a is not null&&b is not null&&
        a.Environment==b.Environment&&a.Heaps.SequenceEqual(b.Heaps);
    private static bool SameComposedRead(ComposedSchemaRead a,ComposedSchemaRead b)=>a.Reader==b.Reader&&a.RawDigest==b.RawDigest&&
        a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.Absence==b.Absence&&
        (a.Scope is null&&b.Scope is null||SameComposedScope(a.Scope,b.Scope));
    private static bool MatchComposedCreated(ComposedSchemaScope source,ComposedSchemaScope? created,SingleTableSchemaAbsence target)=>created is not null&&
        created.Environment.Owner==source.Environment.Owner&&created.Environment.Database.Cluster==target.SystemId&&
        created.Environment.Database.Oid==target.DatabaseOid&&created.Environment.Database.Name==target.Database&&
        created.Heaps.Length==source.Heaps.Length&&created.Heaps.Zip(source.Heaps).All(x=>
            x.First.Witness.Host==target.Host&&x.First.Witness.Port==target.Port&&x.First.Witness.Database==target.Database&&
            x.First.Witness.Schema==target.Schema&&x.First.Witness.Table==x.Second.Witness.Table&&
            x.First.Witness.Column==x.Second.Witness.Column&&x.First.NotNull==x.Second.NotNull);

    // Raw local metadata protects unrelated namespace and object identities,
    // principals and ACLs. Only independently observed new exact class/type/
    // namespace ids and their outgoing dependency edges may be normalized.
    private static readonly string[] ComposedSchemaRawQueries=
    [
        "SELECT to_jsonb(n)::text FROM pg_namespace n WHERE n.nspname !~ '^pg_temp_' AND n.nspname !~ '^pg_toast_temp_' AND n.oid::bigint<>@namespace",
        "SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND NOT(c.oid::bigint=ANY(@tables))",
        "SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND NOT(a.attrelid::bigint=ANY(@tables))",
        "SELECT to_jsonb(t)::text FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND NOT(t.oid::bigint=ANY(@types))",
        "SELECT to_jsonb(c)::text FROM pg_constraint c",
        "SELECT to_jsonb(i)::text FROM pg_index i",
        "SELECT to_jsonb(a)::text FROM pg_attrdef a",
        "SELECT to_jsonb(i)::text FROM pg_inherits i",
        "SELECT to_jsonb(t)::text FROM pg_trigger t",
        "SELECT to_jsonb(p)::text FROM pg_policy p",
        "SELECT to_jsonb(p)::text FROM pg_publication p",
        "SELECT to_jsonb(e)::text FROM pg_event_trigger e",
        "SELECT (to_jsonb(r)-'rolpassword')::text FROM pg_roles r",
        "SELECT to_jsonb(m)::text FROM pg_auth_members m",
        "SELECT to_jsonb(a)::text FROM pg_default_acl a",
        "SELECT to_jsonb(d)::text FROM pg_depend d WHERE NOT((d.classid='pg_class'::regclass AND d.objid::bigint=ANY(@tables)) OR (d.classid='pg_type'::regclass AND d.objid::bigint=ANY(@types)))",
        "SELECT to_jsonb(s)::text FROM pg_shdepend s WHERE (s.dbid=0 OR s.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())) AND NOT(s.dbid<>0 AND s.deptype='o' AND s.objsubid=0 AND ((s.classid='pg_namespace'::regclass AND s.objid::bigint=@namespace) OR (s.classid='pg_class'::regclass AND s.objid::bigint=ANY(@tables)) OR (s.classid='pg_type'::regclass AND s.objid::bigint=ANY(@types))))",
        "SELECT to_jsonb(d)::text FROM pg_description d WHERE d.objoid>=16384",
        "SELECT to_jsonb(s)::text FROM pg_seclabel s",
        "SELECT (to_jsonb(d)-ARRAY['datfrozenxid','datminmxid'])::text FROM pg_database d WHERE d.datname=current_database()"
    ];
    private static async Task<string> ComposedSchemaRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,ComposedSchemaScope? exclude,CancellationToken ct)
    {
        var tables=exclude?.Heaps.Select(h=>h.Witness.TableOid).ToArray()??Array.Empty<long>();
        var types=exclude?.Heaps.SelectMany(h=>new[]{h.Witness.RowTypeOid,h.Witness.ArrayTypeOid}).ToArray()??Array.Empty<long>();
        var hashes=new List<string>();int count=0;long bytes=0;
        foreach(var sql in ComposedSchemaRawQueries)
        {
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=12};
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",exclude?.Environment.NamespaceOid??0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",tables);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",types);
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireComposed(!r.IsDBNull(0)&&++count<=65536,"pg_composed_schema_raw_scope");var value=r.GetString(0);
                bytes+=Encoding.UTF8.GetByteCount(value);RequireComposed(bytes<=16*1024*1024,"pg_composed_schema_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
    private static async Task<ComposedSchemaRead> ReadComposedSchema(NpgsqlConnectionStringBuilder b,string schema,bool present,
        bool normalizeNew,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await ComposedSchemaPrincipal(db,tx,false,ct);RequireComposed(principal==b.Username,"pg_composed_schema_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);
        var scope=present?await ObserveComposedSchema(db,tx,schema,ct):null;
        var absent=present?null:await ObserveSingleTableSchemaAbsence(db,tx,schema,ct);
        RequireComposed(present?scope is not null:absent is not null,"pg_composed_schema_observation");
        var raw=await ComposedSchemaRawDigest(db,tx,normalizeNew?scope:null,ct);await tx.CommitAsync(ct);
        return new(catalog,scope,absent,principal!,raw);
    }
    private static bool DifferentComposedDatabases(SingleTableSchemaAbsence a,SingleTableSchemaAbsence b)=>a.SystemId!=b.SystemId||a.DatabaseOid!=b.DatabaseOid;
    internal static async Task<ComposedSchemaExecutionReview> PrepareComposedSchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string schemaId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);
        var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        RequireComposed(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&schemaId.Length<=128,"pg_composed_schema_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==schemaId)?.Key;
        RequireComposed(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Schema==key.Name,"pg_composed_schema_selection");
        var a=await ReadComposedSchema(s,key!.Name,true,false,ct);var b=await ReadComposedSchema(t,key.Name,false,false,ct);var backup=await ReadComposedSchema(r,key.Name,false,false,ct);
        var draft=BindComposedSchemaClosedDraft(report,a.Scope,b.Absence);
        RequireComposed(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            draft is not null&&backup.Catalog.Fingerprint==b.Catalog.Fingerprint&&DifferentComposedDatabases(b.Absence!,backup.Absence!)&&
            (a.Scope!.Environment.Database.Cluster!=backup.Absence!.SystemId||a.Scope.Environment.Database.Oid!=backup.Absence.DatabaseOid),"pg_composed_schema_review_or_restore");
        return new(report,draft!,a,b,backup,re);
    }
    private static async Task<bool> EmptyComposedSchema(NpgsqlConnection db,NpgsqlTransaction tx,ComposedSchemaClosedDraft draft,CancellationToken ct)
    {
        foreach(var table in draft.Tables)
        {await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM "+Name(table)+");",db,tx){CommandTimeout=10};if(await q.ExecuteScalarAsync(ct) is not true)return false;}
        return true;
    }
    internal static async Task<ComposedSchemaResult> ExecuteComposedSchemaNativeAsync(ComposedSchemaExecutionReview review,ComposedSchemaApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_composed_schema_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
            RequireComposed(ClusterEndpoint(s)==review.Report.SourceEndpoint&&ClusterEndpoint(t)==review.Report.TargetEndpoint&&
                ClusterEndpoint(r)==review.RestoreEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&w.Username==d.Owner&&
                w.Username!=s.Username&&w.Username!=t.Username&&w.Username!=r.Username,"pg_composed_schema_writer_endpoint");
            var schema=d.Schema.Name;var original=review.Target.Absence!;
            async Task<bool> OtherEndpoints(CancellationToken token)=>SameComposedRead(review.Source,await ReadComposedSchema(s,schema,true,false,token))&&
                SameComposedRead(review.Restore,await ReadComposedSchema(r,schema,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameComposedRead(review.Target,await ReadComposedSchema(t,schema,false,false,token));
            if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("rejected","pg_composed_schema_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                var writerBefore=await CatalogInTransaction(db,tx,ct);
                RequireComposed(await ComposedSchemaPrincipal(db,tx,true,ct)==d.Owner&&writerBefore.Fingerprint==d.TargetFingerprint&&
                    await ObserveSingleTableSchemaAbsence(db,tx,schema,ct)==original&&await ComposedSchemaRawDigest(db,tx,null,ct)==review.Target.RawDigest,
                    "pg_composed_schema_writer_before");
                var canonical=BindComposedSchemaClosedDraft(review.Report,review.Source.Scope,original);
                RequireComposed(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands)&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_composed_schema_final_preflight");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var command in canonical!.Commands)
                {sent=true;await using var q=new NpgsqlCommand(command,db,tx){CommandTimeout=30};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition";
                var created=await ObserveComposedSchema(db,tx,schema,ct);
                RequireComposed(MatchComposedCreated(review.Source.Scope!,created,original)&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==d.ExpectedTarget.Fingerprint&&
                    await ComposedSchemaRawDigest(db,tx,created,ct)==review.Target.RawDigest&&await EmptyComposedSchema(db,tx,d,ct)&&
                    await ComposedSchemaPrincipal(db,tx,true,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_composed_schema_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireComposed(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_composed_schema_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await OtherEndpoints(token))return new("unknown","pg_composed_schema_other_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_composed_schema_rollback_verified"):new("unknown","pg_composed_schema_rollback_readback");
                var actual=await ReadComposedSchema(t,schema,true,true,token);
                return actual.Reader==review.Target.Reader&&actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&
                    actual.RawDigest==review.Target.RawDigest&&SameComposedScope(created,actual.Scope)?
                    new("committed","pg_composed_schema_commit_verified"):new("unknown","pg_composed_schema_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_composed_schema_completion_unconfirmed:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));if(!await OtherEndpoints(deadline.Token)||!await OriginalTarget(deadline.Token))return new("unknown","pg_composed_schema_rollback_readback:"+stage);
                    return sent?new("rolled_back","pg_composed_schema_rollback_verified:"+stage):new("rejected","pg_composed_schema_preflight:"+stage);}
                catch{return new("unknown","pg_composed_schema_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_composed_schema_completion_unconfirmed"):new("rejected","pg_composed_schema_preflight");}
    }
}
