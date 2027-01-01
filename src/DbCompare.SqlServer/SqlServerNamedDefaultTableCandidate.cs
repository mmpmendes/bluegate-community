using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal sealed record NamedDefaultTableCreateCandidate(string GuardedBody, ImmutableArray<CatalogObject> Expected);

// Research preparation only. Runtime observations and writer routing are separate gates.
internal static class SqlServerNamedDefaultTableCandidate
{
    internal static NamedDefaultTableCreateCandidate? Prepare(ExportPlan plan, ComparisonReport report)
    {
        if (plan.Engine != Engine.SqlServer || report.Engine != Engine.SqlServer ||
            plan.SourceEndpoint is null || plan.TargetEndpoint is null || plan.SourceEndpoint == plan.TargetEndpoint ||
            plan.SourceEndpoint != report.SourceEndpoint || plan.TargetEndpoint != report.TargetEndpoint ||
            plan.SourceFingerprint != report.SourceFingerprint || plan.TargetFingerprint != report.TargetFingerprint ||
            !DboObserved(report.Source) || !DboObserved(report.Target) ||
            plan.Changes is not [var change] || change.Action != ChangeAction.Add ||
            change.Key is not { Kind: ObjectKind.Table, Schema: "dbo", Parent: null } key ||
            change.Id != key.Id || !change.Dependencies.IsEmpty || change.Risks.Contains(Risk.PossibleDataLoss) ||
            plan.Requested is not [var requested] || plan.Included is not [var included] ||
            included != requested || included != change.Id || !plan.AddedDependencies.IsEmpty)
            return null;

        var table = report.Source.Objects.SingleOrDefault(obj => obj.Key == key);
        var children = report.Source.Objects.Where(obj => obj.Key.Schema == key.Schema && obj.Key.Parent == key.Name).ToArray();
        if (table is not { Supported: true } || !table.Dependencies.IsEmpty || children.Length != 2)
            return null;

        var column = children.FirstOrDefault(obj => obj.Key.Kind == ObjectKind.Column);
        var constraint = children.FirstOrDefault(obj => obj.Key.Kind == ObjectKind.Constraint);
        if (column is not { Supported: true } || constraint is not { Supported: true } ||
            !column.Dependencies.SequenceEqual([table.Id]) || !constraint.Dependencies.SequenceEqual([table.Id]) ||
            !report.Differences.Any(d => d.Id == table.Id && d.Key == key && d.Action == ChangeAction.Add && d.ExportSupported))
            return null;

        CatalogObject[] expected = [table, column, constraint];
        var selectedIds = expected.Select(obj => obj.Id).ToHashSet(StringComparer.Ordinal);
        if (report.Target.Objects.Any(obj => obj.Key.Schema.Equals(key.Schema, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(obj.Key.Parent, key.Name, StringComparison.OrdinalIgnoreCase)) ||
            report.Source.Objects.Concat(report.Target.Objects).Any(obj => !selectedIds.Contains(obj.Id) &&
                obj.Dependencies.Any(selectedIds.Contains)))
            return null;

        try
        {
            if (JsonNode.Parse(table.Definition) is not JsonObject definition ||
                definition["defaultTableFilegroup"]?.GetValue<string>() != "PRIMARY" ||
                definition["children"] is not JsonArray { Count: 1 } ||
                !definition.TryGetPropertyValue("indexes", out var indexes) || indexes is not (null or JsonArray { Count: 0 }) ||
                JsonNode.Parse(column.Definition) is not JsonObject col || !PlainInt(col) ||
                JsonNode.Parse(constraint.Definition) is not JsonObject namedDefault ||
                namedDefault["type_desc"]?.GetValue<string>() != "DEFAULT_CONSTRAINT" ||
                namedDefault["constraintColumn"]?.GetValue<string>() != column.Key.Name ||
                col["defaultDefinition"]?.GetValue<string>() != namedDefault["definition"]?.GetValue<string>())
                return null;

            var exports = SqlServerExtendedTableExport.Build(report.Source, report.Target, new HashSet<string>());
            if (!exports.TryGetValue(table.Id, out var export) || !export.Dependencies.IsEmpty ||
                plan.Script != SqlServerModuleExport.Script(plan.TargetEndpoint.Database, plan.Included, exports) ||
                !MatchesAst(export.Sql, key, column.Key.Name, constraint.Key.Name))
                return null;

            return new(export.Sql, [..expected]);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    private static bool DboObserved(CatalogSnapshot snapshot) =>
        snapshot.Engine == Engine.SqlServer &&
        snapshot.CoverageLimits.Contains("SQL Server catalog major version: 16", StringComparer.Ordinal) &&
        snapshot.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence, StringComparer.Ordinal);

    private static bool PlainInt(JsonObject column) =>
        column["typeSchema"]?.GetValue<string>() == "sys" && column["typeName"]?.GetValue<string>() == "int" &&
        column["max_length"]?.GetValue<int>() == 4 && column["precision"]?.GetValue<int>() == 10 &&
        column["scale"]?.GetValue<int>() == 0 && column["is_identity"]?.GetValue<bool>() == false &&
        column["is_nullable"]?.GetValue<bool>() == false;

    private static bool MatchesAst(string guardedBody, ObjectKey table, string columnName, string constraintName)
    {
        using var reader = new StringReader(guardedBody);
        var fragment = new TSql160Parser(true).Parse(reader, out var errors);
        if (errors.Count != 0 || fragment is not TSqlScript { Batches: [var batch] } ||
            batch.Statements is not [IfStatement, IfStatement, IfStatement, IfStatement, IfStatement, CreateTableStatement create] ||
            create.SchemaObjectName.Identifiers is not [var schema, var name] ||
            schema.Value != table.Schema || name.Value != table.Name ||
            create.OnFileGroupOrPartitionScheme is not { Name.Value: "PRIMARY", PartitionSchemeColumns.Count: 0 } ||
            create.Options.Count != 0 || create.Definition.TableConstraints.Count != 0 ||
            create.Definition.ColumnDefinitions is not [var column] || column.ColumnIdentifier.Value != columnName ||
            column.DataType is not SqlDataTypeReference { SqlDataTypeOption: SqlDataTypeOption.Int, Parameters.Count: 0 } ||
            column.IdentityOptions is not null || column.Index is not null ||
            column.Constraints is not [NullableConstraintDefinition { Nullable: false }] ||
            column.DefaultConstraint is not { ConstraintIdentifier.Value: var identifier, WithValues: false } defaultConstraint ||
            identifier != constraintName)
            return false;

        // Start with one positive literal so no conversion or evaluation policy is inferred.
        var value = defaultConstraint.Expression;
        while (value is ParenthesisExpression parenthesis)
            value = parenthesis.Expression;
        return value is IntegerLiteral { Value: "7" };
    }
}
