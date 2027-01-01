using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed qualification entry point: typed native SQL only. No generic
    // route, client-supplied SQL, admission switch or public Apply activation.
    internal sealed record ScalarWidenRead(CatalogSnapshot Catalog,ScalarWidenScope Native,string Principal,string RawDigest,NativeScalarRowWitness? Rows);
    internal sealed record ScalarWidenApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool RewriteConfirmed=false);
    internal sealed record ScalarWidenResult(string State,string Code);
    internal sealed class ScalarWidenExecutionReview
    {
        private int consumed;
        internal ScalarWidenExecutionReview(ComparisonReport report,SelectionRequest selection,ScalarWidenDraft draft,ScalarWidenRead source,ScalarWidenRead target,ScalarWidenRead owner)
        {
            Report=report;Selection=selection;Draft=draft;Source=source;Target=target;Owner=owner;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_scalar_widen_native_v1",draft.Digest,SourceReader=source.Principal,TargetReader=target.Principal,Owner=owner.Principal,
                SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,OwnerRaw=owner.RawDigest,owner.Rows}));
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal ScalarWidenDraft Draft{get;}
        internal ScalarWidenRead Source{get;}
        internal ScalarWidenRead Target{get;}
        internal ScalarWidenRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL scalar widening execution review (redacted)";
    }
    private static void RequireScalarWiden(bool ok,string code)
    {if(!ok)throw new PlanBlockedException(code,"Exact native scalar widening proof required. Recompare.");}

    // Exact raw ledger except the selected type attributes and native rewrite
    // relation fields. All other attributes/objects retain their physical and
    // raw identity. The typed observer separately proves the normalized fields.
    private static async Task<string> ScalarWidenRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,ScalarWidenScope native,ObjectKey selected,bool rewrite,CancellationToken ct)
    {
        var count=0;long bytes=0;var hashes=new List<string>();var ordinal=native.Columns.Single(c=>c.Column==selected).Position;
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p"))
        {
            var sql=template switch
            {
                _ when rewrite&&template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace",StringComparison.Ordinal)
                    =>template.Replace("to_jsonb(c)::text","(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-ARRAY['relfilenode','relpages','reltuples','relallvisible','relfrozenxid','relminmxid','relallfrozen'] ELSE to_jsonb(c) END)::text",StringComparison.Ordinal),
                _ when template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)
                    =>template.Replace("to_jsonb(a)::text","(CASE WHEN a.attrelid::bigint=@selected AND a.attnum=@ordinal THEN to_jsonb(a)-ARRAY['atttypid','atttypmod','attlen','attbyval','attalign','attoptions'] ELSE to_jsonb(a) END)::text",StringComparison.Ordinal),
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",(long)native.RelationOid);
            if(sql.Contains("@ordinal",StringComparison.Ordinal))q.Parameters.AddWithValue("ordinal",ordinal);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",Array.Empty<long>());
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireScalarWiden(!r.IsDBNull(0)&&++count<=65536,"pg_scalar_widen_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireScalarWiden(bytes<=16*1024*1024,"pg_scalar_widen_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }

    private static async Task<ScalarWidenRead> ReadScalarWidenEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,ObjectKey column,bool rewrite,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireScalarWiden(principal==b.Username,"pg_scalar_widen_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var native=await ReadScalarWidenScope(db,tx,table,ct);
        RequireScalarWiden(native is not null&&native.Endpoint==ClusterEndpoint(b),"pg_scalar_widen_native_observation");
        RequireScalarWiden(native!.Columns.Any(c=>c.Column==column)&&(!ownerRows||principal==native.Environment.Owner),"pg_scalar_widen_owner_reader");
        var raw=await ScalarWidenRawDigest(db,tx,native,column,rewrite,ct);
        var values=ownerRows?await ReadScalarWidenRows(db,tx,native,ct):null;
        RequireScalarWiden(!ownerRows||values is not null,"pg_scalar_widen_row_witness");
        await tx.CommitAsync(ct);return new(catalog,native!,principal!,raw,values);
    }
    private static bool SameScalarWidenRead(ScalarWidenRead a,ScalarWidenRead b)=>
        a.Principal==b.Principal&&a.RawDigest==b.RawDigest&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameScalarWidenScope(a.Native,b.Native)&&a.Rows==b.Rows;
    private static bool SameScalarWidenMetadata(ScalarWidenRead a,ScalarWidenRead b)=>
        a.RawDigest==b.RawDigest&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameScalarWidenScope(a.Native,b.Native);

    internal static async Task<ScalarWidenExecutionReview> PrepareScalarWidenExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireScalarWiden(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length==1,"pg_scalar_widen_endpoint");
        var column=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireScalarWiden(column is {Kind:ObjectKind.Column,Parent:not null},"pg_scalar_widen_selection");
        var table=new ObjectKey(ObjectKind.Table,column!.Schema,column.Parent!);
        // Determine rewrite only from two native observations; then capture the
        // correctly normalized raw witness afresh and require stable metadata.
        var firstSource=await ReadScalarWidenEndpoint(s,table,column,false,false,ct);
        var firstTarget=await ReadScalarWidenEndpoint(t,table,column,false,false,ct);
        var rule=PostgreSqlNativeWidening.Describe(firstSource.Native.Columns.Single(c=>c.Column==column),firstTarget.Native.Columns.Single(c=>c.Column==column));
        RequireScalarWiden(rule is not null,"pg_scalar_widen_rule");
        var rewrite=rule!.Physical==PostgreSqlNativeWidening.PhysicalExpectation.IntegerRewriteRequired;
        var a=await ReadScalarWidenEndpoint(s,table,column,false,false,ct);var b=await ReadScalarWidenEndpoint(t,table,column,rewrite,false,ct);
        RequireScalarWiden(SameScalarWidenScope(firstSource.Native,a.Native)&&SameScalarWidenScope(firstTarget.Native,b.Native)&&
            firstSource.Catalog.Fingerprint==a.Catalog.Fingerprint&&firstTarget.Catalog.Fingerprint==b.Catalog.Fingerprint,"pg_scalar_widen_stale_review");
        var ownerRead=await ReadScalarWidenEndpoint(w,table,column,rewrite,true,ct);
        RequireScalarWiden(SameScalarWidenMetadata(b,ownerRead)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Environment.Owner&&b.Principal!=b.Native.Environment.Owner&&ownerRead.Principal==b.Native.Environment.Owner,"pg_scalar_widen_review_metadata");
        var draft=BindScalarWidenDraft(report,selection,a.Native,b.Native,ownerRead.Rows!);
        RequireScalarWiden(draft is not null,"pg_scalar_widen_review_scope");
        return new(report,selection,draft!,a,b,ownerRead);
    }

    internal static async Task<ScalarWidenResult> ExecuteScalarWidenNativeAsync(ScalarWidenExecutionReview review,ScalarWidenApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||d.ExpectedRewrite&&!approval.RewriteConfirmed)
            return new("rejected","pg_scalar_widen_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            RequireScalarWiden(ClusterEndpoint(s)==d.Source.Endpoint&&ClusterEndpoint(t)==d.Target.Endpoint&&ClusterEndpoint(w)==d.Target.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_scalar_widen_writer_endpoint");
            var table=d.Table;var column=d.Column;var rewrite=d.ExpectedRewrite;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameScalarWidenRead(review.Source,await ReadScalarWidenEndpoint(s,table,column,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameScalarWidenRead(review.Target,await ReadScalarWidenEndpoint(t,table,column,rewrite,false,token))&&
                (!includeRows||SameScalarWidenRead(review.Owner,await ReadScalarWidenEndpoint(w,table,column,rewrite,true,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_scalar_widen_stale_review");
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
                RequireScalarWiden(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner,"pg_scalar_widen_owner");
                var writerCatalog=await CatalogInTransaction(db,tx,ct);var before=await ReadScalarWidenScope(db,tx,table,ct);
                var rows=before is null?null:await ReadScalarWidenRows(db,tx,before,ct);
                RequireScalarWiden(before is not null&&rows is not null&&d.MatchesBefore(review.Source.Catalog,writerCatalog,d.Source,before,rows)&&
                    await ScalarWidenRawDigest(db,tx,before,column,rewrite,ct)==review.Target.RawDigest&&await SourceUnchanged(ct)&&await OriginalTarget(ct,false),"pg_scalar_widen_locked_before");
                var canonical=BindScalarWidenDraft(review.Report,review.Selection,d.Source,before!,rows!);
                RequireScalarWiden(canonical is not null&&canonical.Digest==d.Digest&&canonical.Sql==d.Sql,"pg_scalar_widen_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                sent=true;await using(var q=new NpgsqlCommand(canonical!.Sql,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadScalarWidenScope(db,tx,table,ct);
                var finalRows=after is null?null:await ReadScalarWidenRows(db,tx,after,ct);
                RequireScalarWiden(after is not null&&finalRows is not null&&d.MatchesAfter(review.Source.Catalog,targetCatalog,d.Source,after,finalRows)&&
                    await ScalarWidenRawDigest(db,tx,after,column,rewrite,ct)==review.Target.RawDigest&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_scalar_widen_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireScalarWiden(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_scalar_widen_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_scalar_widen_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_scalar_widen_rollback_verified"):new("unknown","pg_scalar_widen_rollback_readback");
                var actual=await ReadScalarWidenEndpoint(t,table,column,rewrite,false,token);var ownerRead=await ReadScalarWidenEndpoint(w,table,column,rewrite,true,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==d.Owner&&SameScalarWidenMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&actual.RawDigest==review.Target.RawDigest&&SameScalarWidenScope(actual.Native,after!)&&ownerRead.Rows==finalRows
                    ?new("committed","pg_scalar_widen_commit_verified"):new("unknown","pg_scalar_widen_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_scalar_widen_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_scalar_widen_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_scalar_widen_rollback_verified:"+stage):new("unknown","pg_scalar_widen_rollback_readback:"+stage);}
                catch{return new("unknown","pg_scalar_widen_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_scalar_widen_completion_unconfirmed"):new("rejected","pg_scalar_widen_preflight");}
    }
}
