using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    public const string OrdinalReviewLabel="PostgreSQL ordinal rebuild review (non-executable)";
    public static bool IsOrdinalReorderPreview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(d=>d.SelectionGranularity==OrdinalReviewLabel);
    private static bool OrdinalOnly(Difference d)
    {
        try
        {
            if(d.Action!=ChangeAction.Change||d.Key.Kind!=ObjectKind.Column||d.Key.Parent is null||d.SourceDefinition is null||d.TargetDefinition is null)return false;
            var a=Parse<ColumnDef>(d.SourceDefinition);var b=Parse<ColumnDef>(d.TargetDefinition);
            return OrdinalOrdinaryColumn(a)&&OrdinalOrdinaryColumn(b)&&a.Position!=b.Position&&(a with{Position=b.Position})==b;
        }
        catch(System.Text.Json.JsonException){return false;}
    }
    private static async Task<ComparisonReport> PromoteOrdinalReviewAsync(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        // Bounded positive review only. Never classify unrelated columns or
        // hide any unsupported difference. Each group is reconstructed as one
        // indivisible selected table instead of two misleading ALTERs.
        var groups=report.Differences.Where(OrdinalOnly).GroupBy(d=>(d.Key.Schema,d.Key.Parent)).Where(g=>g.Count()==2).Take(17).ToArray();
        if(groups.Length==0||groups.Length>16)return report;
        var changes=report.Differences.ToList();
        await using var a=new NpgsqlConnection(SecretConnection(source));await using var b=new NpgsqlConnection(SecretConnection(target));
        await a.OpenAsync(token);await b.OpenAsync(token);
        foreach(var group in groups)
        {
            var table=new ObjectKey(ObjectKind.Table,group.Key.Schema,group.Key.Parent!);var ids=group.Select(d=>d.Id).ToHashSet(StringComparer.Ordinal);
            if(changes.Any(d=>d.Key==table||d.Key.Schema==table.Schema&&d.Key.Parent==table.Name&&!ids.Contains(d.Id)))continue;
            OrdinalReorderDraft? draft;
            try{draft=await ObserveOrdinalReorderReviewAsync(a,b,table,token);}catch(OperationCanceledException){throw;}catch(NpgsqlException){continue;}
            if(draft is null||draft.Source.CatalogFingerprint!=report.SourceFingerprint||draft.Target.CatalogFingerprint!=report.TargetFingerprint||DescribeOrdinalCommands(draft) is null)continue;
            var definitions=report.Source.Objects.Single(x=>x.Id==table.Id);var prior=report.Target.Objects.Single(x=>x.Id==table.Id);
            changes.RemoveAll(d=>ids.Contains(d.Id));
            changes.Add(new(table.Id,table,ChangeAction.Change,definitions.Definition,prior.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],
                [new NativeComponent("Column",draft.First.Name,"Change",false,1),new NativeComponent("Column",draft.Second.Name,"Change",false,1)],OrdinalReviewLabel));
        }
        return report with{Differences=changes.OrderBy(d=>d.Id,StringComparer.Ordinal).ToImmutableArray()};
    }

    public async Task<ExportPlan> ReviewOrdinalRecoveryAsync(Endpoint source,Endpoint target,Endpoint restored,SelectionRequest selection,CancellationToken token)
    {
        Planning.ValidateEndpoints(Engine,source,target);Planning.ValidateEndpoints(Engine,target,restored);
        return await ReviewOrdinalPlan(await CompareAsync(source,target,token),source,target,selection,token,restored);
    }
    private static async Task<ExportPlan> ReviewOrdinalPlan(ComparisonReport report,Endpoint source,Endpoint target,SelectionRequest selected,CancellationToken token,Endpoint? restored=null,Action<OrdinalReorderDraft,OrdinalReorderCommandPlan,OrdinalRecoveryReview>? observed=null)
    {
        var included=Planning.CloseSelection(report,selected);
        if(selected.ObjectIds.Length!=1||included is not [var id]||selected.IncludeDependencies||selected.AllowDestructive||report.Differences.Single(d=>d.Id==id) is not {SelectionGranularity:OrdinalReviewLabel} change)
            throw new PlanBlockedException("pg_ordinal_selection","Select only the reviewed PostgreSQL ordinal reconstruction table.");
        await using var a=new NpgsqlConnection(SecretConnection(source));await using var b=new NpgsqlConnection(SecretConnection(target));
        await a.OpenAsync(token);await b.OpenAsync(token);
        var draft=await ObserveOrdinalReorderReviewAsync(a,b,change.Key,token);
        if(draft is null||draft.Source.CatalogFingerprint!=report.SourceFingerprint||draft.Target.CatalogFingerprint!=report.TargetFingerprint||DescribeOrdinalCommands(draft) is not {} plan)
            throw new PlanBlockedException("pg_ordinal_review_stale","Complete fresh ordinal review unavailable; compare again.");
        var warnings=new List<string>{draft.Preview,"Review digest: "+draft.ReviewDigest,"Typed command digest: "+plan.PlanDigest};
        if(restored is not null)
        {
            await using var copy=new NpgsqlConnection(SecretConnection(restored));await copy.OpenAsync(token);
            var recovery=await ObserveOrdinalRecoveryAsync(a,b,copy,draft,token)??throw new PlanBlockedException("pg_ordinal_recovery","Independent restored selected-table backup does not match the reviewed destination.");
            warnings.Add("Restored selected table verified independently. Recovery review: "+recovery.RecoveryDigest);
            observed?.Invoke(draft,plan,recovery);
        }
        else warnings.Add("Restored backup must be independently reviewed before any replacement is eligible.");
        // The script is deliberately stopped and commands are comments only.
        // This review does not itself permit execution or set a final approval.
        return Planning.CreatePlan(report,selected,included,plan.StoppedArtifact,warnings);
    }
}
