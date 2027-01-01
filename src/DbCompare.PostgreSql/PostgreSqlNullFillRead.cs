using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    public static ObjectKey? NullFillColumn(ComparisonReport report, SelectionRequest request)
    {
        if (report.Engine != Engine.PostgreSql || report.Source.Engine != report.Engine ||
            report.Target.Engine != report.Engine || report.SourceEndpoint is null || report.TargetEndpoint is null ||
            report.SourceEndpoint == report.TargetEndpoint || request.SourceEndpoint != report.SourceEndpoint ||
            request.TargetEndpoint != report.TargetEndpoint || request.SourceFingerprint != report.SourceFingerprint ||
            request.TargetFingerprint != report.TargetFingerprint || request.IncludeDependencies || request.AllowDestructive ||
            request.ObjectIds is not [var id]) return null;
        try
        {
            var delta = report.Differences.SingleOrDefault(d => d.Id == id);
            if (delta is null || !ChangesNullability(delta) || delta.Key.Parent is null) return null;
            var key = delta.Key;
            string? Literal(CatalogSnapshot snapshot, string? definition, bool required)
            {
                if (!snapshot.CoverageLimits.Contains(DefaultEnvironmentEvidence) ||
                    snapshot.Objects.SingleOrDefault(o => o.Id == TypeDefaultsKey.Id) is not { } environment ||
                    Parse<TypeDefaultsDef>(environment.Definition).ServerVersionNum is not (>= 170000 and < 180000) ||
                    snapshot.Objects.SingleOrDefault(o => o.Id == id) is not { } obj ||
                    obj.Key != key || obj.Definition != definition) return null;
                var column = Parse<ColumnDef>(obj.Definition);
                if (column.TypeSchema != "pg_catalog" || column.Type != "integer" ||
                    column.NotNull != required || column.Generated != "" || column.Identity != "") return null;
                return ProvenIntegerLiteral(snapshot, key, column.Default);
            }
            return Literal(report.Source, delta.SourceDefinition, true) is { } literal &&
                literal == Literal(report.Target, delta.TargetDefinition, false) ? key : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException)
        { return null; }
    }

    // The Web session supplies the same read-only transaction that observed the target catalog.
    public static async Task<string> ReadNullFillPreview(ComparisonReport report, SelectionRequest selection,
        NpgsqlConnection db, NpgsqlTransaction tx, CancellationToken token)
    {
        var key = NullFillColumn(report, selection);
        if (key is null || tx.Connection != db || tx.IsolationLevel != System.Data.IsolationLevel.RepeatableRead)
            return "Estimativa indisponível. Catálogo ou transação incompatível.";
        await using var command = new NpgsqlCommand("SELECT current_setting('transaction_read_only') = 'on'", db, tx)
            { CommandTimeout = 10 };
        if (await command.ExecuteScalarAsync(token) is not true)
            return "Estimativa indisponível. A ligação exige uma transação só de leitura.";
        // Catalog identifiers only. The extra row detects overflow, never a sample.
        command.CommandText = $"""
            SELECT pg_catalog.count(*), pg_catalog.count(*) FILTER (WHERE missing)
            FROM (SELECT {Q(key.Name)} IS NULL AS missing FROM ONLY {Parent(key)} LIMIT 10001) AS observed
            """;
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return "Estimativa indisponível.";
        return SummarizeNullFill(reader.GetInt64(0), reader.GetInt64(1));
    }

    internal static string SummarizeNullFill(long rows, long missing)
    {
        if (rows < 0 || missing < 0 || missing > rows) return "Estimativa indisponível.";
        if (rows > 10000) return "Estimativa indisponível. O destino ultrapassa 10 000 linhas.";
        return $"Estimativa não executável. Linhas visíveis no destino: {rows}. Com NULL: {missing}. " +
            "Cobertura limitada à leitura atual da tabela, sem descendentes. " +
            "Não comprova completude, consentimento ou autorização de escrita.";
    }
}
