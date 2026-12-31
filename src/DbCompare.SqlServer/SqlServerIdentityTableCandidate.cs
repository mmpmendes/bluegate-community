using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal sealed record IdentityTableCreateCandidate(string GuardedBody, ImmutableArray<CatalogObject> Expected);

// Offline candidate. DdlApply deliberately has no route to this helper.
internal static class SqlServerIdentityTableCandidate
{
    private static bool HasDboEvidence(CatalogSnapshot snapshot) =>
        snapshot.Engine == Engine.SqlServer &&
        snapshot.CoverageLimits.Contains("SQL Server catalog major version: 16", StringComparer.Ordinal) &&
        snapshot.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence, StringComparer.Ordinal);

    internal static IdentityTableCreateCandidate? Prepare(ExportPlan plan, ComparisonReport report)
    {
        if (plan.Engine != Engine.SqlServer || report.Engine != Engine.SqlServer ||
            !HasDboEvidence(report.Source) || !HasDboEvidence(report.Target) ||
            plan.SourceEndpoint is null || plan.TargetEndpoint is null ||
            plan.SourceEndpoint == plan.TargetEndpoint ||
            plan.SourceEndpoint != report.SourceEndpoint || plan.TargetEndpoint != report.TargetEndpoint ||
            plan.SourceFingerprint != report.SourceFingerprint || plan.TargetFingerprint != report.TargetFingerprint ||
            plan.Changes is not [var change] || change.Action != ChangeAction.Add ||
            change.Key is not { Kind: ObjectKind.Table, Schema: "dbo", Parent: null } key ||
            change.Id != key.Id || !change.Dependencies.IsEmpty || change.Risks.Contains(Risk.PossibleDataLoss) ||
            plan.Requested is not [var requested] || plan.Included is not [var included] ||
            requested != change.Id || included != requested || !plan.AddedDependencies.IsEmpty)
            return null;

        var table = report.Source.Objects.SingleOrDefault(o => o.Key == key);
        var columns = report.Source.Objects.Where(o => o.Key is { Kind: ObjectKind.Column, Schema: "dbo" } &&
            o.Key.Parent == key.Name).ToArray();
        if (table is not { Supported: true } || columns is not [{ Supported: true } column] ||
            !column.Dependencies.SequenceEqual([table.Id]) ||
            !report.Differences.Any(d => d.Id == table.Id && d.Key == key &&
                d.Action == ChangeAction.Add && d.ExportSupported) ||
            report.Target.Objects.Any(o => o.Key.Schema.Equals(key.Schema, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(o.Key.Parent, key.Name, StringComparison.OrdinalIgnoreCase)) ||
            report.Source.Objects.Concat(report.Target.Objects).Any(o => o.Id != column.Id &&
                (o.Dependencies.Contains(table.Id) || o.Dependencies.Contains(column.Id))))
            return null;

        try
        {
            if (JsonNode.Parse(table.Definition) is not JsonObject definition ||
                definition["defaultTableFilegroup"]?.GetValue<string>() != "PRIMARY" ||
                !EmptyInventory(definition, "children") || !EmptyInventory(definition, "indexes") ||
                JsonNode.Parse(column.Definition) is not JsonObject identity || !ExactIdentity(identity))
                return null;

            var exports = SqlServerExtendedTableExport.Build(report.Source, report.Target, new HashSet<string>());
            if (!exports.TryGetValue(table.Id, out var export) || !export.Dependencies.IsEmpty ||
                plan.Script != SqlServerModuleExport.Script(plan.TargetEndpoint.Database, plan.Included, exports) ||
                !MatchesAst(export.Sql, key, column.Key.Name))
                return null;

            return new(export.Sql, [table, column]);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    private static bool EmptyInventory(JsonObject definition, string field) =>
        definition.TryGetPropertyValue(field, out var value) && value is null or JsonArray { Count: 0 };

    private static bool ExactIdentity(JsonObject column) =>
        column["typeSchema"]?.GetValue<string>() == "sys" && column["typeName"]?.GetValue<string>() == "int" &&
        column["max_length"]?.GetValue<int>() == 4 && column["precision"]?.GetValue<int>() == 10 &&
        column["scale"]?.GetValue<int>() == 0 && column["is_identity"]?.GetValue<bool>() == true &&
        column["is_nullable"]?.GetValue<bool>() == false && column["identityNotForReplication"]?.GetValue<bool>() == false &&
        column["identitySeed"]?.GetValue<string>() == "1" && column["identityIncrement"]?.GetValue<string>() == "1";

    private static bool MatchesAst(string guardedBody, ObjectKey table, string columnName)
    {
        using var reader = new StringReader(guardedBody);
        var fragment = new TSql160Parser(true).Parse(reader, out var errors);
        if (errors.Count != 0 || fragment is not TSqlScript { Batches: [var batch] } ||
            batch.Statements is not [IfStatement, IfStatement, IfStatement, IfStatement, IfStatement, CreateTableStatement create] ||
            create.SchemaObjectName.Identifiers is not [var schema, var name] ||
            schema.Value != table.Schema || name.Value != table.Name ||
            create.OnFileGroupOrPartitionScheme is not { Name.Value: "PRIMARY", PartitionSchemeColumns.Count: 0 } ||
            create.Options.Count != 0 || create.Definition.TableConstraints.Count != 0 ||
            create.Definition.ColumnDefinitions is not [var column])
            return false;

        return column.ColumnIdentifier.Value == columnName &&
            column.DataType is SqlDataTypeReference { SqlDataTypeOption: SqlDataTypeOption.Int, Parameters.Count: 0 } &&
            column.IdentityOptions is
            {
                IdentitySeed: IntegerLiteral { Value: "1" },
                IdentityIncrement: IntegerLiteral { Value: "1" },
                IsIdentityNotForReplication: false
            } &&
            column.DefaultConstraint is null && column.Constraints is [NullableConstraintDefinition { Nullable: false }];
    }
}
