using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;
using F=DbCompare.PostgreSql.PostgreSqlAdditionalNullFillEffect;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;

namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    internal sealed record AdditionalFillRead(CatalogSnapshot Catalog,F.Scope Scope,string Principal,N.Privileges? Permissions,E.Rows? Rows);
    internal sealed record AdditionalFillLocked(ReadOnlyCatalogJournal Journal,string ScopeSha256,string Digest);
    internal sealed record AdditionalFillApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool ExistingRowsConfirmed);
    internal sealed record AdditionalFillResult(string State,string Code);
    internal sealed class AdditionalFillReview
    {
        private int consumed;
        internal AdditionalFillReview(ComparisonReport report,SelectionRequest selection,F.Rule rule,ImmutableArray<string> commands,CatalogSnapshot expected,
            AdditionalFillRead source,AdditionalFillRead target,AdditionalFillRead owner,AdditionalFillRead restore,AdditionalFillRead restoreOwner,AdditionalFillLocked locked)
        {
            Report=report;Selection=selection;Rule=rule;Commands=commands;Expected=expected;Source=source;Target=target;Owner=owner;Restore=restore;RestoreOwner=restoreOwner;Locked=locked;
            Hash=AdditionalFillHash(new{Scope="pg_additional_fill_native_review_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,rule.Digest,commands,Expected=expected.Fingerprint,Source=AdditionalFillReadDigest(source),Target=AdditionalFillReadDigest(target),
                Owner=AdditionalFillReadDigest(owner),Restore=AdditionalFillReadDigest(restore),RestoreOwner=AdditionalFillReadDigest(restoreOwner),Locked=locked.Digest});
        }
        internal ComparisonReport Report{get;}internal SelectionRequest Selection{get;}internal F.Rule Rule{get;}internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot Expected{get;}internal AdditionalFillRead Source{get;}internal AdditionalFillRead Target{get;}internal AdditionalFillRead Owner{get;}
        internal AdditionalFillRead Restore{get;}internal AdditionalFillRead RestoreOwner{get;}internal AdditionalFillLocked Locked{get;}internal string Hash{get;}
        internal bool CanApply=>false;internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL additional existing DEFAULT NULL fill qualification (redacted)";
    }
    private static string AdditionalFillHash(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    private static void RequireAdditionalFill(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact native additional DEFAULT fill proof required. Recompare.");}
    private static string AdditionalFillReadDigest(AdditionalFillRead r)=>AdditionalFillHash(new{r.Catalog.Fingerprint,r.Scope,r.Principal,
        Permissions=r.Permissions is null?null:N.PermissionDigest(r.Permissions,r.Scope.Shape.Native.Columns.Length),Rows=r.Rows?.NativeEvidenceSha256});
    private static bool SameAdditionalFillRead(AdditionalFillRead a,AdditionalFillRead b)=>AdditionalFillReadDigest(a)==AdditionalFillReadDigest(b);
    private static bool SameAdditionalFillMetadata(AdditionalFillRead a,AdditionalFillRead b)=>a.Catalog.Fingerprint==b.Catalog.Fingerprint&&F.ScopeDigest(a.Scope)==F.ScopeDigest(b.Scope);
    private static async Task<AdditionalFillRead> ReadAdditionalFillEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey selected,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireAdditionalFill(principal==b.Username,"pg_additional_fill_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadAdditionalFillScope(db,tx,selected,catalog,ct);
        RequireAdditionalFill(scope is not null&&scope.Shape.Native.Endpoint==ClusterEndpoint(b)&&(!ownerRows||principal==scope.Shape.Native.Environment.Owner),"pg_additional_fill_scope");
        var p=ownerRows?await ReadAdditionalDirectPrivileges(db,tx,scope!.Shape,ct):null;
        var rows=ownerRows?await ReadAdditionalDirectRows(db,tx,scope!.Shape,ct):null;
        RequireAdditionalFill(!ownerRows||p is not null&&rows is not null&&N.PermissionDigest(p,scope!.Shape.Native.Columns.Length) is not null,"pg_additional_fill_owner_observation");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,p,rows);
    }
    private static bool SameAdditionalFillRestore(AdditionalFillRead target,AdditionalFillRead restored)=>
        DistinctIdentityDatabases(target.Scope.Shape.Native.Environment.Database,restored.Scope.Shape.Native.Environment.Database)&&
        F.SameLogical(target.Scope,restored.Scope)&&target.Scope.Shape.Native.Columns.Select(c=>c.Nullable).SequenceEqual(restored.Scope.Shape.Native.Columns.Select(c=>c.Nullable))&&
        S.SameValues(target.Rows?.Witness,restored.Rows?.Witness)&&target.Rows?.SelectedNullCount==restored.Rows?.SelectedNullCount;
    private static F.Rule? BindAdditionalFillEffect(AdditionalFillRead source,AdditionalFillRead target,AdditionalFillRead owner)=>
        SameAdditionalFillMetadata(target,owner)&&owner.Permissions is not null&&owner.Rows is not null?F.Describe(source.Scope,target.Scope,owner.Permissions,owner.Rows):null;
    private static ImmutableArray<string> AdditionalFillCommands(F.Rule r)=>
        ["UPDATE ONLY "+Name(r.Target.Shape.Native.Table)+" SET "+Q(r.Target.Shape.Selected.Name)+" = DEFAULT WHERE "+Q(r.Target.Shape.Selected.Name)+" IS NULL;",
         "ALTER TABLE ONLY "+Name(r.Target.Shape.Native.Table)+" ALTER COLUMN "+Q(r.Target.Shape.Selected.Name)+" SET NOT NULL;"];
    private static string AdditionalFillLockedDigest(ReadOnlyCatalogJournal journal,string shape)=>AdditionalFillHash(new{Scope="pg_additional_fill_locked_v1",journal.Digest,shape});
    private static async Task<AdditionalFillLocked> CaptureAdditionalFillLocked(NpgsqlConnectionStringBuilder b,AdditionalFillRead expected,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        RequireAdditionalFill(await RelatedSchemaPrincipal(db,tx,false,ct)==expected.Principal,"pg_additional_fill_locked_reader");
        var journal=await CaptureReadOnlyCatalogJournal(db,tx,ct);
        var scope=expected.Scope.Shape;var catalog=await CatalogInTransaction(db,tx,ct);var actual=await ReadAdditionalFillScope(db,tx,scope.Selected,catalog,ct);
        RequireAdditionalFill(journal is not null&&journal.Fingerprint==expected.Catalog.Fingerprint&&journal.Endpoint==scope.Native.Endpoint&&journal.Physical==scope.Native.Environment.Database&&
            catalog.Fingerprint==expected.Catalog.Fingerprint&&actual is not null&&F.ScopeDigest(actual)==F.ScopeDigest(expected.Scope),"pg_additional_fill_locked_journal");
        var digest=E.ScopeDigest(scope);await tx.CommitAsync(ct);return new(journal!,digest,AdditionalFillLockedDigest(journal!,digest));
    }
    internal static async Task<bool> MatchesAdditionalFillLocked(NpgsqlConnectionStringBuilder b,AdditionalFillRead expected,AdditionalFillLocked locked,CancellationToken ct)
    {
        var scope=expected.Scope.Shape;
        if(expected.Principal!=b.Username||b.Username==scope.Native.Environment.Owner||scope.Native.Endpoint!=ClusterEndpoint(b)||
            locked.Journal.Fingerprint!=expected.Catalog.Fingerprint||locked.Journal.Endpoint!=scope.Native.Endpoint||locked.Journal.Physical!=scope.Native.Environment.Database||
            locked.ScopeSha256!=E.ScopeDigest(scope)||locked.Digest!=AdditionalFillLockedDigest(locked.Journal,locked.ScopeSha256))return false;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        if(await RelatedSchemaPrincipal(db,tx,false,ct)!=expected.Principal||!await locked.Journal.Matches(db,tx,ct))return false;
        // Independent reader may not deparse pg_attrdef while the writer
        // owns ACCESS EXCLUSIVE. Replay its read-only catalog journal and
        // freshly inspect native identity, raw attributes and revisions.
        var actual=await ObserveAdditionalDirectScope(db,tx,scope.Native.Table,ct,defaults:true);
        if(actual is not {} a||!SameAdditionalAppendScope(scope.Native,a.Native)||!scope.AttributeRevisions.SequenceEqual(a.Revisions)||
            !scope.AttributeInvariants.SequenceEqual(a.Invariants)||
            await NullRawDigest(db,tx,checked((uint)scope.Native.RelationOid),scope.Native.Columns.Single(c=>c.Key==scope.Selected).Ordinal,checked((uint)(scope.Native.Toast?.Oid??0)),ct)!=scope.OtherRaw)return false;
        await tx.CommitAsync(ct);return true;
    }
    internal static async Task<AdditionalFillReview> PrepareAdditionalFillReviewAsync(Endpoint source,Endpoint target,Endpoint owner,Endpoint restore,Endpoint restoreOwner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
        RequireAdditionalFill(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(b)==ClusterEndpoint(bw)&&ClusterEndpoint(b)!=ClusterEndpoint(t)&&ClusterEndpoint(b)!=ClusterEndpoint(s)&&ClusterEndpoint(s)!=ClusterEndpoint(t)&&
            w.Username!=s.Username&&w.Username!=t.Username&&b.Username!=bw.Username&&selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&
            selection.SourceFingerprint==report.SourceFingerprint&&selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&
            selection.ObjectIds.Length==1,"pg_additional_fill_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireAdditionalFill(key is {Kind:ObjectKind.Column,Parent:not null},"pg_additional_fill_selection");
        var l=await ReadAdditionalFillEndpoint(s,key!,false,ct);var r=await ReadAdditionalFillEndpoint(t,key!,false,ct);
        var o=await ReadAdditionalFillEndpoint(w,key!,true,ct);var backup=await ReadAdditionalFillEndpoint(b,key!,false,ct);var bo=await ReadAdditionalFillEndpoint(bw,key!,true,ct);
        RequireAdditionalFill(SameAdditionalFillMetadata(r,o)&&SameAdditionalFillMetadata(backup,bo)&&l.Catalog.Fingerprint==report.SourceFingerprint&&r.Catalog.Fingerprint==report.TargetFingerprint&&
            l.Principal!=l.Scope.Shape.Native.Environment.Owner&&r.Principal!=r.Scope.Shape.Native.Environment.Owner&&o.Principal==r.Scope.Shape.Native.Environment.Owner&&
            backup.Principal!=backup.Scope.Shape.Native.Environment.Owner&&bo.Principal==backup.Scope.Shape.Native.Environment.Owner&&
            DistinctIdentityDatabases(l.Scope.Shape.Native.Environment.Database,backup.Scope.Shape.Native.Environment.Database)&&SameAdditionalFillRestore(o,bo),"pg_additional_fill_restore_review");
        var rule=BindAdditionalFillEffect(l,r,o);RequireAdditionalFill(rule is not null,"pg_additional_fill_effect");
        var expected=ExpectedDirectNull(report,key!);RequireAdditionalFill(expected is not null,"pg_additional_fill_expected");
        var locked=await CaptureAdditionalFillLocked(t,r,ct);
        return new(report,selection,rule!,AdditionalFillCommands(rule!),expected!,l,r,o,backup,bo,locked);
    }
    private static bool AdditionalFillAfter(AdditionalFillReview review,CatalogSnapshot catalog,AdditionalFillRead actual,long updated)=>
        catalog.Fingerprint==review.Expected.Fingerprint&&actual.Permissions is not null&&actual.Rows is not null&&F.MatchesAfter(review.Rule,review.Source.Scope,actual.Scope,actual.Permissions,actual.Rows,updated);
    internal static async Task<AdditionalFillResult> ExecuteAdditionalFillAsync(AdditionalFillReview review,AdditionalFillApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,Endpoint restore,Endpoint restoreOwner,bool rollbackForQualification,CancellationToken ct)
    {
        bool sent=false;
        if(AdditionalNullFillNativeGatePassed||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.ExistingRowsConfirmed)
            return new("rejected","pg_additional_fill_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
            var table=review.Target.Scope.Shape.Native.Table;var key=review.Target.Scope.Shape.Selected;
            RequireAdditionalFill(ClusterEndpoint(s)==review.Source.Scope.Shape.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Shape.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Shape.Native.Endpoint&&
                ClusterEndpoint(b)==review.Restore.Scope.Shape.Native.Endpoint&&ClusterEndpoint(bw)==review.RestoreOwner.Scope.Shape.Native.Endpoint&&s.Username==review.Source.Principal&&
                t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&b.Username==review.Restore.Principal&&bw.Username==review.RestoreOwner.Principal&&
                w.Username!=s.Username&&w.Username!=t.Username,"pg_additional_fill_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameAdditionalFillRead(review.Source,await ReadAdditionalFillEndpoint(s,key,false,token));
            async Task<bool> RestoreUnchanged(CancellationToken token)=>SameAdditionalFillRead(review.Restore,await ReadAdditionalFillEndpoint(b,key,false,token))&&
                SameAdditionalFillRead(review.RestoreOwner,await ReadAdditionalFillEndpoint(bw,key,true,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameAdditionalFillRead(review.Target,await ReadAdditionalFillEndpoint(t,key,false,token))&&
                SameAdditionalFillRead(review.Owner,await ReadAdditionalFillEndpoint(w,key,true,token));
            if(!await SourceUnchanged(ct)||!await RestoreUnchanged(ct)||!await OriginalTarget(ct))return new("rejected","pg_additional_fill_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";
                RequireAdditionalFill(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Shape.Native.Environment,table.Schema,ct)==review.Owner.Principal,"pg_additional_fill_owner");
                stage="locked_catalog";var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadAdditionalFillScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadAdditionalDirectPrivileges(db,tx,before.Shape,ct);var rows=before is null?null:await ReadAdditionalDirectRows(db,tx,before.Shape,ct);
                RequireAdditionalFill(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    F.ScopeDigest(before)==F.ScopeDigest(review.Target.Scope),"pg_additional_fill_locked_before");
                stage="locked_source";RequireAdditionalFill(await SourceUnchanged(ct),"pg_additional_fill_locked_source");
                stage="locked_restore";RequireAdditionalFill(await RestoreUnchanged(ct),"pg_additional_fill_locked_restore");
                stage="locked_independent_target";RequireAdditionalFill(await MatchesAdditionalFillLocked(t,review.Target,review.Locked,ct),"pg_additional_fill_locked_independent_target");
                stage="locked_canonical";var canonical=BindAdditionalFillEffect(review.Source,review.Target,new(catalog,before!,review.Owner.Principal,p,rows));
                RequireAdditionalFill(canonical is not null&&canonical.Digest==review.Rule.Digest&&AdditionalFillCommands(canonical).SequenceEqual(review.Commands),"pg_additional_fill_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="update";int changed;sent=true;await using(var q=new NpgsqlCommand(review.Commands[0],db,tx){CommandTimeout=45})changed=await q.ExecuteNonQueryAsync(ct);
                RequireAdditionalFill(changed==review.Rule.NullCount,"pg_additional_fill_exact_count");
                stage="set_not_null";await using(var q=new NpgsqlCommand(review.Commands[1],db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadAdditionalFillScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadAdditionalDirectPrivileges(db,tx,after.Shape,ct);var afterRows=after is null?null:await ReadAdditionalDirectRows(db,tx,after.Shape,ct);
                RequireAdditionalFill(after is not null&&afterP is not null&&afterRows is not null,"pg_additional_fill_after_observation");
                stage="postcondition_effect";
                RequireAdditionalFill(AdditionalFillAfter(review,afterCatalog,new(afterCatalog,after!,review.Owner.Principal,afterP,afterRows),changed),"pg_additional_fill_postcondition");
                stage="postcondition_owner";RequireAdditionalFill(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Shape.Native.Environment,table.Schema,ct)==review.Owner.Principal,"pg_additional_fill_owner");
                stage="postcondition_transaction";RequireAdditionalFill(await MissingKeyTransaction(db,tx,ct)==transaction,"pg_additional_fill_transaction");
                stage="postcondition_baselines";RequireAdditionalFill(await SourceUnchanged(ct)&&await RestoreUnchanged(ct),"pg_additional_fill_baselines");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireAdditionalFill(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_additional_fill_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token)||!await RestoreUnchanged(token))return new("unknown","pg_additional_fill_baseline_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_additional_fill_rollback_verified"):new("unknown","pg_additional_fill_rollback_readback");
                var actual=await ReadAdditionalFillEndpoint(t,key,false,token);var actualOwner=await ReadAdditionalFillEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameAdditionalFillMetadata(actual,actualOwner)&&
                    F.ScopeDigest(actual.Scope)==F.ScopeDigest(after!)&&AdditionalFillAfter(review,actual.Catalog,actualOwner,changed)?
                    new("committed","pg_additional_fill_commit_verified"):new("unknown","pg_additional_fill_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_additional_fill_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_additional_fill_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await RestoreUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token)?
                    new("rolled_back","pg_additional_fill_rollback_verified:"+stage):new("unknown","pg_additional_fill_rollback_readback:"+stage);}
                catch{return new("unknown","pg_additional_fill_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_additional_fill_completion_unconfirmed"):new("rejected","pg_additional_fill_preflight");}
    }
}
