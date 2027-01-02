using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // No public/Web caller. Only the exact closed native qualification mode
    // is permitted. Preserve the existing admitted additional/default paths.
    private static bool MixedAdditionalDefaultLabEnabled()=>!MixedAdditionalDefaultNativeQualified&&
        Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_MIXED_ADDITIONAL_DEFAULT_NATIVE_ONLY")=="1";
    internal sealed record MixedDefaultRevision(int Ordinal,PostgreSqlCatalogTupleRevision Attribute,long? DefaultOid,PostgreSqlCatalogTupleRevision? Default);
    internal sealed record MixedDefaultRead(AdditionalDefaultRead Read,ImmutableArray<MixedDefaultRevision> Revisions)
    {
        internal CatalogSnapshot Catalog=>Read.Catalog;
        internal AdditionalDefaultTable Native=>Read.Native;
        internal string Principal=>Read.Principal;
        internal AdditionalDefaultRows? Rows=>Read.Rows;
    }
    internal sealed class MixedAdditionalDefaultReview
    {
        private int consumed;
        internal MixedAdditionalDefaultReview(ComparisonReport report,SelectionRequest selection,MixedAdditionalDefaultDraft draft,CatalogSnapshot expected,
            MixedDefaultRead source,MixedDefaultRead target,MixedDefaultRead owner)
        {
            Report=report;Selection=selection;Draft=draft;Expected=expected;Source=source;Target=target;Owner=owner;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_mixed_additional_default_native_v1",draft.Digest,Expected=expected.Fingerprint,
                SourceReader=source.Principal,TargetReader=target.Principal,Owner=owner.Principal,TargetJournal=target.Read.Locked?.Digest,
                SourceRevisions=source.Revisions,TargetRevisions=target.Revisions,OwnerRows=owner.Rows?.Digest}));
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal MixedAdditionalDefaultDraft Draft{get;}
        internal CatalogSnapshot Expected{get;}
        internal MixedDefaultRead Source{get;}
        internal MixedDefaultRead Target{get;}
        internal MixedDefaultRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL mixed additional DEFAULT native review (redacted)";
    }
    private static async Task<ImmutableArray<MixedDefaultRevision>> ReadMixedDefaultRevisions(NpgsqlConnection db,NpgsqlTransaction tx,AdditionalDefaultTable table,CancellationToken ct)
    {
        var result=ImmutableArray.CreateBuilder<MixedDefaultRevision>();
        await using var q=new NpgsqlCommand("""
SELECT a.attnum::int,a.xmin::text,a.ctid::text,d.oid::bigint,d.xmin::text,d.ctid::text
FROM pg_catalog.pg_attribute a LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
WHERE a.attrelid=@oid::oid AND a.attnum>0 AND NOT a.attisdropped ORDER BY a.attnum
""",db,tx){CommandTimeout=20};q.Parameters.AddWithValue("oid",table.Scope.RelationOid);
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            int ordinal=r.GetInt32(0);long? oid=r.IsDBNull(3)?null:r.GetInt64(3);
            var attr=PostgreSqlCatalogTupleRevision.Parse(r.GetString(1),r.GetString(2));
            var def=r.IsDBNull(4)||r.IsDBNull(5)?null:PostgreSqlCatalogTupleRevision.Parse(r.GetString(4),r.GetString(5));
            if(ordinal!=result.Count+1||ordinal>table.Columns.Length||attr is null||oid!=table.Columns[ordinal-1].Current?.Oid||(oid is null)!=(def is null))return [];
            result.Add(new(ordinal,attr,oid,def));
        }
        return result.Count==table.Columns.Length?result.ToImmutable():[];
    }
    private static async Task<MixedDefaultRead> ReadMixedDefaultEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,int? original,bool withRows,bool normalize,CancellationToken ct,bool captureJournal=false,bool independentReadRows=false,bool preserveTargetReader=false)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=preserveTargetReader?await PreserveHistoryTargetReaderPrincipal(db,tx,table,ct):await RelatedSchemaPrincipal(db,tx,false,ct);
        RequireAdditionalDefault(principal==b.Username&&(!independentReadRows||preserveTargetReader),preserveTargetReader?"pg_preserve_history_default_target_reader":"pg_mixed_default_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var native=await ReadAdditionalDefaultTable(db,tx,table,catalog,original,normalize,ct);
        RequireAdditionalDefault(native is not null&&native.Scope.Endpoint==ClusterEndpoint(b)&&(!withRows||principal==native.Scope.Environment.Owner||independentReadRows&&principal!=native.Scope.Environment.Owner),"pg_mixed_default_observation");
        var revisions=await ReadMixedDefaultRevisions(db,tx,native!,ct);RequireAdditionalDefault(revisions.Length==native!.Columns.Length,"pg_mixed_default_revisions");
        var rows=withRows?await ReadAdditionalDefaultRows(db,tx,native,ct):null;
        RequireAdditionalDefault(!withRows||rows is not null,"pg_mixed_default_rows");
        AdditionalDefaultLocked? locked=null;
        if(captureJournal)
        {
            var journal=await CaptureReadOnlyCatalogJournal(db,tx,ct);
            RequireAdditionalDefault(journal is not null&&journal.Fingerprint==catalog.Fingerprint&&journal.Endpoint==native.Scope.Endpoint&&
                journal.Physical==native.Scope.Environment.Database&&NativeScalarContract.IsDigest(journal.Digest),"pg_mixed_default_journal");
            var raw=await AdditionalDefaultRawDigest(db,tx,native.Scope,native.Scope.Columns.Length,false,native.Columns,ct);
            locked=new(journal!,raw,AdditionalDefaultJournalDigest(journal!.Digest,native.Scope,raw));
        }
        await tx.CommitAsync(ct);return new(new(catalog,native,principal!,rows,locked),revisions);
    }
    private static bool SameMixedMetadata(MixedDefaultRead a,MixedDefaultRead b)=>SameAdditionalDefaultMetadata(a.Read,b.Read)&&a.Revisions.SequenceEqual(b.Revisions);
    private static bool SameMixedRead(MixedDefaultRead a,MixedDefaultRead b)=>SameAdditionalDefaultRead(a.Read,b.Read)&&a.Revisions.SequenceEqual(b.Revisions);
    internal static async Task<bool> MatchesLockedMixedDefaultTarget(NpgsqlConnectionStringBuilder b,MixedDefaultRead expected,CancellationToken ct,bool preserveTargetReader=false)
    {
        var locked=expected.Read.Locked;var scope=expected.Native.Scope;
        if(locked is null||expected.Principal!=b.Username||expected.Principal==scope.Environment.Owner||scope.Endpoint!=ClusterEndpoint(b)||
            locked.Journal.Endpoint!=scope.Endpoint||locked.Journal.Physical!=scope.Environment.Database||locked.Journal.Fingerprint!=expected.Catalog.Fingerprint||
            !NativeScalarContract.IsDigest(locked.Raw)||locked.Digest!=AdditionalDefaultJournalDigest(locked.Journal.Digest,scope,locked.Raw))return false;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        if((preserveTargetReader?await PreserveHistoryTargetReaderPrincipal(db,tx,scope.Table,ct):await RelatedSchemaPrincipal(db,tx,false,ct))!=expected.Principal||!await locked.Journal.Matches(db,tx,ct))return false;
        var actual=await ObserveAdditionalScope(db,tx,scope.Table,true,ct);
        if(actual is null||!SameAdditionalAppendScope(scope,actual))return false;
        if(await AdditionalDefaultRawDigest(db,tx,actual,actual.Columns.Length,false,expected.Native.Columns,ct)!=locked.Raw||
            !(await ReadMixedDefaultRevisions(db,tx,expected.Native,ct)).SequenceEqual(expected.Revisions))return false;
        await tx.CommitAsync(ct);return true;
    }
    internal static async Task<MixedAdditionalDefaultReview> PrepareMixedAdditionalDefaultReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        RequireAdditionalDefault(MixedAdditionalDefaultLabEnabled()||MixedAdditionalDefaultWebQualified,"pg_mixed_default_gate");
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireAdditionalDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=2 and <=64,"pg_mixed_default_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireAdditionalDefault(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_mixed_default_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var a=await ReadMixedDefaultEndpoint(s,table,null,false,false,ct);
        var b=await ReadMixedDefaultEndpoint(t,table,null,false,false,ct,captureJournal:true);
        var o=await ReadMixedDefaultEndpoint(w,table,b.Native.Scope.Columns.Length,true,false,ct);
        RequireAdditionalDefault(SameMixedMetadata(b,o)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Scope.Environment.Owner&&b.Principal!=b.Native.Scope.Environment.Owner&&o.Principal==b.Native.Scope.Environment.Owner,"pg_mixed_default_metadata");
        var draft=BindMixedAdditionalDefaultDraft(report,selection,a.Native,b.Native,o.Rows!);
        RequireAdditionalDefault(draft is not null,"pg_mixed_default_scope");
        var expected=ProjectMixedAdditionalDefaultCoverage(report,draft!);
        RequireAdditionalDefault(expected is not null,"pg_mixed_default_coverage");
        return new(report,selection,draft!,expected!,a,b,o);
    }
    internal static async Task<AdditionalDefaultResult> ExecuteMixedAdditionalDefaultNativeAsync(MixedAdditionalDefaultReview review,AdditionalDefaultApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        if(!MixedAdditionalDefaultLabEnabled()&&!MixedAdditionalDefaultWebQualified)return new("rejected","pg_mixed_default_gate");
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_mixed_default_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var owner=d.Target.Scope.Environment.Owner;
            RequireAdditionalDefault(ClusterEndpoint(s)==d.Source.Scope.Endpoint&&ClusterEndpoint(t)==d.Target.Scope.Endpoint&&ClusterEndpoint(w)==d.Target.Scope.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_mixed_default_writer_endpoint");
            var table=d.Target.Scope.Table;var original=d.Target.Scope.Columns.Length;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameMixedRead(review.Source,await ReadMixedDefaultEndpoint(s,table,null,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameMixedRead(review.Target,await ReadMixedDefaultEndpoint(t,table,original,false,false,token))&&
                SameMixedRead(review.Owner,await ReadMixedDefaultEndpoint(w,table,original,true,false,token));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct))return new("rejected","pg_mixed_default_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";RequireAdditionalDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==owner,"pg_mixed_default_owner");
                stage="locked_catalog";var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadAdditionalDefaultTable(db,tx,table,catalog,original,false,ct);
                var rows=before is null?null:await ReadAdditionalDefaultRows(db,tx,before,ct);
                RequireAdditionalDefault(before is not null&&rows is not null&&catalog.Fingerprint==review.Report.TargetFingerprint&&before.Digest==d.Target.Digest&&rows.Digest==review.Owner.Rows!.Digest&&
                    (await ReadMixedDefaultRevisions(db,tx,before!,ct)).SequenceEqual(review.Target.Revisions),"pg_mixed_default_locked_before");
                stage="locked_source";RequireAdditionalDefault(await SourceUnchanged(ct),"pg_mixed_default_locked_source");
                stage="locked_independent_target";RequireAdditionalDefault(await MatchesLockedMixedDefaultTarget(t,review.Target,ct),"pg_mixed_default_locked_target");
                stage="locked_canonical";var canonical=BindMixedAdditionalDefaultDraft(review.Report,review.Selection,d.Source,before!,rows!);
                RequireAdditionalDefault(canonical is not null&&canonical.Digest==d.Digest&&canonical.Cells.SequenceEqual(d.Cells)&&
                    ProjectMixedAdditionalDefaultCoverage(review.Report,canonical)?.Fingerprint==review.Expected.Fingerprint,"pg_mixed_default_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";foreach(var cell in canonical!.Cells){sent=true;await using var q=new NpgsqlCommand(cell.Command,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition_catalog";var afterCatalog=await CatalogInTransaction(db,tx,ct);
                RequireAdditionalDefault(afterCatalog.Fingerprint==review.Expected.Fingerprint,"pg_mixed_default_coverage_projection");
                stage="postcondition_native";var after=await ReadAdditionalDefaultTable(db,tx,table,afterCatalog,original,true,ct);
                var finalRows=after is null?null:await ReadAdditionalDefaultRows(db,tx,after,ct);
                RequireAdditionalDefault(after is not null&&finalRows is not null&&d.MatchesNativeAfter(after,finalRows),"pg_mixed_default_postcondition");
                stage="postcondition_revisions";var afterRevisions=await ReadMixedDefaultRevisions(db,tx,after!,ct);
                RequireAdditionalDefault(afterRevisions.Length==after!.Columns.Length&&afterRevisions.Take(original).SequenceEqual(review.Target.Revisions),"pg_mixed_default_postcondition_revisions");
                stage="postcondition_owner_source";RequireAdditionalDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==owner&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_mixed_default_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireAdditionalDefault(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_mixed_default_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_mixed_default_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_mixed_default_rollback_verified"):new("unknown","pg_mixed_default_rollback_readback");
                var actual=await ReadMixedDefaultEndpoint(t,table,original,false,true,token);var ownerRead=await ReadMixedDefaultEndpoint(w,table,original,true,true,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==owner&&SameMixedMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==review.Expected.Fingerprint&&actual.Native.Digest==after!.Digest&&actual.Revisions.SequenceEqual(afterRevisions)&&ownerRead.Rows?.Digest==finalRows!.Digest?
                    new("committed","pg_mixed_default_commit_verified"):new("unknown","pg_mixed_default_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_mixed_default_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_mixed_default_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token)?
                    new("rolled_back","pg_mixed_default_rollback_verified:"+stage):new("unknown","pg_mixed_default_rollback_readback:"+stage);}
                catch{return new("unknown","pg_mixed_default_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_mixed_default_completion_unconfirmed"):new("rejected","pg_mixed_default_preflight");}
    }
}
