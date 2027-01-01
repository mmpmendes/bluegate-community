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
    public static string BigIntGranularity=>ExecutionQualifiedFor(RequiredDefaultValueType.Int64)?"Independent reviewed application-only ADD bigint NOT NULL with named DEFAULT":"Independent reviewed ADD bigint NOT NULL with named DEFAULT (execution blocked)";
    public static bool IsGranularity(string? value)=>value==Granularity||value==BigIntGranularity;
    internal static string GranularityFor(RequiredDefaultValueType value)=>value==RequiredDefaultValueType.Int64?BigIntGranularity:Granularity;
    internal static bool ExecutionQualifiedFor(RequiredDefaultValueType value)=>ExecutionQualified&&
        (value==RequiredDefaultValueType.Int32||value==RequiredDefaultValueType.Int64&&SqlServerAddRequiredDefaultProposal.BigIntDraftNativeGatePassed);
    public static bool ExecutionQualifiedForPlan(ExportPlan plan)=>plan.Changes is [var c]&&IsGranularity(c.SelectionGranularity)&&
        ExecutionQualifiedFor(c.SelectionGranularity==BigIntGranularity?RequiredDefaultValueType.Int64:RequiredDefaultValueType.Int32);
    internal static void Remember(ComparisonReport report,SqlServerAddRequiredDefaultEvidence.Review review)=>SqlServerScopedLegacyReview.Remember(report,review.Proposal.Column.Id,review);
    internal static SqlServerAddRequiredDefaultEvidence.Review? For(ComparisonReport report,string id)=>SqlServerScopedLegacyReview.For<SqlServerAddRequiredDefaultEvidence.Review>(report,id);
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,SqlServerAddRequiredDefaultEvidence.Review review)
    {
        Planning.ValidateFingerprints(report,request);var p=review.Proposal;
        if(report.Engine!=Engine.SqlServer||selected.Length!=1||request.ObjectIds.Length!=1||selected[0]!=p.Column.Id||request.ObjectIds[0]!=p.Column.Id||request.AllowDestructive||For(report,p.Column.Id)!=review)
            throw new PlanBlockedException("required_default_selection","Review one NOT NULL column and named DEFAULT separately.");
        var artifact=SqlServerAddRequiredDefaultDraft.SyntheticReview(review,report,request);
        var d=report.Differences.SingleOrDefault(x=>x.Id==p.Column.Id);
        if(artifact is null||d is not {Action:ChangeAction.Add,ExportSupported:true}||d.SelectionGranularity!=GranularityFor(p.ValueType)||d.SourceDefinition!=artifact.Script||!d.Dependencies.IsEmpty)
            throw new PlanBlockedException("required_default_review","The typed required DEFAULT review is unavailable.");
        return Planning.CreatePlan(report,request,selected,artifact.Script,[ExecutionQualifiedFor(p.ValueType)?"Application-only operation; the standalone script remains blocked.":"Application-only draft; standalone script is blocked and automatic execution is not validated.","All rows present at application will expose the reviewed literal in the new NOT NULL column; future omitted or DEFAULT values use that literal. Explicit values remain explicit.","Specific confirmation of the existing-row effect is required in addition to backup and maintenance approval."]);
    }
    public static SqlServerAddRequiredDefaultExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!ExecutionQualifiedForPlan(plan))return null;
        return PrepareDraft(plan,report);
    }
    internal static SqlServerAddRequiredDefaultExecution? PrepareDraft(ExportPlan plan,ComparisonReport report)
    {
        if(SqlServerScopedLegacyReview.ForSelection<SqlServerAddRequiredDefaultEvidence.Review>(report,plan) is not { } review)return null;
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
        if(SqlServerScopedLegacyReview.ForSelection<SqlServerAddRequiredDefaultEvidence.Review>(report,plan) is not { } review)return null;
        try
        {
            var req=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var rebuilt=Plan(report,req,plan.Included,review);
            if(rebuilt.PlanSha256!=plan.PlanSha256||rebuilt.Script!=plan.Script)return null;
            var p=review.Proposal;
            return "Todas as linhas existentes no momento da aplicação passarão a apresentar "+p.Literal.ToString(System.Globalization.CultureInfo.InvariantCulture)+" na nova coluna "+p.Column.DisplayName+
                (p.ValueType==RequiredDefaultValueType.Int64?" (bigint).":".")+" Valores omitidos ou DEFAULT em inserções futuras também usarão este literal.";
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
}
