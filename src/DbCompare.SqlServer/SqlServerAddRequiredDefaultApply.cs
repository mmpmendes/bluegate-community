using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Comparison/review and dormant transaction builder. No public execution spec
// exists while either independently fixed native gate is closed.
public static class SqlServerAddRequiredDefaultApply
{
    public static bool NativeGatePassed=>true;
    public static bool ExecutionQualified=>NativeGatePassed&&SqlServerAddRequiredDefaultDraft.NativeGatePassed;
    public static bool ConfirmationAccepted(string? effect,bool confirmed)=>effect is null||confirmed;
    public static string Granularity=>ExecutionQualified?"Independent reviewed application-only ADD int NOT NULL with named DEFAULT":"Independent reviewed ADD int NOT NULL with named DEFAULT (execution blocked)";
    private static readonly ConditionalWeakTable<ComparisonReport,SqlServerAddRequiredDefaultEvidence.Review> Reviews=new();
    internal static void Remember(ComparisonReport report,SqlServerAddRequiredDefaultEvidence.Review review)=>Reviews.Add(report,review);
    internal static SqlServerAddRequiredDefaultEvidence.Review? For(ComparisonReport report)=>Reviews.TryGetValue(report,out var value)?value:null;
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,SqlServerAddRequiredDefaultEvidence.Review review)
    {
        Planning.ValidateFingerprints(report,request);var p=review.Proposal;
        if(report.Engine!=Engine.SqlServer||selected.Length!=1||request.ObjectIds.Length!=1||selected[0]!=p.Column.Id||request.ObjectIds[0]!=p.Column.Id||request.AllowDestructive||For(report)!=review)
            throw new PlanBlockedException("required_default_selection","Review one NOT NULL column and named DEFAULT separately.");
        var artifact=SqlServerAddRequiredDefaultDraft.SyntheticReview(review,report,request);
        var d=report.Differences.SingleOrDefault(x=>x.Id==p.Column.Id);
        if(artifact is null||d is not {Action:ChangeAction.Add,ExportSupported:true}||d.SelectionGranularity!=Granularity||d.SourceDefinition!=artifact.Script||!d.Dependencies.IsEmpty)
            throw new PlanBlockedException("required_default_review","The typed required DEFAULT review is unavailable.");
        return Planning.CreatePlan(report,request,selected,artifact.Script,[ExecutionQualified?"Application-only operation; the standalone script remains blocked.":"Application-only draft; standalone script is blocked and automatic execution is not validated.","All rows present at application will expose the reviewed literal in the new NOT NULL column; future omitted or DEFAULT values use that literal. Explicit values remain explicit.","Specific confirmation of the existing-row effect is required in addition to backup and maintenance approval."]);
    }
    public static SqlServerAddRequiredDefaultExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!ExecutionQualified)return null;
        return PrepareDraft(plan,report);
    }
    internal static SqlServerAddRequiredDefaultExecution? PrepareDraft(ExportPlan plan,ComparisonReport report)
    {
        if(For(report) is not { } review)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var fresh=Plan(report,request,plan.Included,review);
            var effect=ExistingRowsEffect(plan,report);
            if(fresh.PlanSha256!=plan.PlanSha256||fresh.Script!=plan.Script||effect is null)return null;
            var spec=new SqlServerAddRequiredDefaultExecution(review,plan.PlanSha256,effect);
            return spec.MatchesFreshPlan(plan)?spec:null;
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
    public static string? ExistingRowsEffect(ExportPlan plan,ComparisonReport report)
    {
        if(For(report) is not { } review)return null;
        try
        {
            var req=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var rebuilt=Plan(report,req,plan.Included,review);
            if(rebuilt.PlanSha256!=plan.PlanSha256||rebuilt.Script!=plan.Script)return null;
            return "Todas as linhas existentes no momento da aplicação passarão a apresentar "+review.Proposal.Literal.ToString(System.Globalization.CultureInfo.InvariantCulture)+" na nova coluna "+review.Proposal.Column.DisplayName+". Valores omitidos ou DEFAULT em inserções futuras também usarão este literal.";
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
}
