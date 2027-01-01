using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed native execution qualification for the parameterized compound
    // identity table. It is not a legacy/general DDL fallback. A separate
    // actual normal Web qualification is required before admission.
    internal sealed record ParameterizedCompoundRead(CatalogSnapshot Catalog,CompoundIdentityScope? Present,IdentityAbsent? Absent,string Reader,string RawDigest);
    internal sealed record ParameterizedCompoundApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record ParameterizedCompoundResult(string State,string Code);
    internal sealed class ParameterizedCompoundExecutionReview
    {
        private int consumed;
        internal ParameterizedCompoundExecutionReview(ComparisonReport report,CompoundCreateReview draft,ParameterizedCompoundRead source,ParameterizedCompoundRead target,ParameterizedCompoundRead restore,EndpointIdentity restoreEndpoint)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restore=restore;RestoreEndpoint=restoreEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_parameterized_compound_identity_native_v1",draft.Digest,SourceReader=source.Reader,TargetReader=target.Reader,
                RestoreReader=restore.Reader,SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,RestoreRaw=restore.RawDigest,restore.Absent,restoreEndpoint}));
        }
        internal ComparisonReport Report{get;}
        internal CompoundCreateReview Draft{get;}
        internal ParameterizedCompoundRead Source{get;}
        internal ParameterizedCompoundRead Target{get;}
        internal ParameterizedCompoundRead Restore{get;}
        internal EndpointIdentity RestoreEndpoint{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL parameterized identity native execution review (redacted)";
    }
    private static void RequireParameterizedCompound(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact parameterized compound identity native proof required. Recompare.");}

    // All existing local raw catalog objects retain their physical identities,
    // attributes, ownership and metadata. Exclude ONLY the independently
    // re-observed newly created table, sequence, row/array types, default and
    // check, plus their proved outgoing dependencies. No source or unrelated
    // sequence's last_value/is_called is read or modified by this ledger.
    private static async Task<string> ParameterizedCompoundRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,CompoundIdentityScope? created,CancellationToken ct)
    {
        var relations=created is null?Array.Empty<long>():new[]{created.Identity.TableOid,created.Identity.SequenceOid};
        var types=created is null?Array.Empty<long>():new[]{created.RowTypeOid,created.ArrayTypeOid};
        var constraints=created is null?Array.Empty<long>():new[]{created.CheckOid};
        var defaults=created is null?Array.Empty<long>():new[]{created.DefaultOid};
        var sequences=created is null?Array.Empty<long>():new[]{created.Identity.SequenceOid};
        int count=0;long bytes=0;var hashes=new List<string>();
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p WHERE NOT(p.seqrelid::bigint=ANY(@sequences))"))
        {
            var sql=template switch
            {
                "SELECT to_jsonb(a)::text FROM pg_attrdef a"=>"SELECT to_jsonb(a)::text FROM pg_attrdef a WHERE NOT(a.oid::bigint=ANY(@defaults))",
                _ when template.StartsWith("SELECT to_jsonb(d)::text FROM pg_depend d ",StringComparison.Ordinal)
                    =>template[..^1]+" OR (d.classid='pg_attrdef'::regclass AND d.objid::bigint=ANY(@defaults)))",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",relations);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",types);
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",constraints);
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            if(sql.Contains("@defaults",StringComparison.Ordinal))q.Parameters.AddWithValue("defaults",defaults);
            if(sql.Contains("@sequences",StringComparison.Ordinal))q.Parameters.AddWithValue("sequences",sequences);
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireParameterizedCompound(!r.IsDBNull(0)&&++count<=65536,"pg_parameterized_compound_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireParameterizedCompound(bytes<=16*1024*1024,"pg_parameterized_compound_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
    private static async Task<ParameterizedCompoundRead> ReadParameterizedCompound(NpgsqlConnectionStringBuilder b,ObjectKey table,ObjectKey? sequence,bool present,bool normalizeNew,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireParameterizedCompound(principal==b.Username,"pg_parameterized_compound_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);
        var scope=present?await ReadParameterizedCompoundIdentityScope(db,tx,table,ct):null;
        var absent=present||sequence is null?null:await ReadIdentityAbsent(db,tx,table,sequence,ct);
        RequireParameterizedCompound(present?scope is not null&&(sequence is null||scope.Identity.Sequence==sequence):absent is not null,"pg_parameterized_compound_observation");
        var raw=await ParameterizedCompoundRawDigest(db,tx,normalizeNew?scope:null,ct);await tx.CommitAsync(ct);
        return new(catalog,scope,absent,principal!,raw);
    }
    private static bool SameParameterizedCompoundRead(ParameterizedCompoundRead a,ParameterizedCompoundRead b)
        =>a.Reader==b.Reader&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.RawDigest==b.RawDigest&&a.Present==b.Present&&a.Absent==b.Absent;
    private static bool SameParameterizedCompoundShape(CompoundIdentityScope source,CompoundIdentityScope actual)
        =>source.Parameterized&&actual.Parameterized&&source.IdentityType==actual.IdentityType&&ClosedCompoundWriterVerification.SameCompoundLogicalShape(source,actual)&&
          ParameterizedCompoundIdentitySpec(source) is {} left&&ParameterizedCompoundIdentitySpec(actual) is {} right&&OrdinaryTableContract.Digest(left)==OrdinaryTableContract.Digest(right);
    private static async Task<string?> ParameterizedCompoundWriterPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,IdentityEnvironment expected,string schema,CancellationToken ct)
    {
        const string sql="""
SELECT r.rolname::text FROM pg_roles r JOIN pg_namespace n ON n.nspname=@schema AND n.oid::bigint=@namespace
WHERE r.rolname=current_user AND current_user=session_user AND r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls
AND NOT EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid)
AND n.nspowner=r.oid AND has_schema_privilege(n.oid,'CREATE') AND has_schema_privilege(n.oid,'USAGE') AND current_setting('transaction_read_only')='off'
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("schema",schema);q.Parameters.AddWithValue("namespace",expected.NamespaceOid);
        return await q.ExecuteScalarAsync(ct) as string;
    }
    private static async Task<bool> InitialParameterizedAllocator(NpgsqlConnection db,NpgsqlTransaction tx,CompoundCreateReview review,CancellationToken ct)
    {
        // Only the new destination table and sequence are sampled. Do not
        // advance or copy the source allocator, even on a failed test.
        await using(var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM ONLY "+Name(review.Draft.Table)+");",db,tx){CommandTimeout=10})
            if(await q.ExecuteScalarAsync(ct) is not true)return false;
        await using var cmd=new NpgsqlCommand("SELECT last_value,is_called FROM "+Name(review.Draft.Sequence)+";",db,tx){CommandTimeout=10};
        await using var r=await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)&&r.GetInt64(0)==review.Source.Identity.Start&&!r.GetBoolean(1)&&!await r.ReadAsync(ct);
    }
    internal static async Task<ParameterizedCompoundExecutionReview> PrepareParameterizedCompoundExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string tableId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);
        var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        RequireParameterizedCompound(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&tableId.Length<=128,"pg_parameterized_compound_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==tableId)?.Key;
        RequireParameterizedCompound(key is {Kind:ObjectKind.Table,Parent:null},"pg_parameterized_compound_selection");
        var a=await ReadParameterizedCompound(s,key!,null,true,false,ct);var sequence=a.Present!.Identity.Sequence;
        var b=await ReadParameterizedCompound(t,key!,sequence,false,false,ct);var backup=await ReadParameterizedCompound(r,key!,sequence,false,false,ct);
        var draft=BindParameterizedCompoundCreateReview(report,a.Present,b.Absent);
        RequireParameterizedCompound(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&draft is not null&&
            backup.Catalog.Fingerprint==b.Catalog.Fingerprint&&backup.Absent!.Environment.Database.Cluster!=a.Present.Environment.Database.Cluster&&
            backup.Absent.Environment.Database.Cluster!=b.Absent!.Environment.Database.Cluster&&backup.Absent.Environment.Owner==b.Absent.Environment.Owner&&
            a.Reader!=draft.Draft.Owner&&b.Reader!=draft.Draft.Owner&&backup.Reader!=draft.Draft.Owner,"pg_parameterized_compound_review_or_restore");
        return new(report,draft!,a,b,backup,re);
    }
    internal static async Task<ParameterizedCompoundResult> ExecuteParameterizedCompoundNativeAsync(ParameterizedCompoundExecutionReview review,ParameterizedCompoundApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_parameterized_compound_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
            RequireParameterizedCompound(ClusterEndpoint(s)==review.Report.SourceEndpoint&&ClusterEndpoint(t)==review.Report.TargetEndpoint&&ClusterEndpoint(r)==review.RestoreEndpoint&&
                ClusterEndpoint(w)==ClusterEndpoint(t)&&w.Username==d.Draft.Owner&&w.Username!=s.Username&&w.Username!=t.Username&&w.Username!=r.Username,"pg_parameterized_compound_writer_endpoint");
            var table=d.Draft.Table;var seq=d.Draft.Sequence;var original=d.Target;
            async Task<bool> OtherEndpoints(CancellationToken token)=>SameParameterizedCompoundRead(review.Source,await ReadParameterizedCompound(s,table,seq,true,false,token))&&
                SameParameterizedCompoundRead(review.Restore,await ReadParameterizedCompound(r,table,seq,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameParameterizedCompoundRead(review.Target,await ReadParameterizedCompound(t,table,seq,false,false,token));
            if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("rejected","pg_parameterized_compound_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                RequireParameterizedCompound(await ParameterizedCompoundWriterPrincipal(db,tx,original.Environment,table.Schema,ct)==d.Draft.Owner&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==d.TargetFingerprint&&await ReadIdentityAbsent(db,tx,table,seq,ct)==original&&
                    await ParameterizedCompoundRawDigest(db,tx,null,ct)==review.Target.RawDigest,"pg_parameterized_compound_before");
                var canonical=BindParameterizedCompoundCreateReview(review.Report,review.Source.Present,original);
                RequireParameterizedCompound(canonical is not null&&canonical.Digest==d.Digest&&canonical.Draft.Sql==d.Draft.Sql&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_parameterized_compound_final_preflight");
                var transaction=await MissingKeyTransaction(db,tx,ct);stage="native";
                sent=true;await using(var q=new NpgsqlCommand(canonical!.Draft.Sql,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";var created=await ReadParameterizedCompoundIdentityScope(db,tx,table,ct);
                RequireParameterizedCompound(created is not null&&created.Environment==original.Environment&&SameParameterizedCompoundShape(d.Source,created)&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==d.ExpectedTarget.Fingerprint&&
                    await ParameterizedCompoundRawDigest(db,tx,created,ct)==review.Target.RawDigest&&await InitialParameterizedAllocator(db,tx,d,ct)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,original.Environment,table.Schema,ct)==d.Draft.Owner&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_parameterized_compound_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireParameterizedCompound(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_parameterized_compound_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await OtherEndpoints(token))return new("unknown","pg_parameterized_compound_other_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_parameterized_compound_rollback_verified"):new("unknown","pg_parameterized_compound_rollback_readback");
                var actual=await ReadParameterizedCompound(t,table,seq,true,true,token);
                var ownerRead=await ReadParameterizedCompound(w,table,seq,true,true,token);
                if(actual.Reader!=review.Target.Reader||actual.Catalog.Fingerprint!=d.ExpectedTarget.Fingerprint||actual.RawDigest!=review.Target.RawDigest||actual.Present!=created||
                   ownerRead.Reader!=d.Draft.Owner||ownerRead.Catalog.Fingerprint!=actual.Catalog.Fingerprint||ownerRead.Present!=created||ownerRead.RawDigest!=actual.RawDigest)
                    return new("unknown","pg_parameterized_compound_commit_readback");
                await using var ownerDb=new NpgsqlConnection(w.ConnectionString);await ownerDb.OpenAsync(token);await using var ownerTx=await ownerDb.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
                await ClusterExecSetup(ownerDb,ownerTx,true,token);
                var verified=await RelatedSchemaPrincipal(ownerDb,ownerTx,false,token)==d.Draft.Owner&&
                    await ReadParameterizedCompoundIdentityScope(ownerDb,ownerTx,table,token)==created&&await InitialParameterizedAllocator(ownerDb,ownerTx,d,token);
                await ownerTx.CommitAsync(token);
                return verified?new("committed","pg_parameterized_compound_commit_verified"):new("unknown","pg_parameterized_compound_allocator_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_parameterized_compound_completion_unconfirmed:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));if(!await OtherEndpoints(deadline.Token)||!await OriginalTarget(deadline.Token))return new("unknown","pg_parameterized_compound_rollback_readback:"+stage);
                    return sent?new("rolled_back","pg_parameterized_compound_rollback_verified:"+stage):new("rejected","pg_parameterized_compound_preflight:"+stage);}
                catch{return new("unknown","pg_parameterized_compound_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_parameterized_compound_completion_unconfirmed"):new("rejected","pg_parameterized_compound_preflight");}
    }
}
