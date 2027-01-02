using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    internal sealed record AdditionalDefaultLocked(ReadOnlyCatalogJournal Journal,string Raw,string Digest);
    internal sealed record AdditionalDefaultRead(CatalogSnapshot Catalog,AdditionalDefaultTable Native,string Principal,AdditionalDefaultRows? Rows,AdditionalDefaultLocked? Locked=null);
    internal sealed record AdditionalDefaultApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool ExistingRowsConfirmed);
    internal sealed record AdditionalDefaultResult(string State,string Code);
    internal sealed class AdditionalDefaultReview
    {
        private int consumed;
        internal AdditionalDefaultReview(AdditionalDefaultDraft draft,AdditionalDefaultRead source,AdditionalDefaultRead target,AdditionalDefaultRead owner)
        {
            Draft=draft;Source=source;Target=target;Owner=owner;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_additional_default_native_review_v1",draft.Digest,Source=source.Principal,Target=target.Principal,
                Owner=owner.Principal,TargetJournal=target.Locked?.Digest,OwnerRows=owner.Rows?.Digest}));
        }
        internal AdditionalDefaultDraft Draft{get;}
        internal AdditionalDefaultRead Source{get;}
        internal AdditionalDefaultRead Target{get;}
        internal AdditionalDefaultRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL additional DEFAULT native review (redacted)";
    }
    internal static string AdditionalDefaultJournalDigest(string journalDigest,AdditionalAppendScope scope,string raw)=>
        ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_additional_default_locked_v1",Digest=journalDigest,NativeScope=scope,raw}));
    private static async Task<AdditionalDefaultRead> ReadAdditionalDefaultEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,int? original,bool withRows,bool normalize,CancellationToken ct,bool captureJournal=false)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireAdditionalDefault(principal==b.Username,"pg_additional_default_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var native=await ReadAdditionalDefaultTable(db,tx,table,catalog,original,normalize,ct);
        RequireAdditionalDefault(native is not null&&native.Scope.Endpoint==ClusterEndpoint(b)&&(!withRows||principal==native.Scope.Environment.Owner),"pg_additional_default_observation");
        var rows=withRows?await ReadAdditionalDefaultRows(db,tx,native!,ct):null;
        RequireAdditionalDefault(!withRows||rows is not null,"pg_additional_default_rows");
        AdditionalDefaultLocked? locked=null;
        if(captureJournal)
        {
            var journal=await CaptureReadOnlyCatalogJournal(db,tx,ct);
            RequireAdditionalDefault(journal is not null&&journal.Fingerprint==catalog.Fingerprint&&journal.Endpoint==native!.Scope.Endpoint&&
                journal.Physical==native.Scope.Environment.Database&&NativeScalarContract.IsDigest(journal.Digest),"pg_additional_default_journal");
            var raw=await AdditionalDefaultRawDigest(db,tx,native!.Scope,native.Scope.Columns.Length,false,native.Columns,ct);
            locked=new(journal!,raw,AdditionalDefaultJournalDigest(journal!.Digest,native.Scope,raw));
        }
        await tx.CommitAsync(ct);return new(catalog,native!,principal!,rows,locked);
    }
    internal static async Task<bool> MatchesLockedAdditionalDefaultTarget(NpgsqlConnectionStringBuilder b,AdditionalDefaultRead expected,CancellationToken ct)
    {
        var locked=expected.Locked;var scope=expected.Native.Scope;
        if(locked is null||expected.Principal!=b.Username||expected.Principal==scope.Environment.Owner||scope.Endpoint!=ClusterEndpoint(b)||
            locked.Journal.Endpoint!=scope.Endpoint||locked.Journal.Physical!=scope.Environment.Database||locked.Journal.Fingerprint!=expected.Catalog.Fingerprint||
            !NativeScalarContract.IsDigest(locked.Raw)||locked.Digest!=AdditionalDefaultJournalDigest(locked.Journal.Digest,scope,locked.Raw))return false;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        if(await RelatedSchemaPrincipal(db,tx,false,ct)!=expected.Principal||!await locked.Journal.Matches(db,tx,ct))return false;
        var actual=await ObserveAdditionalScope(db,tx,scope.Table,true,ct);
        if(actual is null||!SameAdditionalAppendScope(scope,actual))return false;
        if(await AdditionalDefaultRawDigest(db,tx,actual,actual.Columns.Length,false,expected.Native.Columns,ct)!=locked.Raw)return false;
        await tx.CommitAsync(ct);return true;
    }
    private static bool SameAdditionalDefaultMetadata(AdditionalDefaultRead a,AdditionalDefaultRead b)=>
        a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.Native.Digest==b.Native.Digest&&SameAdditionalAppendScope(a.Native.Scope,b.Native.Scope);
    private static bool SameAdditionalDefaultRead(AdditionalDefaultRead a,AdditionalDefaultRead b)=>
        a.Principal==b.Principal&&SameAdditionalDefaultMetadata(a,b)&&a.Rows?.Digest==b.Rows?.Digest;
    internal static async Task<AdditionalDefaultReview> PrepareAdditionalDefaultReviewAsync(Endpoint source,Endpoint target,Endpoint owner,ComparisonReport report,
        SelectionRequest selection,bool required,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireAdditionalDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=1 and <=64,"pg_additional_default_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireAdditionalDefault(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_additional_default_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var a=await ReadAdditionalDefaultEndpoint(s,table,null,false,false,ct);
        var b=await ReadAdditionalDefaultEndpoint(t,table,null,false,false,ct,captureJournal:true);
        var o=await ReadAdditionalDefaultEndpoint(w,table,b.Native.Scope.Columns.Length,true,false,ct);
        RequireAdditionalDefault(SameAdditionalDefaultMetadata(b,o)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Scope.Environment.Owner&&b.Principal!=b.Native.Scope.Environment.Owner&&o.Principal==b.Native.Scope.Environment.Owner,"pg_additional_default_metadata");
        var draft=BindAdditionalDefaultDraft(report,selection,a.Native,b.Native,o.Rows!,required);
        RequireAdditionalDefault(draft is not null,"pg_additional_default_scope");
        return new(draft!,a,b,o);
    }
    internal static async Task<AdditionalDefaultResult> ExecuteAdditionalDefaultNativeAsync(AdditionalDefaultReview review,AdditionalDefaultApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_additional_default_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            RequireAdditionalDefault(ClusterEndpoint(s)==d.Source.Scope.Endpoint&&ClusterEndpoint(t)==d.Target.Scope.Endpoint&&ClusterEndpoint(w)==d.Target.Scope.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_additional_default_writer_endpoint");
            var table=d.Table;var original=d.Target.Scope.Columns.Length;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameAdditionalDefaultRead(review.Source,await ReadAdditionalDefaultEndpoint(s,table,null,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameAdditionalDefaultRead(review.Target,await ReadAdditionalDefaultEndpoint(t,table,original,false,false,token))&&
                SameAdditionalDefaultRead(review.Owner,await ReadAdditionalDefaultEndpoint(w,table,original,true,false,token));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct))return new("rejected","pg_additional_default_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";RequireAdditionalDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==d.Owner,"pg_additional_default_owner");
                stage="locked_catalog";var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadAdditionalDefaultTable(db,tx,table,catalog,original,false,ct);
                var rows=before is null?null:await ReadAdditionalDefaultRows(db,tx,before,ct);
                RequireAdditionalDefault(before is not null&&rows is not null&&catalog.Fingerprint==d.Report.TargetFingerprint&&
                    before.Digest==d.Target.Digest&&rows.Digest==review.Owner.Rows!.Digest,"pg_additional_default_locked_before");
                stage="locked_source";RequireAdditionalDefault(await SourceUnchanged(ct),"pg_additional_default_locked_source");
                stage="locked_independent_target";RequireAdditionalDefault(await MatchesLockedAdditionalDefaultTarget(t,review.Target,ct),"pg_additional_default_locked_target");
                stage="locked_canonical";var canonical=BindAdditionalDefaultDraft(d.Report,d.Selection,d.Source,before!,rows!,d.Required);
                RequireAdditionalDefault(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands),"pg_additional_default_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var sql in canonical!.Commands){sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition";var afterCatalog=await CatalogInTransaction(db,tx,ct);
                var after=await ReadAdditionalDefaultTable(db,tx,table,afterCatalog,original,true,ct);
                var finalRows=after is null?null:await ReadAdditionalDefaultRows(db,tx,after,ct);
                stage="postcondition_observation";
                RequireAdditionalDefault(after is not null&&finalRows is not null,"pg_additional_default_postcondition");
                var failure=d.AfterFailure(afterCatalog,after!,finalRows!);
                stage="postcondition_"+(failure??"verified");
                RequireAdditionalDefault(failure is null,"pg_additional_default_postcondition");
                stage="postcondition_owner";
                RequireAdditionalDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==d.Owner,"pg_additional_default_postcondition");
                stage="postcondition_transaction";
                RequireAdditionalDefault(await MissingKeyTransaction(db,tx,ct)==transaction,"pg_additional_default_postcondition");
                stage="postcondition_source";
                RequireAdditionalDefault(await SourceUnchanged(ct),"pg_additional_default_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireAdditionalDefault(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_additional_default_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_additional_default_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_additional_default_rollback_verified"):new("unknown","pg_additional_default_rollback_readback");
                var actual=await ReadAdditionalDefaultEndpoint(t,table,original,false,true,token);
                var ownerRead=await ReadAdditionalDefaultEndpoint(w,table,original,true,true,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==d.Owner&&SameAdditionalDefaultMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&actual.Native.Digest==after!.Digest&&ownerRead.Rows?.Digest==finalRows!.Digest?
                    new("committed","pg_additional_default_commit_verified"):new("unknown","pg_additional_default_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_additional_default_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_additional_default_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token)?
                    new("rolled_back","pg_additional_default_rollback_verified:"+stage):new("unknown","pg_additional_default_rollback_readback:"+stage);}
                catch{return new("unknown","pg_additional_default_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_additional_default_completion_unconfirmed"):new("rejected","pg_additional_default_preflight");}
    }
}
