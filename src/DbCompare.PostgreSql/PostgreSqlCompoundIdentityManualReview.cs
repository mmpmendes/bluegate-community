using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Review only. A successful observed compound graph is selectable as one
    // commented SQL artifact, not general CREATE or an automatic writer.
    private const string CompoundManualReviewGranularity="Independent compound PostgreSQL identity table (typed review)";
    private static readonly ConditionalWeakTable<ComparisonReport,CompoundCreateReview> ManualCompoundReviews=new();
    public static bool IsCompoundManualReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(x=>x.SelectionGranularity==CompoundManualReviewGranularity||x.SelectionGranularity==VariableCompoundManualGranularity);
    private static async Task<ComparisonReport> PromoteCompoundManualReview(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(CompoundIdentityCreateNativeGatePassed)return report;
        // ComparisonReport is the weak key of existing operation-specific
        // observations. Replacing it would discard already captured proof for
        // a different eligible operation. Preserve the original report; after
        // that independent operation is resolved, a fresh comparison can
        // qualify this compound table without reusing or moving any proof.
        if(IdentityReviews.TryGetValue(report,out _)||SingleTableSchemaReviews.TryGetValue(report,out _)||
            ExistingDefaultDraftReviews.TryGetValue(report,out _)||RemoveDefaultDraftReviews.TryGetValue(report,out _)||
            RemoveDefaultProtections.TryGetValue(report,out _))return report;
        try{
            var tables=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Table&&d.Action==ChangeAction.Add&&!d.ExportSupported).Select(d=>d.Key)
                .Where(k=>report.Source.Objects.Count(c=>c.Key.Kind==ObjectKind.Column&&c.Key.Schema==k.Schema&&c.Key.Parent==k.Name&&Parse<ColumnDef>(c.Definition).Identity is "a" or "d")==1&&
                    report.Source.Objects.Any(c=>c.Key.Kind==ObjectKind.Column&&c.Key.Schema==k.Schema&&c.Key.Parent==k.Name&&Parse<ColumnDef>(c.Definition).Default is not null))
                .Take(2).ToArray();
            if(tables.Length!=1)return report;
            var review=await CaptureClosedCompoundCreateReview(report,source,target,tables[0],ct);
            if(review is null)return report;
            var key=review.Draft.Table;
            var promoted=report with{Differences=report.Differences.Select(d=>d.Key==key?d with{ExportSupported=true,UnsupportedReason=null,
                SourceDefinition="-- "+review.Draft.Sql,Dependencies=[],Risks=[Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unknown],
                SelectionGranularity=CompoundManualReviewGranularity,Components=[new("Column",review.Draft.Identity.DisplayName,"Add",false,1),new("Column",review.Draft.Value.DisplayName,"Add",false,1),new("Sequence",review.Draft.Sequence.DisplayName,"Add",false,1),new("Constraint",review.Draft.Check.DisplayName,"Add",false,1)]}:d).ToImmutableArray()};
            ManualCompoundReviews.Add(promoted,review);
            return promoted;
        }catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is Npgsql.NpgsqlException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){return report;}
    }
    private static ExportPlan? PlanCompoundManualReview(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included)
    {
        if(!report.Differences.Any(d=>included.Contains(d.Id)&&d.SelectionGranularity==CompoundManualReviewGranularity))return null;
        if(!ManualCompoundReviews.TryGetValue(report,out var review)||request.AllowDestructive||included.Length!=1||request.ObjectIds.Length!=1||
            included[0]!=review.Draft.Table.Id||request.ObjectIds[0]!=review.Draft.Table.Id)
            throw new PlanBlockedException("pg_compound_manual_review","Review the independent compound table alone.");
        var commented="-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- "+review.Draft.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,commented,
            ["Exact observed table, owned identity sequence, literal default and named CHECK. Automatic application requires the separately qualified typed review.",
             "Source rows and live allocator state are not copied. The expected target is an empty new table.",
             ..(review.Source.Parameterized?new[]{"Typed identity bounds, increment, cache, cycle and owned sequence are independently observed. Confirm a restorable target backup; this normal Web review does not attest backup contents."}:Array.Empty<string>()),
             "Scoped native catalog review SHA-256: "+review.Digest]);
        RememberClosedCompoundPlan(plan,review);
        return plan;
    }
    private static async Task RevalidateCompoundManualReview(ComparisonReport report,ExportPlan plan,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(IsVariableCompoundManualReview(plan)){await RevalidateVariableCompoundManualReview(report,plan,source,target,ct);return;}
        if(!IsCompoundManualReview(plan))return;
        if(!ManualCompoundReviews.TryGetValue(report,out var old)||plan.Changes.Length!=1||
            (await CaptureClosedCompoundCreateReview(report,source,target,old.Draft.Table,ct)) is not { } fresh||fresh.Digest!=old.Digest)
            throw new PlanBlockedException("pg_compound_manual_stale","Compound table graph or destination namespace changed; compare again.");
    }
}
