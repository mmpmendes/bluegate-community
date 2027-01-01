using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

internal enum TableCreateObservationPhase { Source, TargetAbsent, TargetCreated }

internal sealed record TableCreateObservationScope(ExportPlan Plan, ComparisonReport Report,
    ObservedSqlDatabase Source, ObservedSqlDatabase Target, ImmutableArray<CatalogObject> Expected,
    string Collation, int Compatibility)
{
    internal ObjectKey Table => Expected[0].Key;
    internal ObjectKey Column => Expected[1].Key;
    internal ObjectKey? Default => Expected.Length == 3 ? Expected[2].Key : null;
}

internal sealed record TableCreateNamespace(int SchemaId, string OwnerSid, string Collation, int Compatibility, int FilegroupId);
internal sealed record TableCreateObject(int TableId, string Created, int ColumnId, int? DefaultId, bool? AllocatorUnused, string? DefaultCreated, string? IdentityLastValue);
internal sealed record TableCreateObservation(string ReviewHash, TableCreateObservationPhase Phase, ObservedSqlDatabase Database,
    TableCreateNamespace Namespace, TableCreateObject? Object, bool? Empty, string PhysicalDigest);

// Read-only research evidence. This class has no writer registration or mutation SQL.
internal static class SqlServerTableCreateObserver
{
    internal static TableCreateObservationScope? Bind(ExportPlan plan, ComparisonReport report,
        ObservedSqlDatabase? source, ObservedSqlDatabase? target)
    {
        if (source is null || target is null || !SqlServerDropExport.Distinct(source, target) ||
            source.Database != plan.SourceEndpoint?.Database || target.Database != plan.TargetEndpoint?.Database)
            return null;

        var identity = SqlServerIdentityTableCandidate.Prepare(plan, report);
        var namedDefault = SqlServerNamedDefaultTableCandidate.Prepare(plan, report);
        if ((identity is null) == (namedDefault is null)) return null;
        var expected = identity?.Expected ?? namedDefault!.Expected;
        try
        {
            var context = report.Target.CoverageLimits.Single(x =>
                x.StartsWith(SqlServerExtendedTableExport.ContextPrefix, StringComparison.Ordinal));
            var json = JsonNode.Parse(context[SqlServerExtendedTableExport.ContextPrefix.Length..]);
            var collation = json?["databaseCollation"]?.GetValue<string>();
            var compatibility = json?["compatibilityLevel"]?.GetValue<int>();
            return !string.IsNullOrWhiteSpace(collation) && compatibility is int level && level == 160
                ? new(plan, report, source, target, expected, collation, level)
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    internal static async Task<TableCreateObservation?> Read(SqlConnection db, SqlTransaction tx,
        TableCreateObservationScope scope, TableCreateObservationPhase phase, CancellationToken token,
        TableCreateObservation? before = null)
    {
        if (tx.Connection != db || phase is not (TableCreateObservationPhase.Source or
            TableCreateObservationPhase.TargetAbsent or TableCreateObservationPhase.TargetCreated))
            return null;
        var source = phase == TableCreateObservationPhase.Source;
        var after = phase == TableCreateObservationPhase.TargetCreated;
        var expectedDatabase = source ? scope.Source : scope.Target;
        var reviewHash = scope.Plan.PlanSha256;
        if (after && (before is not { Phase: TableCreateObservationPhase.TargetAbsent, Object: null, Empty: null } ||
            before.Database != expectedDatabase || before.ReviewHash != reviewHash))
            return null;

        try
        {
            var observed = await SqlServerAdapter.ObserveCatalogInTransaction(db, tx, token);
            if (observed.Drop.Identity != expectedDatabase || !observed.Drop.DdlSafe)
                return null;
            var ns = await Namespace(db, tx, scope, token);
            if (ns is null || after && ns != before!.Namespace) return null;

            var present = phase != TableCreateObservationPhase.TargetAbsent;
            var obj = present ? await Object(db, tx, scope, token) : null;
            if (present && (obj is null || !observed.Drop.Objects.TryGetValue(scope.Table.Id, out var physical) ||
                physical.ObjectId != obj.TableId || physical.SchemaId != ns.SchemaId || physical.Type != "U"))
                return null;
            if (!await CheckNamespaceAndDependencies(db, tx, scope, ns.SchemaId, obj, token)) return null;
            var physicalDigest=PhysicalDigest(observed.Drop,after?scope.Table:null);
            if(after&&physicalDigest!=before!.PhysicalDigest)return null;

            if (!after)
            {
                var expectedFingerprint = source ? scope.Plan.SourceFingerprint : scope.Plan.TargetFingerprint;
                return observed.Snapshot.Fingerprint == expectedFingerprint
                    ? new(reviewHash, phase, expectedDatabase, ns, obj, null, physicalDigest)
                    : null;
            }

            if (scope.Default is null && obj!.AllocatorUnused != true ||
                !MatchesNewCatalog(scope, observed.Snapshot) ||
                !await IsEmpty(db, tx, scope.Table, token))
                return null;
            return new(reviewHash, phase, expectedDatabase, ns, obj, true, physicalDigest);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208 or 229 or 297 or 300 or 1222)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
        catch (Exception ex) when (ex is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    // Exact previously observed top-level physical inventory. A CREATE is
    // allowed to add only its one new physical table. The complete logical
    // catalog and native default/column observation are checked separately.
    internal static string PhysicalDigest(DropObservation observation,ObjectKey? newlyCreated)=>
        ModelJson.Hash(ModelJson.Serialize(new{observation.Identity,observation.DdlSafe,Objects=observation.Objects
            .Where(x=>newlyCreated is null||x.Key!=newlyCreated.Id).OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()}));

    internal static bool MatchesNewCatalog(TableCreateObservationScope scope, CatalogSnapshot after)
    {
        var before = scope.Report.Target;
        var createdIds = scope.Expected.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        if (after.Engine != before.Engine || before.Objects.Any(o => createdIds.Contains(o.Id)) ||
            after.Objects.Length != before.Objects.Length + createdIds.Count)
            return false;
        var actual = after.Objects.ToDictionary(o => o.Id, StringComparer.Ordinal);
        return scope.Expected.Concat(before.Objects).All(expected =>
            actual.TryGetValue(expected.Id, out var found) && expected.Supported == found.Supported &&
            expected.UnsupportedReason == found.UnsupportedReason && expected.Dependencies.SequenceEqual(found.Dependencies) &&
            (createdIds.Contains(expected.Id)
                ? JsonNode.DeepEquals(JsonNode.Parse(expected.Definition), JsonNode.Parse(found.Definition))
                : expected.Definition == found.Definition)) &&
            before.CoverageLimits.Append(SqlServerSimpleIndexApply.UniqueTableEvidence(scope.Table))
                .ToHashSet(StringComparer.Ordinal).SetEquals(after.CoverageLimits);
    }

    private static SqlCommand Query(SqlConnection db, SqlTransaction tx, string text)
    {
        var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = text;
        command.CommandTimeout = 10;
        return command;
    }

    private static void Names(SqlCommand command, TableCreateObservationScope scope)
    {
        command.Parameters.Add("@table", SqlDbType.NVarChar, 128).Value = scope.Table.Name;
        command.Parameters.Add("@column", SqlDbType.NVarChar, 128).Value = scope.Column.Name;
        command.Parameters.Add("@default", SqlDbType.NVarChar, 128).Value = (object?)scope.Default?.Name ?? DBNull.Value;
    }

    private static async Task<TableCreateNamespace?> Namespace(SqlConnection db, SqlTransaction tx,
        TableCreateObservationScope scope, CancellationToken token)
    {
        await using var q = Query(db, tx, """
SELECT s.schema_id,CONVERT(varchar(170),p.sid,2),d.collation_name,CONVERT(int,d.compatibility_level),f.data_space_id
FROM sys.schemas s JOIN sys.database_principals p ON p.principal_id=s.principal_id
JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
CROSS JOIN sys.filegroups f
WHERE CONVERT(varbinary(256),s.name)=CONVERT(varbinary(256),N'dbo')
 AND p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN (2,3,4)
 AND CONVERT(varbinary(256),d.collation_name)=CONVERT(varbinary(256),@collation)
 AND d.compatibility_level=@compatibility AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1;
""");
        q.Parameters.Add("@collation", SqlDbType.NVarChar, 128).Value = scope.Collation;
        q.Parameters.Add("@compatibility", SqlDbType.Int).Value = scope.Compatibility;
        await using var r = await q.ExecuteReaderAsync(token);
        if (!await r.ReadAsync(token) || Enumerable.Range(0, 5).Any(r.IsDBNull)) return null;
        var result = new TableCreateNamespace(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4));
        return await r.ReadAsync(token) ? null : result;
    }

    private static async Task<TableCreateObject?> Object(SqlConnection db, SqlTransaction tx,
        TableCreateObservationScope scope, CancellationToken token)
    {
        await using var q = Query(db, tx, """
SELECT t.object_id,CONVERT(nvarchar(30),t.create_date,126),c.column_id,d.object_id,
       CONVERT(bit,CASE WHEN ic.object_id IS NOT NULL THEN CASE WHEN ic.last_value IS NULL THEN 1 ELSE 0 END END),
       CONVERT(nvarchar(30),d.create_date,126),CONVERT(varchar(30),ic.last_value)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.columns c ON c.object_id=t.object_id
JOIN sys.indexes i ON i.object_id=t.object_id AND i.index_id=0
JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
LEFT JOIN sys.identity_columns ic ON ic.object_id=t.object_id AND ic.column_id=c.column_id
LEFT JOIN sys.default_constraints d ON d.parent_object_id=t.object_id AND d.parent_column_id=c.column_id
WHERE CONVERT(varbinary(256),s.name)=CONVERT(varbinary(256),N'dbo')
 AND CONVERT(varbinary(256),t.name)=CONVERT(varbinary(256),@table)
 AND CONVERT(varbinary(256),c.name)=CONVERT(varbinary(256),@column)
 AND t.principal_id IS NULL AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND c.column_id=1 AND c.system_type_id=TYPE_ID(N'int') AND c.user_type_id=c.system_type_id
 AND c.is_nullable=0 AND c.max_length=4 AND c.precision=10 AND c.scale=0
 AND ((@default IS NULL AND c.is_identity=1 AND ic.is_not_for_replication=0
       AND CONVERT(int,ic.seed_value)=1 AND CONVERT(int,ic.increment_value)=1 AND c.default_object_id=0)
   OR (@default IS NOT NULL AND c.is_identity=0 AND ic.object_id IS NULL AND d.is_system_named=0
       AND d.object_id=c.default_object_id AND d.principal_id IS NULL
       AND CONVERT(varbinary(256),d.name)=CONVERT(varbinary(256),@default)));
""");
        Names(q, scope);
        await using var r = await q.ExecuteReaderAsync(token);
        if (!await r.ReadAsync(token) || r.IsDBNull(0) || r.IsDBNull(1) || r.IsDBNull(2)) return null;
        var result = new TableCreateObject(r.GetInt32(0), r.GetString(1), r.GetInt32(2),
            r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? null : r.GetBoolean(4),
            r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6));
        if(scope.Default is null&&(result.DefaultId is not null||result.DefaultCreated is not null||result.AllocatorUnused is null||(result.AllocatorUnused==true)!=(result.IdentityLastValue is null))||
            scope.Default is not null&&(result.DefaultId is not >0||string.IsNullOrWhiteSpace(result.DefaultCreated)||result.AllocatorUnused is not null||result.IdentityLastValue is not null))return null;
        return await r.ReadAsync(token) ? null : result;
    }

    private static async Task<bool> CheckNamespaceAndDependencies(SqlConnection db, SqlTransaction tx,
        TableCreateObservationScope scope, int schemaId, TableCreateObject? obj, CancellationToken token)
    {
        // Use the catalogue's native name comparison to reject collisions.
        // An unknown, possibly local deferred target blocks as well.
        await using var q = Query(db, tx, """
SELECT CASE WHEN
 (SELECT COUNT(*) FROM sys.objects o WHERE o.schema_id=@schemaId AND (o.name=@table OR o.name=@default))=@expectedNames
 AND NOT EXISTS(SELECT 1 FROM sys.types ty WHERE ty.schema_id=@schemaId AND ty.is_user_defined=1 AND (ty.name=@table OR ty.name=@default))
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p
   WHERE (p.class=3 AND p.major_id=@schemaId) OR (p.class=1 AND p.major_id IN (@tableId,@defaultId)))
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys f WHERE f.parent_object_id=@tableId OR f.referenced_object_id=@tableId)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies dep
   WHERE dep.referencing_id IN (@tableId,@defaultId) OR dep.referenced_id IN (@tableId,@defaultId)
      OR (dep.referenced_id IS NULL AND (dep.referenced_schema_name IS NULL OR dep.referenced_schema_name=N'dbo')
          AND (dep.referenced_entity_name IS NULL OR dep.referenced_entity_name=@table OR dep.referenced_entity_name=@default)))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms sn
   WHERE PARSENAME(sn.base_object_name,1) IS NULL
      OR ((PARSENAME(sn.base_object_name,1)=@table OR PARSENAME(sn.base_object_name,1)=@default)
          AND (PARSENAME(sn.base_object_name,2) IS NULL OR PARSENAME(sn.base_object_name,2)=N'dbo')))
 THEN 1 ELSE 0 END;
""");
        Names(q, scope);
        q.Parameters.Add("@schemaId", SqlDbType.Int).Value = schemaId;
        q.Parameters.Add("@tableId", SqlDbType.Int).Value = (object?)obj?.TableId ?? DBNull.Value;
        q.Parameters.Add("@defaultId", SqlDbType.Int).Value = (object?)obj?.DefaultId ?? DBNull.Value;
        q.Parameters.Add("@expectedNames", SqlDbType.Int).Value = obj is null ? 0 : obj.DefaultId is null ? 1 : 2;
        return await q.ExecuteScalarAsync(token) is int result && result == 1;
    }

    private static async Task<bool> IsEmpty(SqlConnection db, SqlTransaction tx, ObjectKey table, CancellationToken token)
    {
        // Bound to the exact observed table. Parameterized permission probe first.
        var qualified = "[dbo].[" + table.Name.Replace("]", "]]", StringComparison.Ordinal) + "]";
        await using var permission = Query(db, tx, "SELECT HAS_PERMS_BY_NAME(@table,N'OBJECT',N'SELECT');");
        permission.Parameters.Add("@table", SqlDbType.NVarChar, 517).Value = qualified;
        if (await permission.ExecuteScalarAsync(token) is not int permitted || permitted != 1) return false;
        await using var read = Query(db, tx, "SELECT CASE WHEN EXISTS(SELECT 1 FROM " + qualified + ") THEN 0 ELSE 1 END;");
        return await read.ExecuteScalarAsync(token) is int empty && empty == 1;
    }
}
