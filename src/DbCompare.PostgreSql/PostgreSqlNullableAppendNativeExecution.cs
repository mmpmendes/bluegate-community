using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed qualification entry point: typed native SQL only. No generic
    // route, client-supplied SQL, admission switch or public Apply activation.
    internal sealed record NullableAppendRead(CatalogSnapshot Catalog,NullableAppendNative Native,string Principal,string RawDigest,NullableAppendRows? Rows);
    internal sealed record NullableAppendApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record NullableAppendResult(string State,string Code);
    internal sealed class NullableAppendExecutionReview
    {
        private int consumed;
        internal NullableAppendExecutionReview(ComparisonReport report,SelectionRequest selection,NullableAppendDraft draft,NullableAppendRead source,NullableAppendRead target,NullableAppendRead owner)
        {
            Report=report;Selection=selection;Draft=draft;Source=source;Target=target;Owner=owner;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_nullable_append_native_v1",draft.Digest,SourceReader=source.Principal,TargetReader=target.Principal,Owner=owner.Principal,
                SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,OwnerRaw=owner.RawDigest,owner.Rows}));
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal NullableAppendDraft Draft{get;}
        internal NullableAppendRead Source{get;}
        internal NullableAppendRead Target{get;}
        internal NullableAppendRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL nullable append execution review (redacted)";
    }
    private static void RequireNullableAppend(bool ok,string code)
    {if(!ok)throw new PlanBlockedException(code,"Exact native nullable append proof required. Recompare.");}

    // Retain all independently observed attributes of every *old* column,
    // physical class/type/sequence IDs and raw ACL/dependency/constraint
    // metadata. The only normalization is selected relation relnatts and
    // independently proved new attributes above originalColumnCount.
    private static async Task<string> NullableAppendRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,NullableAppendNative native,int originalColumnCount,CancellationToken ct)
    {
        var count=0;long bytes=0;var hashes=new List<string>();
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p"))
        {
            var sql=template switch
            {
                _ when template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace",StringComparison.Ordinal)
                    =>template.Replace("to_jsonb(c)::text","(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-'relnatts' ELSE to_jsonb(c) END)::text",StringComparison.Ordinal),
                _ when template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)
                    =>template+" AND NOT(a.attrelid::bigint=@selected AND a.attnum>@original)",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",native.RelationOid);
            if(sql.Contains("@original",StringComparison.Ordinal))q.Parameters.AddWithValue("original",originalColumnCount);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",Array.Empty<long>());
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireNullableAppend(!r.IsDBNull(0)&&++count<=65536,"pg_nullable_append_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireNullableAppend(bytes<=16*1024*1024,"pg_nullable_append_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }

    private static async Task<NullableAppendRead> ReadNullableAppendEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,int? original,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireNullableAppend(principal==b.Username,"pg_nullable_append_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var native=await ReadNullableAppendNative(db,tx,table,ct);
        RequireNullableAppend(native is not null&&native.Endpoint==ClusterEndpoint(b),"pg_nullable_append_native_observation");
        var columns=original??native!.Columns.Length;
        RequireNullableAppend(columns>=1&&columns<=native!.Columns.Length&&native.Columns.Length-columns<=8&&(!ownerRows||principal==native.Environment.Owner),"pg_nullable_append_owner_reader");
        var raw=await NullableAppendRawDigest(db,tx,native!,columns,ct);
        var values=ownerRows?await ReadNullableAppendRows(db,tx,native!,columns,ct):null;
        RequireNullableAppend(!ownerRows||values is not null,"pg_nullable_append_row_witness");
        await tx.CommitAsync(ct);return new(catalog,native!,principal!,raw,values);
    }
    private static bool SameNullableAppendRead(NullableAppendRead a,NullableAppendRead b)=>
        a.Principal==b.Principal&&a.RawDigest==b.RawDigest&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameNullableAppendNative(a.Native,b.Native)&&a.Rows==b.Rows;
    private static bool SameNullableAppendMetadata(NullableAppendRead a,NullableAppendRead b)=>
        a.RawDigest==b.RawDigest&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameNullableAppendNative(a.Native,b.Native);

    internal static async Task<NullableAppendExecutionReview> PrepareNullableAppendExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireNullableAppend(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=1 and <=8,"pg_nullable_append_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireNullableAppend(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_nullable_append_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var a=await ReadNullableAppendEndpoint(s,table,null,false,ct);var b=await ReadNullableAppendEndpoint(t,table,null,false,ct);
        var ownerRead=await ReadNullableAppendEndpoint(w,table,b.Native.Columns.Length,true,ct);
        RequireNullableAppend(SameNullableAppendMetadata(b,ownerRead)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Environment.Owner&&b.Principal!=b.Native.Environment.Owner&&ownerRead.Principal==b.Native.Environment.Owner,"pg_nullable_append_review_metadata");
        var draft=BindNullableAppendDraft(report,selection,a.Native,b.Native,ownerRead.Rows!);
        RequireNullableAppend(draft is not null,"pg_nullable_append_review_scope");
        return new(report,selection,draft!,a,b,ownerRead);
    }

    internal static async Task<NullableAppendResult> ExecuteNullableAppendNativeAsync(NullableAppendExecutionReview review,NullableAppendApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_nullable_append_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            RequireNullableAppend(ClusterEndpoint(s)==d.SourceEndpoint&&ClusterEndpoint(t)==d.TargetEndpoint&&ClusterEndpoint(w)==d.TargetEndpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_nullable_append_writer_endpoint");
            var table=d.Table;var original=d.Target.Columns.Length;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameNullableAppendRead(review.Source,await ReadNullableAppendEndpoint(s,table,null,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameNullableAppendRead(review.Target,await ReadNullableAppendEndpoint(t,table,original,false,token))&&
                (!includeRows||SameNullableAppendRead(review.Owner,await ReadNullableAppendEndpoint(w,table,original,true,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_nullable_append_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                // Lock before taking the first writer snapshot. A new metadata
                // reader AFTER the lock catches same-name replacement during wait.
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireNullableAppend(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner,"pg_nullable_append_owner");
                var writerCatalog=await CatalogInTransaction(db,tx,ct);var before=await ReadNullableAppendNative(db,tx,table,ct);
                var rows=before is null?null:await ReadNullableAppendRows(db,tx,before,original,ct);
                RequireNullableAppend(before is not null&&rows is not null&&d.MatchesBefore(review.Source.Catalog,writerCatalog,d.Source,before,rows)&&
                    await NullableAppendRawDigest(db,tx,before,original,ct)==review.Target.RawDigest&&await SourceUnchanged(ct)&&await OriginalTarget(ct,false),"pg_nullable_append_locked_before");
                var canonical=BindNullableAppendDraft(review.Report,review.Selection,d.Source,before!,rows!);
                RequireNullableAppend(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands),"pg_nullable_append_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var sql in canonical!.Commands)
                {
                    sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);
                }
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadNullableAppendNative(db,tx,table,ct);
                var finalRows=after is null?null:await ReadNullableAppendRows(db,tx,after,original,ct);
                RequireNullableAppend(after is not null&&finalRows is not null&&d.MatchesAfter(review.Source.Catalog,targetCatalog,d.Source,after,finalRows)&&
                    await NullableAppendRawDigest(db,tx,after,original,ct)==review.Target.RawDigest&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_nullable_append_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireNullableAppend(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_nullable_append_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_nullable_append_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_nullable_append_rollback_verified"):new("unknown","pg_nullable_append_rollback_readback");
                var actual=await ReadNullableAppendEndpoint(t,table,original,false,token);var ownerRead=await ReadNullableAppendEndpoint(w,table,original,true,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==d.Owner&&SameNullableAppendMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&actual.RawDigest==review.Target.RawDigest&&SameNullableAppendNative(actual.Native,after!)&&ownerRead.Rows==finalRows
                    ?new("committed","pg_nullable_append_commit_verified"):new("unknown","pg_nullable_append_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_nullable_append_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_nullable_append_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_nullable_append_rollback_verified:"+stage):new("unknown","pg_nullable_append_rollback_readback:"+stage);}
                catch{return new("unknown","pg_nullable_append_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_nullable_append_completion_unconfirmed"):new("rejected","pg_nullable_append_preflight");}
    }
}
