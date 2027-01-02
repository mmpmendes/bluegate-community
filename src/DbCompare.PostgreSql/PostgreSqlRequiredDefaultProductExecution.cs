using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Distinct product contract: explicit restorable-backup and historical
    // row consent. Product does NOT attest live backup contents. The native
    // qualification review independently observes the actual restored target
    // and keeps its restore checks unchanged. This entry remains closed.
    internal sealed class RequiredDefaultProductReview
    {
        private int consumed;
        internal RequiredDefaultProductReview(ComparisonReport report,SelectionRequest selection,E.Rule effect,ImmutableArray<string> commands,
            CatalogSnapshot expected,RequiredDefaultRead source,RequiredDefaultRead target,RequiredDefaultRead owner)
        {
            Report=report;Selection=selection;Effect=effect;Commands=commands;ExpectedTarget=expected;Source=source;Target=target;Owner=owner;
            Hash=RequiredHash(new{Scope="pg_required_default_product_v1",Report.SourceFingerprint,Report.TargetFingerprint,
                Report.SourceEndpoint,Report.TargetEndpoint,selection,effect.Digest,Commands,Expected=expected.Fingerprint,
                Source=ReadDigest(source),Target=ReadDigest(target),Owner=ReadDigest(owner),TargetJournal=target.Journal?.Digest,BackupPolicy="operator_restorable_backup_confirmation_not_content_attestation"});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal E.Rule Effect{get;}
        internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot ExpectedTarget{get;}
        internal RequiredDefaultRead Source{get;}
        internal RequiredDefaultRead Target{get;}
        internal RequiredDefaultRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL required DEFAULT product review (redacted)";
    }
    internal static async Task<RequiredDefaultProductReview> PrepareRequiredDefaultProductReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireRequiredDefault(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&
            ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length is >=1 and <=8&&
            selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()==selection.ObjectIds.Length,"pg_required_default_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireRequiredDefault(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_required_default_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var left=await ReadRequiredDefaultEndpoint(s,table,null,false,ct);var right=await ReadRequiredDefaultEndpoint(t,table,null,false,ct,captureJournal:true);
        var ownerRead=await ReadRequiredDefaultEndpoint(w,table,right.Native.Table.ColumnCount,true,ct);
        RequireRequiredDefault(RequiredDefaultProductTargetJournalBound(right)&&SameRequiredMetadata(right,ownerRead)&&
            left.Catalog.Fingerprint==report.SourceFingerprint&&right.Catalog.Fingerprint==report.TargetFingerprint&&
            left.Principal!=left.Native.Environment.Owner&&right.Principal!=right.Native.Environment.Owner&&ownerRead.Principal==right.Native.Environment.Owner,
            "pg_required_default_product_review");
        var ordered=left.Native.Table.Columns.Skip(right.Native.Table.ColumnCount).Select(c=>c.Scalar.Key).ToImmutableArray();
        RequireRequiredDefault(ordered.Select(k=>k.Id).ToHashSet(StringComparer.Ordinal).SetEquals(selection.ObjectIds),"pg_required_default_suffix");
        var effect=E.Describe(left.Native.Table,right.Native.Table,ordered,ownerRead.Rows!);
        RequireRequiredDefault(effect is not null,"pg_required_default_effect");
        var expected=RequiredDefaultExpected(report,effect!);
        RequireRequiredDefault(expected is not null,"pg_required_default_expected");
        return new(report,selection,effect!,RequiredDefaultCommands(effect!),expected!,left,right,ownerRead);
    }

    internal static async Task<RequiredDefaultResult> ExecuteRequiredDefaultProductAsync(RequiredDefaultProductReview review,RequiredDefaultApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)
    {
        bool sent=false;var effect=review.Effect;
        if(!RequiredDefaultProductWebQualified||!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||
            !approval.ExistingRowsConfirmed)return new("rejected","pg_required_default_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            var table=effect.Target.Key;var original=effect.Target.ColumnCount;
            RequireRequiredDefault(ClusterEndpoint(s)==review.Source.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Native.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&
                w.Username!=s.Username&&w.Username!=t.Username,
                "pg_required_default_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameRequiredRead(review.Source,await ReadRequiredDefaultEndpoint(s,table,null,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameRequiredRead(review.Target,await ReadRequiredDefaultEndpoint(t,table,original,false,token))&&
                (!includeRows||SameRequiredRead(review.Owner,await ReadRequiredDefaultEndpoint(w,table,original,true,token)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_required_default_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                // Lock first, before native row snapshot. A fresh independent
                // reader after lock detects same-name replacement while waiting.
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";
                RequireRequiredDefault(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Native.Environment,table.Schema,ct)==effect.Target.Owner,
                    "pg_required_default_owner");
                stage="locked_catalog";
                var writerCatalog=await CatalogInTransaction(db,tx,ct);
                stage="locked_native";
                var native=await ReadRequiredDefaultNative(db,tx,table,writerCatalog,original,ct);
                stage="locked_rows";
                var values=native is null?null:await ReadRequiredDefaultRows(db,tx,native,ct);
                stage="locked_writer_match";
                RequireRequiredDefault(native is not null&&values is not null&&writerCatalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    RequiredHash(native)==RequiredHash(review.Target.Native),"pg_required_default_locked_before");
                stage="locked_source";
                RequireRequiredDefault(await SourceUnchanged(ct),"pg_required_default_locked_source");
                // The independent target reader still observes the complete
                // previously captured catalog path and physical raw scope.
                // Only the fixed native DEFAULT deparse projections are
                // replayed raw to avoid waiting on our own writer lock.
                stage="locked_independent_target";
                RequireRequiredDefault(await MatchesLockedRequiredDefaultTarget(t,review.Target,ct),"pg_required_default_locked_target");
                stage="locked_canonical";
                var canonical=E.Describe(effect.Source,native!.Table,effect.AddedColumns.Select(x=>x.Key).ToImmutableArray(),values!);
                RequireRequiredDefault(canonical is not null&&canonical.Digest==effect.Digest&&RequiredDefaultCommands(canonical).SequenceEqual(review.Commands),"pg_required_default_canonical");
                stage="locked_transaction";
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var sql in review.Commands)
                {
                    sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);
                }
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadRequiredDefaultNative(db,tx,table,targetCatalog,original,ct);
                var final=after is null?null:await ReadRequiredDefaultRows(db,tx,after,ct);
                RequireRequiredDefault(after is not null&&final is not null&&targetCatalog.Fingerprint==review.ExpectedTarget.Fingerprint&&
                    E.MatchesAfter(effect,effect.Source,after.Table,final)&&await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Native.Environment,table.Schema,ct)==effect.Target.Owner&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_required_default_postcondition");
                ct.ThrowIfCancellationRequested();
                stage="commit";await completion.Commit(tx.CommitAsync);
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_required_default_baseline_readback");
                var actual=await ReadRequiredDefaultEndpoint(t,table,original,false,token);
                var actualOwner=await ReadRequiredDefaultEndpoint(w,table,original,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameRequiredMetadata(actual,actualOwner)&&
                    actual.Catalog.Fingerprint==review.ExpectedTarget.Fingerprint&&RequiredHash(actual.Native)==RequiredHash(after!)&&
                    E.MatchesAfter(effect,effect.Source,actual.Native.Table,actualOwner.Rows!)
                    ?new("committed","pg_required_default_commit_verified"):new("unknown","pg_required_default_commit_readback");
            }
            catch(Exception error)
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_required_default_completion_unconfirmed:"+stage);
                if(!sent)
                {
                    var sqlstate=error is PostgresException p&&p.SqlState.Length==5&&p.SqlState.All(char.IsAsciiLetterOrDigit)?":"+p.SqlState:"";
                    return new("rejected","pg_required_default_preflight:"+stage+sqlstate);
                }
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_required_default_rollback_verified:"+stage):new("unknown","pg_required_default_rollback_readback:"+stage);}
                catch{return new("unknown","pg_required_default_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_required_default_completion_unconfirmed"):new("rejected","pg_required_default_preflight");}
    }
}
