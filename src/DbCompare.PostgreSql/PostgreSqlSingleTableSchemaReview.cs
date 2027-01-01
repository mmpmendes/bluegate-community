using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string SingleTableSchemaReviewMarker="Reviewed independent new PostgreSQL populated schema evidence SHA-256: ";
    private sealed record SingleTableSchemaReview(SingleTableSchemaContract Contract,ExportPlan Plan,string Sql,string EvidenceSha256,
        ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage);
    private static readonly ConditionalWeakTable<ComparisonReport,Dictionary<string,SingleTableSchemaReview>> SingleTableSchemaReviews=new();

    // The native evidence is a separate immutable commitment attached to the
    // canonical review; it never leaks native identities into logical equality.
    // Ordinary export continues unchanged if no complete evidence exists.
    private static SingleTableSchemaReview? BindSingleTableSchemaReview(ComparisonReport report,ExportPlan draft,
        SingleTableSchemaWitness source,SingleTableSchemaAbsence target)
    {
        var contract=BindSingleTableSchemaContract(draft,report,source,target);
        if(contract is null||TrySingleTableSchema(report,contract.Table) is not { } candidate)return null;
        var digest=ModelJson.Hash(ModelJson.Serialize(contract));
        var plan=draft with{Warnings=draft.Warnings.Add(SingleTableSchemaReviewMarker+digest)};
        return new(contract,plan,candidate.Sql,digest,candidate.Expected,candidate.Coverage);
    }
    // Pure fixture: compare the bound review hash without exposing any writer
    // capability. Works while the product gate itself remains closed.
    internal static ExportPlan? DescribeBoundSingleTableSchemaReview(ComparisonReport report,ExportPlan draft,
        SingleTableSchemaWitness source,SingleTableSchemaAbsence target)=>BindSingleTableSchemaReview(report,draft,source,target)?.Plan;

    private static async Task ObserveSingleTableSchemaReviews(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(!SingleTableSchemaValidated)return;
        var available=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Table&&d.Action==ChangeAction.Add&&d.ExportSupported&&
            TrySingleTableSchema(report,d.Key) is not null).Take(65).ToArray();
        if(available.Length is 0 or >64)return;
        try
        {
            await using var a=new NpgsqlConnection(new NpgsqlConnectionStringBuilder(SecretConnection(source)){Pooling=false}.ConnectionString);
            await using var b=new NpgsqlConnection(new NpgsqlConnectionStringBuilder(SecretConnection(target)){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            foreach(var (db,tx) in new[]{(a,at),(b,bt)})
            {
                await using var q=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx){CommandTimeout=10};
                await q.ExecuteNonQueryAsync(token);
            }
            if((await CatalogInTransaction(a,at,token)).Fingerprint!=report.SourceFingerprint||
                (await CatalogInTransaction(b,bt,token)).Fingerprint!=report.TargetFingerprint)return;
            var reviews=new Dictionary<string,SingleTableSchemaReview>(StringComparer.Ordinal);
            foreach(var d in available)
            {
                var observed=await ObserveSingleTableSchemaWitness(a,at,d.Key,token);
                var absent=await ObserveSingleTableSchemaAbsence(b,bt,d.Key.Schema,token);
                if(observed is null||absent is null)continue;
                var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[d.Id],true,false,report.SourceEndpoint,report.TargetEndpoint);
                var draft=DescribeSingleTableSchemaPlan(report,request);
                if(draft is not null&&BindSingleTableSchemaReview(report,draft,observed,absent) is { } review)reviews.Add(d.Id,review);
            }
            await at.CommitAsync(token);await bt.CommitAsync(token);
            if(reviews.Count>0)SingleTableSchemaReviews.Add(report,reviews);
        }
        catch(PostgresException){}
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or KeyNotFoundException){}
    }
    private static ExportPlan? PlanSingleTableSchemaReview(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included)
    {
        if(!SingleTableSchemaValidated||request.ObjectIds.Length!=1||!SingleTableSchemaReviews.TryGetValue(report,out var reviews)||
            !reviews.TryGetValue(request.ObjectIds[0],out var review))return null;
        var exact=SingleTableSchemaPlan(report,request,included);
        return exact is not null&&exact.PlanSha256==review.Contract.PlanSha256?review.Plan:null;
    }
    public static bool IsSingleTableSchemaScope(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&
        plan.Changes.Any(c=>c.Key.Kind==ObjectKind.Schema)&&plan.Changes.Any(c=>c.Key.Kind==ObjectKind.Table);
    public static PostgreSqlSingleTableSchemaExecution? PrepareSingleTableSchemaApply(ExportPlan plan,ComparisonReport report)
    {
        if(!SingleTableSchemaValidated||!IsSingleTableSchemaScope(plan)||plan.Requested.Length!=1||!SingleTableSchemaReviews.TryGetValue(report,out var reviews)||
            !reviews.TryGetValue(plan.Requested[0],out var review))return null;
        try
        {
            var selection=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var fresh=PlanSingleTableSchemaReview(report,selection,Planning.CloseSelection(report,selection));
            return fresh is not null&&fresh.PlanSha256==plan.PlanSha256?new(review.Contract,review.Plan,review.Sql,review.EvidenceSha256,review.Expected,review.ExpectedCoverage):null;
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }
}

// Immutable reviewed spec. The sole constructor is internal and the product
// admission gate remains false. No part of this object executes DDL.
public sealed class PostgreSqlSingleTableSchemaExecution
{
    private readonly PostgreSqlAdapter.SingleTableSchemaContract contract;
    private readonly ExportPlan plan;
    internal PostgreSqlSingleTableSchemaExecution(PostgreSqlAdapter.SingleTableSchemaContract contract,ExportPlan plan,string sql,string evidence,
        ImmutableArray<CatalogObject> expected,ImmutableArray<string> coverage)
    {this.contract=contract;this.plan=plan;Sql=sql;EvidenceSha256=evidence;Expected=expected;ExpectedCoverage=coverage;}
    [JsonIgnore] public string Sql{get;}
    [JsonIgnore] public string RequiredOwner=>contract.Owner;
    [JsonIgnore] public ObjectKey Table=>contract.Table;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected{get;}
    [JsonIgnore] public ImmutableArray<string> ExpectedCoverage{get;}
    public string SqlSha256=>ModelJson.Hash(Sql);
    public string EvidenceSha256{get;}
    public bool MatchesFreshPlan(ExportPlan current)=>current.PlanSha256==plan.PlanSha256;
    private void RequireGate()
    {
        if(!PostgreSqlAdapter.SingleTableSchemaValidated)throw new PlanBlockedException("pg_schema_table_gate","Populated schema creation remains closed pending normal route qualification.");
    }
    public async Task VerifyBefore(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CancellationToken token)
    {
        RequireGate();if(!await PostgreSqlAdapter.VerifySingleTableSchemaBefore(contract,source,sourceTx,writer,writerTx,token))
            throw new PlanBlockedException("pg_schema_table_before","Complete reviewed source, writer identity, absent namespace or catalog differs.");
    }
    public async Task VerifyAfter(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CancellationToken token)
    {
        RequireGate();if(!await PostgreSqlAdapter.VerifySingleTableSchemaAfter(contract,source,sourceTx,writer,writerTx,token))
            throw new PlanBlockedException("pg_schema_table_after","Complete created catalog, source, owner or empty heap differs from review.");
    }
    public async Task VerifyCurrentTarget(NpgsqlConnection observer,NpgsqlTransaction observerTx,CancellationToken token)
    {
        RequireGate();if(!await PostgreSqlAdapter.VerifyCurrentSingleTableSchemaTarget(contract,observer,observerTx,token))
            throw new PlanBlockedException("pg_schema_table_current_target","Independent destination observation differs from the reviewed absent namespace or complete before catalog.");
    }
}
