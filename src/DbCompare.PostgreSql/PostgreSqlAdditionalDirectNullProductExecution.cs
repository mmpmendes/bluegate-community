using System.Data;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed class AdditionalDirectNullProductReview
    {
        private int consumed;
        internal AdditionalDirectNullProductReview(ComparisonReport report,SelectionRequest selection,B.Rule rule,string sql,CatalogSnapshot expected,
            AdditionalDirectNullRead source,AdditionalDirectNullRead target,AdditionalDirectNullRead owner)
        {
            Report=report;Selection=selection;Rule=rule;Sql=sql;Expected=expected;Source=source;Target=target;Owner=owner;
            Hash=AdditionalDirectHash(new{Scope="pg_additional_direct_null_product_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,rule.Digest,sql,Expected=expected.Fingerprint,Source=AdditionalDirectReadDigest(source),Target=AdditionalDirectReadDigest(target),
                Owner=AdditionalDirectReadDigest(owner),Policy="operator_restorable_backup_confirmation_not_content_attestation"});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal B.Rule Rule{get;}
        internal string Sql{get;}
        internal CatalogSnapshot Expected{get;}
        internal AdditionalDirectNullRead Source{get;}
        internal AdditionalDirectNullRead Target{get;}
        internal AdditionalDirectNullRead Owner{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL additional direct nullability qualification review (redacted)";
    }
    internal static async Task<AdditionalDirectNullProductReview> PrepareAdditionalDirectProductReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireAdditionalDirect(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length==1,"pg_additional_direct_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireAdditionalDirect(key is {Kind:ObjectKind.Column,Parent:not null},"pg_additional_direct_selection");
        var a=await ReadAdditionalDirectEndpoint(s,key!,false,ct);var d=await ReadAdditionalDirectEndpoint(t,key!,false,ct);
        var o=await ReadAdditionalDirectEndpoint(w,key!,true,ct);
        RequireAdditionalDirect(SameAdditionalDirectMetadata(d,o)&&a.Catalog.Fingerprint==report.SourceFingerprint&&d.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Scope.Native.Environment.Owner&&d.Principal!=d.Scope.Native.Environment.Owner&&o.Principal==d.Scope.Native.Environment.Owner,"pg_additional_direct_product_review");
        var rule=BuildAdditionalDirect(a,d,o);RequireAdditionalDirect(rule is not null,"pg_additional_direct_rule_no_fill");
        var expected=ExpectedDirectNull(report,key!);RequireAdditionalDirect(expected is not null,"pg_additional_direct_expected");
        return new(report,selection,rule!,AdditionalDirectSql(rule!),expected!,a,d,o);
    }

    internal static async Task<AdditionalDirectNullResult> ExecuteAdditionalDirectProductAsync(AdditionalDirectNullProductReview review,AdditionalDirectNullApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)
    {
        bool sent=false;
        if(!AdditionalDirectNullProductWebQualified||!AdditionalDirectNullAdmittedFamily(review.Target.Scope.Native.Columns.Single(c=>c.Key==review.Target.Scope.Selected).Canonical)||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_additional_direct_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            var table=review.Target.Scope.Native.Table;var key=review.Target.Scope.Selected;
            RequireAdditionalDirect(ClusterEndpoint(s)==review.Source.Scope.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Native.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&w.Username!=s.Username&&w.Username!=t.Username,"pg_additional_direct_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameAdditionalDirectRead(review.Source,await ReadAdditionalDirectEndpoint(s,key,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameAdditionalDirectRead(review.Target,await ReadAdditionalDirectEndpoint(t,key,false,token));
            // Separate owner read only before locking/after rollback, never
            // while the write transaction owns an exclusive table lock.
            async Task<bool> OriginalOwner(CancellationToken token)=>SameAdditionalDirectRead(review.Owner,await ReadAdditionalDirectEndpoint(w,key,true,token));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct)||!await OriginalOwner(ct))return new("rejected","pg_additional_direct_stale_review");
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
                    B.ScopeDigest(before)==B.ScopeDigest(review.Target.Scope)&&await SourceUnchanged(ct)&&await OriginalTarget(ct),"pg_additional_direct_locked_before");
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
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_additional_direct_postcondition");
                ct.ThrowIfCancellationRequested();
                stage="commit";await completion.Commit(tx.CommitAsync);
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_additional_direct_baseline_readback");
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
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&
                    await OriginalTarget(deadline.Token)&&await OriginalOwner(deadline.Token)?new("rolled_back","pg_additional_direct_rollback_verified:"+stage):
                    new("unknown","pg_additional_direct_rollback_readback:"+stage);}
                catch{return new("unknown","pg_additional_direct_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_additional_direct_completion_unconfirmed"):new("rejected","pg_additional_direct_preflight");}
    }
}
