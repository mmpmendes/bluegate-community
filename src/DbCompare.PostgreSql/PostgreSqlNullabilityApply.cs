using DbCompare.Core;
using System.Text.Json;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlRelaxNullabilityExecution(string Sql,ObjectKey Table,string RequiredOwner,CatalogObject Expected);
public sealed record PostgreSqlNullabilityExecution(string Sql,ObjectKey Table,string RequiredOwner,CatalogObject Expected,bool SetsNotNull);

public sealed partial class PostgreSqlAdapter
{
    private static bool ChangesNullability(Difference difference)=>
        difference.Key.Kind==ObjectKind.Column&&difference.Action==ChangeAction.Change&&
        difference.SourceDefinition is { } source&&difference.TargetDefinition is { } target&&
        ChangesOnlyNullability(Parse<ColumnDef>(source),Parse<ColumnDef>(target));

    private static bool ChangesOnlyNullability(ColumnDef source,ColumnDef target)=>
        source.NotNull!=target.NotNull&&(source with{NotNull=target.NotNull})==target;

    private static PostgreSqlNullabilityExecution? TryVerifiedNullability(ComparisonReport report,ObjectKey column)
    {
        try
        {
            var context=ObserveIndependentColumnChange(report,column);
            if(context is null||context.SourceColumn.Default is not null||!ChangesOnlyNullability(context.SourceColumn,context.TargetColumn))return null;

            foreach(var snapshot in new[]{report.Source,report.Target})
                if(!snapshot.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||
                    !snapshot.CoverageLimits.Contains(ViewBaseEvidence(context.Table),StringComparer.Ordinal)||
                    !snapshot.CoverageLimits.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal)||
                    !snapshot.CoverageLimits.Contains(UniqueTableEvidence(context.Table),StringComparer.Ordinal))return null;

            var action=context.SourceColumn.NotNull?"SET NOT NULL":"DROP NOT NULL";
            var sql="ALTER TABLE "+Name(context.Table)+" ALTER COLUMN "+Q(column.Name)+" "+action+";";
            return new(sql,context.Table,context.Owner,context.Source,context.SourceColumn.NotNull);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    public static PostgreSqlNullabilityExecution? PrepareNullabilityApply(ExportPlan plan,ComparisonReport report)
    {
        var actual=ApprovedColumnChange(plan,report);
        if(actual is null)return null;
        var candidate=TryVerifiedNullability(report,actual.Key);
        var target=report.Target.Objects.SingleOrDefault(x=>x.Id==actual.Id);
        if(candidate is null||target is null||actual.SourceDefinition!=candidate.Expected.Definition||actual.TargetDefinition!=target.Definition||
            !MatchesColumnSql(plan,candidate.Sql))return null;
        return candidate;
    }

    public static PostgreSqlRelaxNullabilityExecution? PrepareRelaxNullabilityApply(ExportPlan plan,ComparisonReport report)=>
        PrepareNullabilityApply(plan,report) is {SetsNotNull:false} change?new(change.Sql,change.Table,change.RequiredOwner,change.Expected):null;

    public static string? ExplainColumnApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareNullabilityApply(plan,report) is not null)return null;
        try
        {
            if(report.Differences.Any(d=>plan.Included.Contains(d.Id,StringComparer.Ordinal)&&ChangesNullability(d)))
                return "pg_nullability_proof: Automatic nullability changes require a single existing int4 column in an equivalent independent heap, with verified owner and dependencies.";
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return ExplainDefaultApply(plan,report);}
        return ExplainDefaultApply(plan,report);
    }
}
