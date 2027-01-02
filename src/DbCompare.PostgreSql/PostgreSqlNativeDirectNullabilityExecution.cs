using System.Data;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlNativeScalarLink;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record DirectNullRead(CatalogSnapshot Catalog,NullNativeScope Scope,string Principal,N.Privileges? Permissions,NullNativeRows? Rows);
    internal sealed record DirectNullApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record DirectNullResult(string State,string Code);
    internal sealed class DirectNullReview
    {
        private int consumed;
        internal DirectNullReview(ComparisonReport report,SelectionRequest selection,B.NullabilityLink link,string sql,CatalogSnapshot expected,
            DirectNullRead source,DirectNullRead target,DirectNullRead owner,DirectNullRead restore,DirectNullRead restoreOwner)
        {
            Report=report;Selection=selection;Link=link;Sql=sql;Expected=expected;
            Source=source;Target=target;Owner=owner;Restore=restore;RestoreOwner=restoreOwner;
            Hash=NullHash(new{Kind="pg_native_direct_nullability_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,link.Digest,sql,Expected=expected.Fingerprint,Source=NullReadDigest(source),Target=NullReadDigest(target),
                Owner=NullReadDigest(owner),Restore=NullReadDigest(restore),RestoreOwner=NullReadDigest(restoreOwner)});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal B.NullabilityLink Link{get;}
        internal string Sql{get;}
        internal CatalogSnapshot Expected{get;}
        internal DirectNullRead Source{get;}
        internal DirectNullRead Target{get;}
        internal DirectNullRead Owner{get;}
        internal DirectNullRead Restore{get;}
        internal DirectNullRead RestoreOwner{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL native direct nullability qualification review (redacted)";
    }
    private static void RequireNativeNull(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact independent native direct nullability proof required. Recompare.");}
    private static string NullReadDigest(DirectNullRead r)=>NullHash(new{r.Catalog.Fingerprint,r.Scope,r.Principal,
        Permissions=r.Permissions is null?null:N.PermissionDigest(r.Permissions,r.Scope.Columns.Length),r.Rows});
    private static bool SameNullRead(DirectNullRead a,DirectNullRead b)=>NullReadDigest(a)==NullReadDigest(b);
    private static bool SameNullMetadata(DirectNullRead a,DirectNullRead b)=>a.Catalog.Fingerprint==b.Catalog.Fingerprint&&NullHash(a.Scope)==NullHash(b.Scope);

    private static async Task<DirectNullRead> ReadDirectNullEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey selected,bool ownerRows,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireNativeNull(principal==b.Username,"pg_direct_null_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadNullNativeScope(db,tx,selected,catalog,ct);
        RequireNativeNull(scope is not null&&scope.Endpoint==ClusterEndpoint(b)&&(!ownerRows||principal==scope.Environment.Owner),"pg_direct_null_scope");
        var p=ownerRows?await ReadNullPrivileges(db,tx,scope!,ct):null;
        var rows=ownerRows?await ReadNullNativeRows(db,tx,scope!,ct):null;
        RequireNativeNull(!ownerRows||p is not null&&rows is not null&&N.PermissionDigest(p,scope!.Columns.Length) is not null,"pg_direct_null_owner_observation");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,p,rows);
    }
    private static bool SameNullRestore(DirectNullRead target,DirectNullRead restored)=>DistinctIdentityDatabases(target.Scope.Environment.Database,restored.Scope.Environment.Database)&&
        target.Scope.Table==restored.Scope.Table&&target.Scope.LogicalShape==restored.Scope.LogicalShape&&
        target.Scope.Columns.Select(c=>c.Scalar).SequenceEqual(restored.Scope.Columns.Select(c=>c.Scalar))&&
        NativeScalarWitness.SameValues(target.Rows?.All,restored.Rows?.All)&&target.Rows?.SelectedNulls==restored.Rows?.SelectedNulls;
    private static CatalogSnapshot? ExpectedDirectNull(ComparisonReport report,ObjectKey key)
    {
        var source=report.Source.Objects.SingleOrDefault(o=>o.Id==key.Id);var target=report.Target.Objects.SingleOrDefault(o=>o.Id==key.Id);
        var diff=report.Differences.SingleOrDefault(d=>d.Id==key.Id);
        if(source is null||target is null||!source.Supported||!target.Supported||source.Key!=target.Key||diff is null||diff.Action!=ChangeAction.Change||
            diff.SourceDefinition!=source.Definition||diff.TargetDefinition!=target.Definition||!source.Dependencies.SequenceEqual(target.Dependencies)||
            diff.Risks.Contains(Risk.PossibleDataLoss))return null;
        var a=Parse<ColumnDef>(source.Definition);var b=Parse<ColumnDef>(target.Definition);
        if(a.NotNull==b.NotNull||(a with{NotNull=b.NotNull})!=b)return null;
        return CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(o=>o.Id==key.Id?source:o),report.Target.CoverageLimits);
    }
    private static string DirectNullSql(NullNativeScope scope,N.Operation kind)
        =>"ALTER TABLE ONLY "+Name(scope.Table)+" ALTER COLUMN "+Q(scope.Selected.Name)+(kind==N.Operation.TightenDirect?" SET NOT NULL;":" DROP NOT NULL;");
    private static B.NullabilityLink? BuildDirectNull(DirectNullRead source,DirectNullRead target,DirectNullRead owner)
    {
        if(!SameNullMetadata(target,owner)||owner.Permissions is null||owner.Rows is null||N.PermissionDigest(owner.Permissions,target.Scope.Columns.Length) is not {} permission)return null;
        var link=B.Describe(NullObservation(source.Scope,source.Scope.PermissionRaw),NullObservation(target.Scope,permission),owner.Permissions,NullRows(owner.Scope,owner.Rows));
        return link is not null&&link.Native.Operation is (N.Operation.RelaxDirect or N.Operation.TightenDirect)?link:null;
    }

    internal static async Task<DirectNullReview> PrepareDirectNullReviewAsync(Endpoint source,Endpoint target,Endpoint owner,Endpoint restore,Endpoint restoreOwner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
        RequireNativeNull(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(b)==ClusterEndpoint(bw)&&ClusterEndpoint(b)!=ClusterEndpoint(t)&&ClusterEndpoint(b)!=ClusterEndpoint(s)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&b.Username!=bw.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length==1,"pg_direct_null_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireNativeNull(key is {Kind:ObjectKind.Column,Parent:not null},"pg_direct_null_selection");
        var a=await ReadDirectNullEndpoint(s,key!,false,ct);var d=await ReadDirectNullEndpoint(t,key!,false,ct);
        var o=await ReadDirectNullEndpoint(w,key!,true,ct);var r=await ReadDirectNullEndpoint(b,key!,false,ct);var ro=await ReadDirectNullEndpoint(bw,key!,true,ct);
        RequireNativeNull(SameNullMetadata(d,o)&&SameNullMetadata(r,ro)&&a.Catalog.Fingerprint==report.SourceFingerprint&&d.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Scope.Environment.Owner&&d.Principal!=d.Scope.Environment.Owner&&o.Principal==d.Scope.Environment.Owner&&
            r.Principal!=r.Scope.Environment.Owner&&ro.Principal==r.Scope.Environment.Owner&&
            DistinctIdentityDatabases(a.Scope.Environment.Database,r.Scope.Environment.Database)&&SameNullRestore(o,ro),"pg_direct_null_restore_review");
        var link=BuildDirectNull(a,d,o);RequireNativeNull(link is not null,"pg_direct_null_rule_no_fill");
        var expected=ExpectedDirectNull(report,key!);RequireNativeNull(expected is not null,"pg_direct_null_expected");
        return new(report,selection,link!,DirectNullSql(d.Scope,link!.Native.Operation),expected!,a,d,o,r,ro);
    }

    private static bool NullAfter(DirectNullReview review,CatalogSnapshot catalog,NullNativeScope after,N.Privileges p,NullNativeRows rows)=>
        NullAfterFailure(review,catalog,after,p,rows) is null;

    private static string? NullAfterFailure(DirectNullReview review,CatalogSnapshot catalog,NullNativeScope after,N.Privileges p,NullNativeRows rows)
    {
        if(catalog.Fingerprint!=review.Expected.Fingerprint)return "catalog";
        if(N.PermissionDigest(p,after.Columns.Length) is not {} permission)return "permission_observation";
        if(N.DirectAfterFailure(review.Link.Native,NullObservation(review.Source.Scope,review.Source.Scope.PermissionRaw),
                NullObservation(after,permission),p,NullRows(after,rows)) is {} reason)return reason;
        if(!NativeScalarWitness.SameValues(review.Owner.Rows!.All,rows.All))return "whole_rows";
        // Physical/metadata columns retain exact raw versions except for the
        // independently verified selected attnotnull generation.
        var before=review.Target.Scope;
        if(before.Table!=after.Table||before.Selected!=after.Selected||before.Environment!=after.Environment||before.Endpoint!=after.Endpoint||
            before.RelationOid!=after.RelationOid||before.FileNode!=after.FileNode||before.RowTypeOid!=after.RowTypeOid||before.ArrayTypeOid!=after.ArrayTypeOid||
            before.ToastOid!=after.ToastOid)return "physical_scope";
        if(before.OtherRaw!=after.OtherRaw||before.PermissionRaw!=after.PermissionRaw)return "raw_scope";
        return before.Columns.Where(c=>c.Scalar.Key!=before.Selected).SequenceEqual(after.Columns.Where(c=>c.Scalar.Key!=after.Selected))?null:"unselected_columns";
    }

    internal static async Task<DirectNullResult> ExecuteDirectNullNativeAsync(DirectNullReview review,DirectNullApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,Endpoint restore,Endpoint restoreOwner,bool rollbackForQualification,CancellationToken ct)
    {
        bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_direct_null_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
            var table=review.Target.Scope.Table;var key=review.Target.Scope.Selected;
            RequireNativeNull(ClusterEndpoint(s)==review.Source.Scope.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Endpoint&&
                ClusterEndpoint(b)==review.Restore.Scope.Endpoint&&ClusterEndpoint(bw)==review.RestoreOwner.Scope.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&
                b.Username==review.Restore.Principal&&bw.Username==review.RestoreOwner.Principal&&w.Username!=s.Username&&w.Username!=t.Username,
                "pg_direct_null_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameNullRead(review.Source,await ReadDirectNullEndpoint(s,key,false,token));
            async Task<bool> RestoreUnchanged(CancellationToken token)=>SameNullRead(review.Restore,await ReadDirectNullEndpoint(b,key,false,token))&&
                SameNullRead(review.RestoreOwner,await ReadDirectNullEndpoint(bw,key,true,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameNullRead(review.Target,await ReadDirectNullEndpoint(t,key,false,token))&&
                (!includeRows||SameNullRead(review.Owner,await ReadDirectNullEndpoint(w,key,true,token)));
            if(!await SourceUnchanged(ct)||!await RestoreUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_direct_null_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireNativeNull(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal,"pg_direct_null_owner");
                var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadNullNativeScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadNullPrivileges(db,tx,before,ct);var rows=before is null?null:await ReadNullNativeRows(db,tx,before,ct);
                RequireNativeNull(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    NullHash(before)==NullHash(review.Target.Scope)&&await SourceUnchanged(ct)&&await RestoreUnchanged(ct)&&await OriginalTarget(ct,false),"pg_direct_null_locked_before");
                var ownerRead=new DirectNullRead(catalog,before!,review.Owner.Principal,p,rows);
                var canonical=BuildDirectNull(review.Source,review.Target,ownerRead);
                RequireNativeNull(canonical is not null&&canonical.Digest==review.Link.Digest&&DirectNullSql(before!,canonical.Native.Operation)==review.Sql,
                    "pg_direct_null_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";sent=true;await using(var q=new NpgsqlCommand(review.Sql,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadNullNativeScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadNullPrivileges(db,tx,after,ct);var afterRows=after is null?null:await ReadNullNativeRows(db,tx,after,ct);
                stage="postcondition_observation";
                RequireNativeNull(after is not null&&afterP is not null&&afterRows is not null,"pg_direct_null_postcondition");
                var failure=NullAfterFailure(review,afterCatalog,after!,afterP!,afterRows!);
                stage="postcondition_"+(failure??"verified");
                RequireNativeNull(failure is null,"pg_direct_null_postcondition");
                stage="postcondition_owner";
                RequireNativeNull(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal,"pg_direct_null_postcondition");
                stage="postcondition_transaction";
                RequireNativeNull(await MissingKeyTransaction(db,tx,ct)==transaction,"pg_direct_null_postcondition");
                stage="postcondition_source";
                RequireNativeNull(await SourceUnchanged(ct),"pg_direct_null_postcondition");
                stage="postcondition_restore";
                RequireNativeNull(await RestoreUnchanged(ct),"pg_direct_null_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireNativeNull(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_direct_null_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token)||!await RestoreUnchanged(token))return new("unknown","pg_direct_null_baseline_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_direct_null_rollback_verified"):new("unknown","pg_direct_null_rollback_readback");
                var actual=await ReadDirectNullEndpoint(t,key,false,token);var actualOwner=await ReadDirectNullEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameNullMetadata(actual,actualOwner)&&
                    NullHash(actual.Scope)==NullHash(after!)&&NullAfter(review,actual.Catalog,actual.Scope,actualOwner.Permissions!,actualOwner.Rows!)
                    ?new("committed","pg_direct_null_commit_verified"):new("unknown","pg_direct_null_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_direct_null_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_direct_null_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await RestoreUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_direct_null_rollback_verified:"+stage):new("unknown","pg_direct_null_rollback_readback:"+stage);}
                catch{return new("unknown","pg_direct_null_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_direct_null_completion_unconfirmed"):new("rejected","pg_direct_null_preflight");}
    }
}
