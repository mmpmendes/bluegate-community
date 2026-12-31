using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record FillDefaults(RemoveDefaultObservation Source, RemoveDefaultObservation Target);

    internal static FillDefaults? MatchFillDefaults(ComparisonReport report, SelectionRequest selection,
        RemoveDefaultObservation? source, RemoveDefaultObservation? target)
    {
        if (FillScope(report, selection) is not { } scope || source is null || target is null ||
            source.ClusterId == target.ClusterId && source.DatabaseOid == target.DatabaseOid ||
            source.Database != report.SourceEndpoint!.Database || target.Database != report.TargetEndpoint!.Database)
            return null;
        foreach (var observation in new[] { source, target })
            if (!ValidRemoveDefaultObservation(observation, scope.Context.Source.Key, true) ||
                observation.Owner != scope.Context.Owner || observation.Literal != scope.Value ||
                observation.Historical.AttributeNumber != 1) return null;
        return new(source, target);
    }

    // Repeat the full adapter inventory. A scoped row alone never establishes coverage.
    internal static async Task<FillDefaults?> ObserveFillDefaults(ComparisonReport report, SelectionRequest selection,
        NpgsqlTransaction left, NpgsqlTransaction right, CancellationToken token)
    {
        if (NullFillColumn(report, selection) is not { } key || left.Connection is not { } a ||
            right.Connection is not { } b || a == b) return null;
        await PostgreSqlAddDefaultCatalogWitness.RequireCaptureSnapshot(a, left, token);
        await PostgreSqlAddDefaultCatalogWitness.RequireCaptureSnapshot(b, right, token);
        var source = await ReadDefaultCore(a, left, key, true, true, token);
        var target = await ReadDefaultCore(b, right, key, true, true, token);
        if (source is null || target is null) return null;
        var src = await CatalogInTransactionCore(a, left, token, null, fillDefault: source);
        var dst = await CatalogInTransactionCore(b, right, token, null, fillDefault: target);
        Planning.VerifyUnchanged(report, src, dst);
        var fresh = Compare(src, dst) with { SourceEndpoint = report.SourceEndpoint, TargetEndpoint = report.TargetEndpoint };
        return MatchFillDefaults(fresh, selection, source, target);
    }
}
