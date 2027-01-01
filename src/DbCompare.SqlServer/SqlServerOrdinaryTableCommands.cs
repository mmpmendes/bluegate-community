using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// A closed, pure command/expected-logical-catalog projection. Native catalog
// completeness, session conditions, physical namespace/ownership, permissions,
// actual deparser equivalence and transactional guards remain provider duties.
// Nothing in this type authorizes execution.
internal static class SqlServerOrdinaryTableCommands
{
    internal sealed record Command(string Sql, ImmutableArray<string> Components, ImmutableArray<string> DependsOn);
    internal sealed record Plan(string ReviewSha256, string ObservedSha256, ImmutableArray<Command> Commands,
        CatalogSnapshot ExpectedTarget, string PlanSha256)
    {
        internal bool CanApply => false;
    }

    private static string Q(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    internal static Plan? Build(ComparisonReport report, SelectionRequest request,
        SqlServerNewTableComponentContract.Composition composition, OrdinaryTableScopedReview review)
    {
        try
        {
            if (report.Engine != Engine.SqlServer || composition.Spec.Engine != Engine.SqlServer) return null;
            var spec = OrdinaryTableContract.Validate(composition.Spec);
            var table = report.Source.Objects.Single(o => o.Key == spec.Table);
            var schemaKey = new ObjectKey(ObjectKind.Schema, spec.Table.Schema, spec.Table.Schema);
            // The currently typed heap contract has no representation for a
            // different owner; equivalent observed dbo schemas only.
            if (!SqlServerNullabilityExport.DboSchema(report.Source.Objects.Single(o => o.Key == schemaKey)) ||
                !SqlServerNullabilityExport.DboSchema(report.Target.Objects.Single(o => o.Key == schemaKey))) return null;
            var basis = spec with
            {
                Columns = spec.Columns.Select(c => c with { Default = null }).ToImmutableArray(),
                Keys = [], Checks = [], Indexes = []
            };
            var children = report.Source.Objects.Where(o => o.Key.Schema == spec.Table.Schema &&
                o.Key.Parent == spec.Table.Name).ToArray();
            // Reparse independent observed source, never generate from a caller
            // edited record (even a caller that recomputed its digest).
            var independentlyBound = SqlServerNewTableComponentContract.Compose(table, children, basis);
            if (independentlyBound is null ||
                ModelJson.Serialize(independentlyBound) != ModelJson.Serialize(composition) ||
                independentlyBound.SpecSha256 != OrdinaryTableContract.Digest(spec)) return null;
            var scope = OrdinaryTableScopeReview.Bind(report, request, independentlyBound.Spec);
            if (ModelJson.Serialize(scope) != ModelJson.Serialize(review) || !scope.AtomicComponents.IsEmpty) return null;

            var members = OrdinaryTableContract.Members(spec);
            var standalone = spec.Indexes.Select(ix => ix.Key.Id).ToHashSet(StringComparer.Ordinal);
            var createGroup = members.Where(m => m.Key != schemaKey && !standalone.Contains(m.Key.Id)).ToArray();
            if (createGroup.Length == 0) return null;
            var filegroup = JsonNode.Parse(table.Definition)?["defaultTableFilegroup"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(filegroup) || filegroup.Length > 128 ||
                filegroup.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029') ||
                filegroup.StartsWith("<system-generated:", StringComparison.Ordinal)) return null;
            // Strict Unicode roundtrip, as in the typed identifier contract.
            _ = new System.Text.UTF8Encoding(false, true).GetByteCount(filegroup);
            var cols = spec.Columns.ToDictionary(c => c.Key.Id, StringComparer.Ordinal);
            var name = Q(spec.Table.Schema) + "." + Q(spec.Table.Name);
            string ColumnList(ImmutableArray<string> ids) => string.Join(", ", ids.Select(id => Q(cols[id].Key.Name) + " ASC"));
            static string Operator(OrdinaryIntegerComparison op) => op switch
            {
                OrdinaryIntegerComparison.Equal => "=",
                OrdinaryIntegerComparison.NotEqual => "<>",
                OrdinaryIntegerComparison.Less => "<",
                OrdinaryIntegerComparison.LessOrEqual => "<=",
                OrdinaryIntegerComparison.Greater => ">",
                OrdinaryIntegerComparison.GreaterOrEqual => ">=",
                _ => throw new ArgumentException("Unknown comparison")
            };
            static string Type(OrdinaryIntegerType type) => type switch
            {
                OrdinaryIntegerType.TinyInt => "tinyint",
                OrdinaryIntegerType.SmallInt => "smallint",
                OrdinaryIntegerType.Int => "int",
                OrdinaryIntegerType.BigInt => "bigint",
                _ => throw new ArgumentException("Unknown type")
            };

            var definitions = new List<string>();
            foreach (var c in spec.Columns)
            {
                var sql = Q(c.Key.Name) + " " + Type(c.Type);
                if (c.Identity is {} identity)
                    sql += " IDENTITY(" + N(identity.Start) + ", " + N(identity.Increment) + ")";
                sql += c.Nullable ? " NULL" : " NOT NULL";
                if (c.Default is { Key: {} key } literal)
                    sql += " CONSTRAINT " + Q(key.Name) + " DEFAULT (" + N(literal.Value) + ")";
                // Column CHECK syntax preserves parent_column_id, unlike an
                // equivalent table-level predicate, which is a distinct object.
                foreach (var ck in spec.Checks.Where(ck => ck.ColumnId == c.Key.Id))
                    sql += " CONSTRAINT " + Q(ck.Key.Name) + " CHECK (" + Q(c.Key.Name) + " " + Operator(ck.Operator) + " " + N(ck.Value) + ")";
                definitions.Add(sql);
            }
            foreach (var key in spec.Keys)
                definitions.Add("CONSTRAINT " + Q(key.Key.Name) + (key.Primary ? " PRIMARY KEY" : " UNIQUE") +
                    " NONCLUSTERED (" + ColumnList(key.ColumnIds) + ") ON " + Q(filegroup));
            var commands = ImmutableArray.CreateBuilder<Command>();
            var createIds = createGroup.Select(m => m.Key.Id).ToImmutableArray();
            var createSet = createIds.ToHashSet(StringComparer.Ordinal);
            commands.Add(new("CREATE TABLE " + name + " (\n    " + string.Join(",\n    ", definitions) +
                "\n) ON " + Q(filegroup) + ";", createIds,
                createGroup.SelectMany(m => m.Dependencies).Where(d => !createSet.Contains(d))
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray()));
            foreach (var ix in spec.Indexes)
            {
                var member = members.Single(m => m.Key == ix.Key);
                commands.Add(new("CREATE " + (ix.Unique ? "UNIQUE " : "") + "NONCLUSTERED INDEX " + Q(ix.Key.Name) +
                    " ON " + name + " (" + ColumnList(ix.ColumnIds) + ") ON " + Q(filegroup) + ";",
                    [ix.Key.Id], member.Dependencies));
            }
            var expectedIds = scope.Components.Where(c => c.State == OrdinarySchemaState.Absent)
                .Select(c => c.Key.Id).ToHashSet(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal) { schemaKey.Id };
            foreach (var command in commands)
                if (!command.DependsOn.All(seen.Contains) || command.Components.Any(id => !seen.Add(id))) return null;
            seen.Remove(schemaKey.Id);
            if (!seen.SetEquals(expectedIds) || !seen.SetEquals(independentlyBound.Observed.Select(o => o.Id))) return null;
            // Exact source observations specify a postcondition, not a claim
            // that our rendered SQL will reproduce native raw metadata (e.g.
            // expression deparser, catalog ordering or filegroup defaults).
            var expected = CatalogSnapshot.Create(Engine.SqlServer,
                report.Target.Objects.Concat(independentlyBound.Observed), report.Target.CoverageLimits);
            if (!expected.Objects.Where(o => !seen.Contains(o.Id)).SequenceEqual(report.Target.Objects)
                    && ModelJson.Serialize(expected.Objects.Where(o => !seen.Contains(o.Id))) != ModelJson.Serialize(report.Target.Objects))
                return null;
            var ordered = commands.ToImmutable();
            var digest = ModelJson.Hash(ModelJson.Serialize(new { Version = "sql_ordinary_table_commands_v1",
                scope.ReviewSha256, independentlyBound.ObservedSha256, Commands = ordered, ExpectedTarget = expected.Fingerprint }));
            return new(scope.ReviewSha256, independentlyBound.ObservedSha256, ordered, expected, digest);
        }
        catch (Exception e) when (e is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException)
        { return null; }
    }
}
