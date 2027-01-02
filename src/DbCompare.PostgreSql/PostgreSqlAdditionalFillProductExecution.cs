using System.Data;
using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using F=DbCompare.PostgreSql.PostgreSqlAdditionalNullFillEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed class AdditionalFillProductReview
    {
        private int consumed;
        internal AdditionalFillProductReview(ComparisonReport report,SelectionRequest selection,F.Rule effect,ImmutableArray<string> commands,CatalogSnapshot expected,
            AdditionalFillRead source,AdditionalFillRead target,AdditionalFillRead owner,AdditionalFillLocked locked)
        {
            Report=report;Selection=selection;Effect=effect;Commands=commands;Expected=expected;
            Source=source;Target=target;Owner=owner;Locked=locked;
            Hash=AdditionalFillHash(new{Scope="pg_additional_native_null_fill_product_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,effect.Digest,commands,Expected=expected.Fingerprint,Source=AdditionalFillReadDigest(source),Target=AdditionalFillReadDigest(target),
                Owner=AdditionalFillReadDigest(owner),TargetJournal=locked.Digest,Policy="operator_restorable_backup_confirmation_not_content_attestation"});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal F.Rule Effect{get;}
        internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot Expected{get;}
        internal AdditionalFillRead Source{get;}
        internal AdditionalFillRead Target{get;}
        internal AdditionalFillRead Owner{get;}
        internal AdditionalFillLocked Locked{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL native null fill qualification review (redacted)";
    }
    internal static async Task<AdditionalFillProductReview> PrepareAdditionalFillProductReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireAdditionalFill(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&
            w.Username!=s.Username&&w.Username!=t.Username&&selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&
            selection.SourceFingerprint==report.SourceFingerprint&&selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&
            selection.ObjectIds.Length==1,"pg_additional_fill_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireAdditionalFill(key is {Kind:ObjectKind.Column,Parent:not null},"pg_additional_fill_selection");
        var l=await ReadAdditionalFillEndpoint(s,key!,false,ct);var r=await ReadAdditionalFillEndpoint(t,key!,false,ct);
        var o=await ReadAdditionalFillEndpoint(w,key!,true,ct);
        RequireAdditionalFill(SameAdditionalFillMetadata(r,o)&&l.Catalog.Fingerprint==report.SourceFingerprint&&r.Catalog.Fingerprint==report.TargetFingerprint&&
            l.Principal!=l.Scope.Shape.Native.Environment.Owner&&r.Principal!=r.Scope.Shape.Native.Environment.Owner&&o.Principal==r.Scope.Shape.Native.Environment.Owner,"pg_additional_fill_product_review");
        var rule=BindAdditionalFillEffect(l,r,o);RequireAdditionalFill(rule is not null,"pg_additional_fill_effect");
        var expected=ExpectedDirectNull(report,key!);RequireAdditionalFill(expected is not null,"pg_additional_fill_expected");
        var locked=await CaptureAdditionalFillLocked(t,r,ct);
        return new(report,selection,rule!,AdditionalFillCommands(rule!),expected!,l,r,o,locked);
    }
    private static bool AdditionalFillProductAfter(AdditionalFillProductReview review,CatalogSnapshot catalog,AdditionalFillRead actual,long updated)
        =>catalog.Fingerprint==review.Expected.Fingerprint&&actual.Permissions is not null&&actual.Rows is not null&&
            F.MatchesAfter(review.Effect,review.Source.Scope,actual.Scope,actual.Permissions,actual.Rows,updated);

    internal static async Task<AdditionalFillResult> ExecuteAdditionalFillProductAsync(AdditionalFillProductReview review,AdditionalFillApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)
    {
        bool sent=false;
        if(!AdditionalFillProductWebQualified||!AdditionalFillAdmittedFamily(review.Target.Scope.Shape.Native.Columns.Single(c=>c.Key==review.Target.Scope.Shape.Selected).Canonical)||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_additional_fill_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            var table=review.Target.Scope.Shape.Native.Table;var key=review.Target.Scope.Shape.Selected;
            RequireAdditionalFill(ClusterEndpoint(s)==review.Source.Scope.Shape.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Shape.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Shape.Native.Endpoint&&
                s.Username==review.Source.Principal&&
                t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&
                w.Username!=s.Username&&w.Username!=t.Username,"pg_additional_fill_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameAdditionalFillRead(review.Source,await ReadAdditionalFillEndpoint(s,key,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameAdditionalFillRead(review.Target,await ReadAdditionalFillEndpoint(t,key,false,token))&&
                (!includeRows||SameAdditionalFillRead(review.Owner,await ReadAdditionalFillEndpoint(w,key,true,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_additional_fill_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireAdditionalFill(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Shape.Native.Environment,table.Schema,ct)==review.Owner.Principal,"pg_additional_fill_owner");
                var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadAdditionalFillScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadAdditionalDirectPrivileges(db,tx,before.Shape,ct);var rows=before is null?null:await ReadAdditionalDirectRows(db,tx,before.Shape,ct);
                RequireAdditionalFill(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    AdditionalFillHash(before)==AdditionalFillHash(review.Target.Scope)&&await SourceUnchanged(ct)&&await MatchesAdditionalFillLocked(t,review.Target,review.Locked,ct),"pg_additional_fill_locked_before");
                var ownerRead=new AdditionalFillRead(catalog,before!,review.Owner.Principal,p,rows);
                var canonical=BindAdditionalFillEffect(review.Source,review.Target,ownerRead);
                RequireAdditionalFill(canonical is not null&&canonical.Digest==review.Effect.Digest&&AdditionalFillCommands(canonical).SequenceEqual(review.Commands),"pg_additional_fill_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="update";int changed;sent=true;
                await using(var q=new NpgsqlCommand(review.Commands[0],db,tx){CommandTimeout=45})changed=await q.ExecuteNonQueryAsync(ct);
                RequireAdditionalFill(changed==review.Effect.NullCount,"pg_additional_fill_exact_count");
                stage="set_not_null";await using(var q=new NpgsqlCommand(review.Commands[1],db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadAdditionalFillScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadAdditionalDirectPrivileges(db,tx,after.Shape,ct);var afterRows=after is null?null:await ReadAdditionalDirectRows(db,tx,after.Shape,ct);
                RequireAdditionalFill(after is not null&&afterP is not null&&afterRows is not null&&
                    AdditionalFillProductAfter(review,afterCatalog,new(afterCatalog,after,review.Owner.Principal,afterP,afterRows),changed)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Shape.Native.Environment,table.Schema,ct)==review.Owner.Principal&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_additional_fill_postcondition");
                ct.ThrowIfCancellationRequested();
                stage="commit";await completion.Commit(tx.CommitAsync);
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_additional_fill_baseline_readback");
                var actual=await ReadAdditionalFillEndpoint(t,key,false,token);var actualOwner=await ReadAdditionalFillEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameAdditionalFillMetadata(actual,actualOwner)&&
                    AdditionalFillHash(actual.Scope)==AdditionalFillHash(after!)&&AdditionalFillProductAfter(review,actual.Catalog,actualOwner,changed)
                    ?new("committed","pg_additional_fill_commit_verified"):new("unknown","pg_additional_fill_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_additional_fill_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_additional_fill_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_additional_fill_rollback_verified:"+stage):new("unknown","pg_additional_fill_rollback_readback:"+stage);}
                catch{return new("unknown","pg_additional_fill_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_additional_fill_completion_unconfirmed"):new("rejected","pg_additional_fill_preflight");}
    }
}
