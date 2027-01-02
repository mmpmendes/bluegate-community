using System.Data;
using DbCompare.Core;
using Npgsql;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record BroadDefaultLockedReader(ReadOnlyCatalogJournal Journal,string FullRawDigest,string Digest);
    internal sealed record BroadDefaultRead(CatalogSnapshot Catalog,BroadDefaultNativeTable Native,string Principal,E.Rows? Rows,BroadDefaultLockedReader? Locked=null);
    internal sealed record BroadDefaultApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool ExistingRowsConfirmed);
    internal sealed record BroadDefaultResult(string State,string Code);
    internal sealed class BroadDefaultExecutionReview
    {
        private int consumed;
        internal BroadDefaultExecutionReview(BroadDefaultDraft draft,BroadDefaultRead source,BroadDefaultRead target,BroadDefaultRead owner,E.Operation operation)
        {
            Draft=draft;Source=source;Target=target;Owner=owner;Operation=operation;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_broad_default_native_review_v1",draft.Digest,Source=source.Principal,Target=target.Principal,Owner=owner.Principal,
                SourceMetadata=source.Native.Effect.MetadataSha256,TargetMetadata=target.Native.Effect.MetadataSha256,TargetJournal=target.Locked?.Digest,Rows=owner.Rows!.NativeEvidenceSha256,operation}));
        }
        internal BroadDefaultDraft Draft{get;}
        internal BroadDefaultRead Source{get;}
        internal BroadDefaultRead Target{get;}
        internal BroadDefaultRead Owner{get;}
        internal E.Operation Operation{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL broad DEFAULT native execution review (redacted)";
    }
    private static async Task<BroadDefaultRead> ReadBroadDefaultEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,int? original,bool withRows,
        bool toastTransition,bool normalizeNew,int? futureOrdinal,CancellationToken ct,bool captureJournal=false)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireBroadDefault(principal==b.Username,"pg_broad_default_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);
        var native=await ReadBroadDefaultTable(db,tx,table,catalog,original,toastTransition,normalizeNew,futureOrdinal,ct);
        RequireBroadDefault(native is not null&&native.Scope.Endpoint==ClusterEndpoint(b)&&(!withRows||principal==native.Scope.Environment.Owner),"pg_broad_default_observation");
        var rows=withRows?await ReadBroadDefaultRows(db,tx,native!,ct):null;
        RequireBroadDefault(!withRows||rows is not null,"pg_broad_default_rows");
        BroadDefaultLockedReader? locked=null;
        if(captureJournal)
        {
            var journal=await CaptureReadOnlyCatalogJournal(db,tx,ct);
            RequireBroadDefault(journal is not null&&journal.Fingerprint==catalog.Fingerprint&&journal.Endpoint==native!.Scope.Endpoint&&
                journal.Physical==native.Scope.Environment.Database&&NativeScalarContract.IsDigest(journal.Digest),"pg_broad_default_target_journal");
            // No selected future/append normalization in the independent
            // pre-dispatch witness: exact old pg_attrdef and raw attributes.
            var raw=await BroadDefaultRawDigest(db,tx,native!.Scope,native.Scope.Columns.Length,false,false,native.Defaults,null,ct);
            locked=new(journal!,raw,BroadDefaultLockedDigest(journal!,native.Scope,raw));
        }
        await tx.CommitAsync(ct);return new(catalog,native!,principal!,rows,locked);
    }
    private static string BroadDefaultLockedDigest(ReadOnlyCatalogJournal journal,BroadAppendScope scope,string raw)=>ModelJson.Hash(ModelJson.Serialize(new{
        Policy="pg_broad_default_locked_reader_v1",journal.Digest,Scope=scope,FullRaw=raw}));
    internal static async Task<bool> MatchesLockedBroadDefaultTarget(NpgsqlConnectionStringBuilder target,BroadDefaultRead expected,CancellationToken ct)
    {
        var locked=expected.Locked;var scope=expected.Native.Scope;
        if(locked is null||expected.Principal!=target.Username||expected.Principal==scope.Environment.Owner||
            scope.Endpoint!=ClusterEndpoint(target)||locked.Journal.Endpoint!=scope.Endpoint||locked.Journal.Physical!=scope.Environment.Database||
            locked.Journal.Fingerprint!=expected.Catalog.Fingerprint||!NativeScalarContract.IsDigest(locked.FullRawDigest)||
            locked.Digest!=BroadDefaultLockedDigest(locked.Journal,scope,locked.FullRawDigest))return false;
        await using var db=new NpgsqlConnection(target.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        if(await RelatedSchemaPrincipal(db,tx,false,ct)!=expected.Principal||!await locked.Journal.Matches(db,tx,ct))return false;
        // Observe only native heap/type/send/attribute/TOAST catalogs and
        // replay the complete raw unnormalized ledger; never deparse or
        // acquire ACCESS SHARE on the selected table while writer holds X.
        var actual=await ObserveBroadDefaultTableScope(db,tx,scope.Table,ct);
        if(actual is null||!SameBroadAppendScope(scope,actual))return false;
        // Separate MVCC witness for the one selected future-only
        // attribute and existing attrdef, without deparsing under X lock.
        var selected=expected.Native.Defaults.Where(x=>x.TupleRevision is not null).ToArray();
        if(selected.Length>1)return false;
        if(selected is [var column])
        {
            await using var q=new NpgsqlCommand("""
SELECT a.xmin::text,a.ctid::text,d.xmin::text,d.ctid::text,d.oid::bigint
FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
WHERE a.attrelid=@relation::oid AND a.attnum=@ordinal AND a.attname=@name
""",db,tx){CommandTimeout=10};
            q.Parameters.AddWithValue("relation",actual.RelationOid);q.Parameters.AddWithValue("ordinal",column.Ordinal);q.Parameters.AddWithValue("name",column.Key.Name);
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct)||PostgreSqlCatalogTupleRevision.Parse(r.GetString(0),r.GetString(1))!=column.TupleRevision||
                PostgreSqlCatalogTupleRevision.Parse(r.GetString(2),r.GetString(3))!=column.DefaultRevision||
                r.GetInt64(4)!=column.Current?.Native.Oid||await r.ReadAsync(ct))return false;
        }
        var raw=await BroadDefaultRawDigest(db,tx,actual,actual.Columns.Length,false,false,expected.Native.Defaults,null,ct);
        if(raw!=locked.FullRawDigest)return false;
        await tx.CommitAsync(ct);return true;
    }
    private static bool SameBroadDefaultMetadata(BroadDefaultRead a,BroadDefaultRead b)=>
        a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameBroadDefaultNative(a.Native,b.Native);
    private static bool SameBroadDefaultRead(BroadDefaultRead a,BroadDefaultRead b)=>
        a.Principal==b.Principal&&SameBroadDefaultMetadata(a,b)&&a.Rows?.NativeEvidenceSha256==b.Rows?.NativeEvidenceSha256;

    internal static async Task<BroadDefaultExecutionReview> PrepareBroadDefaultExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,E.Operation operation,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireBroadDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=1 and <=64,"pg_broad_default_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireBroadDefault(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_broad_default_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        int? futureOrdinal=null;
        if(operation==E.Operation.SetFutureDefault)
        {
            RequireBroadDefault(keys.Length==1,"pg_broad_default_selection");
            futureOrdinal=Parse<ColumnDef>(report.Target.Objects.Single(o=>o.Id==keys[0]!.Id).Definition).Position;
        }
        var a=await ReadBroadDefaultEndpoint(s,table,null,false,false,false,futureOrdinal,ct);
        var initial=await ReadBroadDefaultEndpoint(t,table,null,false,false,false,futureOrdinal,ct);
        var transition=operation!=E.Operation.SetFutureDefault&&initial.Native.Scope.Toast is null&&a.Native.Scope.Toast is not null;
        var b=await ReadBroadDefaultEndpoint(t,table,null,false,transition,false,futureOrdinal,ct,captureJournal:true);
        RequireBroadDefault(initial.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameBroadAppendScope(initial.Native.Scope,b.Native.Scope),"pg_broad_default_stale_target");
        var ownerRead=await ReadBroadDefaultEndpoint(w,table,b.Native.Scope.Columns.Length,true,transition,false,futureOrdinal,ct);
        RequireBroadDefault(SameBroadDefaultMetadata(b,ownerRead)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Scope.Environment.Owner&&b.Principal!=b.Native.Scope.Environment.Owner&&ownerRead.Principal==b.Native.Scope.Environment.Owner,"pg_broad_default_review_metadata");
        var draft=BindBroadDefaultDraft(report,selection,operation,a.Native,b.Native,ownerRead.Rows!);
        RequireBroadDefault(draft is not null&&draft.CreatesToast==transition,"pg_broad_default_review_scope");
        return new(draft!,a,b,ownerRead,operation);
    }

    // Closed typed laboratory writer: owner credentials are used in read-only
    // witness sessions, then lock-first serializable transaction. No arbitrary
    // SQL, generic fallback, public dispatch, or new privilege grants.
    internal static async Task<BroadDefaultResult> ExecuteBroadDefaultNativeAsync(BroadDefaultExecutionReview review,BroadDefaultApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||
            d.RequiresExistingRowsConfirmation&&!approval.ExistingRowsConfirmed)
            return new("rejected","pg_broad_default_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            RequireBroadDefault(ClusterEndpoint(s)==d.Source.Scope.Endpoint&&ClusterEndpoint(t)==d.Target.Scope.Endpoint&&ClusterEndpoint(w)==d.Target.Scope.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_broad_default_writer_endpoint");
            var table=d.Table;var original=d.Target.Scope.Columns.Length;var transition=d.CreatesToast;var future=d.FutureOrdinal;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameBroadDefaultRead(review.Source,await ReadBroadDefaultEndpoint(s,table,null,false,false,false,future,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameBroadDefaultRead(review.Target,await ReadBroadDefaultEndpoint(t,table,original,false,transition,false,future,token))&&
                (!includeRows||SameBroadDefaultRead(review.Owner,await ReadBroadDefaultEndpoint(w,table,original,true,transition,false,future,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_broad_default_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";
                RequireBroadDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==d.Owner,"pg_broad_default_owner");
                stage="locked_catalog";var writerCatalog=await CatalogInTransaction(db,tx,ct);var before=await ReadBroadDefaultTable(db,tx,table,writerCatalog,original,transition,false,future,ct);
                var rows=before is null?null:await ReadBroadDefaultRows(db,tx,before,ct);
                RequireBroadDefault(before is not null&&rows is not null&&writerCatalog.Fingerprint==d.Report.TargetFingerprint&&
                    SameBroadDefaultNative(d.Target,before)&&rows.NativeEvidenceSha256==review.Owner.Rows!.NativeEvidenceSha256,"pg_broad_default_locked_before");
                stage="locked_source";RequireBroadDefault(await SourceUnchanged(ct),"pg_broad_default_locked_source");
                stage="locked_independent_target";RequireBroadDefault(await MatchesLockedBroadDefaultTarget(t,review.Target,ct),"pg_broad_default_locked_target");
                stage="locked_canonical";
                var canonical=BindBroadDefaultDraft(d.Report,d.Selection,review.Operation,d.Source,before!,rows!);
                RequireBroadDefault(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands),"pg_broad_default_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var sql in canonical!.Commands)
                {
                    sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);
                }
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);
                var after=await ReadBroadDefaultTable(db,tx,table,targetCatalog,original,transition,true,future,ct);
                var finalRows=after is null?null:await ReadBroadDefaultRows(db,tx,after,ct);
                if(d.Future is {} futureRule)
                {
                    stage="postcondition_future_catalog";
                    RequireBroadDefault(targetCatalog.Fingerprint==d.ExpectedTarget.Fingerprint,"pg_broad_default_future_catalog");
                    stage="postcondition_future_observation";
                    RequireBroadDefault(after is not null&&finalRows is not null,"pg_broad_default_future_observation");
                    stage="postcondition_future_"+(E.FutureAfterFailure(futureRule,d.Source.Effect,after!.Effect,finalRows!)??"scope");
                }
                RequireBroadDefault(after is not null&&finalRows is not null&&d.After(review.Source.Catalog,targetCatalog,d.Source,after,finalRows)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&
                    await SourceUnchanged(ct),"pg_broad_default_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireBroadDefault(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_broad_default_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_broad_default_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_broad_default_rollback_verified"):new("unknown","pg_broad_default_rollback_readback");
                var actual=await ReadBroadDefaultEndpoint(t,table,original,false,transition,true,future,token);
                var ownerRead=await ReadBroadDefaultEndpoint(w,table,original,true,transition,true,future,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==d.Owner&&SameBroadDefaultMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&SameBroadDefaultNative(actual.Native,after!)&&ownerRead.Rows?.NativeEvidenceSha256==finalRows!.NativeEvidenceSha256
                    ?new("committed","pg_broad_default_commit_verified"):new("unknown","pg_broad_default_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_broad_default_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_broad_default_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_broad_default_rollback_verified:"+stage):new("unknown","pg_broad_default_rollback_readback:"+stage);}
                catch{return new("unknown","pg_broad_default_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_broad_default_completion_unconfirmed"):new("rejected","pg_broad_default_preflight");}
    }
}
