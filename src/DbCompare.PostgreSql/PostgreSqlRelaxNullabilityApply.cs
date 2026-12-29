using DbCompare.Core;
using System.Text.Json;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlRelaxNullabilityExecution(string Sql,ObjectKey Table,string RequiredOwner,CatalogObject Expected);

public sealed partial class PostgreSqlAdapter
{
    private static bool RelaxesNullability(Difference difference)=>
        difference.Key.Kind==ObjectKind.Column&&difference.Action==ChangeAction.Change&&
        difference.SourceDefinition is { } source&&difference.TargetDefinition is { } target&&
        IsRelaxation(Parse<ColumnDef>(source),Parse<ColumnDef>(target));

    private static bool IsRelaxation(ColumnDef source,ColumnDef target)=>
        !source.NotNull&&target.NotNull&&source.Default==target.Default;

    public static PostgreSqlRelaxNullabilityExecution? PrepareRelaxNullabilityApply(ExportPlan plan,ComparisonReport report)
    {
        try
        {
            var actual=ApprovedColumnChange(plan,report);
            if(actual is null||!RelaxesNullability(actual))return null;
            var context=ObserveIndependentColumnChange(report,actual.Key);
            if(context is null||context.SourceColumn.Default is not null||context.TargetColumn.Default is not null||
                !IsRelaxation(context.SourceColumn,context.TargetColumn)||(context.SourceColumn with{NotNull=true})!=context.TargetColumn||
                actual.SourceDefinition!=context.Source.Definition||actual.TargetDefinition!=context.Target.Definition)return null;

            foreach(var snapshot in new[]{report.Source,report.Target})
                if(!snapshot.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||
                    !snapshot.CoverageLimits.Contains(ViewBaseEvidence(context.Table),StringComparer.Ordinal)||
                    !snapshot.CoverageLimits.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal)||
                    !snapshot.CoverageLimits.Contains(UniqueTableEvidence(context.Table),StringComparer.Ordinal))return null;

            var sql="ALTER TABLE "+Name(context.Table)+" ALTER COLUMN "+Q(actual.Key.Name)+" DROP NOT NULL;";
            return MatchesColumnSql(plan,sql)?new(sql,context.Table,context.Owner,context.Source):null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    public static string? ExplainColumnApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareRelaxNullabilityApply(plan,report) is not null)return null;
        try
        {
            if(report.Differences.Any(d=>plan.Included.Contains(d.Id,StringComparer.Ordinal)&&RelaxesNullability(d)))
                return "pg_nullability_proof: Automatic DROP NOT NULL requires a single existing int4 column in an equivalent independent heap, with verified owner and dependencies.";
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return ExplainDefaultApply(plan,report);}
        return ExplainDefaultApply(plan,report);
    }
}
