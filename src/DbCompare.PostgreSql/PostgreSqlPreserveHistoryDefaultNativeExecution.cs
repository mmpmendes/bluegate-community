using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private static bool PreserveHistoryDefaultLabEnabled()=>!PreserveNewNullableHistoryNativeQualified&&
        Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_PRESERVE_NULL_DEFAULT_NATIVE_ONLY")=="1";
    internal sealed class PreserveHistoryDefaultReview
    {
        private int consumed;
        internal PreserveHistoryDefaultReview(ComparisonReport report,SelectionRequest selection,PreserveHistoryDefaultDraft draft,MixedDefaultRead source,MixedDefaultRead target,MixedDefaultRead owner,bool preserveTargetReader)
        {
            Report=report;Selection=selection;Draft=draft;Source=source;Target=target;Owner=owner;PreserveTargetReader=preserveTargetReader;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_preserve_history_default_native_review_v1",draft.Intent,draft.Digest,SourceReader=source.Principal,TargetReader=target.Principal,
                Owner=owner.Principal,PreserveTargetReader=preserveTargetReader,SourceRevisions=source.Revisions,TargetRevisions=target.Revisions,TargetJournal=target.Read.Locked?.Digest,OwnerRows=owner.Rows?.Digest}));
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal PreserveHistoryDefaultDraft Draft{get;}
        internal MixedDefaultRead Source{get;}
        internal MixedDefaultRead Target{get;}
        internal MixedDefaultRead Owner{get;}
        internal string Hash{get;}
        internal bool PreserveTargetReader{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL preserve historical NULL native review (redacted)";
    }
    internal static async Task<PreserveHistoryDefaultReview> PreparePreserveHistoryDefaultReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,string intent,CancellationToken ct,bool preserveTargetReader=false)
    {
        RequireAdditionalDefault((preserveTargetReader?PreserveHistoryDefaultWebQualified:PreserveHistoryDefaultLabEnabled())&&intent==PreserveNewNullableHistoryIntent&&selection.HistoricalDefaultIntent==intent,"pg_preserve_history_default_gate_or_intent");
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireAdditionalDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=1 and <=64,"pg_preserve_history_default_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireAdditionalDefault(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_preserve_history_default_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var a=await ReadMixedDefaultEndpoint(s,table,null,false,false,ct);
        var b=await ReadMixedDefaultEndpoint(t,table,null,false,false,ct,captureJournal:true,preserveTargetReader:preserveTargetReader);
        var o=await ReadMixedDefaultEndpoint(w,table,b.Native.Scope.Columns.Length,true,false,ct);
        RequireAdditionalDefault(SameMixedMetadata(b,o)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&a.Rows is null&&b.Rows is null&&
            a.Principal!=a.Native.Scope.Environment.Owner&&b.Principal!=b.Native.Scope.Environment.Owner&&o.Principal==b.Native.Scope.Environment.Owner,"pg_preserve_history_default_metadata");
        var draft=BindPreserveHistoryDefaultDraft(report,selection,intent,a.Native,b.Native,o.Rows!);
        RequireAdditionalDefault(draft is not null,"pg_preserve_history_default_scope");return new(report,selection,draft!,a,b,o,preserveTargetReader);
    }
    internal static async Task<AdditionalDefaultResult> ExecutePreserveHistoryDefaultNativeAsync(PreserveHistoryDefaultReview review,AdditionalDefaultApproval approval,
        string intent,Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        if(!(review.PreserveTargetReader?PreserveHistoryDefaultWebQualified:PreserveHistoryDefaultLabEnabled()))return new("rejected","pg_preserve_history_default_gate_or_intent");
        var d=review.Draft;bool sent=false;
        if(!review.Consume())return new("rejected","pg_preserve_history_default_consumed_or_confirmation");
        if(intent!=PreserveNewNullableHistoryIntent||d.Intent!=intent)return new("rejected","pg_preserve_history_default_gate_or_intent");
        if(approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_preserve_history_default_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var owner=d.Target.Scope.Environment.Owner;
            RequireAdditionalDefault(ClusterEndpoint(s)==d.Source.Scope.Endpoint&&ClusterEndpoint(t)==d.Target.Scope.Endpoint&&ClusterEndpoint(w)==d.Target.Scope.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_preserve_history_default_writer_endpoint");
            var table=d.Target.Scope.Table;var original=d.Target.Scope.Columns.Length;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameMixedRead(review.Source,await ReadMixedDefaultEndpoint(s,table,null,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameMixedRead(review.Target,await ReadMixedDefaultEndpoint(t,table,original,false,false,token,preserveTargetReader:review.PreserveTargetReader))&&
                SameMixedRead(review.Owner,await ReadMixedDefaultEndpoint(w,table,original,true,false,token));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct))return new("rejected","pg_preserve_history_default_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";RequireAdditionalDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==owner,"pg_preserve_history_default_owner");
                stage="locked_catalog";var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadAdditionalDefaultTable(db,tx,table,catalog,original,false,ct);
                var rows=before is null?null:await ReadAdditionalDefaultRows(db,tx,before,ct);
                RequireAdditionalDefault(before is not null&&rows is not null&&catalog.Fingerprint==review.Report.TargetFingerprint&&before.Digest==d.Target.Digest&&rows.Digest==review.Owner.Rows!.Digest&&
                    (await ReadMixedDefaultRevisions(db,tx,before!,ct)).SequenceEqual(review.Target.Revisions),"pg_preserve_history_default_locked_before");
                stage="locked_source";RequireAdditionalDefault(await SourceUnchanged(ct),"pg_preserve_history_default_locked_source");
                stage="locked_independent_target";RequireAdditionalDefault(await MatchesLockedMixedDefaultTarget(t,review.Target,ct,preserveTargetReader:review.PreserveTargetReader),"pg_preserve_history_default_locked_target");
                stage="locked_canonical";var canonical=BindPreserveHistoryDefaultDraft(review.Report,review.Selection,intent,d.Source,before!,rows!);
                RequireAdditionalDefault(canonical is not null&&canonical.Digest==d.Digest&&canonical.Cells.SequenceEqual(d.Cells)&&canonical.Intermediate.Fingerprint==d.Intermediate.Fingerprint&&
                    canonical.ExpectedTarget.Fingerprint==d.ExpectedTarget.Fingerprint,"pg_preserve_history_default_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                // The first phase never creates a DEFAULT, including on an
                // empty heap. Verify the independently predicted full catalog
                // and all generated NULL cells before SET DEFAULT is sent.
                stage="add_nullable_without_default";
                foreach(var cell in canonical!.Cells){sent=true;await using var q=new NpgsqlCommand(cell.AddSql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);}
                stage="intermediate_catalog";var intermediateCatalog=await CatalogInTransaction(db,tx,ct);
                RequireAdditionalDefault(intermediateCatalog.Fingerprint==d.Intermediate.Fingerprint,"pg_preserve_history_default_intermediate_coverage");
                stage="intermediate_native";var middle=await ReadAdditionalDefaultTable(db,tx,table,intermediateCatalog,original,true,ct);
                var middleRows=middle is null?null:await ReadAdditionalDefaultRows(db,tx,middle,ct);
                RequireAdditionalDefault(middle is not null&&middleRows is not null&&d.IntermediateMatches(intermediateCatalog,middle,middleRows),"pg_preserve_history_default_intermediate_nulls");
                var middleRevisions=await ReadMixedDefaultRevisions(db,tx,middle!,ct);
                RequireAdditionalDefault(middleRevisions.Length==middle!.Columns.Length&&middleRevisions.Take(original).SequenceEqual(review.Target.Revisions)&&middleRevisions.Skip(original).All(r=>r.DefaultOid is null&&r.Default is null)&&
                    await MissingKeyTransaction(db,tx,ct)==transaction,"pg_preserve_history_default_intermediate_revisions");
                stage="set_future_defaults_on_new_columns";
                foreach(var cell in canonical.Cells){await using var q=new NpgsqlCommand(cell.SetSql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition_catalog";var afterCatalog=await CatalogInTransaction(db,tx,ct);
                RequireAdditionalDefault(afterCatalog.Fingerprint==d.ExpectedTarget.Fingerprint,"pg_preserve_history_default_final_coverage");
                stage="postcondition_native";var after=await ReadAdditionalDefaultTable(db,tx,table,afterCatalog,original,true,ct);
                var finalRows=after is null?null:await ReadAdditionalDefaultRows(db,tx,after,ct);
                RequireAdditionalDefault(after is not null&&finalRows is not null&&d.After(afterCatalog,after,finalRows),"pg_preserve_history_default_final_nulls");
                stage="postcondition_revisions";var afterRevisions=await ReadMixedDefaultRevisions(db,tx,after!,ct);
                RequireAdditionalDefault(afterRevisions.Length==after!.Columns.Length&&afterRevisions.Take(original).SequenceEqual(review.Target.Revisions)&&
                    afterRevisions.Skip(original).All(r=>r.DefaultOid>0&&r.Default is {Valid:true})&&afterRevisions.Skip(original).Select(r=>r.DefaultOid).Distinct().Count()==d.Cells.Length,
                    "pg_preserve_history_default_final_revisions");
                stage="postcondition_owner_source";RequireAdditionalDefault(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Scope.Environment,table.Schema,ct)==owner&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_preserve_history_default_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireAdditionalDefault(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_preserve_history_default_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_preserve_history_default_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_preserve_history_default_rollback_verified"):new("unknown","pg_preserve_history_default_rollback_readback");
                var actual=await ReadMixedDefaultEndpoint(t,table,original,false,true,token,preserveTargetReader:review.PreserveTargetReader);var ownerRead=await ReadMixedDefaultEndpoint(w,table,original,true,true,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==owner&&SameMixedMetadata(actual,ownerRead)&&actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&
                    actual.Native.Digest==after!.Digest&&actual.Revisions.SequenceEqual(afterRevisions)&&ownerRead.Rows?.Digest==finalRows!.Digest&&d.After(actual.Catalog,ownerRead.Native,ownerRead.Rows!)?
                    new("committed","pg_preserve_history_default_commit_verified"):new("unknown","pg_preserve_history_default_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_preserve_history_default_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_preserve_history_default_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token)?
                    new("rolled_back","pg_preserve_history_default_rollback_verified:"+stage):new("unknown","pg_preserve_history_default_rollback_readback:"+stage);}
                catch{return new("unknown","pg_preserve_history_default_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_preserve_history_default_completion_unconfirmed"):new("rejected","pg_preserve_history_default_preflight");}
    }
}
