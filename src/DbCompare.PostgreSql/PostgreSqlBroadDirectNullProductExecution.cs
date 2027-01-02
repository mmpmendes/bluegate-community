using System.Data;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlBroadDirectNullability;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed class BroadDirectNullProductReview
    {
        private int consumed;
        internal BroadDirectNullProductReview(ComparisonReport report,SelectionRequest selection,B.Rule rule,string sql,CatalogSnapshot expected,
            BroadDirectNullRead source,BroadDirectNullRead target,BroadDirectNullRead owner)
        {
            Report=report;Selection=selection;Rule=rule;Sql=sql;Expected=expected;Source=source;Target=target;Owner=owner;
            Hash=BroadNullHash(new{Scope="pg_broad_direct_null_product_v1",report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
                selection,rule.Digest,sql,Expected=expected.Fingerprint,Source=BroadDirectReadDigest(source),Target=BroadDirectReadDigest(target),
                Owner=BroadDirectReadDigest(owner),Policy="operator_restorable_backup_confirmation_not_content_attestation"});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal B.Rule Rule{get;}
        internal string Sql{get;}
        internal CatalogSnapshot Expected{get;}
        internal BroadDirectNullRead Source{get;}
        internal BroadDirectNullRead Target{get;}
        internal BroadDirectNullRead Owner{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL broad direct nullability qualification review (redacted)";
    }
    internal static async Task<BroadDirectNullProductReview> PrepareBroadDirectProductReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireBroadDirect(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length==1,"pg_broad_direct_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==selection.ObjectIds[0])?.Key;
        RequireBroadDirect(key is {Kind:ObjectKind.Column,Parent:not null},"pg_broad_direct_selection");
        var a=await ReadBroadDirectEndpoint(s,key!,false,ct);var d=await ReadBroadDirectEndpoint(t,key!,false,ct);
        var o=await ReadBroadDirectEndpoint(w,key!,true,ct);
        RequireBroadDirect(SameBroadDirectMetadata(d,o)&&a.Catalog.Fingerprint==report.SourceFingerprint&&d.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Scope.Native.Environment.Owner&&d.Principal!=d.Scope.Native.Environment.Owner&&o.Principal==d.Scope.Native.Environment.Owner,"pg_broad_direct_product_review");
        var rule=BuildBroadDirect(a,d,o);RequireBroadDirect(rule is not null,"pg_broad_direct_rule_no_fill");
        var expected=ExpectedDirectNull(report,key!);RequireBroadDirect(expected is not null,"pg_broad_direct_expected");
        return new(report,selection,rule!,BroadDirectSql(rule!),expected!,a,d,o);
    }

    internal static async Task<BroadDirectNullResult> ExecuteBroadDirectProductAsync(BroadDirectNullProductReview review,BroadDirectNullApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)
    {
        bool sent=false;
        if(!BroadDirectNullProductWebQualified||!BroadDirectNullAdmittedFamily(review.Target.Scope.Native.Columns.Single(c=>c.Key==review.Target.Scope.Selected).Declaration.Canonical)||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_broad_direct_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            var table=review.Target.Scope.Native.Table;var key=review.Target.Scope.Selected;
            RequireBroadDirect(ClusterEndpoint(s)==review.Source.Scope.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Scope.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Scope.Native.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&w.Username!=s.Username&&w.Username!=t.Username,"pg_broad_direct_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameBroadDirectRead(review.Source,await ReadBroadDirectEndpoint(s,key,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameBroadDirectRead(review.Target,await ReadBroadDirectEndpoint(t,key,false,token));
            // Separate owner read only before locking/after rollback, never
            // while the write transaction owns an exclusive table lock.
            async Task<bool> OriginalOwner(CancellationToken token)=>SameBroadDirectRead(review.Owner,await ReadBroadDirectEndpoint(w,key,true,token));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct)||!await OriginalOwner(ct))return new("rejected","pg_broad_direct_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireBroadDirect(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Native.Environment,table.Schema,ct)==review.Owner.Principal,"pg_broad_direct_owner");
                var catalog=await CatalogInTransaction(db,tx,ct);var before=await ReadBroadDirectScope(db,tx,key,catalog,ct);
                var p=before is null?null:await ReadBroadNullPrivileges(db,tx,before,ct);var rows=before is null?null:await ReadBroadNullRows(db,tx,before,ct);
                RequireBroadDirect(before is not null&&p is not null&&rows is not null&&catalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    B.ScopeDigest(before)==B.ScopeDigest(review.Target.Scope)&&await SourceUnchanged(ct)&&await OriginalTarget(ct),"pg_broad_direct_locked_before");
                var canonical=BuildBroadDirect(review.Source,review.Target,new(catalog,before!,review.Owner.Principal,p,rows));
                RequireBroadDirect(canonical is not null&&canonical.Digest==review.Rule.Digest&&BroadDirectSql(canonical)==review.Sql,"pg_broad_direct_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";sent=true;await using(var q=new NpgsqlCommand(review.Sql,db,tx){CommandTimeout=45})await q.ExecuteNonQueryAsync(ct);
                stage="postcondition";
                var afterCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadBroadDirectScope(db,tx,key,afterCatalog,ct);
                var afterP=after is null?null:await ReadBroadNullPrivileges(db,tx,after,ct);var afterRows=after is null?null:await ReadBroadNullRows(db,tx,after,ct);
                RequireBroadDirect(after is not null&&afterP is not null&&afterRows is not null&&afterCatalog.Fingerprint==review.Expected.Fingerprint&&
                    B.MatchesAfter(review.Rule,review.Source.Scope,after,afterP,afterRows)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Scope.Native.Environment,table.Schema,ct)==review.Owner.Principal&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_broad_direct_postcondition");
                ct.ThrowIfCancellationRequested();
                stage="commit";await completion.Commit(tx.CommitAsync);
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_broad_direct_baseline_readback");
                var actual=await ReadBroadDirectEndpoint(t,key,false,token);var actualOwner=await ReadBroadDirectEndpoint(w,key,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameBroadDirectMetadata(actual,actualOwner)&&
                    actual.Catalog.Fingerprint==review.Expected.Fingerprint&&B.ScopeDigest(actual.Scope)==B.ScopeDigest(after!)&&
                    B.MatchesAfter(review.Rule,review.Source.Scope,actual.Scope,actualOwner.Permissions!,actualOwner.Rows!)
                    ?new("committed","pg_broad_direct_commit_verified"):new("unknown","pg_broad_direct_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_broad_direct_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_broad_direct_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&
                    await OriginalTarget(deadline.Token)&&await OriginalOwner(deadline.Token)?new("rolled_back","pg_broad_direct_rollback_verified:"+stage):
                    new("unknown","pg_broad_direct_rollback_readback:"+stage);}
                catch{return new("unknown","pg_broad_direct_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_broad_direct_completion_unconfirmed"):new("rejected","pg_broad_direct_preflight");}
    }
}
