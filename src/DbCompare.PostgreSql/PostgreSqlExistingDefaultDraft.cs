using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Read-only product integration. The existing literal-addition execution
    // policy is untouched. An independently admitted global freshness and
    // native transaction proof is still required before a replacement writer.
    public static bool ExistingDefaultReplacementNativeGatePassed=>true;
    private const string ExistingDefaultDraftWarningPrefix="Existing DEFAULT replacement conditional review; exact writer protection required. Scoped observation SHA-256: ";
    private static readonly ConditionalWeakTable<ComparisonReport,ExistingDefaultReview> ExistingDefaultDraftReviews=new();

    internal static bool BindExistingDefaultDraft(ComparisonReport report,ExportPlan plan,ExistingDefaultObservation? source,ExistingDefaultObservation? target)
    {
        // Only exact server-owned reports carry the observation. Synthetic
        // reports in unit tests may exercise this same pure binding contract.
        if(plan.Warnings.Any(x=>x.StartsWith(ExistingDefaultDraftWarningPrefix,StringComparison.Ordinal)))return false;
        var review=PrepareScopedExistingDefaultReview(plan,report,source,target);
        if(review is null)return false;
        // The previous independent freshness proof covered exactly one DEFAULT
        // in each database. Do not present this draft as broader evidence.
        foreach(var (snapshot,observation) in new[]{(report.Source,review.Source),(report.Target,review.Target)})
        {
            var defaults=snapshot.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(o.Definition).Default is not null).ToArray();
            if(defaults.Length!=1||defaults[0].Key!=review.Column||Parse<ColumnDef>(defaults[0].Definition).Position!=observation.Historical.AttributeNumber)return false;
        }
        return ExistingDefaultDraftReviews.TryAdd(report,review);
    }
    internal static ExportPlan BindExistingDefaultDraftPlan(ComparisonReport report,ExportPlan plan)
    {
        if(!ExistingDefaultDraftReviews.TryGetValue(report,out var review)||plan.PlanSha256!=review.PlanHash||plan.ScriptSha256!=review.SqlHash||
            !MatchesScopedExistingDefaultReview(review,plan,report,review.Source,review.Target))return plan;
        return plan with{Warnings=plan.Warnings.Add(ExistingDefaultDraftWarningPrefix+review.ReviewHash)};
    }
    private static ExportPlan? UnboundExistingDefaultDraftPlan(ComparisonReport report,ExportPlan plan)
    {
        if(!ExistingDefaultDraftReviews.TryGetValue(report,out var review)||plan.Warnings.IsEmpty||
            plan.Warnings[^1]!=ExistingDefaultDraftWarningPrefix+review.ReviewHash)return null;
        var original=plan with{Warnings=plan.Warnings.RemoveAt(plan.Warnings.Length-1)};
        return original.PlanSha256==review.PlanHash&&original.ScriptSha256==review.SqlHash&&
            MatchesScopedExistingDefaultReview(review,original,report,review.Source,review.Target)?original:null;
    }
    internal static bool MatchesFreshExistingDefaultDraft(ComparisonReport report,ExportPlan plan,ExistingDefaultObservation? source,ExistingDefaultObservation? target)=>
        UnboundExistingDefaultDraftPlan(report,plan) is { } original&&ExistingDefaultDraftReviews.TryGetValue(report,out var review)&&
        MatchesScopedExistingDefaultReview(review,original,report,source,target);

    private static async Task<ExistingDefaultObservation?> CaptureExistingDefaultDraftSide(string connection,CatalogSnapshot expected,ObjectKey key,CancellationToken token)
    {
        var options=new NpgsqlConnectionStringBuilder(connection){Pooling=false};
        if(options.Host is null||options.Host.Contains(','))return null;
        await using var db=new NpgsqlConnection(options.ConnectionString);
        await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var cmd=db.CreateCommand())
        {cmd.Transaction=tx;cmd.CommandText="SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;";await cmd.ExecuteNonQueryAsync(token);}
        var actual=await CatalogInTransaction(db,tx,token);
        if(actual.Fingerprint!=expected.Fingerprint)return null;
        var observation=await ReadScopedExistingDefault(db,tx,key,token);
        if(observation is null||observation.Database!=options.Database)return null;
        await tx.CommitAsync(token);return observation;
    }
    private static async Task ObserveExistingDefaultDraft(ComparisonReport report,string source,string target,CancellationToken token)
    {
        // Do not broaden the established add-default or nullability paths, nor
        // perform extra catalog reads for unrelated changes or mixed reviews.
        var picks=new List<ExportPlan>();
        foreach(var d in report.Differences.Where(x=>x.ExportSupported&&x.Action==ChangeAction.Change&&x.Key.Kind==ObjectKind.Column))
        {
            if(d.SourceDefinition is null||d.TargetDefinition is null)continue;
            var left=Parse<ColumnDef>(d.SourceDefinition);var right=Parse<ColumnDef>(d.TargetDefinition);
            if(left.Default is null||right.Default is null||left.Default==right.Default)continue;
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[d.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            try
            {
                var plan=Plan(report,selection);
                if(PrepareExistingDefaultCandidateCore(plan,report,requireSyntheticHistory:false) is not null)picks.Add(plan);
            }
            catch(PlanBlockedException){ /* No independently selectable replacement. */ }
            if(picks.Count>1)return;
        }
        if(picks.Count!=1)return;
        var selected=picks[0];var key=selected.Changes[0].Key;
        try
        {
            var a=await CaptureExistingDefaultDraftSide(source,report.Source,key,token);
            var b=await CaptureExistingDefaultDraftSide(target,report.Target,key,token);
            BindExistingDefaultDraft(report,selected,a,b);
        }
        catch(NpgsqlException){token.ThrowIfCancellationRequested(); /* no scoped evidence, manual-only remains */}
    }
    private static async Task RevalidateExistingDefaultDraft(ComparisonReport report,ExportPlan plan,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(!plan.Warnings.Any(x=>x.StartsWith(ExistingDefaultDraftWarningPrefix,StringComparison.Ordinal)))return;
        var original=UnboundExistingDefaultDraftPlan(report,plan);
        if(original is null)throw new PlanBlockedException("pg_existing_default_review","Existing DEFAULT scoped review differs from the exact plan.");
        var key=original.Changes[0].Key;
        var a=await CaptureExistingDefaultDraftSide(SecretConnection(source),report.Source,key,token);
        var b=await CaptureExistingDefaultDraftSide(SecretConnection(target),report.Target,key,token);
        if(!MatchesFreshExistingDefaultDraft(report,plan,a,b))throw new PlanBlockedException("pg_existing_default_review","Existing DEFAULT scoped observation changed; compare again.");
        // Optional additive evidence: manual export stays available when this
        // read-only capture is unavailable. It never grants write authority.
        PostgreSqlExistingDefaultReplacementExecution.ClearClosedManualProtection(plan);
        var draft=PrepareExistingDefaultReplacementDraftExecution(plan,report);
        if(draft is null)return;
        await CaptureOptionalExistingDefaultManualProtection(plan,ct=>draft.CaptureManualReviewProtection(plan,source,target,ct),token);
    }
    // The delegate is internal and cannot manufacture a protection: its type
    // requires actual captured journals. It also permits offline failure tests.
    internal static async Task CaptureOptionalExistingDefaultManualProtection(ExportPlan plan,
        Func<CancellationToken,Task<PostgreSqlExistingDefaultReplacementExecution.ReadOnlyProtection?>> capture,CancellationToken token)
    {
        var generation=PostgreSqlExistingDefaultReplacementExecution.ClearClosedManualProtection(plan);
        token.ThrowIfCancellationRequested();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var protection=await capture(deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            PostgreSqlExistingDefaultReplacementExecution.RememberClosedManualProtection(plan,generation,protection);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){ /* manual review remains available */ }
        catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or FormatException or IOException or System.Net.Sockets.SocketException or TimeoutException)
        { /* optional evidence unavailable; retain the existing manual review */ }
    }
}
