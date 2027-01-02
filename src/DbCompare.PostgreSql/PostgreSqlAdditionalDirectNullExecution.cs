using System.Data;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record AdditionalDirectNullRead(CatalogSnapshot Catalog,B.Scope Scope,string Principal,N.Privileges? Permissions,B.Rows? Rows);
    internal sealed record AdditionalDirectNullApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record AdditionalDirectNullResult(string State,string Code);
    internal sealed class AdditionalDirectNullReview
    {
        private int consumed;
        internal AdditionalDirectNullReview(ComparisonReport report,SelectionRequest selection,B.Rule rule,string sql,CatalogSnapshot expected,
            AdditionalDirectNullRead source,AdditionalDirectNullRead target,AdditionalDirectNullRead owner,AdditionalDirectNullRead restore,AdditionalDirectNullRead restoreOwner)
        {
            Report=report;Selection=selection;Rule=rule;Sql=sql;Expected=expected;Source=source;Target=target;Owner=owner;Restore=restore;RestoreOwner=restoreOwner;
            Hash=AdditionalDirectHash(new{Scope="pg_additional_direct_null_native_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,rule.Digest,sql,Expected=expected.Fingerprint,Source=AdditionalDirectReadDigest(source),Target=AdditionalDirectReadDigest(target),
                Owner=AdditionalDirectReadDigest(owner),Restore=AdditionalDirectReadDigest(restore),RestoreOwner=AdditionalDirectReadDigest(restoreOwner)});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal B.Rule Rule{get;}
        internal string Sql{get;}
        internal CatalogSnapshot Expected{get;}
        internal AdditionalDirectNullRead Source{get;}
        internal AdditionalDirectNullRead Target{get;}
        internal AdditionalDirectNullRead Owner{get;}
        internal AdditionalDirectNullRead Restore{get;}
        internal AdditionalDirectNullRead RestoreOwner{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL additional direct nullability qualification review (redacted)";
    }
    private static void RequireAdditionalDirect(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact additional native direct nullability proof required. Recompare.");}
    private static string AdditionalDirectReadDigest(AdditionalDirectNullRead r)=>AdditionalDirectHash(new{r.Catalog.Fingerprint,r.Scope,r.Principal,
        Permissions=r.Permissions is null?null:N.PermissionDigest(r.Permissions,r.Scope.Native.Columns.Length),Rows=r.Rows?.NativeEvidenceSha256});
    private static bool SameAdditionalDirectRead(AdditionalDirectNullRead a,AdditionalDirectNullRead b)=>AdditionalDirectReadDigest(a)==AdditionalDirectReadDigest(b);
    private static bool SameAdditionalDirectMetadata(AdditionalDirectNullRead a,AdditionalDirectNullRead b)=>a.Catalog.Fingerprint==b.Catalog.Fingerprint&&B.ScopeDigest(a.Scope)==B.ScopeDigest(b.Scope);

    private static async Task<AdditionalDirectNullRead> ReadAdditionalDirectEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey selected,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireAdditionalDirect(principal==b.Username,"pg_additional_direct_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadAdditionalDirectScope(db,tx,selected,catalog,ct);
        RequireAdditionalDirect(scope is not null&&scope.Native.Endpoint==ClusterEndpoint(b)&&(!ownerRows||principal==scope.Native.Environment.Owner),"pg_additional_direct_scope");
        var p=ownerRows?await ReadAdditionalDirectPrivileges(db,tx,scope!,ct):null;
        var rows=ownerRows?await ReadAdditionalDirectRows(db,tx,scope!,ct):null;
        RequireAdditionalDirect(!ownerRows||p is not null&&rows is not null&&N.PermissionDigest(p,scope!.Native.Columns.Length) is not null,"pg_additional_direct_owner_observation");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,p,rows);
    }
    private static bool SameAdditionalDirectRestore(AdditionalDirectNullRead target,AdditionalDirectNullRead restored)
        =>DistinctIdentityDatabases(target.Scope.Native.Environment.Database,restored.Scope.Native.Environment.Database)&&
            target.Scope.Native.Table==restored.Scope.Native.Table&&target.Scope.LogicalShape==restored.Scope.LogicalShape&&
            target.Scope.Native.Columns.Select(c=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Common,c.Extra)).SequenceEqual(
                restored.Scope.Native.Columns.Select(c=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Common,c.Extra)))&&
            S.SameValues(target.Rows?.Witness,restored.Rows?.Witness)&&target.Rows?.SelectedNullCount==restored.Rows?.SelectedNullCount;
    private static B.Rule? BuildAdditionalDirect(AdditionalDirectNullRead source,AdditionalDirectNullRead target,AdditionalDirectNullRead owner)
        =>SameAdditionalDirectMetadata(target,owner)&&owner.Permissions is not null&&owner.Rows is not null?
            B.Describe(source.Scope,target.Scope,owner.Permissions,owner.Rows):null;
    private static string AdditionalDirectSql(B.Rule r)=>"ALTER TABLE ONLY "+Name(r.Target.Native.Table)+" ALTER COLUMN "+Q(r.Target.Selected.Name)+(r.Tightens?" SET NOT NULL;":" DROP NOT NULL;");

    internal static async Task<AdditionalDirectNullReview> PrepareAdditionalDirectReviewAsync(Endpoint source,Endpoint target,Endpoint owner,Endpoint restore,Endpoint restoreOwner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
        RequireAdditionalDirect(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(b)==ClusterEndpoint(bw)&&ClusterEndpoint(b)!=ClusterEndpoint(t)&&ClusterEndpoint(b)!=ClusterEndpoint(s)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&b.Username!=bw.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length==1,"pg_additional_direct_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireAdditionalDirect(key is {Kind:ObjectKind.Column,Parent:not null},"pg_additional_direct_selection");
        var a=await ReadAdditionalDirectEndpoint(s,key!,false,ct);var d=await ReadAdditionalDirectEndpoint(t,key!,false,ct);
        var o=await ReadAdditionalDirectEndpoint(w,key!,true,ct);var r=await ReadAdditionalDirectEndpoint(b,key!,false,ct);var ro=await ReadAdditionalDirectEndpoint(bw,key!,true,ct);
        RequireAdditionalDirect(SameAdditionalDirectMetadata(d,o)&&SameAdditionalDirectMetadata(r,ro)&&a.Catalog.Fingerprint==report.SourceFingerprint&&d.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Scope.Native.Environment.Owner&&d.Principal!=d.Scope.Native.Environment.Owner&&o.Principal==d.Scope.Native.Environment.Owner&&
            r.Principal!=r.Scope.Native.Environment.Owner&&ro.Principal==r.Scope.Native.Environment.Owner&&
            DistinctIdentityDatabases(a.Scope.Native.Environment.Database,r.Scope.Native.Environment.Database)&&SameAdditionalDirectRestore(o,ro),"pg_additional_direct_restore_review");
        var rule=BuildAdditionalDirect(a,d,o);RequireAdditionalDirect(rule is not null,"pg_additional_direct_rule_no_fill");
        var expected=ExpectedDirectNull(report,key!);RequireAdditionalDirect(expected is not null,"pg_additional_direct_expected");
        return new(report,selection,rule!,AdditionalDirectSql(rule!),expected!,a,d,o,r,ro);
    }

    internal static async Task<AdditionalDirectNullResult> ExecuteAdditionalDirectNativeAsync(AdditionalDirectNullReview review,AdditionalDirectNullApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,Endpoint restore,Endpoint restoreOwner,bool rollbackForQualification,CancellationToken ct)
    {
        bool sent=false;
        if(AdditionalDirectNullNativeGatePassed||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_additional_direct_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
            var table=review.Target.Scope.Native.Table;var key=review.Target.Scope.Selected;
            RequireAdditionalDirect(ClusterEndpoint(s)==review.Source.Scope.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Native.Endpoint&&
                ClusterEndpoint(b)==review.Restore.Scope.Native.Endpoint&&ClusterEndpoint(bw)==review.RestoreOwner.Scope.Native.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&
                b.Username==review.Restore.Principal&&bw.Username==review.RestoreOwner.Principal&&w.Username!=s.Username&&w.Username!=t.Username,"pg_additional_direct_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameAdditionalDirectRead(review.Source,await ReadAdditionalDirectEndpoint(s,key,false,token));
            async Task<bool> RestoreUnchanged(CancellationToken token)=>SameAdditionalDirectRead(review.Restore,await ReadAdditionalDirectEndpoint(b,key,false,token))&&
                SameAdditionalDirectRead(review.RestoreOwner,await ReadAdditionalDirectEndpoint(bw,key,true,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameAdditionalDirectRead(review.Target,await ReadAdditionalDirectEndpoint(t,key,false,token));
            // Separate owner read only before locking/after rollback, never
            // while the write transaction owns an exclusive table lock.
            async Task<bool> OriginalOwner(CancellationToken token)=>SameAdditionalDirectRead(review.Owner,await ReadAdditionalDirectEndpoint(w,key,true,token));
            if(!await SourceUnchanged(ct)||!await RestoreUnchanged(ct)||!await OriginalTarget(ct)||!await OriginalOwner(ct))return new("rejected","pg_additional_direct_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireAdditionalDirect(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Native.Environment,table.Schema,ct)==review.Owner.Principal,"pg_additional_direct_owner");
                var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadAdditionalDirectScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadAdditionalDirectPrivileges(db,tx,before,ct);var rows=before is null?null:await ReadAdditionalDirectRows(db,tx,before,ct);
                RequireAdditionalDirect(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    B.ScopeDigest(before)==B.ScopeDigest(review.Target.Scope)&&await SourceUnchanged(ct)&&await RestoreUnchanged(ct)&&await OriginalTarget(ct),"pg_additional_direct_locked_before");
                var canonical=BuildAdditionalDirect(review.Source,review.Target,new(catalog,before!,review.Owner.Principal,p,rows));
                RequireAdditionalDirect(canonical is not null&&canonical.Digest==review.Rule.Digest&&AdditionalDirectSql(canonical)==review.Sql,"pg_additional_direct_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";sent=true;await using(var q=new NpgsqlCommand(review.Sql,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadAdditionalDirectScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadAdditionalDirectPrivileges(db,tx,after,ct);var afterRows=after is null?null:await ReadAdditionalDirectRows(db,tx,after,ct);
                RequireAdditionalDirect(after is not null&&afterP is not null&&afterRows is not null&&afterCatalog.Fingerprint==review.Expected.Fingerprint&&
                    B.MatchesAfter(review.Rule,review.Source.Scope,after,afterP,afterRows)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Native.Environment,table.Schema,ct)==review.Owner.Principal&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct)&&await RestoreUnchanged(ct),"pg_additional_direct_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireAdditionalDirect(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_additional_direct_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token)||!await RestoreUnchanged(token))return new("unknown","pg_additional_direct_baseline_readback");
                if(rollbackForQualification)return await OriginalTarget(token)&&await OriginalOwner(token)?new("rolled_back","pg_additional_direct_rollback_verified"):new("unknown","pg_additional_direct_rollback_readback");
                var actual=await ReadAdditionalDirectEndpoint(t,key,false,token);var actualOwner=await ReadAdditionalDirectEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameAdditionalDirectMetadata(actual,actualOwner)&&
                    actual.Catalog.Fingerprint==review.Expected.Fingerprint&&B.ScopeDigest(actual.Scope)==B.ScopeDigest(after!)&&
                    B.MatchesAfter(review.Rule,review.Source.Scope,actual.Scope,actualOwner.Permissions!,actualOwner.Rows!)
                    ?new("committed","pg_additional_direct_commit_verified"):new("unknown","pg_additional_direct_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_additional_direct_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_additional_direct_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await RestoreUnchanged(deadline.Token)&&
                    await OriginalTarget(deadline.Token)&&await OriginalOwner(deadline.Token)?new("rolled_back","pg_additional_direct_rollback_verified:"+stage):
                    new("unknown","pg_additional_direct_rollback_readback:"+stage);}
                catch{return new("unknown","pg_additional_direct_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_additional_direct_completion_unconfirmed"):new("rejected","pg_additional_direct_preflight");}
    }
}
