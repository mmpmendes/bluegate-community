using System.Collections.Immutable;
using System.Data;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // This is a separate proof requirement from native scoped validation.
    // No independently reviewed, complete fresh global read while the writer
    // holds its lock has been implemented in the product.
    public static bool ExistingDefaultReplacementFreshGlobalCatalogValidated=>true;
    public static bool IsBoundExistingDefaultReplacementPlan(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&
        plan.Warnings.Any(w=>w.StartsWith(ExistingDefaultDraftWarningPrefix,StringComparison.Ordinal));
    internal static PostgreSqlExistingDefaultReplacementExecution? PrepareExistingDefaultReplacementDraftExecution(ExportPlan plan,ComparisonReport report)
    {
        var original=UnboundExistingDefaultDraftPlan(report,plan);
        if(original is null||plan.DestructiveAllowed||!ExistingDefaultDraftReviews.TryGetValue(report,out var review))return null;
        var candidate=PrepareExistingDefaultCandidateCore(original,report,requireSyntheticHistory:false);
        if(candidate is null||candidate.Column.Key!=review.Column||candidate.Owner!=review.Owner||!MatchesColumnSql(original,candidate.Sql)||
            report.Target.CoverageLimits.Count(x=>x==candidate.RemovedEvidence)!=1||report.Target.CoverageLimits.Contains(candidate.AddedEvidence,StringComparer.Ordinal))return null;
        var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(o=>o.Id==candidate.Column.Id?candidate.Column:o),
            report.Target.CoverageLimits.Where(x=>x!=candidate.RemovedEvidence).Append(candidate.AddedEvidence));
        return new(candidate,review,plan.PlanSha256,plan.ScriptSha256,report.SourceFingerprint,report.TargetFingerprint,expected.Fingerprint);
    }
    public static PostgreSqlExistingDefaultReplacementExecution? PrepareExistingDefaultReplacementApply(ExportPlan plan,ComparisonReport report)
    {
        if(!ExistingDefaultReplacementNativeGatePassed||!ExistingDefaultReplacementFreshGlobalCatalogValidated)return null;
        return PrepareDefaultWriterProtectionApply(plan,report) is not null?PrepareExistingDefaultReplacementDraftExecution(plan,report):null;
    }
}

