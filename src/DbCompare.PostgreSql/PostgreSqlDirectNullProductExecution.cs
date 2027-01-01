using System.Data;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlNativeScalarLink;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed class DirectNullProductReview
    {
        private int consumed;
        internal DirectNullProductReview(ComparisonReport report,SelectionRequest selection,B.NullabilityLink link,string sql,CatalogSnapshot expected,
            DirectNullRead source,DirectNullRead target,DirectNullRead owner)
        {
            Report=report;Selection=selection;Link=link;Sql=sql;Expected=expected;
            Source=source;Target=target;Owner=owner;
            Hash=NullHash(new{Kind="pg_direct_null_product_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,link.Digest,sql,Expected=expected.Fingerprint,Source=NullReadDigest(source),Target=NullReadDigest(target),
                Owner=NullReadDigest(owner),Policy="operator_restorable_backup_confirmation_not_content_attestation"});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal B.NullabilityLink Link{get;}
        internal string Sql{get;}
        internal CatalogSnapshot Expected{get;}
        internal DirectNullRead Source{get;}
        internal DirectNullRead Target{get;}
        internal DirectNullRead Owner{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL native direct nullability qualification review (redacted)";
    }
    internal static async Task<DirectNullProductReview> PrepareDirectNullProductReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireNativeNull(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length==1,"pg_direct_null_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireNativeNull(key is {Kind:ObjectKind.Column,Parent:not null},"pg_direct_null_selection");
        var a=await ReadDirectNullEndpoint(s,key!,false,ct);var d=await ReadDirectNullEndpoint(t,key!,false,ct);
        var o=await ReadDirectNullEndpoint(w,key!,true,ct);
        RequireNativeNull(SameNullMetadata(d,o)&&a.Catalog.Fingerprint==report.SourceFingerprint&&d.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Scope.Environment.Owner&&d.Principal!=d.Scope.Environment.Owner&&o.Principal==d.Scope.Environment.Owner,"pg_direct_null_product_review");
        var link=BuildDirectNull(a,d,o);RequireNativeNull(link is not null&&BasicDirectNullAdmittedFamily(link.Native.Type.CanonicalType),"pg_direct_null_rule_no_fill");
        var expected=ExpectedDirectNull(report,key!);RequireNativeNull(expected is not null,"pg_direct_null_expected");
        return new(report,selection,link!,DirectNullSql(d.Scope,link!.Native.Operation),expected!,a,d,o);
    }

    private static bool NullProductAfter(DirectNullProductReview review,CatalogSnapshot catalog,NullNativeScope after,N.Privileges p,NullNativeRows rows)=>
        NullProductAfterFailure(review,catalog,after,p,rows) is null;

    private static string? NullProductAfterFailure(DirectNullProductReview review,CatalogSnapshot catalog,NullNativeScope after,N.Privileges p,NullNativeRows rows)
    {
        if(catalog.Fingerprint!=review.Expected.Fingerprint)return "catalog";
        if(N.PermissionDigest(p,after.Columns.Length) is not {} permission)return "permission_observation";
        if(N.DirectAfterFailure(review.Link.Native,NullObservation(review.Source.Scope,review.Source.Scope.PermissionRaw),
                NullObservation(after,permission),p,NullRows(after,rows)) is {} reason)return reason;
        if(!NativeScalarWitness.SameValues(review.Owner.Rows!.All,rows.All))return "whole_rows";
        var before=review.Target.Scope;
        if(before.Table!=after.Table||before.Selected!=after.Selected||before.Environment!=after.Environment||before.Endpoint!=after.Endpoint||
            before.RelationOid!=after.RelationOid||before.FileNode!=after.FileNode||before.RowTypeOid!=after.RowTypeOid||before.ArrayTypeOid!=after.ArrayTypeOid||
            before.ToastOid!=after.ToastOid)return "physical_scope";
        if(before.OtherRaw!=after.OtherRaw||before.PermissionRaw!=after.PermissionRaw)return "raw_scope";
        return before.Columns.Where(c=>c.Scalar.Key!=before.Selected).SequenceEqual(after.Columns.Where(c=>c.Scalar.Key!=after.Selected))?null:"unselected_columns";
    }

    internal static async Task<DirectNullResult> ExecuteDirectNullProductAsync(DirectNullProductReview review,DirectNullApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)
    {
        bool sent=false;
        if(!DirectNullProductWebQualified||!BasicDirectNullAdmittedFamily(review.Link.Native.Type.CanonicalType)||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_direct_null_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            var table=review.Target.Scope.Table;var key=review.Target.Scope.Selected;
            RequireNativeNull(ClusterEndpoint(s)==review.Source.Scope.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&w.Username!=s.Username&&w.Username!=t.Username,
                "pg_direct_null_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameNullRead(review.Source,await ReadDirectNullEndpoint(s,key,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameNullRead(review.Target,await ReadDirectNullEndpoint(t,key,false,token))&&
                (!includeRows||SameNullRead(review.Owner,await ReadDirectNullEndpoint(w,key,true,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_direct_null_stale_review");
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
                    NullHash(before)==NullHash(review.Target.Scope)&&await SourceUnchanged(ct)&&await OriginalTarget(ct,false),"pg_direct_null_locked_before");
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
                var failure=NullProductAfterFailure(review,afterCatalog,after!,afterP!,afterRows!);
                stage="postcondition_"+(failure??"verified");
                RequireNativeNull(failure is null,"pg_direct_null_postcondition");
                stage="postcondition_owner";RequireNativeNull(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Environment,table.Schema,ct)==review.Owner.Principal,"pg_direct_null_postcondition");
                stage="postcondition_transaction";RequireNativeNull(await MissingKeyTransaction(db,tx,ct)==transaction,"pg_direct_null_postcondition");
                stage="postcondition_source";RequireNativeNull(await SourceUnchanged(ct),"pg_direct_null_postcondition");
                ct.ThrowIfCancellationRequested();
                stage="commit";await completion.Commit(tx.CommitAsync);
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_direct_null_baseline_readback");
                var actual=await ReadDirectNullEndpoint(t,key,false,token);var actualOwner=await ReadDirectNullEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameNullMetadata(actual,actualOwner)&&
                    NullHash(actual.Scope)==NullHash(after!)&&NullProductAfter(review,actual.Catalog,actual.Scope,actualOwner.Permissions!,actualOwner.Rows!)
                    ?new("committed","pg_direct_null_commit_verified"):new("unknown","pg_direct_null_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_direct_null_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_direct_null_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_direct_null_rollback_verified:"+stage):new("unknown","pg_direct_null_rollback_readback:"+stage);}
                catch{return new("unknown","pg_direct_null_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_direct_null_completion_unconfirmed"):new("rejected","pg_direct_null_preflight");}
    }
}
