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
    internal sealed record FillNativeRead(CatalogSnapshot Catalog,FillNativeScope Scope,string Principal,N.Privileges? Permissions,E.RowCapture? Rows);
    internal sealed record FillNativeApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool ExistingRowsConfirmed);
    internal sealed record FillNativeResult(string State,string Code);
    internal sealed class FillNativeReview
    {
        private int consumed;
        internal FillNativeReview(ComparisonReport report,SelectionRequest selection,F.Rule effect,ImmutableArray<string> commands,CatalogSnapshot expected,
            FillNativeRead source,FillNativeRead target,FillNativeRead owner,FillNativeRead restore,FillNativeRead restoreOwner,FillProductLockedReader locked)
        {
            Report=report;Selection=selection;Effect=effect;Commands=commands;Expected=expected;
            Source=source;Target=target;Owner=owner;Restore=restore;RestoreOwner=restoreOwner;Locked=locked;
            Hash=FillHash(new{Scope="pg_native_null_fill_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,effect.Digest,commands,Expected=expected.Fingerprint,Source=FillReadDigest(source),Target=FillReadDigest(target),
                Owner=FillReadDigest(owner),Restore=FillReadDigest(restore),RestoreOwner=FillReadDigest(restoreOwner),TargetJournal=locked.Digest});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal F.Rule Effect{get;}
        internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot Expected{get;}
        internal FillNativeRead Source{get;}
        internal FillNativeRead Target{get;}
        internal FillNativeRead Owner{get;}
        internal FillNativeRead Restore{get;}
        internal FillNativeRead RestoreOwner{get;}
        internal FillProductLockedReader Locked{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL native null fill qualification review (redacted)";
    }
    private static void RequireNativeFill(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact native NULL fill proof required. Recompare.");}
    private static string FillReadDigest(FillNativeRead r)=>FillHash(new{r.Catalog.Fingerprint,r.Scope,r.Principal,
        Permissions=r.Permissions is null?null:N.PermissionDigest(r.Permissions,r.Scope.Table.ColumnCount),Rows=r.Rows?.NativeEvidenceSha256});
    private static bool SameFillRead(FillNativeRead a,FillNativeRead b)=>FillReadDigest(a)==FillReadDigest(b);
    private static bool SameFillMetadata(FillNativeRead a,FillNativeRead b)=>a.Catalog.Fingerprint==b.Catalog.Fingerprint&&FillHash(a.Scope)==FillHash(b.Scope);
    private static NativeScalarRowWitness FillRows(FillNativeRead r)=>NativeScalarWitness.Capture(r.Scope.Table.Columns.Select(c=>c.Scalar).ToImmutableArray(),r.Rows!.Values);
    private static E.Table? OwnedFillTable(FillNativeRead r)=>r.Permissions is not null&&N.PermissionDigest(r.Permissions,r.Scope.Table.ColumnCount) is {} permission?
        r.Scope.Table with{PermissionStateSha256=permission}:null;

    private static async Task<FillNativeRead> ReadFillNativeEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey selected,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireNativeFill(principal==b.Username,"pg_native_fill_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadFillNativeScope(db,tx,selected,catalog,ct);
        RequireNativeFill(scope is not null&&scope.Endpoint==ClusterEndpoint(b)&&(!ownerRows||principal==scope.Environment.Owner),"pg_native_fill_scope");
        var p=ownerRows?await ReadNullPrivileges(db,tx,scope!.PermissionsScope,ct):null;
        var rows=ownerRows?await ReadFillNativeRows(db,tx,scope!,ct):null;
        RequireNativeFill(!ownerRows||p is not null&&rows is not null&&N.PermissionDigest(p,scope!.Table.ColumnCount) is not null,"pg_native_fill_owner_observation");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,p,rows);
    }
    private static bool SameFillRestore(FillNativeRead target,FillNativeRead restored)
        =>DistinctIdentityDatabases(target.Scope.Environment.Database,restored.Scope.Environment.Database)&&
            target.Scope.Table.Key==restored.Scope.Table.Key&&target.Scope.Table.LogicalNonColumnShapeSha256==restored.Scope.Table.LogicalNonColumnShapeSha256&&
            target.Scope.Table.Columns.Select(c=>(c.Scalar,c.CurrentDefault?.Literal)).SequenceEqual(restored.Scope.Table.Columns.Select(c=>(c.Scalar,c.CurrentDefault?.Literal)))&&
            NativeScalarWitness.SameValues(FillRows(target),FillRows(restored));
    private static F.Rule? BindFillEffect(FillNativeRead source,FillNativeRead target,FillNativeRead owner)
        =>SameFillMetadata(target,owner)&&owner.Permissions is not null&&owner.Rows is not null&&OwnedFillTable(owner) is {} owned?
            F.Describe(source.Scope.Table,owned,target.Scope.Selected,owner.Permissions,owner.Rows):null;
    private static ImmutableArray<string> FillNativeCommands(F.Rule rule)=>
        ["UPDATE ONLY "+Name(rule.Target.Key)+" SET "+Q(rule.Column.Name)+" = DEFAULT WHERE "+Q(rule.Column.Name)+" IS NULL;",
         "ALTER TABLE ONLY "+Name(rule.Target.Key)+" ALTER COLUMN "+Q(rule.Column.Name)+" SET NOT NULL;"];

    internal static async Task<FillNativeReview> PrepareNativeFillReviewAsync(Endpoint source,Endpoint target,Endpoint owner,Endpoint restore,Endpoint restoreOwner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
        RequireNativeFill(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(b)==ClusterEndpoint(bw)&&ClusterEndpoint(b)!=ClusterEndpoint(t)&&ClusterEndpoint(b)!=ClusterEndpoint(s)&&ClusterEndpoint(s)!=ClusterEndpoint(t)&&
            w.Username!=s.Username&&w.Username!=t.Username&&b.Username!=bw.Username&&selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&
            selection.SourceFingerprint==report.SourceFingerprint&&selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&
            selection.ObjectIds.Length==1,"pg_native_fill_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireNativeFill(key is {Kind:ObjectKind.Column,Parent:not null},"pg_native_fill_selection");
        var l=await ReadFillNativeEndpoint(s,key!,false,ct);var r=await ReadFillNativeEndpoint(t,key!,false,ct);
        var o=await ReadFillNativeEndpoint(w,key!,true,ct);var backup=await ReadFillNativeEndpoint(b,key!,false,ct);var bo=await ReadFillNativeEndpoint(bw,key!,true,ct);
        RequireNativeFill(SameFillMetadata(r,o)&&SameFillMetadata(backup,bo)&&l.Catalog.Fingerprint==report.SourceFingerprint&&r.Catalog.Fingerprint==report.TargetFingerprint&&
            l.Principal!=l.Scope.Environment.Owner&&r.Principal!=r.Scope.Environment.Owner&&o.Principal==r.Scope.Environment.Owner&&
            backup.Principal!=backup.Scope.Environment.Owner&&bo.Principal==backup.Scope.Environment.Owner&&
            DistinctIdentityDatabases(l.Scope.Environment.Database,backup.Scope.Environment.Database)&&SameFillRestore(o,bo),"pg_native_fill_restore_review");
        var rule=BindFillEffect(l,r,o);RequireNativeFill(rule is not null,"pg_native_fill_effect");
        var expected=ExpectedDirectNull(report,key!);RequireNativeFill(expected is not null,"pg_native_fill_expected");
        var locked=await CaptureFillLockedReader(t,r,null,ct);
        return new(report,selection,rule!,FillNativeCommands(rule!),expected!,l,r,o,backup,bo,locked);
    }
    private static bool FillAfter(FillNativeReview review,CatalogSnapshot catalog,FillNativeRead actual,long updated)
        =>catalog.Fingerprint==review.Expected.Fingerprint&&actual.Permissions is not null&&actual.Rows is not null&&OwnedFillTable(actual) is {} owned&&
            F.MatchesAfter(review.Effect,review.Source.Scope.Table,owned,actual.Permissions,actual.Rows,updated);

    internal static async Task<FillNativeResult> ExecuteNativeFillAsync(FillNativeReview review,FillNativeApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,Endpoint restore,Endpoint restoreOwner,bool rollbackForQualification,CancellationToken ct)
    {
        bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_native_fill_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
            var table=review.Target.Scope.Table.Key;var key=review.Target.Scope.Selected;
            RequireNativeFill(ClusterEndpoint(s)==review.Source.Scope.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Endpoint&&
                ClusterEndpoint(b)==review.Restore.Scope.Endpoint&&ClusterEndpoint(bw)==review.RestoreOwner.Scope.Endpoint&&s.Username==review.Source.Principal&&
                t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&b.Username==review.Restore.Principal&&bw.Username==review.RestoreOwner.Principal&&
                w.Username!=s.Username&&w.Username!=t.Username,"pg_native_fill_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameFillRead(review.Source,await ReadFillNativeEndpoint(s,key,false,token));
            async Task<bool> RestoreUnchanged(CancellationToken token)=>SameFillRead(review.Restore,await ReadFillNativeEndpoint(b,key,false,token))&&
                SameFillRead(review.RestoreOwner,await ReadFillNativeEndpoint(bw,key,true,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameFillRead(review.Target,await ReadFillNativeEndpoint(t,key,false,token))&&
                (!includeRows||SameFillRead(review.Owner,await ReadFillNativeEndpoint(w,key,true,token)));
            if(!await SourceUnchanged(ct)||!await RestoreUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_native_fill_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";
                RequireNativeFill(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal,"pg_native_fill_owner");
                stage="locked_catalog";var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadFillNativeScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadNullPrivileges(db,tx,before.PermissionsScope,ct);var rows=before is null?null:await ReadFillNativeRows(db,tx,before,ct);
                RequireNativeFill(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    FillHash(before)==FillHash(review.Target.Scope),"pg_native_fill_locked_before");
                stage="locked_source";RequireNativeFill(await SourceUnchanged(ct),"pg_native_fill_locked_source");
                stage="locked_restore";RequireNativeFill(await RestoreUnchanged(ct),"pg_native_fill_locked_restore");
                stage="locked_independent_target";RequireNativeFill(await MatchesFillLockedReader(t,review.Locked,review.Target.Principal,review.Target.Catalog.Fingerprint,ct),"pg_native_fill_locked_independent_target");
                stage="locked_canonical";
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
                    FillAfter(review,afterCatalog,new(afterCatalog,after,review.Owner.Principal,afterP,afterRows),changed)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct)&&await RestoreUnchanged(ct),"pg_native_fill_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireNativeFill(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_native_fill_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token)||!await RestoreUnchanged(token))return new("unknown","pg_native_fill_baseline_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_native_fill_rollback_verified"):new("unknown","pg_native_fill_rollback_readback");
                var actual=await ReadFillNativeEndpoint(t,key,false,token);var actualOwner=await ReadFillNativeEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameFillMetadata(actual,actualOwner)&&
                    FillHash(actual.Scope)==FillHash(after!)&&FillAfter(review,actual.Catalog,actualOwner,changed)
                    ?new("committed","pg_native_fill_commit_verified"):new("unknown","pg_native_fill_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_native_fill_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_native_fill_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await RestoreUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_native_fill_rollback_verified:"+stage):new("unknown","pg_native_fill_rollback_readback:"+stage);}
                catch{return new("unknown","pg_native_fill_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_native_fill_completion_unconfirmed"):new("rejected","pg_native_fill_preflight");}
    }
}
