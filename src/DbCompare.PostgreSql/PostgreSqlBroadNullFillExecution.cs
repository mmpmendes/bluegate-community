using System.Data;
using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using D=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using F=DbCompare.PostgreSql.PostgreSqlBroadNullFillEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record BroadFillRead(CatalogSnapshot Catalog,BroadFillScope Scope,string Principal,N.Privileges? Permissions,D.Rows? Rows);
    internal sealed record BroadFillApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool ExistingRowsConfirmed);
    internal sealed record BroadFillResult(string State,string Code);
    internal sealed class BroadFillReview
    {
        private int consumed;
        internal BroadFillReview(ComparisonReport report,SelectionRequest selection,F.Rule effect,ImmutableArray<string> commands,CatalogSnapshot expected,
            BroadFillRead source,BroadFillRead target,BroadFillRead owner,BroadFillRead restore,BroadFillRead restoreOwner,FillProductLockedReader locked)
        {
            Report=report;Selection=selection;Effect=effect;Commands=commands;Expected=expected;
            Source=source;Target=target;Owner=owner;Restore=restore;RestoreOwner=restoreOwner;Locked=locked;
            Hash=BroadFillHash(new{Scope="pg_broad_native_null_fill_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,effect.Digest,commands,Expected=expected.Fingerprint,Source=BroadFillReadDigest(source),Target=BroadFillReadDigest(target),
                Owner=BroadFillReadDigest(owner),Restore=BroadFillReadDigest(restore),RestoreOwner=BroadFillReadDigest(restoreOwner),TargetJournal=locked.Digest});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal F.Rule Effect{get;}
        internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot Expected{get;}
        internal BroadFillRead Source{get;}
        internal BroadFillRead Target{get;}
        internal BroadFillRead Owner{get;}
        internal BroadFillRead Restore{get;}
        internal BroadFillRead RestoreOwner{get;}
        internal FillProductLockedReader Locked{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL native null fill qualification review (redacted)";
    }
    private static void RequireBroadFill(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact native NULL fill proof required. Recompare.");}
    private static string BroadFillReadDigest(BroadFillRead r)=>BroadFillHash(new{r.Catalog.Fingerprint,r.Scope,r.Principal,
        Permissions=r.Permissions is null?null:N.PermissionDigest(r.Permissions,r.Scope.Effect.Table.Columns.Length),Rows=r.Rows?.NativeEvidenceSha256});
    private static bool SameBroadFillRead(BroadFillRead a,BroadFillRead b)=>BroadFillReadDigest(a)==BroadFillReadDigest(b);
    private static bool SameBroadFillMetadata(BroadFillRead a,BroadFillRead b)=>a.Catalog.Fingerprint==b.Catalog.Fingerprint&&BroadFillHash(a.Scope)==BroadFillHash(b.Scope);
    private static NativeScalarRowWitness BroadFillRows(BroadFillRead r)=>NativeScalarWitness.Capture(r.Scope.Effect.Table.Columns.Select(c=>c.Scalar).ToImmutableArray(),r.Rows!.Values,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
    private static F.Scope? OwnedBroadFillTable(BroadFillRead r)=>r.Permissions is not null&&N.PermissionDigest(r.Permissions,r.Scope.Effect.Table.Columns.Length) is {} permission?
        r.Scope.Effect with{Table=r.Scope.Effect.Table with{PermissionSha256=permission}}:null;

    private static async Task<BroadFillRead> ReadBroadFillEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey selected,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireBroadFill(principal==b.Username,"pg_broad_fill_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadBroadFillScope(db,tx,selected,catalog,ct);
        RequireBroadFill(scope is not null&&scope.Physical.Endpoint==ClusterEndpoint(b)&&(!ownerRows||principal==scope.Physical.Environment.Owner),"pg_broad_fill_scope");
        var p=ownerRows?await ReadNullPrivileges(db,tx,scope!.AclScope,ct):null;
        var rows=ownerRows?await ReadBroadFillRows(db,tx,scope!,ct):null;
        RequireBroadFill(!ownerRows||p is not null&&rows is not null&&N.PermissionDigest(p,scope!.Effect.Table.Columns.Length) is not null,"pg_broad_fill_owner_observation");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,p,rows);
    }
    private static bool SameBroadFillRestore(BroadFillRead target,BroadFillRead restored)
        =>DistinctIdentityDatabases(target.Scope.Physical.Environment.Database,restored.Scope.Physical.Environment.Database)&&
            target.Scope.Effect.Table.Key==restored.Scope.Effect.Table.Key&&target.Scope.Effect.Table.NonColumnLogicalSha256==restored.Scope.Effect.Table.NonColumnLogicalSha256&&
            target.Scope.Effect.Table.Columns.Select(c=>(c.Scalar,c.CurrentDefault?.Value)).SequenceEqual(restored.Scope.Effect.Table.Columns.Select(c=>(c.Scalar,c.CurrentDefault?.Value)))&&
            NativeScalarWitness.SameValues(BroadFillRows(target),BroadFillRows(restored));
    private static F.Rule? BindBroadFillEffect(BroadFillRead source,BroadFillRead target,BroadFillRead owner)
        =>SameBroadFillMetadata(target,owner)&&owner.Permissions is not null&&owner.Rows is not null&&OwnedBroadFillTable(owner) is {} owned?
            F.Describe(source.Scope.Effect,owned,target.Scope.Selected,owner.Permissions,owner.Rows):null;
    private static ImmutableArray<string> BroadFillCommands(F.Rule rule)=>
        ["UPDATE ONLY "+Name(rule.Target.Table.Key)+" SET "+Q(rule.Column.Name)+" = DEFAULT WHERE "+Q(rule.Column.Name)+" IS NULL;",
         "ALTER TABLE ONLY "+Name(rule.Target.Table.Key)+" ALTER COLUMN "+Q(rule.Column.Name)+" SET NOT NULL;"];

    internal static async Task<BroadFillReview> PrepareBroadFillReviewAsync(Endpoint source,Endpoint target,Endpoint owner,Endpoint restore,Endpoint restoreOwner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
        RequireBroadFill(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(b)==ClusterEndpoint(bw)&&ClusterEndpoint(b)!=ClusterEndpoint(t)&&ClusterEndpoint(b)!=ClusterEndpoint(s)&&ClusterEndpoint(s)!=ClusterEndpoint(t)&&
            w.Username!=s.Username&&w.Username!=t.Username&&b.Username!=bw.Username&&selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&
            selection.SourceFingerprint==report.SourceFingerprint&&selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&
            selection.ObjectIds.Length==1,"pg_broad_fill_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireBroadFill(key is {Kind:ObjectKind.Column,Parent:not null},"pg_broad_fill_selection");
        var l=await ReadBroadFillEndpoint(s,key!,false,ct);var r=await ReadBroadFillEndpoint(t,key!,false,ct);
        var o=await ReadBroadFillEndpoint(w,key!,true,ct);var backup=await ReadBroadFillEndpoint(b,key!,false,ct);var bo=await ReadBroadFillEndpoint(bw,key!,true,ct);
        RequireBroadFill(SameBroadFillMetadata(r,o)&&SameBroadFillMetadata(backup,bo)&&l.Catalog.Fingerprint==report.SourceFingerprint&&r.Catalog.Fingerprint==report.TargetFingerprint&&
            l.Principal!=l.Scope.Physical.Environment.Owner&&r.Principal!=r.Scope.Physical.Environment.Owner&&o.Principal==r.Scope.Physical.Environment.Owner&&
            backup.Principal!=backup.Scope.Physical.Environment.Owner&&bo.Principal==backup.Scope.Physical.Environment.Owner&&
            DistinctIdentityDatabases(l.Scope.Physical.Environment.Database,backup.Scope.Physical.Environment.Database)&&SameBroadFillRestore(o,bo),"pg_broad_fill_restore_review");
        var rule=BindBroadFillEffect(l,r,o);RequireBroadFill(rule is not null,"pg_broad_fill_effect");
        var expected=ExpectedDirectNull(report,key!);RequireBroadFill(expected is not null,"pg_broad_fill_expected");
        var locked=await CaptureFillLockedReader(t,null,r,ct);
        return new(report,selection,rule!,BroadFillCommands(rule!),expected!,l,r,o,backup,bo,locked);
    }
    private static bool BroadFillAfter(BroadFillReview review,CatalogSnapshot catalog,BroadFillRead actual,long updated)
        =>catalog.Fingerprint==review.Expected.Fingerprint&&actual.Permissions is not null&&actual.Rows is not null&&OwnedBroadFillTable(actual) is {} owned&&
            F.MatchesAfter(review.Effect,review.Source.Scope.Effect,owned,actual.Permissions,actual.Rows,updated);

    internal static async Task<BroadFillResult> ExecuteBroadFillAsync(BroadFillReview review,BroadFillApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,Endpoint restore,Endpoint restoreOwner,bool rollbackForQualification,CancellationToken ct)
    {
        bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_broad_fill_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
            var table=review.Target.Scope.Effect.Table.Key;var key=review.Target.Scope.Selected;
            RequireBroadFill(ClusterEndpoint(s)==review.Source.Scope.Physical.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Physical.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Physical.Endpoint&&
                ClusterEndpoint(b)==review.Restore.Scope.Physical.Endpoint&&ClusterEndpoint(bw)==review.RestoreOwner.Scope.Physical.Endpoint&&s.Username==review.Source.Principal&&
                t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&b.Username==review.Restore.Principal&&bw.Username==review.RestoreOwner.Principal&&
                w.Username!=s.Username&&w.Username!=t.Username,"pg_broad_fill_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameBroadFillRead(review.Source,await ReadBroadFillEndpoint(s,key,false,token));
            async Task<bool> RestoreUnchanged(CancellationToken token)=>SameBroadFillRead(review.Restore,await ReadBroadFillEndpoint(b,key,false,token))&&
                SameBroadFillRead(review.RestoreOwner,await ReadBroadFillEndpoint(bw,key,true,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameBroadFillRead(review.Target,await ReadBroadFillEndpoint(t,key,false,token))&&
                (!includeRows||SameBroadFillRead(review.Owner,await ReadBroadFillEndpoint(w,key,true,token)));
            if(!await SourceUnchanged(ct)||!await RestoreUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_broad_fill_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";
                RequireBroadFill(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Physical.Environment,table.Schema,ct)==review.Owner.Principal,"pg_broad_fill_owner");
                stage="locked_catalog";var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadBroadFillScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadNullPrivileges(db,tx,before.AclScope,ct);var rows=before is null?null:await ReadBroadFillRows(db,tx,before,ct);
                RequireBroadFill(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    BroadFillHash(before)==BroadFillHash(review.Target.Scope),"pg_broad_fill_locked_before");
                stage="locked_source";RequireBroadFill(await SourceUnchanged(ct),"pg_broad_fill_locked_source");
                stage="locked_restore";RequireBroadFill(await RestoreUnchanged(ct),"pg_broad_fill_locked_restore");
                stage="locked_independent_target";RequireBroadFill(await MatchesFillLockedReader(t,review.Locked,review.Target.Principal,review.Target.Catalog.Fingerprint,ct),"pg_broad_fill_locked_independent_target");
                stage="locked_canonical";
                var ownerRead=new BroadFillRead(catalog,before!,review.Owner.Principal,p,rows);
                var canonical=BindBroadFillEffect(review.Source,review.Target,ownerRead);
                RequireBroadFill(canonical is not null&&canonical.Digest==review.Effect.Digest&&BroadFillCommands(canonical).SequenceEqual(review.Commands),"pg_broad_fill_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="update";int changed;sent=true;
                await using(var q=new NpgsqlCommand(review.Commands[0],db,tx){CommandTimeout=45})changed=await q.ExecuteNonQueryAsync(ct);
                RequireBroadFill(changed==review.Effect.NullCount,"pg_broad_fill_exact_count");
                stage="set_not_null";await using(var q=new NpgsqlCommand(review.Commands[1],db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadBroadFillScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadNullPrivileges(db,tx,after.AclScope,ct);var afterRows=after is null?null:await ReadBroadFillRows(db,tx,after,ct);
                RequireBroadFill(after is not null&&afterP is not null&&afterRows is not null&&
                    BroadFillAfter(review,afterCatalog,new(afterCatalog,after,review.Owner.Principal,afterP,afterRows),changed)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Physical.Environment,table.Schema,ct)==review.Owner.Principal&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct)&&await RestoreUnchanged(ct),"pg_broad_fill_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireBroadFill(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_broad_fill_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token)||!await RestoreUnchanged(token))return new("unknown","pg_broad_fill_baseline_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_broad_fill_rollback_verified"):new("unknown","pg_broad_fill_rollback_readback");
                var actual=await ReadBroadFillEndpoint(t,key,false,token);var actualOwner=await ReadBroadFillEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameBroadFillMetadata(actual,actualOwner)&&
                    BroadFillHash(actual.Scope)==BroadFillHash(after!)&&BroadFillAfter(review,actual.Catalog,actualOwner,changed)
                    ?new("committed","pg_broad_fill_commit_verified"):new("unknown","pg_broad_fill_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_broad_fill_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_broad_fill_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await RestoreUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_broad_fill_rollback_verified:"+stage):new("unknown","pg_broad_fill_rollback_readback:"+stage);}
                catch{return new("unknown","pg_broad_fill_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_broad_fill_completion_unconfirmed"):new("rejected","pg_broad_fill_preflight");}
    }
}
