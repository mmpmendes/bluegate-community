using System.Data;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed qualification entry point: typed native SQL only. No generic
    // route, client-supplied SQL, admission switch or public Apply activation.
    internal sealed record EmptyRequiredAppendApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record EmptyRequiredAppendResult(string State,string Code);
    internal sealed class EmptyRequiredAppendExecutionReview
    {
        private int consumed;
        internal EmptyRequiredAppendExecutionReview(ComparisonReport report,SelectionRequest selection,EmptyRequiredAppendDraft draft,BroadAppendRead source,BroadAppendRead target,BroadAppendRead owner)
        {
            Report=report;Selection=selection;Draft=draft;Source=source;Target=target;Owner=owner;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_empty_required_append_native_v1",draft.Digest,SourceReader=source.Principal,TargetReader=target.Principal,Owner=owner.Principal,
                SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,OwnerRaw=owner.RawDigest,owner.Rows}));
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal EmptyRequiredAppendDraft Draft{get;}
        internal BroadAppendRead Source{get;}
        internal BroadAppendRead Target{get;}
        internal BroadAppendRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL empty required append execution review (redacted)";
    }
    private static void RequireEmptyRequiredAppend(bool ok,string code)
    {if(!ok)throw new PlanBlockedException(code,"Exact native empty required append proof required. Recompare.");}

    internal static async Task<EmptyRequiredAppendExecutionReview> PrepareEmptyRequiredAppendExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireEmptyRequiredAppend(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=1 and <=64,"pg_empty_required_append_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireEmptyRequiredAppend(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_empty_required_append_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var a=await ReadBroadAppendEndpoint(s,table,null,false,false,false,ct);var initial=await ReadBroadAppendEndpoint(t,table,null,false,false,false,ct);
        var transition=initial.Native.Toast is null&&a.Native.Toast is not null;
        var b=transition?await ReadBroadAppendEndpoint(t,table,null,false,true,false,ct):initial;
        RequireEmptyRequiredAppend(SameBroadAppendScope(initial.Native,b.Native)&&initial.Catalog.Fingerprint==b.Catalog.Fingerprint,"pg_empty_required_append_stale_target");
        var ownerRead=await ReadBroadAppendEndpoint(w,table,b.Native.Columns.Length,true,transition,false,ct);
        RequireEmptyRequiredAppend(SameBroadAppendMetadata(b,ownerRead)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Environment.Owner&&b.Principal!=b.Native.Environment.Owner&&ownerRead.Principal==b.Native.Environment.Owner,"pg_empty_required_append_review_metadata");
        RequireEmptyRequiredAppend(ownerRead.Rows is {RowCount:0,ByteCount:0},"pg_empty_required_append_nonempty");
        var draft=BindEmptyRequiredAppendDraft(report,selection,a.Native,b.Native,ownerRead.Rows!);
        RequireEmptyRequiredAppend(draft is not null,"pg_empty_required_append_review_scope");
        return new(report,selection,draft!,a,b,ownerRead);
    }

    internal static async Task<EmptyRequiredAppendResult> ExecuteEmptyRequiredAppendNativeAsync(EmptyRequiredAppendExecutionReview review,EmptyRequiredAppendApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!d.OwnerRowsObserved||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_empty_required_append_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            RequireEmptyRequiredAppend(ClusterEndpoint(s)==d.Source.Endpoint&&ClusterEndpoint(t)==d.Target.Endpoint&&ClusterEndpoint(w)==d.Target.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_empty_required_append_writer_endpoint");
            var table=d.Table;var original=d.Target.Columns.Length;var transition=d.CreatesToast;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameBroadAppendRead(review.Source,await ReadBroadAppendEndpoint(s,table,null,false,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameBroadAppendRead(review.Target,await ReadBroadAppendEndpoint(t,table,original,false,transition,false,token))&&
                (!includeRows||SameBroadAppendRead(review.Owner,await ReadBroadAppendEndpoint(w,table,original,true,transition,false,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_empty_required_append_stale_review");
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
                RequireEmptyRequiredAppend(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner,"pg_empty_required_append_owner");
                var writerCatalog=await CatalogInTransaction(db,tx,ct);var before=await ObserveBroadAppendScope(db,tx,table,ct);
                var rows=before is null?null:await ReadBroadAppendRows(db,tx,before,original,ct);
                RequireEmptyRequiredAppend(before is not null&&rows is {RowCount:0,ByteCount:0}&&d.Before(review.Source.Catalog,writerCatalog,d.Source,before,rows)&&
                    await BroadAppendRawDigest(db,tx,before,original,transition,false,ct)==review.Target.RawDigest&&await SourceUnchanged(ct)&&await OriginalTarget(ct,false),"pg_empty_required_append_locked_before");
                var canonical=BindEmptyRequiredAppendDraft(review.Report,review.Selection,d.Source,before!,rows!);
                RequireEmptyRequiredAppend(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands),"pg_empty_required_append_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                RequireEmptyRequiredAppend(rows is {RowCount:0,ByteCount:0},"pg_empty_required_append_locked_nonempty");
                foreach(var sql in canonical!.Commands)
                {
                    sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);
                }
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);var after=await ObserveBroadAppendScope(db,tx,table,ct);
                var finalRows=after is null?null:await ReadBroadAppendRows(db,tx,after,original,ct);
                RequireEmptyRequiredAppend(after is not null&&finalRows is {RowCount:0,ByteCount:0}&&d.After(review.Source.Catalog,targetCatalog,d.Source,after,finalRows)&&
                    await BroadAppendRawDigest(db,tx,after,original,transition,true,ct)==review.Target.RawDigest&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_empty_required_append_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireEmptyRequiredAppend(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_empty_required_append_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_empty_required_append_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_empty_required_append_rollback_verified"):new("unknown","pg_empty_required_append_rollback_readback");
                var actual=await ReadBroadAppendEndpoint(t,table,original,false,transition,true,token);var ownerRead=await ReadBroadAppendEndpoint(w,table,original,true,transition,true,token);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==d.Owner&&SameBroadAppendMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&actual.RawDigest==review.Target.RawDigest&&SameBroadAppendScope(actual.Native,after!)&&ownerRead.Rows==finalRows
                    ?new("committed","pg_empty_required_append_commit_verified"):new("unknown","pg_empty_required_append_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_empty_required_append_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_empty_required_append_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_empty_required_append_rollback_verified:"+stage):new("unknown","pg_empty_required_append_rollback_readback:"+stage);}
                catch{return new("unknown","pg_empty_required_append_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_empty_required_append_completion_unconfirmed"):new("rejected","pg_empty_required_append_preflight");}
    }
}
