using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // A bounded one-column model. No SQL, approval token or ExportPlan.
    internal sealed record NullFillDraft(ObjectKey Column, string Owner, int Literal, int EstimatedRows,
        string ReviewHash, string ExpectedTargetFingerprint)
    {
        internal string Preview => $"Pré-visualização não executável. {Column.DisplayName}: " +
            $"substituir apenas NULL por {Literal} em {EstimatedRows} linhas do destino e impor NOT NULL " +
            "na mesma transação. Manter o DEFAULT existente. Exige confirmação da alteração de dados.";

        internal bool MatchesConsent(string reviewedHash, bool confirmedDataChange) =>
            confirmedDataChange && ReviewHash == reviewedHash;
    }

    private static (IndependentColumnChange Context, int Value)? FillScope(ComparisonReport report, SelectionRequest request)
    {
        if (report.Engine != Engine.PostgreSql || report.Source.Engine != report.Engine ||
            report.Target.Engine != report.Engine || report.SourceEndpoint is null || report.TargetEndpoint is null ||
            report.SourceEndpoint == report.TargetEndpoint || request.SourceEndpoint != report.SourceEndpoint ||
            request.TargetEndpoint != report.TargetEndpoint || request.SourceFingerprint != report.SourceFingerprint ||
            request.TargetFingerprint != report.TargetFingerprint || request.IncludeDependencies || request.AllowDestructive ||
            request.ObjectIds is not [var id])
            return null;
        try
        {
            var delta = Compare(report.Source, report.Target).Differences.SingleOrDefault(d => d.Id == id);
            if (delta is null || !ChangesNullability(delta) ||
                report.Differences.SingleOrDefault(d => d.Id == id) is not { } reviewed ||
                reviewed.Key != delta.Key || reviewed.Action != delta.Action ||
                reviewed.SourceDefinition != delta.SourceDefinition || reviewed.TargetDefinition != delta.TargetDefinition)
                return null;
            var key = delta.Key;
            var context = ObserveIndependentColumnChange(report, key);
            if (context is null || !context.SourceColumn.NotNull || context.TargetColumn.NotNull ||
                context.SourceColumn.Position != 1 || !ChangesOnlyNullability(context.SourceColumn, context.TargetColumn))
                return null;
            var literal = ProvenIntegerLiteral(report.Source, key, context.SourceColumn.Default);
            if (literal is null || literal != ProvenIntegerLiteral(report.Target, key, context.TargetColumn.Default) ||
                !int.TryParse(literal, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
            foreach (var snapshot in new[] { report.Source, report.Target })
            {
                if (snapshot.Objects.Count(o => o.Key.Kind == ObjectKind.Column && o.Key.Schema == key.Schema &&
                    o.Key.Parent == key.Parent) != 1) return null;
                foreach (var proof in new[] { ViewEnvironmentEvidence, ViewBaseEvidence(context.Table),
                    UniqueEnvironmentEvidence, UniqueTableEvidence(context.Table) })
                    if (!snapshot.CoverageLimits.Contains(proof, StringComparer.Ordinal)) return null;
            }
            return (context, value);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException)
        { return null; }
    }

    internal static NullFillDraft? PreviewNullFill(ComparisonReport report, SelectionRequest request,
        ImmutableArray<int?> destination)
    {
        if (destination.IsDefaultOrEmpty || destination.Length > 10000 ||
            FillScope(report, request) is not { } scope) return null;
        var (context, value) = scope;
        var key = context.Source.Key;
        var id = key.Id;
        int count = destination.Count(n => n is null);
        if (count == 0) return null;
        var expected = CatalogSnapshot.Create(report.Engine, report.Target.Objects.Select(o =>
            o.Id == id ? o with { Definition = context.Source.Definition } : o), report.Target.CoverageLimits);
        // Heap order is immaterial. Preserve duplicates and bind all observed values.
        var hash = ModelJson.Hash(ModelJson.Serialize(new
        {
            operation = "pg17-fill-null-set-not-null-v1", request, context.Owner, value, count,
            before = destination.Order().ToArray(), expected.Fingerprint
        }));
        return new(key, context.Owner, value, count, hash, expected.Fingerprint);
    }
    // Pure acceptance oracle for the proposed transaction and its rollback.
    internal static bool MatchesNullFillOutcome(ComparisonReport before, SelectionRequest request,
        ImmutableArray<int?> original, string reviewHash, bool confirmedDataChange,
        CatalogSnapshot sourceAfter, CatalogSnapshot targetAfter, ImmutableArray<int?> observed,
        int updatedRows, bool rolledBack)
    {
        var plan = PreviewNullFill(before, request, original);
        if (plan is null || !plan.MatchesConsent(reviewHash, confirmedDataChange) ||
            sourceAfter.Fingerprint != request.SourceFingerprint || observed.IsDefault ||
            observed.Length != original.Length) return false;
        if (rolledBack)
            return targetAfter.Fingerprint == request.TargetFingerprint && original.Order().SequenceEqual(observed.Order());
        return updatedRows == plan.EstimatedRows && targetAfter.Fingerprint == plan.ExpectedTargetFingerprint &&
            original.Select(n => (int?)(n ?? plan.Literal)).Order().SequenceEqual(observed.Order());
    }
}
