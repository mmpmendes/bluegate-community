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
    internal sealed record RelatedSchemaRead(CatalogSnapshot Catalog,RelatedSchemaScope? Scope,
        SingleTableSchemaAbsence? Absence,string Reader,string RawDigest);
    internal sealed record RelatedSchemaApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record RelatedSchemaResult(string State,string Code);
    internal sealed class RelatedSchemaExecutionReview
    {
        private int consumed;
        internal RelatedSchemaExecutionReview(ComparisonReport report,RelatedSchemaClosedDraft draft,
            RelatedSchemaRead source,RelatedSchemaRead target,RelatedSchemaRead restore,EndpointIdentity restoreEndpoint)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restore=restore;RestoreEndpoint=restoreEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_related_schema_native_v1",draft.Digest,source.Reader,TargetReader=target.Reader,
                RestoreReader=restore.Reader,SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,RestoreRaw=restore.RawDigest,
                RestoredEndpoint=restoreEndpoint,restore.Absence}));
        }
        internal ComparisonReport Report{get;}
        internal RelatedSchemaClosedDraft Draft{get;}
        internal RelatedSchemaRead Source{get;}
        internal RelatedSchemaRead Target{get;}
        internal RelatedSchemaRead Restore{get;}
        internal EndpointIdentity RestoreEndpoint{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL composed schema execution review (redacted)";
    }
    private static void RequireRelated(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Native composed schema proof failed. Recompare.");}

    private static async Task<string?> RelatedSchemaPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,bool writer,CancellationToken ct)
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
    private static bool SameRelatedScope(RelatedSchemaScope? a,RelatedSchemaScope? b)=>a is not null&&b is not null&&
        ModelJson.Hash(ModelJson.Serialize(a))==ModelJson.Hash(ModelJson.Serialize(b));
    private static bool SameRelatedRead(RelatedSchemaRead a,RelatedSchemaRead b)=>a.Reader==b.Reader&&a.RawDigest==b.RawDigest&&
        a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.Absence==b.Absence&&(a.Scope is null&&b.Scope is null||SameRelatedScope(a.Scope,b.Scope));
    private static string RelatedShape(RelatedSchemaScope scope)
    {
        var tables=scope.Tables.ToDictionary(t=>t.Oid,t=>t.Name);
        var keys=scope.Constraints.ToDictionary(k=>k.Oid,k=>k.Name);
        var indexes=scope.Indexes.ToDictionary(i=>i.Oid,i=>i.Name);
        return ModelJson.Hash(ModelJson.Serialize(new{
            scope.Environment.Owner,Tables=scope.Tables.Select(t=>t.Name).Order(StringComparer.Ordinal),
            Columns=scope.Columns.Select(c=>new{Table=tables[c.TableOid],c.Position,c.Name,c.NotNull}).OrderBy(c=>c.Table,StringComparer.Ordinal).ThenBy(c=>c.Position),
            Indexes=scope.Indexes.Select(i=>new{Table=tables[i.TableOid],i.Name,i.Column,i.Unique,i.Primary,Owner=i.OwnerConstraintOid==0?null:keys[i.OwnerConstraintOid],i.NativeSql}).OrderBy(i=>i.Name,StringComparer.Ordinal),
            Keys=scope.Constraints.Select(k=>new{Table=tables[k.TableOid],k.Name,k.Kind,k.Column,Index=indexes[k.BackingIndexOid],ReferenceTable=k.ReferenceTableOid==0?null:tables[k.ReferenceTableOid],k.ReferenceColumn,k.NativeSql}).OrderBy(k=>k.Table,StringComparer.Ordinal).ThenBy(k=>k.Name,StringComparer.Ordinal),Triggers=scope.TriggerOids.Length}));
    }
    private static bool MatchRelatedCreated(RelatedSchemaScope source,RelatedSchemaScope? created,SingleTableSchemaAbsence target)=>created is not null&&
        created.Environment.Database.Cluster==target.SystemId&&created.Environment.Database.Oid==target.DatabaseOid&&created.Environment.Database.Name==target.Database&&RelatedShape(source)==RelatedShape(created);

    // Raw local metadata protects unrelated namespace and object identities,
    // principals and ACLs. Only independently observed new exact class/type/
    // namespace ids and their outgoing dependency edges may be normalized.
    private static readonly string[] RelatedSchemaRawQueries=
    [
        "SELECT to_jsonb(n)::text FROM pg_namespace n WHERE n.nspname !~ '^pg_temp_' AND n.nspname !~ '^pg_toast_temp_' AND n.oid::bigint<>@namespace",
        "SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND NOT(c.oid::bigint=ANY(@tables))",
        "SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND NOT(a.attrelid::bigint=ANY(@tables))",
        "SELECT to_jsonb(t)::text FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND NOT(t.oid::bigint=ANY(@types))",
        "SELECT to_jsonb(c)::text FROM pg_constraint c WHERE NOT(c.oid::bigint=ANY(@constraints))",
        "SELECT to_jsonb(i)::text FROM pg_index i WHERE NOT(i.indexrelid::bigint=ANY(@tables))",
        "SELECT to_jsonb(a)::text FROM pg_attrdef a",
        "SELECT to_jsonb(i)::text FROM pg_inherits i",
        "SELECT to_jsonb(t)::text FROM pg_trigger t WHERE NOT(t.oid::bigint=ANY(@triggers))",
        "SELECT to_jsonb(p)::text FROM pg_policy p",
        "SELECT to_jsonb(p)::text FROM pg_publication p",
        "SELECT to_jsonb(e)::text FROM pg_event_trigger e",
        "SELECT (to_jsonb(r)-'rolpassword')::text FROM pg_roles r",
        "SELECT to_jsonb(m)::text FROM pg_auth_members m",
        "SELECT to_jsonb(a)::text FROM pg_default_acl a",
        "SELECT to_jsonb(d)::text FROM pg_depend d WHERE NOT((d.classid='pg_class'::regclass AND d.objid::bigint=ANY(@tables)) OR (d.classid='pg_type'::regclass AND d.objid::bigint=ANY(@types)) OR (d.classid='pg_constraint'::regclass AND d.objid::bigint=ANY(@constraints)) OR (d.classid='pg_trigger'::regclass AND d.objid::bigint=ANY(@triggers)))",
        "SELECT to_jsonb(s)::text FROM pg_shdepend s WHERE (s.dbid=0 OR s.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())) AND NOT(s.dbid<>0 AND s.deptype='o' AND s.objsubid=0 AND ((s.classid='pg_namespace'::regclass AND s.objid::bigint=@namespace) OR (s.classid='pg_class'::regclass AND s.objid::bigint=ANY(@tables)) OR (s.classid='pg_type'::regclass AND s.objid::bigint=ANY(@types))))",
        "SELECT to_jsonb(d)::text FROM pg_description d WHERE d.objoid>=16384",
        "SELECT to_jsonb(s)::text FROM pg_seclabel s",
        "SELECT (to_jsonb(d)-ARRAY['datfrozenxid','datminmxid'])::text FROM pg_database d WHERE d.datname=current_database()"
    ];
    private static async Task<string> RelatedSchemaRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,RelatedSchemaScope? exclude,CancellationToken ct)
    {
        var tables=exclude is null?Array.Empty<long>():exclude.Tables.Select(t=>t.Oid).Concat(exclude.Indexes.Select(i=>i.Oid)).ToArray();
        var types=exclude?.Tables.SelectMany(t=>new[]{t.RowType,t.ArrayType}).ToArray()??Array.Empty<long>();
        var constraints=exclude?.Constraints.Select(c=>c.Oid).ToArray()??Array.Empty<long>();var triggers=exclude?.TriggerOids.ToArray()??Array.Empty<long>();
        var hashes=new List<string>();int count=0;long bytes=0;
        foreach(var sql in RelatedSchemaRawQueries)
        {
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=12};
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",exclude?.Environment.NamespaceOid??0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",tables);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",types);
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",constraints);
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",triggers);
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireRelated(!r.IsDBNull(0)&&++count<=65536,"pg_related_schema_raw_scope");var value=r.GetString(0);
                bytes+=Encoding.UTF8.GetByteCount(value);RequireRelated(bytes<=16*1024*1024,"pg_related_schema_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
    private static async Task<RelatedSchemaRead> ReadRelatedSchema(NpgsqlConnectionStringBuilder b,string schema,bool present,
        bool normalizeNew,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireRelated(principal==b.Username,"pg_related_schema_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);
        var scope=present?await ObserveRelatedSchema(db,tx,schema,ct):null;
        var absent=present?null:await ObserveSingleTableSchemaAbsence(db,tx,schema,ct);
        RequireRelated(present?scope is not null:absent is not null,"pg_related_schema_observation");
        var raw=await RelatedSchemaRawDigest(db,tx,normalizeNew?scope:null,ct);await tx.CommitAsync(ct);
        return new(catalog,scope,absent,principal!,raw);
    }
    private static bool DifferentRelatedDatabases(SingleTableSchemaAbsence a,SingleTableSchemaAbsence b)=>a.SystemId!=b.SystemId||a.DatabaseOid!=b.DatabaseOid;
    internal static async Task<RelatedSchemaExecutionReview> PrepareRelatedSchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string schemaId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);
        var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        RequireRelated(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&schemaId.Length<=128,"pg_related_schema_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==schemaId)?.Key;
        RequireRelated(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Schema==key.Name,"pg_related_schema_selection");
        var a=await ReadRelatedSchema(s,key!.Name,true,false,ct);var b=await ReadRelatedSchema(t,key.Name,false,false,ct);var backup=await ReadRelatedSchema(r,key.Name,false,false,ct);
        var draft=BindRelatedSchemaClosedDraft(report,key,a.Scope,b.Absence,se);
        RequireRelated(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            draft is not null&&backup.Catalog.Fingerprint==b.Catalog.Fingerprint&&DifferentRelatedDatabases(b.Absence!,backup.Absence!)&&
            (a.Scope!.Environment.Database.Cluster!=backup.Absence!.SystemId||a.Scope.Environment.Database.Oid!=backup.Absence.DatabaseOid),"pg_related_schema_review_or_restore");
        return new(report,draft!,a,b,backup,re);
    }
    private static async Task<bool> EmptyRelatedSchema(NpgsqlConnection db,NpgsqlTransaction tx,RelatedSchemaClosedDraft draft,CancellationToken ct)
    {
        foreach(var table in draft.Tables)
        {await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM "+Name(table)+");",db,tx){CommandTimeout=10};if(await q.ExecuteScalarAsync(ct) is not true)return false;}
        return true;
    }
    internal static async Task<RelatedSchemaResult> ExecuteRelatedSchemaNativeAsync(RelatedSchemaExecutionReview review,RelatedSchemaApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_related_schema_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
            RequireRelated(ClusterEndpoint(s)==review.Report.SourceEndpoint&&ClusterEndpoint(t)==review.Report.TargetEndpoint&&
                ClusterEndpoint(r)==review.RestoreEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&w.Username==d.Owner&&
                w.Username!=s.Username&&w.Username!=t.Username&&w.Username!=r.Username,"pg_related_schema_writer_endpoint");
            var schema=d.Schema.Name;var original=review.Target.Absence!;
            async Task<bool> OtherEndpoints(CancellationToken token)=>SameRelatedRead(review.Source,await ReadRelatedSchema(s,schema,true,false,token))&&
                SameRelatedRead(review.Restore,await ReadRelatedSchema(r,schema,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameRelatedRead(review.Target,await ReadRelatedSchema(t,schema,false,false,token));
            if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("rejected","pg_related_schema_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                var writerBefore=await CatalogInTransaction(db,tx,ct);
                RequireRelated(await RelatedSchemaPrincipal(db,tx,true,ct)==d.Owner&&writerBefore.Fingerprint==d.TargetFingerprint&&
                    await ObserveSingleTableSchemaAbsence(db,tx,schema,ct)==original&&await RelatedSchemaRawDigest(db,tx,null,ct)==review.Target.RawDigest,
                    "pg_related_schema_writer_before");
                var canonical=BindRelatedSchemaClosedDraft(review.Report,d.Schema,review.Source.Scope,original,ClusterEndpoint(s));
                RequireRelated(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands)&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_related_schema_final_preflight");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var command in canonical!.Commands)
                {sent=true;await using var q=new NpgsqlCommand(command,db,tx){CommandTimeout=30};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition";
                var created=await ObserveRelatedSchema(db,tx,schema,ct);
                RequireRelated(MatchRelatedCreated(review.Source.Scope!,created,original)&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==d.ExpectedTarget.Fingerprint&&
                    await RelatedSchemaRawDigest(db,tx,created,ct)==review.Target.RawDigest&&await EmptyRelatedSchema(db,tx,d,ct)&&
                    await RelatedSchemaPrincipal(db,tx,true,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_related_schema_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireRelated(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_related_schema_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await OtherEndpoints(token))return new("unknown","pg_related_schema_other_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_related_schema_rollback_verified"):new("unknown","pg_related_schema_rollback_readback");
                var actual=await ReadRelatedSchema(t,schema,true,true,token);
                return actual.Reader==review.Target.Reader&&actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&
                    actual.RawDigest==review.Target.RawDigest&&SameRelatedScope(created,actual.Scope)?
                    new("committed","pg_related_schema_commit_verified"):new("unknown","pg_related_schema_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_related_schema_completion_unconfirmed:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));if(!await OtherEndpoints(deadline.Token)||!await OriginalTarget(deadline.Token))return new("unknown","pg_related_schema_rollback_readback:"+stage);
                    return sent?new("rolled_back","pg_related_schema_rollback_verified:"+stage):new("rejected","pg_related_schema_preflight:"+stage);}
                catch{return new("unknown","pg_related_schema_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_related_schema_completion_unconfirmed"):new("rejected","pg_related_schema_preflight");}
    }
}
