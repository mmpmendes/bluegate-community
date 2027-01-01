using System.Buffers.Binary;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Independently scoped writer: existing one-parent native table/key group
    // retained physically, new child graph only; ordinary owner, no DB CREATE.
    public static bool PopulatedRelatedSchemaReaderQualified=>false;
    public static bool PopulatedRelatedSchemaWriterQualified=>false;
    internal sealed class PopulatedRelatedSchemaExecutionReview
    {
        private int consumed;
        internal PopulatedRelatedSchemaExecutionReview(ComparisonReport report,RelatedSchemaClosedDraft draft,RelatedSchemaRead source,RelatedSchemaRead target,RelatedSchemaRead restore,EndpointIdentity restoreEndpoint,ExistingParentWitness parentRows)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restore=restore;RestoreEndpoint=restoreEndpoint;ParentRows=parentRows;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_populated_related_schema_native_v1",draft.Digest,Source=source.Reader,Target=target.Reader,Restore=restore.Reader,SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,RestoreRaw=restore.RawDigest,TargetScope=target.Scope,RestoreScope=restore.Scope,restoreEndpoint,ParentRows=parentRows}));
        }
        internal ComparisonReport Report{get;}
        internal RelatedSchemaClosedDraft Draft{get;}
        internal RelatedSchemaRead Source{get;}
        internal RelatedSchemaRead Target{get;}
        internal RelatedSchemaRead Restore{get;}
        internal EndpointIdentity RestoreEndpoint{get;}
        internal ExistingParentWitness ParentRows{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL existing parent group review (redacted)";
    }
    // Explicit owner of one existing parent and schema; not a database owner
    // escalation. The only permissible parent native change is RI trigger
    // metadata, proved independently by the complete typed related scope.
    private static async Task<string?> PopulatedRelatedPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,RelatedSchemaScope existing,string schema,CancellationToken ct)
    {
        const string sql="""
SELECT r.rolname::text FROM pg_roles r JOIN pg_namespace n ON n.nspname=@schema AND n.oid::bigint=@ns
JOIN pg_class c ON c.relnamespace=n.oid AND c.oid::bigint=@parent AND c.relname=@parentName
WHERE r.rolname=current_user AND current_user=session_user AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls
 AND NOT EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid)
 AND n.nspowner=r.oid AND c.relowner=r.oid AND has_schema_privilege(n.oid,'CREATE') AND current_setting('transaction_read_only')='off'
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=10};q.Parameters.AddWithValue("schema",schema);q.Parameters.AddWithValue("ns",existing.Environment.NamespaceOid);
        q.Parameters.AddWithValue("parent",existing.Tables.Single().Oid);q.Parameters.AddWithValue("parentName",existing.Tables.Single().Name);
        return await q.ExecuteScalarAsync(ct) as string;
    }
    private static async Task<bool> NativeParentTriggerFlag(NpgsqlConnection db,NpgsqlTransaction tx,RelatedSchemaScope scope,bool expected,CancellationToken ct)
    {
        await using var q=new NpgsqlCommand("SELECT relhastriggers FROM pg_class WHERE oid::bigint=@id;",db,tx){CommandTimeout=10};q.Parameters.AddWithValue("id",scope.Tables.Single().Oid);
        return await q.ExecuteScalarAsync(ct) is bool actual&&actual==expected;
    }
    private static bool RetainsExistingRelatedParent(RelatedSchemaScope old,RelatedSchemaScope? full)=>full is not null&&full.Environment==old.Environment&&
        old.Tables.Length==1&&old.Tables.All(t=>full.Tables.Contains(t))&&old.Columns.All(c=>full.Columns.Contains(c))&&
        old.Indexes.All(i=>full.Indexes.Contains(i))&&old.Constraints.All(c=>full.Constraints.Contains(c))&&old.TriggerOids.IsEmpty&&
        full.Columns.Count(c=>c.TableOid==old.Tables[0].Oid)==old.Columns.Length&&full.Indexes.Count(i=>i.TableOid==old.Tables[0].Oid)==old.Indexes.Length&&
        full.Constraints.Count(c=>c.TableOid==old.Tables[0].Oid)==old.Constraints.Length&&
        full.Constraints.Any(c=>c.Kind=="f"&&c.ReferenceTableOid==old.Tables[0].Oid);
    private static async Task<string> PopulatedRelatedRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,RelatedSchemaScope parent,RelatedSchemaScope? full,CancellationToken ct)
    {
        RequireRelated(parent.Tables.Length==1&&(full is null||RetainsExistingRelatedParent(parent,full)),"pg_populated_related_parent_retained");
        var parentOid=parent.Tables.Single().Oid;
        var tables=full is null?Array.Empty<long>():full.Tables.Where(t=>t.Oid!=parentOid).Select(t=>t.Oid).Concat(full.Indexes.Where(i=>i.TableOid!=parentOid).Select(i=>i.Oid)).ToArray();
        var types=full?.Tables.Where(t=>t.Oid!=parentOid).SelectMany(t=>new[]{t.RowType,t.ArrayType}).ToArray()??Array.Empty<long>();
        var constraints=full?.Constraints.Where(c=>c.TableOid!=parentOid).Select(c=>c.Oid).ToArray()??Array.Empty<long>();
        var triggers=full?.TriggerOids.ToArray()??Array.Empty<long>();
        var hashes=new List<string>();int count=0;long bytes=0;
        foreach(var template in RelatedSchemaRawQueries)
        {
            // Existing namespace and parent class/type/index IDs are NEVER
            // excluded. Normalize exactly the independently checked flag, not
            // any other parent catalog fields. All native RI rows and edges of
            // the newly created FK are separately verified by ObserveRelatedSchema.
            var sql=template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c ",StringComparison.Ordinal)?
                template.Replace("to_jsonb(c)::text","(CASE WHEN c.oid::bigint=@parent THEN jsonb_set(to_jsonb(c),'{relhastriggers}','false'::jsonb) ELSE to_jsonb(c) END)::text",StringComparison.Ordinal):template;
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=12};
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@parent",StringComparison.Ordinal))q.Parameters.AddWithValue("parent",parentOid);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",tables);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",types);
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",constraints);
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",triggers);
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct)){RequireRelated(!r.IsDBNull(0)&&++count<=65536,"pg_populated_related_raw_scope");var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);RequireRelated(bytes<=16*1024*1024,"pg_populated_related_raw_scope");rows.Add(ModelJson.Hash(value));}
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
    private static async Task<RelatedSchemaRead> ReadPopulatedRelated(NpgsqlConnectionStringBuilder b,string schema,CancellationToken ct,RelatedSchemaScope? old=null)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireRelated(principal==b.Username,"pg_populated_related_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ObserveRelatedSchema(db,tx,schema,ct,existingParent:old is null);
        RequireRelated(scope is not null&&(old is null||RetainsExistingRelatedParent(old,scope))&&await NativeParentTriggerFlag(db,tx,old??scope!,old is not null,ct),"pg_populated_related_observation");
        var raw=await PopulatedRelatedRawDigest(db,tx,old??scope!,old is null?null:scope,ct);await tx.CommitAsync(ct);
        return new(catalog,scope,null,principal!,raw);
    }
    // Stream all original parent rows in native unique-key order; no row
    // content leaves the transaction, the bound aggregate is length framed.
    // Fixed resource cap is explicit; larger tables require another recorte.
    internal sealed record ExistingParentWitness(int Count,string Digest);
    private static async Task<ExistingParentWitness> ExistingParentRows(NpgsqlConnection db,NpgsqlTransaction tx,RelatedSchemaScope parent,string schema,CancellationToken ct)
    {
        var table=parent.Tables.Single();var key=parent.Constraints.OrderBy(c=>c.Kind,StringComparer.Ordinal).ThenBy(c=>c.Name,StringComparer.Ordinal).First();
        var tk=new ObjectKey(ObjectKind.Table,schema,table.Name);
        await using var q=new NpgsqlCommand("SELECT row_to_json(x)::text FROM ONLY "+Name(tk)+" AS x ORDER BY "+Q(key.Column)+";",db,tx){CommandTimeout=60};
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var length=new byte[4];int rows=0;long bytes=0;
        await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))
        {var value=Encoding.UTF8.GetBytes(r.GetString(0));bytes+=value.Length;RequireRelated(++rows<=1000000&&bytes<=128L*1024*1024,"pg_populated_related_parent_rows_bound");BinaryPrimitives.WriteInt32BigEndian(length,value.Length);hash.AppendData(length);hash.AppendData(value);}
        return new(rows,Convert.ToHexString(hash.GetHashAndReset()));
    }
    // Owner reads only the existing parent, inside a read-only transaction. Bind
    // the same physical/catalog snapshot as the independent metadata reader.
    private static async Task<ExistingParentWitness> ReadParentOwnerWitness(NpgsqlConnectionStringBuilder owner,RelatedSchemaRead expected,string schema,CancellationToken ct)
    {
        var parent=expected.Scope!;
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        RequireRelated(await RelatedSchemaPrincipal(db,tx,false,ct)==parent.Environment.Owner&&owner.Username==parent.Environment.Owner&&
            (await CatalogInTransaction(db,tx,ct)).Fingerprint==expected.Catalog.Fingerprint&&
            SameRelatedScope(parent,await ObserveRelatedSchema(db,tx,schema,ct,existingParent:true))&&
            await NativeParentTriggerFlag(db,tx,parent,false,ct)&&await PopulatedRelatedRawDigest(db,tx,parent,null,ct)==expected.RawDigest,
            "pg_populated_related_owner_witness_scope");
        var witness=await ExistingParentRows(db,tx,parent,schema,ct);await tx.CommitAsync(ct);return witness;
    }
    internal static bool SameParentWitness(ExistingParentWitness? a,ExistingParentWitness? b)=>
        a is {Count:>=0 and <=1000000,Digest.Length:64}&&b is {Count:>=0 and <=1000000,Digest.Length:64}&&
        a.Digest.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F')&&a==b;
    // Owner names can coincide only because the restore has a separately
    // observed physical cluster identity; source and target metadata readers
    // remain distinct from the ordinary owner.
    internal static bool PopulatedOwnerBoundary(string? owner,string? sourceReader,string? targetReader,string? destinationOwner,string? restoreOwner,
        string? sourceCluster,string? targetCluster,string? restoreCluster)=>
        !string.IsNullOrWhiteSpace(owner)&&!string.IsNullOrWhiteSpace(sourceReader)&&!string.IsNullOrWhiteSpace(targetReader)&&
        !string.IsNullOrWhiteSpace(sourceCluster)&&!string.IsNullOrWhiteSpace(targetCluster)&&!string.IsNullOrWhiteSpace(restoreCluster)&&
        destinationOwner==owner&&restoreOwner==owner&&destinationOwner!=sourceReader&&destinationOwner!=targetReader&&
        restoreCluster!=sourceCluster&&restoreCluster!=targetCluster;
    internal static async Task<PopulatedRelatedSchemaExecutionReview> PreparePopulatedRelatedSchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        Endpoint targetOwnerRead,ComparisonReport report,string schemaId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        RequireRelated(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&schemaId.Length<=128,"pg_populated_related_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==schemaId)?.Key;RequireRelated(key is {Kind:ObjectKind.Schema,Parent:null}&&key.Schema==key.Name,"pg_populated_related_selection");
        var a=await ReadRelatedSchema(s,key!.Name,true,false,ct);var b=await ReadPopulatedRelated(t,key.Name,ct);var backup=await ReadPopulatedRelated(r,key.Name,ct);
        var draft=BindExistingRelatedSchemaClosedDraft(report,key,a.Scope,b.Scope,se,te);
        RequireRelated(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&draft is not null&&backup.Catalog.Fingerprint==b.Catalog.Fingerprint&&
            RelatedShape(b.Scope!)==RelatedShape(backup.Scope!)&&
            (b.Scope!.Environment.Database.Cluster!=backup.Scope!.Environment.Database.Cluster||b.Scope.Environment.Database.Oid!=backup.Scope.Environment.Database.Oid)&&
            (a.Scope!.Environment.Database.Cluster!=backup.Scope.Environment.Database.Cluster||a.Scope.Environment.Database.Oid!=backup.Scope.Environment.Database.Oid),"pg_populated_related_review_or_restore");
        // Restore owner also performs the read-only metadata observation; the
        // target owner is supplied only for this review and is never retained.
        var ow=ClusterConnection(targetOwnerRead);
        RequireRelated(ClusterEndpoint(ow)==te&&PopulatedOwnerBoundary(draft!.Owner,s.Username,t.Username,ow.Username,r.Username,
            a.Scope!.Environment.Database.Cluster,b.Scope!.Environment.Database.Cluster,backup.Scope!.Environment.Database.Cluster),
            "pg_populated_related_owner_witness_endpoint");
        var targetRows=await ReadParentOwnerWitness(ow,b,key.Name,ct);
        var restoredRows=await ReadParentOwnerWitness(r,backup,key.Name,ct);
        RequireRelated(SameParentWitness(targetRows,restoredRows),"pg_populated_related_restored_rows");
        return new(report,draft!,a,b,backup,re,targetRows);
    }
    internal static async Task<RelatedSchemaResult> ExecutePopulatedRelatedSchemaNativeAsync(PopulatedRelatedSchemaExecutionReview review,RelatedSchemaApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;var parent=review.Target.Scope!;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)return new("rejected","pg_populated_related_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
            RequireRelated(ClusterEndpoint(s)==review.Report.SourceEndpoint&&ClusterEndpoint(t)==review.Report.TargetEndpoint&&ClusterEndpoint(r)==review.RestoreEndpoint&&
                ClusterEndpoint(w)==ClusterEndpoint(t)&&PopulatedOwnerBoundary(d.Owner,s.Username,t.Username,w.Username,r.Username,
                    review.Source.Scope!.Environment.Database.Cluster,parent.Environment.Database.Cluster,review.Restore.Scope!.Environment.Database.Cluster),
                "pg_populated_related_writer_endpoint");
            var schema=d.Schema.Name;var parentKey=new ObjectKey(ObjectKind.Table,schema,parent.Tables.Single().Name);
            async Task<bool> OtherEndpoints(CancellationToken token)=>SameRelatedRead(review.Source,await ReadRelatedSchema(s,schema,true,false,token))&&SameRelatedRead(review.Restore,await ReadPopulatedRelated(r,schema,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameRelatedRead(review.Target,await ReadPopulatedRelated(t,schema,token));
            if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("rejected","pg_populated_related_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";ExistingParentWitness? rowHash=null;
            async Task<bool> OwnerRows(CancellationToken token)
            {
                if(rowHash is null)return true;
                await using var read=new NpgsqlConnection(w.ConnectionString);await read.OpenAsync(token);await using var rt=await read.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await ClusterExecSetup(read,rt,true,token);
                var same=await RelatedSchemaPrincipal(read,rt,false,token)==w.Username&&await ExistingParentRows(read,rt,parent,schema,token)==rowHash;await rt.CommitAsync(token);return same;
            }
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                // The native parent lock excludes concurrent writes and DDL
                // before the first writer row/catalog snapshot.
                await using(var l=new NpgsqlCommand("LOCK TABLE ONLY "+Name(parentKey)+" IN SHARE ROW EXCLUSIVE MODE;",db,tx){CommandTimeout=20})await l.ExecuteNonQueryAsync(ct);
                RequireRelated(await PopulatedRelatedPrincipal(db,tx,parent,schema,ct)==d.Owner&&(await CatalogInTransaction(db,tx,ct)).Fingerprint==d.TargetFingerprint&&
                    SameRelatedScope(parent,await ObserveRelatedSchema(db,tx,schema,ct,existingParent:true))&&await NativeParentTriggerFlag(db,tx,parent,false,ct)&&
                    await PopulatedRelatedRawDigest(db,tx,parent,null,ct)==review.Target.RawDigest,"pg_populated_related_writer_before");
                rowHash=await ExistingParentRows(db,tx,parent,schema,ct);
                RequireRelated(SameParentWitness(rowHash,review.ParentRows)&&
                    SameParentWitness(await ReadParentOwnerWitness(r,review.Restore,schema,ct),review.ParentRows),"pg_populated_related_restored_rows");
                var canonical=BindExistingRelatedSchemaClosedDraft(review.Report,d.Schema,review.Source.Scope,parent,ClusterEndpoint(s),ClusterEndpoint(t));
                RequireRelated(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands)&&
                    !canonical.Commands.Any(q=>q.StartsWith("CREATE SCHEMA ",StringComparison.Ordinal))&&await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_populated_related_final_preflight");
                var transaction=await MissingKeyTransaction(db,tx,ct);stage="native";
                foreach(var command in canonical!.Commands){sent=true;await using var q=new NpgsqlCommand(command,db,tx){CommandTimeout=30};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition";var created=await ObserveRelatedSchema(db,tx,schema,ct);
                RequireRelated(RetainsExistingRelatedParent(parent,created)&&RelatedShape(review.Source.Scope!)==RelatedShape(created!)&&
                    await NativeParentTriggerFlag(db,tx,parent,true,ct)&&(await CatalogInTransaction(db,tx,ct)).Fingerprint==d.ExpectedTarget.Fingerprint&&
                    await PopulatedRelatedRawDigest(db,tx,parent,created,ct)==review.Target.RawDigest&&await ExistingParentRows(db,tx,parent,schema,ct)==rowHash&&
                    await PopulatedRelatedPrincipal(db,tx,parent,schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_populated_related_postcondition");
                foreach(var table in d.Tables.Where(k=>k!=parentKey))
                {await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM "+Name(table)+");",db,tx){CommandTimeout=10};RequireRelated(await q.ExecuteScalarAsync(ct) is true,"pg_populated_related_child_empty");}
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireRelated(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_populated_related_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await OtherEndpoints(token)||!await OwnerRows(token))return new("unknown","pg_populated_related_other_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_populated_related_rollback_verified"):new("unknown","pg_populated_related_rollback_readback");
                var actual=await ReadPopulatedRelated(t,schema,token,parent);
                return actual.Reader==review.Target.Reader&&actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&actual.RawDigest==review.Target.RawDigest&&SameRelatedScope(created,actual.Scope)?
                    new("committed","pg_populated_related_commit_verified"):new("unknown","pg_populated_related_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_populated_related_completion_unconfirmed:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));if(!await OtherEndpoints(deadline.Token)||!await OriginalTarget(deadline.Token)||!await OwnerRows(deadline.Token))return new("unknown","pg_populated_related_rollback_readback:"+stage);
                    return sent?new("rolled_back","pg_populated_related_rollback_verified:"+stage):new("rejected","pg_populated_related_preflight:"+stage);}
                catch{return new("unknown","pg_populated_related_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_populated_related_completion_unconfirmed"):new("rejected","pg_populated_related_preflight");}
    }
}