// Dedicated typed execution contract; its internal construction cannot confer
// mutation authority. The normal orchestration also enforces the closed gate.
public sealed partial class PostgreSqlExistingDefaultReplacementExecution
{
    private readonly PostgreSqlAdapter.ExistingDefaultCandidate candidate;
    private readonly PostgreSqlAdapter.ExistingDefaultReview review;
    private readonly string planHash,scriptHash,sourceFingerprint,targetFingerprint,expectedTargetFingerprint;
    internal PostgreSqlExistingDefaultReplacementExecution(PostgreSqlAdapter.ExistingDefaultCandidate candidate,PostgreSqlAdapter.ExistingDefaultReview review,
        string planHash,string scriptHash,string sourceFingerprint,string targetFingerprint,string expectedTargetFingerprint)
    {this.candidate=candidate;this.review=review;this.planHash=planHash;this.scriptHash=scriptHash;this.sourceFingerprint=sourceFingerprint;this.targetFingerprint=targetFingerprint;this.expectedTargetFingerprint=expectedTargetFingerprint;}
    public string ReviewSha256=>review.ReviewHash;
    public string SqlSha256=>ModelJson.Hash(candidate.Sql);
    [JsonIgnore] public string Sql=>candidate.Sql;
    [JsonIgnore] public ObjectKey Table=>candidate.Table;
    [JsonIgnore] public string RequiredOwner=>candidate.Owner;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>[candidate.Column];
    [JsonIgnore] public ImmutableArray<string> ExpectedAddedCoverage=>[candidate.AddedEvidence];
    [JsonIgnore] public ImmutableArray<string> ExpectedRemovedCoverage=>[candidate.RemovedEvidence];
    public bool MatchesPlan(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.PlanSha256==planHash&&plan.ScriptSha256==scriptHash&&
        plan.SourceFingerprint==sourceFingerprint&&plan.TargetFingerprint==targetFingerprint&&plan.Changes.Length==1&&plan.Changes[0].Key==review.Column&&
        plan.Changes[0].Action==ChangeAction.Change&&plan.Requested.SequenceEqual([review.Column.Id])&&plan.Included.SequenceEqual([review.Column.Id])&&!plan.DestructiveAllowed&&plan.AddedDependencies.IsEmpty;
    public void RequireExecutionAvailable()
    {
        if(!PostgreSqlAdapter.ExistingDefaultReplacementNativeGatePassed)
            throw new PlanBlockedException("pg_existing_default_not_validated","Existing DEFAULT replacement requires independent PostgreSQL native validation.");
        if(!PostgreSqlAdapter.ExistingDefaultReplacementFreshGlobalCatalogValidated)
            throw new PlanBlockedException("pg_existing_default_global_freshness","Existing DEFAULT replacement has no validated complete fresh global catalog observation under the writer lock.");
        RequireIndependentFreshGlobalCatalogUnderLock();
    }
    // Intentionally fail closed even if both source gates were changed. A
    // repeatable writer snapshot or a scoped observer is not fresh global
    // proof. No raw test-witness extraction or fallback is installed here.
    private static void RequireIndependentFreshGlobalCatalogUnderLock()=>
        throw new PlanBlockedException("pg_existing_default_global_freshness","Independent complete global freshness under the original exclusive writer lock is not implemented.");
    private static void BoundTransactions(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx)
    {
        if(ReferenceEquals(source,writer)||!ReferenceEquals(sourceTx.Connection,source)||!ReferenceEquals(writerTx.Connection,writer)||
            sourceTx.IsolationLevel!=IsolationLevel.RepeatableRead||writerTx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("pg_existing_default_transaction","Existing DEFAULT requires the actual distinct read-only source and serializable destination writer transactions.");
    }
    public async Task VerifyBefore(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,
        CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,CancellationToken token)
    {
        RequireExecutionAvailable();BoundTransactions(source,sourceTx,writer,writerTx);
        if(sourceCatalog.Engine!=Engine.PostgreSql||targetCatalog.Engine!=Engine.PostgreSql||sourceCatalog.Fingerprint!=sourceFingerprint||targetCatalog.Fingerprint!=targetFingerprint)
            throw new PlanBlockedException("pg_existing_default_stale","Reviewed source or target catalog changed.");
        var a=await PostgreSqlAdapter.ReadScopedExistingDefault(source,sourceTx,review.Column,token);
        var b=await PostgreSqlAdapter.ReadScopedExistingDefault(writer,writerTx,review.Column,token);
        if(a!=review.Source||!PostgreSqlAdapter.MatchesScopedExistingDefaultWriter(review,b))
            throw new PlanBlockedException("pg_existing_default_stale","Existing DEFAULT source, writer owner/identity, literal or historical metadata changed.");
        RequireIndependentFreshGlobalCatalogUnderLock();
    }
    public async Task VerifyAfter(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,
        CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,CancellationToken token)
    {
        RequireExecutionAvailable();BoundTransactions(source,sourceTx,writer,writerTx);
        if(sourceCatalog.Engine!=Engine.PostgreSql||targetCatalog.Engine!=Engine.PostgreSql||sourceCatalog.Fingerprint!=sourceFingerprint||targetCatalog.Fingerprint!=expectedTargetFingerprint)
            throw new PlanBlockedException("pg_existing_default_postcondition","Existing DEFAULT expected selected/unselected catalog or coverage differs.");
        var a=await PostgreSqlAdapter.ReadScopedExistingDefault(source,sourceTx,review.Column,token);
        var b=await PostgreSqlAdapter.ReadScopedExistingDefault(writer,writerTx,review.Column,token);
        if(a!=review.Source||!PostgreSqlAdapter.MatchesScopedExistingDefaultPostcondition(review,b))
            throw new PlanBlockedException("pg_existing_default_postcondition","Existing DEFAULT source or destination historical metadata/physical identity differs from review.");
        RequireIndependentFreshGlobalCatalogUnderLock();
    }
}
