using System.Data;
using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;
using F=DbCompare.PostgreSql.PostgreSqlNativeNullFillEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed class FillNativeProductReview
    {
        private int consumed;
        internal FillNativeProductReview(ComparisonReport report,SelectionRequest selection,F.Rule effect,ImmutableArray<string> commands,CatalogSnapshot expected,
            FillNativeRead source,FillNativeRead target,FillNativeRead owner,FillProductLockedReader locked)
        {
            Report=report;Selection=selection;Effect=effect;Commands=commands;Expected=expected;
            Source=source;Target=target;Owner=owner;Locked=locked;
            Hash=FillHash(new{Scope="pg_native_null_fill_product_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,effect.Digest,commands,Expected=expected.Fingerprint,Source=FillReadDigest(source),Target=FillReadDigest(target),
                Owner=FillReadDigest(owner),TargetJournal=locked.Digest,Policy="operator_restorable_backup_confirmation_not_content_attestation"});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal F.Rule Effect{get;}
        internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot Expected{get;}
        internal FillNativeRead Source{get;}
        internal FillNativeRead Target{get;}
        internal FillNativeRead Owner{get;}
        internal FillProductLockedReader Locked{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL native null fill qualification review (redacted)";
    }
    internal static async Task<FillNativeProductReview> PrepareNativeFillProductReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireNativeFill(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&
            w.Username!=s.Username&&w.Username!=t.Username&&selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&
            selection.SourceFingerprint==report.SourceFingerprint&&selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&
            selection.ObjectIds.Length==1,"pg_native_fill_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireNativeFill(key is {Kind:ObjectKind.Column,Parent:not null},"pg_native_fill_selection");
        var l=await ReadFillNativeEndpoint(s,key!,false,ct);var r=await ReadFillNativeEndpoint(t,key!,false,ct);
        var o=await ReadFillNativeEndpoint(w,key!,true,ct);
        RequireNativeFill(SameFillMetadata(r,o)&&l.Catalog.Fingerprint==report.SourceFingerprint&&r.Catalog.Fingerprint==report.TargetFingerprint&&
            l.Principal!=l.Scope.Environment.Owner&&r.Principal!=r.Scope.Environment.Owner&&o.Principal==r.Scope.Environment.Owner,"pg_native_fill_product_review");
        var rule=BindFillEffect(l,r,o);RequireNativeFill(rule is not null,"pg_native_fill_effect");
        var expected=ExpectedDirectNull(report,key!);RequireNativeFill(expected is not null,"pg_native_fill_expected");
        var locked=await CaptureFillLockedReader(t,r,null,ct);
        return new(report,selection,rule!,FillNativeCommands(rule!),expected!,l,r,o,locked);
    }
    private static bool FillProductAfter(FillNativeProductReview review,CatalogSnapshot catalog,FillNativeRead actual,long updated)
        =>catalog.Fingerprint==review.Expected.Fingerprint&&actual.Permissions is not null&&actual.Rows is not null&&OwnedFillTable(actual) is {} owned&&
            F.MatchesAfter(review.Effect,review.Source.Scope.Table,owned,actual.Permissions,actual.Rows,updated);

    internal static async Task<FillNativeResult> ExecuteNativeFillProductAsync(FillNativeProductReview review,FillNativeApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)
    {
        bool sent=false;
        if(!NativeFillProductWebQualified||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_native_fill_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            var table=review.Target.Scope.Table.Key;var key=review.Target.Scope.Selected;
            RequireNativeFill(ClusterEndpoint(s)==review.Source.Scope.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Endpoint&&
                s.Username==review.Source.Principal&&
                t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&
                w.Username!=s.Username&&w.Username!=t.Username,"pg_native_fill_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameFillRead(review.Source,await ReadFillNativeEndpoint(s,key,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameFillRead(review.Target,await ReadFillNativeEndpoint(t,key,false,token))&&
                (!includeRows||SameFillRead(review.Owner,await ReadFillNativeEndpoint(w,key,true,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_native_fill_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireNativeFill(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal,"pg_native_fill_owner");
                var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadFillNativeScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadNullPrivileges(db,tx,before.PermissionsScope,ct);var rows=before is null?null:await ReadFillNativeRows(db,tx,before,ct);
                RequireNativeFill(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    FillHash(before)==FillHash(review.Target.Scope)&&await SourceUnchanged(ct)&&await MatchesFillLockedReader(t,review.Locked,review.Target.Principal,review.Target.Catalog.Fingerprint,ct),"pg_native_fill_locked_before");
                var ownerRead=new FillNativeRead(catalog,before!,review.Owner.Principal,p,rows);
                var canonical=BindFillEffect(review.Source,review.Target,ownerRead);
                RequireNativeFill(canonical is not null&&canonical.Digest==review.Effect.Digest&&FillNativeCommands(canonical).SequenceEqual(review.Commands),"pg_native_fill_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="update";int changed;sent=true;
                await using(var q=new NpgsqlCommand(review.Commands[0],db,tx){CommandTimeout=45})changed=await q.ExecuteNonQueryAsync(ct);
                RequireNativeFill(changed==review.Effect.NullCount,"pg_native_fill_exact_count");
                stage="set_not_null";await using(var q=new NpgsqlCommand(review.Commands[1],db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadFillNativeScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadNullPrivileges(db,tx,after.PermissionsScope,ct);var afterRows=after is null?null:await ReadFillNativeRows(db,tx,after,ct);
                RequireNativeFill(after is not null&&afterP is not null&&afterRows is not null&&
                    FillProductAfter(review,afterCatalog,new(afterCatalog,after,review.Owner.Principal,afterP,afterRows),changed)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_native_fill_postcondition");
                ct.ThrowIfCancellationRequested();
                stage="commit";await completion.Commit(tx.CommitAsync);
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_native_fill_baseline_readback");
                var actual=await ReadFillNativeEndpoint(t,key,false,token);var actualOwner=await ReadFillNativeEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameFillMetadata(actual,actualOwner)&&
                    FillHash(actual.Scope)==FillHash(after!)&&FillProductAfter(review,actual.Catalog,actualOwner,changed)
                    ?new("committed","pg_native_fill_commit_verified"):new("unknown","pg_native_fill_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_native_fill_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_native_fill_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_native_fill_rollback_verified:"+stage):new("unknown","pg_native_fill_rollback_readback:"+stage);}
                catch{return new("unknown","pg_native_fill_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_native_fill_completion_unconfirmed"):new("rejected","pg_native_fill_preflight");}
    }
}
