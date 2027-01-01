using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Independent removal preview. No writer is attached: the required global
    // and scoped freshness under ACCESS EXCLUSIVE has not yet been proved.
    public static bool RemoveDefaultNativeGatePassed=>true;
    private const string RemoveDefaultDraftWarningPrefix="Existing DEFAULT removal conditional review; exact writer protection required. Scoped observation SHA-256: ";
    private static readonly ConditionalWeakTable<ComparisonReport,RemoveDefaultReview> RemoveDefaultDraftReviews=new();
    internal sealed record RemoveDefaultCandidate(string Sql,ObjectKey Table,string Owner,CatalogObject Column,string RemovedEvidence,bool RequiredColumn);
    internal sealed record RemoveDefaultReview(string PlanHash,string SqlHash,ObjectKey Column,string Owner,RemoveDefaultObservation Source,RemoveDefaultObservation Target,string ReviewHash);
    internal static RemoveDefaultCandidate? PrepareRemoveDefaultCandidate(ExportPlan plan,ComparisonReport report)
    {
        try
        {
            var actual=ApprovedColumnChange(plan,report);
            if(actual is null||plan.DestructiveAllowed)return null;
            var context=ObserveIndependentColumnChange(report,actual.Key);
            if(context is null||context.SourceColumn.Default is not null||context.TargetColumn.Default is null||
                context.SourceColumn!=(context.TargetColumn with{Default=null}))return null;
            var removed=DefaultEvidence(actual.Key,context.TargetColumn.Default);if(removed is null)return null;
            string[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(x=>x.StartsWith(DefaultProofPrefix,StringComparison.Ordinal))
                .Where(x=>Parse<DefaultProof>(x[DefaultProofPrefix.Length..]).Id==actual.Id).ToArray();
            if(Proofs(report.Source).Length!=0||!Proofs(report.Target).SequenceEqual([removed]))return null;
            var sql="ALTER TABLE "+Name(context.Table)+" ALTER COLUMN "+Q(actual.Key.Name)+" DROP DEFAULT;";
            if(actual.SourceDefinition!=context.Source.Definition||actual.TargetDefinition!=context.Target.Definition||!MatchesColumnSql(plan,sql))return null;
            return new(sql,context.Table,context.Owner,context.Source,removed,context.SourceColumn.NotNull);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    internal static RemoveDefaultReview? PrepareScopedRemoveDefaultReview(ExportPlan plan,ComparisonReport report,RemoveDefaultObservation? source,RemoveDefaultObservation? target)
    {
        var candidate=PrepareRemoveDefaultCandidate(plan,report);
        if(candidate is null||source is null||target is null||plan.SourceEndpoint is null||plan.TargetEndpoint is null)return null;
        var column=candidate.Column.Key;
        if(!ValidRemoveDefaultObservation(source,column,false)||!ValidRemoveDefaultObservation(target,column,true)||
            source.ClusterId==target.ClusterId&&source.DatabaseOid==target.DatabaseOid||
            source.Database!=plan.SourceEndpoint.Database||target.Database!=plan.TargetEndpoint.Database||source.Owner!=candidate.Owner||target.Owner!=candidate.Owner||
            source.Principal==candidate.Owner||target.Principal==candidate.Owner||target.Literal is not int old||
            DefaultEvidence(column,old.ToString(CultureInfo.InvariantCulture))!=candidate.RemovedEvidence)return null;
        // This draft does not generalize the previously studied one-DEFAULT
        // global scope. The source contains none and the target exactly one.
        var sourceDefaults=report.Source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(o.Definition).Default is not null).ToArray();
        var targetDefaults=report.Target.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(o.Definition).Default is not null).ToArray();
        if(sourceDefaults.Length!=0||targetDefaults.Length!=1||targetDefaults[0].Key!=column||
            Parse<ColumnDef>(candidate.Column.Definition).Position!=source.Historical.AttributeNumber||
            Parse<ColumnDef>(targetDefaults[0].Definition).Position!=target.Historical.AttributeNumber)return null;
        var hash=ModelJson.Hash(ModelJson.Serialize(new{plan.PlanSha256,plan.ScriptSha256,column,candidate.Owner,Source=source,Target=target}));
        return new(plan.PlanSha256,plan.ScriptSha256,column,candidate.Owner,source,target,hash);
    }
    internal static bool MatchesScopedRemoveDefaultReview(RemoveDefaultReview review,ExportPlan plan,ComparisonReport report,RemoveDefaultObservation? source,RemoveDefaultObservation? target)=>
        PrepareScopedRemoveDefaultReview(plan,report,source,target) is { } current&&current==review;
    internal static bool MatchesScopedRemoveDefaultWriter(RemoveDefaultReview review,RemoveDefaultObservation? writer)=>
        writer is not null&&writer.Principal==review.Owner&&writer==review.Target with{Principal=review.Owner};
    // This is a scoped postcondition only; eventual writer must additionally
    // establish full lock/row/catalog continuity and revalidate the source.
    internal static bool MatchesScopedRemoveDefaultPostcondition(RemoveDefaultReview review,RemoveDefaultObservation? after)=>
        after is not null&&ValidRemoveDefaultObservation(after,review.Column,false)&&after.ClusterId==review.Target.ClusterId&&after.DatabaseOid==review.Target.DatabaseOid&&
        after.Database==review.Target.Database&&after.Owner==review.Owner&&after.Principal==review.Owner&&
        MissingValueUnchanged(review.Target.Historical,after.Historical)&&after.AttributeMetadata==review.Target.AttributeMetadata&&after.File==review.Target.File;

    internal static bool BindRemoveDefaultDraft(ComparisonReport report,ExportPlan plan,RemoveDefaultObservation? source,RemoveDefaultObservation? target)
    {
        if(plan.Warnings.Any(x=>x.StartsWith(RemoveDefaultDraftWarningPrefix,StringComparison.Ordinal)))return false;
        var review=PrepareScopedRemoveDefaultReview(plan,report,source,target);
        return review is not null&&RemoveDefaultDraftReviews.TryAdd(report,review);
    }
    private static string RemoveDefaultDraftWarning(RemoveDefaultReview review)=>RemoveDefaultDraftWarningPrefix+review.ReviewHash;
    internal static ExportPlan BindRemoveDefaultDraftPlan(ComparisonReport report,ExportPlan plan)
    {
        if(!RemoveDefaultDraftReviews.TryGetValue(report,out var review)||plan.PlanSha256!=review.PlanHash||plan.ScriptSha256!=review.SqlHash||
            !MatchesScopedRemoveDefaultReview(review,plan,report,review.Source,review.Target))return plan;
        return plan with{Warnings=plan.Warnings.Add(RemoveDefaultDraftWarning(review))};
    }
    private static ExportPlan? UnboundRemoveDefaultDraftPlan(ComparisonReport report,ExportPlan plan)
    {
        if(!RemoveDefaultDraftReviews.TryGetValue(report,out var review)||plan.Warnings.IsEmpty||plan.Warnings[^1]!=RemoveDefaultDraftWarning(review))return null;
        var original=plan with{Warnings=plan.Warnings.RemoveAt(plan.Warnings.Length-1)};
        return original.PlanSha256==review.PlanHash&&original.ScriptSha256==review.SqlHash&&
            MatchesScopedRemoveDefaultReview(review,original,report,review.Source,review.Target)?original:null;
    }
    internal static bool MatchesFreshRemoveDefaultDraft(ComparisonReport report,ExportPlan plan,RemoveDefaultObservation? source,RemoveDefaultObservation? target)=>
        UnboundRemoveDefaultDraftPlan(report,plan) is { } original&&RemoveDefaultDraftReviews.TryGetValue(report,out var review)&&
        MatchesScopedRemoveDefaultReview(review,original,report,source,target);
    private static async Task<RemoveDefaultObservation?> CaptureRemoveDefaultDraftSide(string connection,CatalogSnapshot expected,ObjectKey key,bool present,CancellationToken token)
    {
        var options=new NpgsqlConnectionStringBuilder(connection){Pooling=false};
        if(options.Host is null||options.Host.Contains(','))return null;
        await using var db=new NpgsqlConnection(options.ConnectionString);await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var cmd=db.CreateCommand())
        {cmd.Transaction=tx;cmd.CommandText="SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;";await cmd.ExecuteNonQueryAsync(token);}
        var actual=await CatalogInTransaction(db,tx,token);
        if(actual.Fingerprint!=expected.Fingerprint)return null;
        var observation=await ReadScopedRemoveDefault(db,tx,key,present,token);
        if(observation is null||observation.Database!=options.Database)return null;
        await tx.CommitAsync(token);return observation;
    }
    private static async Task ObserveRemoveDefaultDraft(ComparisonReport report,string source,string target,CancellationToken token)
    {
        var picks=new List<ExportPlan>();
        foreach(var d in report.Differences.Where(x=>x.ExportSupported&&x.Action==ChangeAction.Change&&x.Key.Kind==ObjectKind.Column))
        {
            if(d.SourceDefinition is null||d.TargetDefinition is null)continue;
            var left=Parse<ColumnDef>(d.SourceDefinition);var right=Parse<ColumnDef>(d.TargetDefinition);
            if(left.Default is not null||right.Default is null)continue;
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[d.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            try
            {
                var plan=Plan(report,selection);
                if(PrepareRemoveDefaultCandidate(plan,report) is not null)picks.Add(plan);
            }
            catch(PlanBlockedException){ /* no independently selectable removal */ }
            if(picks.Count>1)return;
        }
        if(picks.Count!=1)return;
        var selected=picks[0];var key=selected.Changes[0].Key;
        try
        {
            var a=await CaptureRemoveDefaultDraftSide(source,report.Source,key,false,token);
            var b=await CaptureRemoveDefaultDraftSide(target,report.Target,key,true,token);
            if(BindRemoveDefaultDraft(report,selected,a,b))
                await CaptureRemoveDefaultProtectionDraft(report,selected,source,target,token);
        }
        catch(NpgsqlException){token.ThrowIfCancellationRequested(); /* manual-only, no scoped evidence */}
    }
    private static async Task RevalidateRemoveDefaultDraft(ComparisonReport report,ExportPlan plan,string source,string target,CancellationToken token)
    {
        if(!plan.Warnings.Any(x=>x.StartsWith(RemoveDefaultDraftWarningPrefix,StringComparison.Ordinal)))return;
        var original=UnboundRemoveDefaultDraftPlan(report,plan);
        if(original is null)throw new PlanBlockedException("pg_remove_default_review","Reviewed DEFAULT removal differs from exact plan.");
        var key=original.Changes[0].Key;
        var a=await CaptureRemoveDefaultDraftSide(source,report.Source,key,false,token);
        var b=await CaptureRemoveDefaultDraftSide(target,report.Target,key,true,token);
        if(!MatchesFreshRemoveDefaultDraft(report,plan,a,b))throw new PlanBlockedException("pg_remove_default_review","DEFAULT removal observation changed; compare again.");
    }
}
