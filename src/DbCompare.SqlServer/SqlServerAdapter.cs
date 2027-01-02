using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

public sealed partial class SqlServerAdapter : IDdlAdapter
{
    public Engine Engine => Engine.SqlServer;
    private static readonly string[] Limits =
    [
        "SQL Server catalog-only: typed safe simple table and independent nullable-column additions; source-only dbo-owned schemas and independent integer sequence creation/safe configuration for manual export; verified independent named literal DEFAULT, trusted CHECK, nonclustered keys and trusted NO ACTION FK additions may be eligible for reviewed application; no native DacFx atomic groups or arbitrary complex table alterations.",
        "Restricted catalog-verified module/index exports are mostly manual. Proven source-only direct projection views, independent empty writer-owned schemas, ordinary nonunique indexes and narrow SQL Server 2022 standalone UNIQUE classes (including a native NOT NULL ASC uniqueidentifier key) may qualify for reviewed application; permissions, principals, specialized features and unproven modules remain inventory-only. No global equality is certified.",
        "Restricted catalog scripts are not a universal rollback guarantee; review warnings and target environment. SQL Server 2022/2025 catalog families only for typed exports; other versions are inventory-only if their catalogs can be read."
    ];
    private static string ConnectionString(Endpoint endpoint)
    {
        if (endpoint.Engine != Engine.SqlServer) throw new PlanBlockedException("cross_engine","SQL Server adapter received non-SQL endpoint");
        SqlConnectionStringBuilder builder;
        try { builder = new(endpoint.GetConnectionString()); }
        catch (ArgumentException) { throw new PlanBlockedException("invalid_connection","Invalid SQL Server connection options"); }
        if (string.IsNullOrWhiteSpace(builder.DataSource) || string.IsNullOrWhiteSpace(builder.InitialCatalog))
            throw new PlanBlockedException("explicit_database_required","Explicit server and database are required");
        var local = endpoint.AllowInsecureLocalLab && builder.DataSource.StartsWith("127.0.0.1,", StringComparison.Ordinal) && builder.InitialCatalog == "dbcmp";
        if (endpoint.AllowInsecureLocalLab && !local) throw new PlanBlockedException("invalid_lab_endpoint","Insecure lab exception requires loopback and dbcmp");
        if (!local && (builder.TrustServerCertificate || builder.Encrypt == SqlConnectionEncryptOption.Optional))
            throw new PlanBlockedException("tls_required","SQL Server TLS validation is required");
        return builder.ConnectionString;
    }
    internal static ObjectKind Kind(string name) => name.ToLowerInvariant() switch
    {
        "table" or "u" => ObjectKind.Table, "view" or "v" => ObjectKind.View, "schema" => ObjectKind.Schema,
        "sequence" or "sequenceobject" or "so" => ObjectKind.Sequence,
        "column" => ObjectKind.Column, "index" or "tableindex" => ObjectKind.Index,
        "foreignkeyconstraint" or "primarykeyconstraint" or "uniqueconstraint" or "checkconstraint" or "defaultconstraint"=>ObjectKind.Constraint,
        "procedure" or "p" or "pc" => ObjectKind.Procedure,
        "function" or "scalarfunction" or "tablevaluedfunction" or "fn" or "if" or "tf" or "fs" or "ft" => ObjectKind.Function,
        "trigger" or "tr" or "ta" => ObjectKind.Trigger,
        "permission" => ObjectKind.Permission, "principal" or "user" or "role" => ObjectKind.Principal,
        "type" or "usertype" or "userdefineddatatype" or "userdefinedtabletype" => ObjectKind.Type,
        _ => ObjectKind.Other
    };
    private static bool Supported(ObjectKind kind) => kind is ObjectKind.Schema or ObjectKind.Table or ObjectKind.View or ObjectKind.Sequence;
    private static string Q(string value)=>"["+value.Replace("]","]]")+"]";
    private static string SqlLiteral(string value)=>"N'"+value.Replace("'","''")+"'";
    private static string Qualified(ObjectKey key)=>Q(key.Schema)+"."+Q(key.Name);
    internal sealed record ObservedCatalog(CatalogSnapshot Snapshot,DropObservation Drop,ExistingDefaultEvidence? DefaultEvidence);
    // Opt-in read-only observation. Keep the diagnostic rows outside the
    // serialized catalog and the observation used by review and execution.
    internal enum PermissionScope { Unknown, Database, Schema, Object, Column }
    internal readonly record struct PermissionTarget(int ClassId, int MajorId, int MinorId)
    {
        internal PermissionScope Scope => (ClassId, MajorId, MinorId) switch
        {
            (0, 0, 0) => PermissionScope.Database,
            (3, > 0, 0) => PermissionScope.Schema,
            (1, not 0, 0) => PermissionScope.Object,
            (1, not 0, > 0) => PermissionScope.Column,
            _ => PermissionScope.Unknown
        };
    }

    internal readonly record struct PermissionVisibility(bool? ViewDefinition, bool? ViewSecurityDefinition);

    // Database-local keys only. Never join these records to JSON by row position.
    internal readonly record struct PermissionRow(PermissionTarget Target, int GranteeId, int GrantorId,
        string TypeCode, string PermissionName, string State)
    {
        internal bool Known => Target.Scope != PermissionScope.Unknown && GranteeId >= 0 && GrantorId >= 0 &&
            !string.IsNullOrWhiteSpace(TypeCode) && !string.IsNullOrWhiteSpace(PermissionName) &&
            State is "G" or "W" or "D" or "R";
        public override string ToString() => nameof(PermissionRow);
    }

    internal sealed class ScopedCatalog(CatalogSnapshot snapshot, ImmutableArray<PermissionRow> rows,
        PermissionVisibility visibility)
    {
        internal CatalogSnapshot Snapshot { get; } = snapshot;
        // One target per visible permission row. IDs are local to this database.
        // No positional join to the separately ordered JSON inventory is valid.
        internal ImmutableArray<PermissionRow> Rows { get; } = rows;
        internal ImmutableArray<PermissionTarget> Targets => Rows.Select(r => r.Target).ToImmutableArray();
        internal PermissionVisibility Visibility { get; } = visibility;
        internal bool? PermissionCoverageComplete => null;
    }

    internal static async Task<ScopedCatalog> CapturePermissionTargetsInTransaction(
        SqlConnection db, SqlTransaction transaction, CancellationToken token)
    {
        var snapshot = await CatalogInTransaction(db, transaction, token);
        return await CaptureTargets(db, transaction, snapshot, token);
    }

    // Opaque transaction-local evidence. Equality only concerns visible assignments, not effective rights.
    public sealed class NullabilityPermissionEvidence
    {
        private readonly ImmutableArray<PermissionRow> rows;

        internal NullabilityPermissionEvidence(ImmutableArray<PermissionRow> observed, PermissionVisibility visibility)
        {
            // Necessary for the two catalog views, never a completeness assertion.
            if (visibility is not { ViewDefinition: true, ViewSecurityDefinition: true })
                throw new PlanBlockedException("nullability_visibility", "Catalog read conditions not confirmed");
            if (observed.IsDefaultOrEmpty || observed.Any(t => !t.Known))
                throw new PlanBlockedException("nullability_permissions", "Permission rows unavailable or unsupported");
            rows = observed;
        }

        public bool PreservedBy(NullabilityPermissionEvidence after)
        {
            if (rows.Length != after.rows.Length) return false;
            var remaining = rows.CountBy(t => t).ToDictionary();
            foreach (var row in after.rows)
            {
                if (!remaining.TryGetValue(row, out var count) || count == 0) return false;
                remaining[row] = count - 1;
            }
            return true;
        }
    }

    public static async Task<NullabilityPermissionEvidence> ObserveNullabilityPermissions(
        SqlConnection db, SqlTransaction transaction, CatalogSnapshot snapshot, CancellationToken token)
    {
        var observed = await CaptureTargets(db, transaction, snapshot, token);
        return new(observed.Rows, observed.Visibility);
    }

    private static async Task<ScopedCatalog> CaptureTargets(SqlConnection db, SqlTransaction transaction,
        CatalogSnapshot snapshot, CancellationToken token)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CONVERT(int, p.class) AS class_id, p.major_id, p.minor_id,
                   p.grantee_principal_id, p.grantor_principal_id, p.type, p.permission_name, p.state
            FROM sys.database_permissions AS p
            ORDER BY p.class, p.major_id, p.minor_id;
            SELECT HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION') AS view_definition,
                   HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW SECURITY DEFINITION') AS view_security_definition;
            """;
        await using var reader = await command.ExecuteReaderAsync(token);
        return await ReadPermissionTargets(snapshot, reader, token);
    }

    internal static async Task<ScopedCatalog> ReadPermissionTargets(CatalogSnapshot snapshot,
        System.Data.Common.DbDataReader reader, CancellationToken token)
    {
        var rows = ImmutableArray.CreateBuilder<PermissionRow>();
        int kind = reader.GetOrdinal("class_id"), major = reader.GetOrdinal("major_id"),
            minor = reader.GetOrdinal("minor_id"), grantee = reader.GetOrdinal("grantee_principal_id"),
            grantor = reader.GetOrdinal("grantor_principal_id"), type = reader.GetOrdinal("type"),
            permission = reader.GetOrdinal("permission_name"), state = reader.GetOrdinal("state");
        while (await reader.ReadAsync(token))
            rows.Add(new(new(reader.GetInt32(kind), reader.GetInt32(major), reader.GetInt32(minor)),
                reader.GetInt32(grantee), reader.GetInt32(grantor), reader.GetString(type),
                reader.GetString(permission), reader.GetString(state)));
        static bool? Flag(object value) => value switch { 1 => true, 0 => false, _ => null };
        PermissionVisibility visibility = default;
        if (await reader.NextResultAsync(token) && await reader.ReadAsync(token))
        {
            visibility = new(Flag(reader["view_definition"]), Flag(reader["view_security_definition"]));
            if (await reader.ReadAsync(token)) visibility = default;
        }
        return new(snapshot, rows.ToImmutable(), visibility);
    }

    // Same read-only observations, in the caller's existing transaction. No
    // write policy, selection, authority or execution is introduced here.
    internal static async Task<ObservedCatalog> ObserveCatalogInTransaction(SqlConnection db,SqlTransaction transaction,CancellationToken token,ObjectKey? reviewDefault=null)
    {
        var result=await CatalogInTransaction(db,transaction,token);
        var observation=await SqlServerDropObservation.Read(db,transaction,Kind,token);
        var defaultEvidence=reviewDefault is null?null:await SqlServerExistingDefaultEvidence.Read(db,transaction,reviewDefault,token);
        return new(result,observation,defaultEvidence);
    }
    private static async Task<ObservedCatalog> CaptureCatalog(string conn,CancellationToken token,ObjectKey? reviewDefault=null)
    {
        await using var db = new SqlConnection(conn);
        await db.OpenAsync(token);
        await using var transaction = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        var result=await ObserveCatalogInTransaction(db,(SqlTransaction)transaction,token,reviewDefault);
        await transaction.CommitAsync(token);return result;
    }
    // Include principal zero: the actual built-in database role public is a
    // legitimate grant recipient. Excluding it makes the logical principal
    // inventory incomplete while sys.database_permissions still contains
    // its raw grants (including negative system object IDs). No ACL row is
    // synthesized, skipped or normalized; the native observer still
    // independently binds exact IDs, grantees, grantors and role inventory.
    internal const string DatabasePrincipalInventorySql="""
SELECT 'Principal','dbo','database_principals',NULL,
 (SELECT p.name,p.type_desc,p.authentication_type_desc,p.default_schema_name,p.is_fixed_role,
 JSON_QUERY((SELECT USER_NAME(r.role_principal_id) AS roleName FROM sys.database_role_members r WHERE r.member_principal_id=p.principal_id ORDER BY roleName FOR JSON PATH,INCLUDE_NULL_VALUES)) AS roles
 FROM sys.database_principals p WHERE p.principal_id>=0 ORDER BY p.name FOR JSON PATH,INCLUDE_NULL_VALUES),CAST(0 AS bit);
""";
    public static async Task<CatalogSnapshot> CatalogInTransaction(SqlConnection db,SqlTransaction transaction,CancellationToken token)
    {
        var objects = new List<CatalogObject>();
        // Full visibility is a precondition for detecting missing definitions.
        await using(var visibility=db.CreateCommand()) {
            visibility.Transaction=(SqlTransaction)transaction;
            visibility.CommandText=SqlServerCatalogVisibility.CompleteMetadataQuery;
            if(Convert.ToInt32(await visibility.ExecuteScalarAsync(token)) != 1)
                throw new PlanBlockedException("catalog_visibility","SQL Server comparison requires complete metadata visibility (database VIEW DEFINITION without an effective metadata DENY)");
        }
        int major;
        await using(var version=db.CreateCommand()){
            version.Transaction=transaction;version.CommandText="SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))";
            major=Convert.ToInt32(await version.ExecuteScalarAsync(token));
        }
        string ddlContext;
        await using(var context=db.CreateCommand()){
            context.Transaction=transaction;
            context.CommandText="""
SELECT CONVERT(nvarchar(128),DATABASEPROPERTYEX(DB_NAME(),'Collation')) AS databaseCollation,
 (SELECT name FROM sys.filegroups WHERE is_default=1 AND type='FG') AS defaultTableFilegroup,
 (SELECT CONVERT(int,value_in_use) FROM sys.configurations WHERE name=N'fill factor (%)') AS serverDefaultFillFactor,
 (SELECT compatibility_level FROM sys.databases WHERE database_id=DB_ID()) AS compatibilityLevel
FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER;
""";
            ddlContext=(await context.ExecuteScalarAsync(token)) as string??"{}";
        }
        var ledgerGuard=major>=16?" OR t.ledger_type<>0 OR t.is_dropped_ledger_table=1":"";
        var ledgerMetadata=major>=16?"t.ledger_type,t.is_dropped_ledger_table":"CAST(NULL AS tinyint) AS ledger_type,CAST(NULL AS bit) AS is_dropped_ledger_table";
        async Task Read(string query)
        {
            await using var cmd=db.CreateCommand();
            cmd.Transaction=(SqlTransaction)transaction; cmd.CommandTimeout=45;cmd.CommandText=query;
            await using var r=await cmd.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token))
            {
                var raw=r.GetString(0); var kind=Kind(raw); var schema=r.GetString(1);var name=r.GetString(2);var parent=r.IsDBNull(3)?null:r.GetString(3);
                var key = kind==ObjectKind.Other?new ObjectKey(kind,schema,name,parent is null?raw:raw+":"+parent):new ObjectKey(kind,schema,name,parent);
                var supported=(major is 16 or 17) && Supported(kind) && r.GetBoolean(5);
                objects.Add(new(key,SqlServerModuleExport.NormalizeCatalog(key,r.GetString(4)),supported,supported?null:"Inventory-only or unsupported SQL Server object/feature",[]));
            }
        }
        await Read("""
SELECT 'Schema',s.name,s.name,NULL,
 (SELECT USER_NAME(s.principal_id) AS owner FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER),CAST(1 AS bit)
FROM sys.schemas s WHERE s.name NOT IN ('sys','INFORMATION_SCHEMA','guest','db_owner','db_accessadmin','db_securityadmin','db_ddladmin','db_backupoperator','db_datareader','db_datawriter','db_denydatareader','db_denydatawriter')
ORDER BY s.name;
""");
        // This fingerprinted evidence is deliberately separate from the schema
        // definition: an existing schema's ownership does not differ merely
        // because one of its objects is missing. No evidence means manual only.
        var schemaEvidence=new List<string>();
        if(major==16)
        {
            await using var owner=db.CreateCommand();owner.Transaction=transaction;owner.CommandTimeout=45;
            owner.CommandText="""
SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.database_principals p
 JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
 WHERE p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 THEN 1 ELSE 0 END;
""";
            if(await owner.ExecuteScalarAsync(token) is int proof&&proof==1)
                schemaEvidence.Add(SqlServerEmptySchemaApply.DboPrincipalEvidence);
        }
        if(major is 16 or 17)
        {
            await using var q=db.CreateCommand();q.Transaction=transaction;q.CommandTimeout=45;
            q.CommandText="""
SELECT s.name FROM sys.schemas s JOIN sys.database_principals ownerp ON ownerp.principal_id=s.principal_id
WHERE ownerp.type='S' AND s.name NOT IN (N'dbo',N'sys',N'INFORMATION_SCHEMA')
 AND NOT EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.types t WHERE t.schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections x WHERE x.schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE p.class=3 AND p.major_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_principals p WHERE p.default_schema_name=s.name)
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties p WHERE p.class=3 AND p.major_id=s.schema_id)
ORDER BY s.name
""";
            await using var r=await q.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token))
            {
                var name=r.GetString(0);schemaEvidence.Add(SqlServerEmptySchemaApply.Evidence(new ObjectKey(ObjectKind.Schema,name,name).Id));
            }
        }
        // Keep the ordinary writer-owned schema observation unchanged. The dbo candidate needs
        // a separate positive observation with the additional dependency metadata predicate.
        if(schemaEvidence.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence,StringComparer.Ordinal))
        {
            await using var q=db.CreateCommand();q.Transaction=transaction;q.CommandTimeout=45;
            q.CommandText="""
SELECT s.name FROM sys.schemas s JOIN sys.database_principals ownerp ON ownerp.principal_id=s.principal_id
WHERE ownerp.principal_id=1 AND ownerp.name=N'dbo' AND s.name NOT IN (N'dbo',N'sys',N'INFORMATION_SCHEMA')
 AND NOT EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.types t WHERE t.schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections x WHERE x.schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE p.class=3 AND p.major_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_principals p WHERE p.default_schema_name=s.name)
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties p WHERE p.class=3 AND p.major_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies p WHERE p.referenced_schema_name=s.name)
ORDER BY s.name;
""";
            await using var r=await q.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token))
            {
                var name=r.GetString(0);schemaEvidence.Add(SqlServerEmptySchemaApply.DboIndependenceEvidence(new ObjectKey(ObjectKind.Schema,name,name).Id));
            }
        }
        await Read($"""
SELECT RTRIM(o.type),s.name,o.name,
 CASE WHEN o.parent_object_id<>0 THEN OBJECT_NAME(o.parent_object_id) END,
 (SELECT o.type_desc AS objectType,USER_NAME(o.principal_id) AS explicitOwner,CAST(CASE WHEN o.principal_id IS NULL THEN 0 ELSE 1 END AS bit) AS has_explicit_owner,CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.security_predicates sp WHERE sp.target_object_id=o.object_id) THEN 1 ELSE 0 END AS bit) AS has_security_policy,TRIM(NCHAR(13)+NCHAR(10)+NCHAR(9)+N' ' FROM OBJECT_DEFINITION(o.object_id)) AS module,
    JSON_QUERY((SELECT m.uses_ansi_nulls,m.uses_quoted_identifier,m.is_schema_bound,m.uses_database_collation,m.is_recompiled,m.null_on_null_input,m.execute_as_principal_id,m.uses_native_compilation,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.crypt_properties cp WHERE cp.class=1 AND cp.major_id=o.object_id) THEN 1 ELSE 0 END AS bit) AS is_signed,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.sql_expression_dependencies dep WHERE dep.referenced_id=o.object_id AND dep.is_schema_bound_reference=1) THEN 1 ELSE 0 END AS bit) AS has_bound_dependents,
      (SELECT tr.is_disabled FROM sys.triggers tr WHERE tr.object_id=o.object_id) AS trigger_disabled,
      (SELECT tr.is_not_for_replication FROM sys.triggers tr WHERE tr.object_id=o.object_id) AS trigger_not_for_replication,
      (SELECT tr.is_instead_of_trigger FROM sys.triggers tr WHERE tr.object_id=o.object_id) AS trigger_instead_of,
      CONVERT(bit,OBJECTPROPERTYEX(o.object_id,'ExecIsFirstInsertTrigger')) AS trigger_order_FirstInsert,
      CONVERT(bit,OBJECTPROPERTYEX(o.object_id,'ExecIsLastInsertTrigger')) AS trigger_order_LastInsert,
      CONVERT(bit,OBJECTPROPERTYEX(o.object_id,'ExecIsFirstUpdateTrigger')) AS trigger_order_FirstUpdate,
      CONVERT(bit,OBJECTPROPERTYEX(o.object_id,'ExecIsLastUpdateTrigger')) AS trigger_order_LastUpdate,
      CONVERT(bit,OBJECTPROPERTYEX(o.object_id,'ExecIsFirstDeleteTrigger')) AS trigger_order_FirstDelete,
      CONVERT(bit,OBJECTPROPERTYEX(o.object_id,'ExecIsLastDeleteTrigger')) AS trigger_order_LastDelete,
      JSON_QUERY((SELECT ev.type_desc,ev.is_first,ev.is_last FROM sys.trigger_events ev WHERE ev.object_id=o.object_id ORDER BY ev.type_desc FOR JSON PATH,INCLUDE_NULL_VALUES)) AS trigger_events,
      JSON_QUERY((SELECT dep.referenced_class,dep.referenced_server_name,dep.referenced_database_name,
        COALESCE(OBJECT_SCHEMA_NAME(dep.referenced_id),dep.referenced_schema_name) AS refSchema,
        COALESCE(OBJECT_NAME(dep.referenced_id),dep.referenced_entity_name) AS refName,
        RTRIM(ref.type) AS refType,COL_NAME(dep.referenced_id,dep.referenced_minor_id) AS refColumn,
        dep.is_caller_dependent,dep.is_ambiguous,dep.is_schema_bound_reference
        FROM sys.sql_expression_dependencies dep LEFT JOIN sys.objects ref ON ref.object_id=dep.referenced_id
        WHERE dep.referencing_id=o.object_id
        ORDER BY dep.referenced_class,dep.referenced_server_name,dep.referenced_database_name,refSchema,refName,refType,refColumn,dep.is_caller_dependent,dep.is_ambiguous,dep.is_schema_bound_reference
        FOR JSON PATH,INCLUDE_NULL_VALUES)) AS refs,
      JSON_QUERY((SELECT p.parameter_id,p.name,TYPE_NAME(p.user_type_id) AS typeName,SCHEMA_NAME(ty.schema_id) AS typeSchema,p.max_length,p.precision,p.scale,p.is_output,p.is_readonly,p.is_cursor_ref,p.has_default_value
        FROM sys.parameters p JOIN sys.types ty ON ty.user_type_id=p.user_type_id WHERE p.object_id=o.object_id ORDER BY p.parameter_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS parameters
      FROM sys.sql_modules m WHERE m.object_id=o.object_id FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER)) AS moduleMeta,
    JSON_QUERY((SELECT c.column_id AS ordinal,c.name,(SELECT SCHEMA_NAME(t2.schema_id) FROM sys.types t2 WHERE t2.user_type_id=c.user_type_id) AS typeSchema,TYPE_NAME(c.user_type_id) AS typeName,c.max_length,c.precision,c.scale,c.is_nullable,c.is_identity,c.is_computed,c.collation_name,c.is_sparse,c.generated_always_type,c.is_hidden,c.is_rowguidcol,c.is_filestream,c.is_column_set,c.is_ansi_padded,c.encryption_type,c.xml_collection_id,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.masked_columns mc WHERE mc.object_id=c.object_id AND mc.column_id=c.column_id AND mc.is_masked=1) THEN 1 ELSE 0 END AS bit) AS is_masked,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.sensitivity_classifications sc WHERE sc.major_id=c.object_id AND sc.minor_id=c.column_id) THEN 1 ELSE 0 END AS bit) AS is_sensitive,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.stats_columns sc JOIN sys.stats st ON st.object_id=sc.object_id AND st.stats_id=sc.stats_id WHERE sc.object_id=c.object_id AND sc.column_id=c.column_id AND st.user_created=1) THEN 1 ELSE 0 END AS bit) AS has_user_statistics,
      dc.definition AS defaultDefinition, cc.definition AS computedDefinition,cc.is_persisted,
      CAST(CASE WHEN c.default_object_id<>0 AND dc.object_id IS NULL THEN 1 ELSE 0 END AS bit) AS has_legacy_default,
      CAST(CASE WHEN c.rule_object_id<>0 THEN 1 ELSE 0 END AS bit) AS has_bound_rule,
      CONVERT(nvarchar(128),ic.seed_value) AS identitySeed,CONVERT(nvarchar(128),ic.increment_value) AS identityIncrement,ic.is_not_for_replication AS identityNotForReplication
      FROM sys.columns c LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
      LEFT JOIN sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id
      LEFT JOIN sys.identity_columns ic ON ic.object_id=c.object_id AND ic.column_id=c.column_id
      WHERE c.object_id=o.object_id ORDER BY c.column_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS columns,
    JSON_QUERY((SELECT CASE WHEN kc.is_system_named=1 THEN CONCAT('<system-generated:',kc.type_desc,'>') COLLATE DATABASE_DEFAULT ELSE i.name COLLATE DATABASE_DEFAULT END AS name,i.type_desc,i.is_unique,i.is_primary_key,i.is_unique_constraint,i.is_disabled,i.has_filter,i.filter_definition,
      i.is_hypothetical,i.is_padded,i.fill_factor,(SELECT CONVERT(int,c.value_in_use) FROM sys.configurations c WHERE c.name=N'fill factor (%)') AS serverDefaultFillFactor,i.ignore_dup_key,i.allow_row_locks,i.allow_page_locks,i.optimize_for_sequential_key,
      (SELECT st.no_recompute FROM sys.stats st WHERE st.object_id=i.object_id AND st.stats_id=i.index_id) AS stats_no_recompute,
      (SELECT st.is_incremental FROM sys.stats st WHERE st.object_id=i.object_id AND st.stats_id=i.index_id) AS stats_incremental,
      (SELECT fg.name FROM sys.filegroups fg WHERE fg.data_space_id=i.data_space_id AND fg.is_default=1) AS defaultFilegroup,
      (SELECT COUNT(*) FROM sys.partitions p WHERE p.object_id=i.object_id AND p.index_id=i.index_id) AS partitionCount,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=i.object_id AND p.index_id=i.index_id AND p.data_compression<>0) THEN 1 ELSE 0 END AS bit) AS compressed,
      JSON_QUERY((SELECT COL_NAME(ix.object_id,ix.column_id) AS name,ix.key_ordinal,ix.is_descending_key,ix.is_included_column,ix.partition_ordinal
      FROM sys.index_columns ix WHERE ix.object_id=i.object_id AND ix.index_id=i.index_id ORDER BY ix.index_column_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS columns
      FROM sys.indexes i LEFT JOIN sys.key_constraints kc ON kc.parent_object_id=i.object_id AND kc.unique_index_id=i.index_id WHERE i.object_id=o.object_id AND i.index_id>0 ORDER BY name,i.type_desc,i.is_unique FOR JSON PATH,INCLUDE_NULL_VALUES)) AS indexes,
    JSON_QUERY((SELECT CASE WHEN COALESCE(kc2.is_system_named,dc2.is_system_named,cc2.is_system_named,fk.is_system_named,0)=1 THEN CONCAT('<system-generated:',child.type_desc,'>') COLLATE DATABASE_DEFAULT ELSE child.name COLLATE DATABASE_DEFAULT END AS name,child.type_desc,OBJECT_DEFINITION(child.object_id) AS definition,(SELECT m.uses_quoted_identifier FROM sys.sql_modules m WHERE m.object_id=child.object_id) AS moduleUsesQuotedIdentifier,COL_NAME(child.parent_object_id,COALESCE(dc2.parent_column_id,cc2.parent_column_id)) AS constraintColumn,
      fk.delete_referential_action_desc,fk.update_referential_action_desc,fk.is_disabled,fk.is_not_trusted,fk.is_not_for_replication AS fk_not_for_replication,
      cc2.is_disabled AS check_disabled,cc2.is_not_trusted AS check_not_trusted,cc2.is_not_for_replication AS check_not_for_replication,cc2.uses_database_collation AS check_uses_database_collation,
      OBJECT_SCHEMA_NAME(fk.referenced_object_id) AS referenceSchema,OBJECT_NAME(fk.referenced_object_id) AS referenceTable,
      (SELECT CASE WHEN rkc.is_system_named=1 THEN CONCAT('<system-generated:',rkc.type_desc,'>') COLLATE DATABASE_DEFAULT ELSE ri.name COLLATE DATABASE_DEFAULT END FROM sys.indexes ri LEFT JOIN sys.key_constraints rkc ON rkc.parent_object_id=ri.object_id AND rkc.unique_index_id=ri.index_id WHERE ri.object_id=fk.referenced_object_id AND ri.index_id=fk.key_index_id) AS referenceIndex,
      JSON_QUERY((SELECT COL_NAME(fc.parent_object_id,fc.parent_column_id) AS parentColumn,COL_NAME(fc.referenced_object_id,fc.referenced_column_id) AS referenceColumn
      FROM sys.foreign_key_columns fc WHERE fc.constraint_object_id=fk.object_id ORDER BY fc.constraint_column_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS fkColumns
      FROM sys.objects child LEFT JOIN sys.foreign_keys fk ON fk.object_id=child.object_id
      LEFT JOIN sys.key_constraints kc2 ON kc2.object_id=child.object_id LEFT JOIN sys.default_constraints dc2 ON dc2.object_id=child.object_id LEFT JOIN sys.check_constraints cc2 ON cc2.object_id=child.object_id
      WHERE child.parent_object_id=o.object_id ORDER BY name,child.type_desc,definition FOR JSON PATH,INCLUDE_NULL_VALUES)) AS children,
    JSON_QUERY((SELECT TYPE_NAME(q.user_type_id) AS typeName,CONVERT(nvarchar(128),q.start_value) AS startValue,CONVERT(nvarchar(128),q.increment) AS incrementValue,CONVERT(nvarchar(128),q.minimum_value) AS minValue,CONVERT(nvarchar(128),q.maximum_value) AS maxValue,q.is_cycling,q.is_cached,q.cache_size,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.types sty WHERE sty.user_type_id=q.user_type_id AND sty.is_user_defined=1) THEN 1 ELSE 0 END AS bit) AS is_user_defined,
      CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.sql_expression_dependencies dep WHERE dep.referenced_id=q.object_id) THEN 1 ELSE 0 END AS bit) AS has_catalog_dependents FROM sys.sequences q WHERE q.object_id=o.object_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS sequence,
    CASE WHEN t.object_id IS NOT NULL THEN CONVERT(nvarchar(128),DATABASEPROPERTYEX(DB_NAME(),'Collation')) END AS databaseCollation,
    (SELECT TOP(1) fg.name FROM sys.indexes hi JOIN sys.filegroups fg ON fg.data_space_id=hi.data_space_id AND fg.is_default=1 WHERE hi.object_id=t.object_id AND hi.index_id IN (0,1) ORDER BY hi.index_id) AS defaultTableFilegroup,
    CASE WHEN t.object_id IS NOT NULL THEN (SELECT CONVERT(int,c.value_in_use) FROM sys.configurations c WHERE c.name=N'fill factor (%)') END AS serverDefaultFillFactor,
    t.temporal_type,t.is_memory_optimized,t.is_filetable,t.is_external,t.is_node,t.is_edge,t.is_replicated,t.is_merge_published,t.is_sync_tran_subscribed,t.has_replication_filter,t.is_tracked_by_cdc,t.uses_ansi_nulls,t.lock_escalation_desc,t.large_value_types_out_of_row,t.text_in_row_limit,t.durability,t.is_remote_data_archive_enabled,{ledgerMetadata},
    CASE WHEN t.object_id IS NOT NULL THEN CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.change_tracking_tables ct WHERE ct.object_id=t.object_id) THEN 1 ELSE 0 END AS bit) END AS has_change_tracking,
    CASE WHEN t.object_id IS NOT NULL THEN CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.fulltext_indexes ft WHERE ft.object_id=t.object_id) THEN 1 ELSE 0 END AS bit) END AS has_fulltext_index,
    CASE WHEN t.object_id IS NOT NULL THEN CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.extended_properties ep WHERE ep.class IN (1,7) AND (ep.major_id=t.object_id OR EXISTS(SELECT 1 FROM sys.objects child WHERE child.parent_object_id=t.object_id AND child.object_id=ep.major_id))) THEN 1 ELSE 0 END AS bit) END AS has_extended_properties
  FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER),
 CAST(CASE WHEN t.object_id IS NOT NULL AND (t.temporal_type<>0 OR t.is_memory_optimized=1 OR t.is_filetable=1 OR t.is_external=1 OR t.is_node=1 OR t.is_edge=1{ledgerGuard}) THEN 0
 WHEN EXISTS(SELECT 1 FROM sys.columns c JOIN sys.types ty ON c.user_type_id=ty.user_type_id WHERE c.object_id=o.object_id AND ty.is_user_defined=1) THEN 0
 WHEN EXISTS(SELECT 1 FROM sys.objects x WHERE x.parent_object_id=o.object_id AND x.type IN ('TR','TA')) THEN 0
 WHEN EXISTS(SELECT 1 FROM sys.indexes ix WHERE ix.object_id=o.object_id AND ix.type NOT IN (0,1,2)) THEN 0
 WHEN t.object_id IS NOT NULL AND EXISTS(SELECT 1 FROM sys.indexes ix JOIN sys.data_spaces ds ON ds.data_space_id=ix.data_space_id LEFT JOIN sys.filegroups fg ON fg.data_space_id=ix.data_space_id WHERE ix.object_id=t.object_id AND (ds.type='PS' OR (fg.data_space_id IS NOT NULL AND fg.is_default=0))) THEN 0
 WHEN t.object_id IS NOT NULL AND EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=t.object_id AND p.data_compression<>0) THEN 0
 ELSE 1 END AS bit)
FROM sys.objects o JOIN sys.schemas s ON o.schema_id=s.schema_id
LEFT JOIN sys.tables t ON t.object_id=o.object_id
WHERE o.is_ms_shipped=0 AND s.name NOT IN ('sys','INFORMATION_SCHEMA') AND (o.parent_object_id=0 OR o.type IN ('TR','TA'))
ORDER BY s.name,o.name,o.type;
""");
        await Read("""
SELECT 'Type',SCHEMA_NAME(t.schema_id),t.name,NULL,
 (SELECT t.is_table_type,t.is_assembly_type,t.max_length,t.precision,t.scale,t.is_nullable,t.collation_name,TYPE_NAME(t.system_type_id) AS baseType FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER),CAST(0 AS bit)
FROM sys.types t WHERE t.is_user_defined=1 ORDER BY SCHEMA_NAME(t.schema_id),t.name;
""");
        await Read("""
SELECT 'Permission','dbo','database_permissions',NULL,
 (SELECT dp.class_desc,CASE WHEN dp.class=1 THEN OBJECT_SCHEMA_NAME(dp.major_id) END AS objectSchema,CASE WHEN dp.class=1 THEN OBJECT_NAME(dp.major_id) WHEN dp.class=3 THEN SCHEMA_NAME(dp.major_id) END AS objectName,CASE WHEN dp.class=1 AND dp.minor_id>0 THEN COL_NAME(dp.major_id,dp.minor_id) END AS columnName,
 USER_NAME(dp.grantee_principal_id) AS grantee,USER_NAME(dp.grantor_principal_id) AS grantor,dp.permission_name,dp.state_desc
 FROM sys.database_permissions dp ORDER BY dp.class_desc,objectSchema,objectName,columnName,grantee,grantor,dp.permission_name,dp.state_desc FOR JSON PATH,INCLUDE_NULL_VALUES),CAST(0 AS bit);
""");
        await Read(DatabasePrincipalInventorySql);
        // Child inventory provides aligned column/constraint/index panels even when
        // the typed table creator groups new table columns and constraints atomically.
        var parents=objects.Where(o=>o.Key.Kind is ObjectKind.Table or ObjectKind.View).ToArray();
        var objectIds=objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var parent in parents)
        {
            using var json=JsonDocument.Parse(parent.Definition);
            foreach(var (field,kind) in new[]{("columns",ObjectKind.Column),("indexes",ObjectKind.Index),("children",ObjectKind.Constraint)})
            {
                if(!json.RootElement.TryGetProperty(field,out var nodes)||nodes.ValueKind!=JsonValueKind.Array)continue;
                foreach(var node in nodes.EnumerateArray())
                {
                    if(!node.TryGetProperty("name",out var name)||name.ValueKind!=JsonValueKind.String)continue;
                    var value=name.GetString()!;
                    if(kind==ObjectKind.Constraint&&node.TryGetProperty("type_desc",out var type)&&type.GetString() is "SQL_TRIGGER" or "CLR_TRIGGER")continue;
                    var canonical=JsonNode.Parse(node.GetRawText())!.ToJsonString();
                    if(value.StartsWith("<system-generated:",StringComparison.Ordinal)) value+=":"+ModelJson.Hash(canonical)[..12];
                    var key=new ObjectKey(kind,parent.Key.Schema,value,parent.Key.Name);
                    // Duplicate normalized system names can occur; certify neither
                    // identity nor safe selection for an ambiguous object.
                    var ambiguous=false;var i=1;
                    while(!objectIds.Add(key.Id)){ambiguous=true;key=new(kind,parent.Key.Schema,value+"#occurrence"+(++i),parent.Key.Name);}
                    objects.Add(new(key,canonical,parent.Supported&&!ambiguous,ambiguous?"Ambiguous normalized child identity":parent.Supported?null:parent.UnsupportedReason,[parent.Id]));
                }
            }
        }
        // A separate stable observation for standalone UNIQUE indexes.
        // Do not infer independence from an empty (possibly invisible) list
        // of dependencies or from matching table text. Only SQL Server 2022
        // on the actually supported server editions may gain this new proof.
        var uniqueIndexEvidence=new List<string>();
        if(major==16)
        {
            bool visible=false;
            await using(var q=db.CreateCommand())
            {
                q.Transaction=transaction;q.CommandText="""
SELECT CASE WHEN CONVERT(int,SERVERPROPERTY('EngineEdition')) IN (2,3,4)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 THEN 1 ELSE 0 END;
""";
                visible=Convert.ToInt32(await q.ExecuteScalarAsync(token))==1;
            }
            if(visible)
            {
                await using var q=db.CreateCommand();q.Transaction=transaction;q.CommandTimeout=45;
                q.CommandText="""
SELECT s.name,t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
WHERE t.is_ms_shipped=0 AND USER_NAME(s.principal_id)=N'dbo'
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE p.class=1 AND p.major_id=t.object_id AND p.minor_id>0)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys f WHERE f.parent_object_id=t.object_id OR f.referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies d WHERE d.referencing_id=t.object_id OR
   ((d.referenced_id=t.object_id OR (d.referenced_id IS NULL AND (d.referenced_entity_name IS NULL OR d.referenced_entity_name=t.name)
    AND (d.referenced_schema_name IS NULL OR d.referenced_schema_name=s.name)))
    AND NOT EXISTS(SELECT 1 FROM sys.objects child WHERE child.object_id=d.referencing_id AND child.parent_object_id=t.object_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms sn WHERE PARSENAME(sn.base_object_name,1) IS NULL OR
   (PARSENAME(sn.base_object_name,1)=t.name AND (PARSENAME(sn.base_object_name,2) IS NULL OR PARSENAME(sn.base_object_name,2)=s.name)))
ORDER BY s.name,t.name;
""";
                await using var r=await q.ExecuteReaderAsync(token);
                while(await r.ReadAsync(token))
                    uniqueIndexEvidence.Add(SqlServerSimpleIndexApply.UniqueTableEvidence(new ObjectKey(ObjectKind.Table,r.GetString(0),r.GetString(1))));
            }
        }
        return CatalogSnapshot.Create(Engine.SqlServer,objects,Limits.Append("SQL Server catalog major version: "+major).Append(SqlServerExtendedTableExport.ContextPrefix+ddlContext).Concat(schemaEvidence).Concat(uniqueIndexEvidence));
    }
    internal sealed record State(ComparisonReport Report,Dictionary<string,string> TypedColumnSql,Dictionary<string,ModuleExport> ModuleSql,Dictionary<string,DropCandidate> DropSql,DropObservation? SourceDrop,DropObservation? TargetDrop,SqlServerExistingDefaultReplacementCandidate? DefaultReplacement=null,SqlServerAddNullableDefaultEvidence.Review? AddDefaultReview=null,SqlServerAddRequiredDefaultEvidence.Review? RequiredDefaultReview=null);
    private static int ColumnOrdinal(CatalogObject column){using var json=JsonDocument.Parse(column.Definition);return json.RootElement.GetProperty("ordinal").GetInt32();}
    private static string? SafeNullableColumnSql(CatalogObject? column)
    {var definition=SafeColumnDefinition(column,true);return definition is null?null:"ALTER TABLE "+Q(column!.Key.Schema)+"."+Q(column.Key.Parent!)+" ADD "+definition+";";}
    internal static string? SafeColumnDefinition(CatalogObject? column,bool nullableOnly)
    {
        if(column is null||!column.Supported||column.Key.Kind!=ObjectKind.Column)return null;
        using var json=JsonDocument.Parse(column.Definition);var p=json.RootElement;
        bool Flag(string n)=>p.TryGetProperty(n,out var v)&&v.ValueKind==JsonValueKind.True;
        bool Null(string n)=>!p.TryGetProperty(n,out var v)||v.ValueKind==JsonValueKind.Null;
        if(nullableOnly&&!Flag("is_nullable")||Flag("is_identity")||Flag("is_computed")||Flag("is_sparse")||Flag("is_hidden")||Flag("is_rowguidcol")||Flag("is_filestream")||Flag("is_column_set")||Flag("is_masked")||Flag("is_sensitive")||Flag("has_user_statistics")||Flag("has_legacy_default")||Flag("has_bound_rule")||
            p.GetProperty("generated_always_type").GetInt32()!=0||p.GetProperty("xml_collection_id").GetInt32()!=0||!Null("encryption_type")||!Null("defaultDefinition")||p.GetProperty("typeSchema").GetString()!="sys")return null;
        var n=p.GetProperty("typeName").GetString()!.ToLowerInvariant();var length=p.GetProperty("max_length").GetInt32();var precision=p.GetProperty("precision").GetInt32();var scale=p.GetProperty("scale").GetInt32();
        var type=n switch {
            "nvarchar" or "nchar"=>n+"("+(length==-1?"max":(length/2).ToString(System.Globalization.CultureInfo.InvariantCulture))+")",
            "varchar" or "char" or "varbinary" or "binary"=>n+"("+(length==-1?"max":length.ToString(System.Globalization.CultureInfo.InvariantCulture))+")",
            "decimal" or "numeric"=>$"{n}({precision},{scale})",
            "datetime2" or "datetimeoffset" or "time"=>$"{n}({scale})",
            "float"=>$"{n}({precision})",
            "int" or "bigint" or "smallint" or "tinyint" or "bit" or "money" or "smallmoney" or "real" or "datetime" or "smalldatetime" or "date" or "uniqueidentifier"=>n,
            _=>null
        };
        if(type is null)return null;
        if(!Null("collation_name"))
        {
            var c=p.GetProperty("collation_name").GetString()!;
            if(!Regex.IsMatch(c,@"^[A-Za-z0-9_]+$"))return null;
            type+=" COLLATE "+c;
        }
        return Q(column.Key.Name)+" "+type+(Flag("is_nullable")?" NULL":" NOT NULL");
    }
    private static string? SafeSimpleCreateTable(CatalogSnapshot source,CatalogSnapshot target,CatalogObject? table)
    {
        if(table is null||!table.Supported||table.Key.Kind!=ObjectKind.Table||target.Objects.Any(o=>o.Id==table.Id)||!target.Objects.Any(o=>o.Key.Kind==ObjectKind.Schema&&o.Key.Schema==table.Key.Schema&&o.Supported))return null;
        using var json=JsonDocument.Parse(table.Definition);var d=json.RootElement;
        if(d.GetProperty("objectType").GetString()!="USER_TABLE"||d.GetProperty("has_explicit_owner").GetBoolean()||d.GetProperty("has_security_policy").GetBoolean()||
            new[]{"has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"}.Any(n=>d.TryGetProperty(n,out var v)&&v.ValueKind==JsonValueKind.True))return null;
        var cols=source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Key.Schema&&o.Key.Parent==table.Key.Name).OrderBy(ColumnOrdinal).ToArray();
        if(cols.Length==0)return null;var definitions=cols.Select(c=>SafeColumnDefinition(c,false)).ToList();if(definitions.Any(x=>x is null))return null;
        JsonElement[]? Known(string property)=>!d.TryGetProperty(property,out var value)?null:value.ValueKind==JsonValueKind.Null?[]:value.ValueKind==JsonValueKind.Array?value.EnumerateArray().ToArray():null;
        var children=Known("children");var indexes=Known("indexes");if(children is null||indexes is null)return null;
        // Only ordinary PK/unique constraints, no other indexes, FK/check/default/trigger or special features.
        if(children.Any(c=>c.GetProperty("type_desc").GetString() is not ("PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT"))||children.Length!=indexes.Length)return null;
        foreach(var i in indexes)
        {
            bool Flag(string n)=>i.GetProperty(n).GetBoolean();
            if(!Flag("is_unique")||Flag("is_disabled")||Flag("has_filter")||!Flag("is_primary_key")&&!Flag("is_unique_constraint")||!SqlServerIndexExport.DefaultOptions(i))return null;
            var kind=i.GetProperty("type_desc").GetString();if(kind is not ("CLUSTERED" or "NONCLUSTERED"))return null;
            var name=i.GetProperty("name").GetString()!;var pk=Flag("is_primary_key");
            if(!children.Any(c=>c.GetProperty("name").GetString()==name&&c.GetProperty("type_desc").GetString()==(pk?"PRIMARY_KEY_CONSTRAINT":"UNIQUE_CONSTRAINT")))return null;
            var ixcols=i.GetProperty("columns").EnumerateArray().ToArray();if(ixcols.Length==0||ixcols.Any(c=>c.GetProperty("is_included_column").GetBoolean()||c.GetProperty("key_ordinal").GetInt32()<1||!cols.Any(o=>o.Key.Name==c.GetProperty("name").GetString())))return null;
            var ordered=ixcols.OrderBy(c=>c.GetProperty("key_ordinal").GetInt32()).Select(c=>Q(c.GetProperty("name").GetString()!)+(c.GetProperty("is_descending_key").GetBoolean()?" DESC":" ASC"));
            definitions.Add((name.StartsWith("<system-generated:",StringComparison.Ordinal)?"":"CONSTRAINT "+Q(name)+" ")+(pk?"PRIMARY KEY ":"UNIQUE ")+kind+" ("+string.Join(", ",ordered)+")");
        }
        return "CREATE TABLE "+Q(table.Key.Schema)+"."+Q(table.Key.Name)+" (\n  "+string.Join(",\n  ",definitions)+"\n);";
    }
    private static ImmutableArray<NativeComponent> TableComponents(CatalogSnapshot source,ObjectKey key)=>source.Objects.Where(o=>o.Key.Schema==key.Schema&&o.Key.Parent==key.Name&&o.Key.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index).Select(o=>new NativeComponent(o.Key.Kind.ToString(),o.Key.DisplayName,"Add",false,1)).ToImmutableArray();
    private static bool TableDiffOnlySafeAdditions(CatalogObject source,CatalogObject target,IReadOnlyCollection<string> addedNames)
    {
        if(!source.Supported||!target.Supported||addedNames.Count==0)return false;
        var a=JsonNode.Parse(source.Definition)?.AsObject();var b=JsonNode.Parse(target.Definition)?.AsObject();
        if(a is null||b is null||a["columns"] is not JsonArray ca||b["columns"] is not JsonArray cb)return false;
        var remaining=new JsonArray(ca.Where(x=>!addedNames.Contains(x?["name"]?.GetValue<string>()??"",StringComparer.Ordinal)).Select(x=>x?.DeepClone()).ToArray());
        if(!JsonNode.DeepEquals(remaining,cb))return false;
        a.Remove("columns");b.Remove("columns");
        return JsonNode.DeepEquals(a,b);
    }
    internal static State CatalogOnly(CatalogSnapshot ac,CatalogSnapshot bc,string sourceConnection,string targetConnection,DropObservation? sourceDrop=null,DropObservation? targetDrop=null,ExistingDefaultReviewEvidence? defaultReview=null,bool allowNullableGuidApply=true)
    {
        var am=ac.Objects.ToDictionary(x=>x.Id);var bm=bc.Objects.ToDictionary(x=>x.Id);
        var typed=new Dictionary<string,string>(StringComparer.Ordinal);
        var append=new HashSet<string>(StringComparer.Ordinal);
        var additionalAppend=new HashSet<string>(StringComparer.Ordinal);
        var requiredEmptyAppend=new HashSet<string>(StringComparer.Ordinal);
        var additionalRequiredEmptyAppend=new HashSet<string>(StringComparer.Ordinal);
        var explained=new HashSet<string>(StringComparer.Ordinal);
        // The same narrow typed rules formerly used by the fallback are now
        // the entire export engine. Never infer native DDL for an inventory delta.
        bool ProvenVersion(CatalogSnapshot c)=>c.CoverageLimits.Any(x=>x is "SQL Server catalog major version: 16" or "SQL Server catalog major version: 17");
        var proven=ProvenVersion(ac)&&ProvenVersion(bc);
        var mixedExtra=proven?SqlServerMixedAdditionalSuffixReview.Groups(ac,bc):[];
        var mixedMax=proven?SqlServerMixedMaxSuffixReview.Groups(ac,bc):[];
        var mixedMaxTables=mixedMax.Select(g=>g.Table.Id).ToHashSet(StringComparer.Ordinal);
        var mixedExtraColumns=mixedExtra.SelectMany(g=>g.Columns.Select(c=>(c.Id,Group:g))).ToDictionary(x=>x.Id,x=>x.Group,StringComparer.Ordinal);
        foreach(var group in mixedExtra.Where(g=>g.Proposal is not null||mixedMaxTables.Contains(g.Table.Id)))
        {
            explained.Add(group.Table.Id);foreach(var c in group.Defaults)explained.Add(c.Id);
        }
        var mixedDefault=proven?SqlServerMultiDefaultAppendReview.Candidates(ac,bc):new Dictionary<string,SqlServerMultiDefaultAppend.Proposal>(StringComparer.Ordinal);
        var mixedDefaultColumns=mixedDefault.Values.SelectMany(x=>x.Added).Select(x=>x.Column.Key.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var p in mixedDefault.Values)
        {
            explained.Add(p.Table.Id);foreach(var c in p.NewComponents)explained.Add(c.Id);
        }
        var nativeAdditionalDefaults=proven?SqlServerAdditionalDefaultReview.Candidates(ac,bc):new Dictionary<string,SqlServerAdditionalDefaultNative.Proposal>(StringComparer.Ordinal);
        foreach(var c in nativeAdditionalDefaults.Values)
        {
            explained.Add(c.Table.Id);
            explained.Add(c.Constraint.Id);
        }

        var nativeTypedDefaults=proven?SqlServerTypedDefaultReview.Candidates(ac,bc):new Dictionary<string,SqlServerTypedDefaultNative.Proposal>(StringComparer.Ordinal);
        foreach(var c in nativeTypedDefaults.Values)
        {
            explained.Add(c.Effect.Table.Id);
            explained.Add(c.Effect.Constraint.Id);
        }
        var nativeIntegerDefaults=proven?SqlServerIntegerDefaultReview.Candidates(ac,bc):new Dictionary<string,SqlServerIntegerDefaultNative.Candidate>(StringComparer.Ordinal);
        foreach(var c in nativeIntegerDefaults.Values)
        {
            explained.Add(c.Proposal.Table.Id);
            explained.Add(c.Append?c.Proposal.Constraint.Id:c.Proposal.Column.Id);
        }
        var nativeDirectNullability=proven?am.Values.Where(o=>o.Key.Kind==ObjectKind.Column&&bm.ContainsKey(o.Id)&&o.Definition!=bm[o.Id].Definition)
            .Select(o=>SqlServerNativeNullabilityReview.Candidate(ac,bc,o.Key)).OfType<SqlServerDirectNullabilityContract.Proposal>().ToDictionary(c=>c.Column.Id,StringComparer.Ordinal):
            new Dictionary<string,SqlServerDirectNullabilityContract.Proposal>(StringComparer.Ordinal);
        foreach(var c in nativeDirectNullability.Values)explained.Add(c.Table.Id);
        var additionalDirectNullability=proven?am.Values.Where(o=>o.Key.Kind==ObjectKind.Column&&bm.ContainsKey(o.Id)&&o.Definition!=bm[o.Id].Definition)
            .Select(o=>SqlServerAdditionalDirectNullability.Analyze(ac,bc,o.Key)).OfType<SqlServerAdditionalDirectNullability.Proposal>().ToDictionary(c=>c.Column.Id,StringComparer.Ordinal):
            new Dictionary<string,SqlServerAdditionalDirectNullability.Proposal>(StringComparer.Ordinal);
        foreach(var c in additionalDirectNullability.Values)explained.Add(c.Table.Id);
        foreach(var table in am.Values.Where(o=>proven&&o.Key.Kind==ObjectKind.Table&&bm.ContainsKey(o.Id)))
        {
            var cols=am.Values.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Key.Schema&&o.Key.Parent==table.Key.Name&&!bm.ContainsKey(o.Id)).ToArray();
            // Recognized exact logical suffix belongs exclusively to the new
            // independently gated route, even if no physical review exists.
            if(cols.Length!=0&&SqlServerAppendNullableColumns.ProjectRequiredEmpty(ac,bc,table.Key,cols.Select(c=>c.Id).ToImmutableArray()) is not null)
            {
                explained.Add(table.Id);foreach(var col in cols)requiredEmptyAppend.Add(col.Id);
                continue;
            }
            if(cols.Length!=0&&SqlServerAdditionalNullableAppend.ProjectRequiredEmpty(ac,bc,table.Key,cols.Select(c=>c.Id).ToImmutableArray()) is not null)
            {
                explained.Add(table.Id);foreach(var col in cols)additionalRequiredEmptyAppend.Add(col.Id);
                continue;
            }
            if(cols.Length!=0&&SqlServerAdditionalNullableAppend.Project(ac,bc,table.Key,cols.Select(c=>c.Id).ToImmutableArray()) is not null)
            {
                explained.Add(table.Id);foreach(var col in cols)additionalAppend.Add(col.Id);
                continue;
            }
            if(cols.Length!=0&&SqlServerAppendNullableColumns.Project(ac,bc,table.Key,cols.Select(c=>c.Id).ToImmutableArray()) is not null)
            {
                explained.Add(table.Id);foreach(var col in cols)append.Add(col.Id);
                continue;
            }
            if(cols.Length==0||cols.Any(c=>SafeNullableColumnSql(c) is null)||!TableDiffOnlySafeAdditions(table,bm[table.Id],cols.Select(c=>c.Key.Name).ToArray()))continue;
            explained.Add(table.Id);
            foreach(var col in cols)typed.Add(col.Id,SafeNullableColumnSql(col)!);
        }
        foreach(var table in am.Values.Where(o=>proven&&o.Key.Kind==ObjectKind.Table&&!bm.ContainsKey(o.Id)))if(SafeSimpleCreateTable(ac,bc,table) is { } sql){typed.Add(table.Id,sql);foreach(var child in am.Values.Where(o=>o.Key.Schema==table.Key.Schema&&o.Key.Parent==table.Key.Name&&o.Key.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index))explained.Add(child.Id);}
        var modules=proven?SqlServerModuleExport.Build(ac,bc):new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        if(proven)foreach(var pair in SqlServerIndexExport.Build(ac,bc,allowNullableGuidApply))modules.Add(pair.Key,pair.Value);
        if(proven)foreach(var pair in SqlServerStructuralExport.Build(ac,bc))modules.Add(pair.Key,pair.Value);
        if(proven)foreach(var pair in SqlServerConstraintExport.Build(ac,bc))modules.Add(pair.Key,pair.Value);
        if(proven)foreach(var pair in SqlServerWideningExport.Build(ac,bc))modules.Add(pair.Key,pair.Value);
        if(proven)foreach(var pair in SqlServerNullabilityExport.Build(ac,bc,key=>SqlServerDropExport.RelaxationGuard(ac,bc,sourceDrop,targetDrop,key)))modules.Add(pair.Key,pair.Value);
        var extended=proven?SqlServerExtendedTableExport.Build(ac,bc,typed.Keys.ToHashSet(StringComparer.Ordinal)):new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        foreach(var pair in extended)
        {
            modules.Add(pair.Key,pair.Value);
            var key=am[pair.Key].Key;
            foreach(var child in am.Values.Where(o=>o.Key.Schema==key.Schema&&o.Key.Parent==key.Name&&o.Key.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index))explained.Add(child.Id);
        }
        // New variable table route is distinct from prior simple/extended
        // table exports and the composed-schema route. It binds all local
        // components into the single selected table; no standalone child
        // can leak into the generic apply path.
        var variable=proven?am.Values.Where(o=>o.Key.Kind==ObjectKind.Table&&!bm.ContainsKey(o.Id)&&!typed.ContainsKey(o.Id)&&!modules.ContainsKey(o.Id))
            .Where(o=>SqlServerVariableTableCreate.Describe(ac,bc,o,sourceDrop,targetDrop) is not null).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal):new HashSet<string>(StringComparer.Ordinal);
        foreach(var id in variable)
        {
            var key=am[id].Key;
            foreach(var child in am.Values.Where(o=>o.Key.Schema==key.Schema&&o.Key.Parent==key.Name&&o.Key.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index))explained.Add(child.Id);
        }
        var schemaDrafts=am.Values.Where(o=>o.Key.Kind==ObjectKind.Table&&!bm.ContainsKey(o.Id)&&!typed.ContainsKey(o.Id)&&!modules.ContainsKey(o.Id)&&!variable.Contains(o.Id))
            .Select(o=>SqlServerSchemaTableApply.CatalogDraft(ac,bc,o,sourceDrop,targetDrop))
            .OfType<SqlServerSchemaTableApply.Draft>().Where(d=>modules.ContainsKey(d.Schema.Id)).ToDictionary(d=>d.Table.Id,StringComparer.Ordinal);
        var drops=proven?SqlServerDropExport.Build(ac,bc,sourceDrop,targetDrop):new Dictionary<string,DropCandidate>(StringComparer.Ordinal);
        var diffs=new List<Difference>();
        foreach(var id in am.Keys.Union(bm.Keys,StringComparer.Ordinal).Where(id=>!explained.Contains(id)))
        {
            am.TryGetValue(id,out var a);bm.TryGetValue(id,out var b);
            if(a?.Definition==b?.Definition)continue;
            var key=(a??b!).Key;var action=a is null?ChangeAction.Remove:b is null?ChangeAction.Add:ChangeAction.Change;
            // The affected existing-table required VARCHAR default is
            // deliberately unsupported even if an unrelated generic path
            // could describe the column. Never hide a native historical
            // byte mismatch behind a selectable structural preview.
            if(proven&&action==ChangeAction.Add&&a is not null&&key.Kind==ObjectKind.Column&&key.Parent is not null&&
                bm.ContainsKey(new ObjectKey(ObjectKind.Table,key.Schema,key.Parent).Id)&&SqlServerTypedDefaultNative.RefusesRequiredVarCharTrailingSpace(a))
            {
                diffs.Add(new(id,key,action,a.Definition,b?.Definition,false,SqlServerTypedLiteralDefault.RequiredVarCharTrailingSpaceReason,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unsupported]));
                continue;
            }
            if(mixedExtraColumns.TryGetValue(id,out var mixedExtraGroup))
            {
                bool max=mixedMaxTables.Contains(mixedExtraGroup.Table.Id);
                bool exact=mixedExtraGroup.Proposal is not null||max;
                diffs.Add(new(id,key,action,max?"-- Exact mixed MAX native suffix: select all five missing columns together; separate physical effect proof required.":"-- Mixed finite/additional native ordered suffix: select all missing columns together.",b?.Definition,exact,
                    exact?null:"Mixed native suffix requires its complete independently qualified typed contract; MAX and other unproved shapes remain blocked.",[],
                    exact?[Risk.Locking,Risk.Dependency,Risk.Security]:[Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unsupported],null,
                    max?SqlServerMixedMaxSuffixReview.DraftLabel:exact?SqlServerMixedAdditionalSuffixReview.DraftLabel:null));
                continue;
            }
            if(mixedDefaultColumns.Contains(id))
            {
                diffs.Add(new(id,key,action,"-- Ordered mixed DEFAULT append: select the contiguous missing suffix from the next native ordinal.",b?.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerMultiDefaultAppendReview.DraftLabel));
                continue;
            }
            if(requiredEmptyAppend.Contains(id))
            {
                diffs.Add(new(id,key,action,"-- Required suffix without DEFAULT: select all missing required columns; exact empty target review required.",b?.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerRequiredEmptyAppendReview.DraftLabel));
                continue;
            }
            if(additionalRequiredEmptyAppend.Contains(id))
            {
                diffs.Add(new(id,key,action,"-- Additional native required suffix without DEFAULT: exact empty target and physical allocation review required.",b?.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerAdditionalRequiredEmptyAppendReview.DraftLabel));
                continue;
            }
            if(additionalAppend.Contains(id))
            {
                diffs.Add(new(id,key,action,"-- Additional native nullable append: select the complete missing suffix in native ordinal order.",b?.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerAdditionalAppendReview.DraftLabel));
                continue;
            }
            if(append.Contains(id))
            {
                diffs.Add(new(id,key,action,"-- Ordered nullable append: select the contiguous missing suffix beginning at the next native ordinal.",b?.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerAppendNullableColumns.DraftLabel));
                continue;
            }
            if(variable.Contains(id))
            {
                diffs.Add(new(id,key,action,"-- Exact ordinary variable table; select the whole table for typed review.",b?.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security],TableComponents(ac,key),SqlServerVariableTableCreate.DraftLabel));
                continue;
            }
            if(schemaDrafts.TryGetValue(id,out var draft))
            {
                diffs.Add(new(id,key,action,string.Join("\n",draft.Sql.Split('\n').Select(line=>"-- "+line)),b?.Definition,true,null,[draft.Schema.Id],[Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unknown],
                    TableComponents(ac,key),SqlServerSchemaTableApply.PreviewLabel));
                continue;
            }
            if(extended.TryGetValue(id,out var grouped))
            {
                diffs.Add(new(id,key,action,grouped.Sql,b?.Definition,true,null,grouped.Dependencies,[Risk.Locking,Risk.Dependency,Risk.Security],TableComponents(ac,key),"Catalog-verified extended table creation (atomic columns, defaults, checks, identity configuration and keys; manual review only)"));
                continue;
            }
            if(drops.ContainsKey(id))
            {
                diffs.Add(new(id,key,action,null,b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security,Risk.PossibleDataLoss],null,"Verified independent DESTRUCTIVE drop export only (manual review)"));
                continue;
            }
            if(additionalDirectNullability.TryGetValue(id,out var extraNullability))
            {
                diffs.Add(new(id,key,action,extraNullability.Sql,b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerAdditionalDirectNullReview.DraftLabel));
                continue;
            }
            if(nativeDirectNullability.TryGetValue(id,out var nativeNullability))
            {
                diffs.Add(new(id,key,action,nativeNullability.Sql,b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerNativeNullabilityReview.DraftLabel));
                continue;
            }
            if(action==ChangeAction.Change&&SqlServerNativeWideningReview.Candidate(ac,bc,key) is {} nativeWidening)
            {
                diffs.Add(new(id,key,action,nativeWidening.Sql,b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerNativeWideningReview.DraftLabel));
                continue;
            }
            if(nativeAdditionalDefaults.TryGetValue(id,out var nativeAdditionalDefault))
            {
                diffs.Add(new(id,key,action,nativeAdditionalDefault.Sql,b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerAdditionalDefaultReview.DraftLabel));
                continue;
            }

            if(nativeTypedDefaults.TryGetValue(id,out var nativeTypedDefault))
            {
                diffs.Add(new(id,key,action,nativeTypedDefault.Effect.Commands.Single(),b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerTypedDefaultReview.DraftLabel));
                continue;
            }
            if(nativeIntegerDefaults.TryGetValue(id,out var nativeDefault))
            {
                diffs.Add(new(id,key,action,nativeDefault.Sql,b?.Definition,true,null,[],[Risk.Locking,Risk.Dependency,Risk.Security],null,SqlServerIntegerDefaultReview.DraftLabel));
                continue;
            }
            if(modules.TryGetValue(id,out var module))
            {
                diffs.Add(new(id,key,action,module.Sql,b?.Definition,true,null,module.Dependencies,
                    [Risk.Locking,Risk.Dependency,Risk.Security],null,module.AutoViewTable is not null?"Independent reviewed simple view creation":module.AutoConstraintTable is not null?"Independent reviewed named constraint creation":module.AutoEmptySchema?"Independent reviewed empty schema creation":module.AutoIndexTable is not null?(module.AutoUniqueIndex?"Independent reviewed UNIQUE index creation":"Independent reviewed nonunique index creation"):key.Kind==ObjectKind.Index?"Catalog-verified index export only (manual review)":key.Kind is ObjectKind.Schema or ObjectKind.Sequence?"Catalog-verified schema/sequence creation or configuration export only (manual review)":key.Kind==ObjectKind.Constraint?"Catalog-verified independent named constraint export only (manual review; key constraint includes backing index)":key.Kind==ObjectKind.Column?(module.AutoNullabilityTable is not null?(module.AutoNullabilityTighten?"Independent reviewed integer nullability tightening":"Independent reviewed integer nullability relaxation"):module.RequiresPhysicalObservation?"Catalog-verified integer nullability relaxation (manual review)":(SqlServerFiniteWideningApply.NativeGatePassed&&a is not null&&b is not null&&key.Parent is not null&&SqlServerFiniteWideningApply.Candidate(ac,bc,a,b,new ObjectKey(ObjectKind.Table,key.Schema,key.Parent))?"Independent reviewed finite widening (fresh physical and statistics evidence required)":"Catalog-verified lossless widening export only (manual review)")):"Catalog-verified module export only (manual review)"));
                continue;
            }
            if(action==ChangeAction.Change && SqlServerReorderDraft.Candidate(ac,bc,sourceDrop,targetDrop,key) is not null)
            {
                diffs.Add(new(id,key,action,a!.Definition,b!.Definition,true,null,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unknown],null,SqlServerReorderDraft.PreviewLabel));
                continue;
            }
            // Pure inventory begins with a blocked structural review. Only
            // BuildState can promote the dedicated candidate after a new
            // complete physical/catalog observation; no generic export path.
            if(action==ChangeAction.Change&&key.Kind==ObjectKind.Constraint&&a is not null&&
                SqlServerExistingDefaultReview.Analyze(ac,bc,a,defaultReview) is not null)
            {
                diffs.Add(new(id,key,action,a.Definition,b?.Definition,false,SqlServerExistingDefaultReview.Blocked+". Review fingerprint: "+defaultReview!.Fingerprint,[],
                    [Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unsupported,Risk.Unknown]));
                continue;
            }
            var exportable=typed.TryGetValue(id,out var sql);
            diffs.Add(new(id,key,action,sql??a?.Definition,b?.Definition,exportable,exportable?null:"Catalog-only coverage: unsupported or unproven catalog details prevent export",[],
                exportable?[Risk.Locking]:[Risk.Unsupported,Risk.Unknown],exportable&&key.Kind==ObjectKind.Table?TableComponents(ac,key):null,exportable?(key.Kind==ObjectKind.Table?"Independent typed simple table creation (atomic columns and PK/unique)":"Independent typed nullable-column addition"):null));
        }
        var unknown=new ObjectKey(ObjectKind.Other,"(engine)","Native schema comparison not included");
        diffs.Add(new(unknown.Id,unknown,ChangeAction.Change,"Native differences indeterminate","Native differences indeterminate",false,
            "Native schema comparison is not included; catalog-only coverage cannot certify global equality or unsupported DDL changes",[],[Risk.Unknown,Risk.Unsupported]));
        var sb=new SqlConnectionStringBuilder(sourceConnection);var tb=new SqlConnectionStringBuilder(targetConnection);
        var report=new ComparisonReport(Engine.SqlServer,ac,bc,diffs.OrderBy(x=>x.Id,StringComparer.Ordinal).ToImmutableArray(),
            Limits.Append(proven?"Native schema comparison not included. Catalog-only typed additions and restricted structural/module/index exports; other observed changes need review.":"Unverified SQL Server catalog version; inventory only, no DDL export or automatic application.").ToImmutableArray(),
            SourceEndpoint:new(sb.DataSource,sb.InitialCatalog),TargetEndpoint:new(tb.DataSource,tb.InitialCatalog));
        SqlServerNullabilityApply.Remember(report,sourceDrop,targetDrop);
        return new(report,typed,modules,drops,sourceDrop,targetDrop);
    }
    private async Task<State> BuildState(Endpoint src,Endpoint dst,CancellationToken token)
    {
        Planning.ValidateEndpoints(Engine,src,dst);
        var a=ConnectionString(src);var b=ConnectionString(dst);
        var ac=await CaptureCatalog(a,token);var bc=await CaptureCatalog(b,token);
        // Every legacy operation retains its original local qualification.
        // Unrelated differences and missing evidence for another object no
        // longer make independently valid individual selections disappear.
        var targets=bc.Snapshot.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var state=CatalogOnly(ac.Snapshot,bc.Snapshot,a,b,ac.Drop,bc.Drop);
        if(!await Revalidate(state,a,b,token,false))return CatalogOnly(ac.Snapshot,bc.Snapshot,a,b);
        var candidates=ac.Snapshot.Objects.Where(x=>x.Key.Kind==ObjectKind.Constraint&&x.Key.Parent is not null&&
            targets.TryGetValue(x.Id,out var old)&&x.Definition!=old.Definition&&
            x.Definition.Contains("DEFAULT_CONSTRAINT",StringComparison.Ordinal)).ToArray();
        foreach(var item in candidates)
        {
            try
            {
                var sa=await CaptureCatalog(a,token,item.Key);var sb=await CaptureCatalog(b,token,item.Key);
                if(sa.Snapshot.Fingerprint!=ac.Snapshot.Fingerprint||sb.Snapshot.Fingerprint!=bc.Snapshot.Fingerprint||
                    !SqlServerDropExport.SameObservation(ac.Drop,sa.Drop)||!SqlServerDropExport.SameObservation(bc.Drop,sb.Drop)||
                    sa.DefaultEvidence is null||sb.DefaultEvidence is null)continue;
                var review=new ExistingDefaultReviewEvidence(ac.Snapshot.Fingerprint,bc.Snapshot.Fingerprint,sa.Drop,sb.Drop,sa.DefaultEvidence,sb.DefaultEvidence);
                var blocked=CatalogOnly(ac.Snapshot,bc.Snapshot,a,b,ac.Drop,bc.Drop,review).Report.Differences.SingleOrDefault(d=>d.Id==item.Id);
                var promoted=PromoteObservedDefault(state,blocked,review);
                if(SqlServerExistingDefaultApply.For(promoted.Report,item.Id) is not {} candidate)continue;
                await RevalidateExistingDefault(candidate,a,b,token);
                state=promoted;
            }
            catch(SqlException){/* unavailable observation is not proof */}
            catch(PlanBlockedException){/* keep earlier independent reviews */}
        }
        var additions=ac.Snapshot.Objects.Where(c=>c.Key.Kind==ObjectKind.Constraint&&c.Key.Parent is not null&&!targets.ContainsKey(c.Id))
            .Select(c=>
            {
                var metadata=JsonNode.Parse(c.Definition) as JsonObject;
                if(metadata?["type_desc"]?.GetValue<string>()!="DEFAULT_CONSTRAINT"||metadata["constraintColumn"]?.GetValue<string>() is not {Length:>0} name)return null;
                return SqlServerAddNullableDefaultProposal.Analyze(ac.Snapshot,bc.Snapshot,new ObjectKey(ObjectKind.Column,c.Key.Schema,name,c.Key.Parent),c.Key);
            }).OfType<SqlServerAddNullableDefaultProposal>().ToArray();
        foreach(var proposal in additions)
        {
            var addReview=await CaptureAddDefaultReview(a,b,proposal,ac.Drop,bc.Drop,token);
            if(addReview is not null&&addReview.Source.Catalog.Fingerprint==ac.Snapshot.Fingerprint&&addReview.Target.Catalog.Fingerprint==bc.Snapshot.Fingerprint)
                state=PromoteAddDefault(state,addReview);
        }
        if(SqlServerRemoveDefaultApply.NativeGatePassed)state=await ObserveRemoveDefault(state,a,b,token);
        if(SqlServerDateDefaultApply.NativeGatePassed)state=await ObserveDateDefault(state,a,b,token);
        if(SqlServerAbsDefaultApply.NativeGatePassed)state=await ObserveAbsDefault(state,a,b,token);
        if(SqlServerModuloCheckApply.NativeGatePassed)state=await ObserveModuloCheck(state,a,b,token);
        var required=ac.Snapshot.Objects.Where(c=>c.Key.Kind==ObjectKind.Constraint&&c.Key.Parent is not null&&!targets.ContainsKey(c.Id))
            .Select(c=>
            {
                var metadata=JsonNode.Parse(c.Definition) as JsonObject;
                if(metadata?["type_desc"]?.GetValue<string>()!="DEFAULT_CONSTRAINT"||metadata["constraintColumn"]?.GetValue<string>() is not {Length:>0} name)return null;
                return SqlServerAddRequiredDefaultProposal.AnalyzeReviewed(ac.Snapshot,bc.Snapshot,new ObjectKey(ObjectKind.Column,c.Key.Schema,name,c.Key.Parent),c.Key);
            }).OfType<SqlServerAddRequiredDefaultProposal>().ToArray();
        foreach(var proposal in required)
        {
            var requiredReview=await CaptureRequiredDefaultReview(a,b,proposal,ac.Drop,bc.Drop,token);
            if(requiredReview is not null&&requiredReview.Source.Catalog.Fingerprint==ac.Snapshot.Fingerprint&&requiredReview.Target.Catalog.Fingerprint==bc.Snapshot.Fingerprint)
                state=PromoteRequiredDefault(state,requiredReview);
        }
        // Observe each independent finite widening candidate against the exact full comparison.
        // This is additional evidence, not an authorization to apply the DDL.
        // Existing manual export and all other operation policies are unchanged.
        var wideningCandidates=SqlServerWideningExport.Build(ac.Snapshot,bc.Snapshot).Keys.Where(id=>
        {
            var column=ac.Snapshot.Objects.SingleOrDefault(o=>o.Id==id);
            var targetColumn=bc.Snapshot.Objects.SingleOrDefault(o=>o.Id==id);
            if(column is null||targetColumn is null||column.Key.Parent is null)return false;
            var table=new ObjectKey(ObjectKind.Table,column.Key.Schema,column.Key.Parent);
            return SqlServerFiniteWideningApply.Candidate(ac.Snapshot,bc.Snapshot,column,targetColumn,table);
        }).ToArray();
        if(ac.Drop.Identity is not null&&bc.Drop.Identity is not null)
        foreach(var wideningId in wideningCandidates)
        {
            var column=ac.Snapshot.Objects.Single(o=>o.Id==wideningId);
            var table=new ObjectKey(ObjectKind.Table,column.Key.Schema,column.Key.Parent!);
            SqlServerWideningStatisticsReview.Remember(state.Report,
                await CaptureWideningReview(a,b,table,ac.Drop,bc.Drop,token));
        }
        if((SqlServerClusteredPrimaryKeyApply.NativeGatePassed||SqlServerClusteredPrimaryKeyApply.NativeUniqueGatePassed)&&
            await SqlServerClusteredPrimaryKeyApply.Capture(a,b,state.Report,state.SourceDrop,state.TargetDrop,token) is { } clustered)
            SqlServerClusteredPrimaryKeyApply.Remember(state.Report,clustered);
        if(SqlServerNamedCheckTableApply.NativeGatePassed&&
            await SqlServerNamedCheckTableApply.Capture(a,b,state.Report,state.SourceDrop,state.TargetDrop,token) is { } checkedTable)
            SqlServerNamedCheckTableApply.Remember(state.Report,checkedTable);
        var composition=await PromoteCompositionManualReview(state,a,b,token);
        if(!ReferenceEquals(state.Report,composition.Report))SqlServerScopedLegacyReview.CarryPromotion(state.Report,composition.Report);
        return composition;
    }
    // Promote only a fully proven server-side review. CatalogOnly remains a
    // pure, nonselectable inventory result; no runtime/test activation flag.
    internal static State PromoteObservedDefault(State state,Difference? blocked,ExistingDefaultReviewEvidence evidence)
    {
        var id=evidence.Source.Constraint.Id;
        if(blocked is not {ExportSupported:false}||blocked.Id!=id||
            blocked.UnsupportedReason!=SqlServerExistingDefaultReview.Blocked+". Review fingerprint: "+evidence.Fingerprint||
            state.Report.Differences.SingleOrDefault(d=>d.Id==id) is not {ExportSupported:false})return state;
        var observed=state.Report with{Differences=state.Report.Differences.Select(d=>d.Id==id?blocked:d).ToImmutableArray()};
        SqlServerScopedLegacyReview.CarryPromotion(state.Report,observed);
        var promoted=PromoteExistingDefault(state with{Report=observed},evidence);
        return SqlServerExistingDefaultApply.For(promoted.Report,id) is not null?promoted:state;
    }
    internal static State PromoteExistingDefault(State state,ExistingDefaultReviewEvidence evidence)
    {
        var report=state.Report;
        var id=evidence.Source.Constraint.Id;
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var candidate=SqlServerExistingDefaultReplacementCandidate.Prepare(report,request,evidence);
        if(candidate is null)return state;
        var promoted=report with{Differences=report.Differences.Select(d=>d.Id==id?d with{
            ExportSupported=true,SourceDefinition=SqlServerExistingDefaultApply.ReviewArtifact(candidate),UnsupportedReason=null,
            Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=SqlServerExistingDefaultApply.Granularity}:d).ToImmutableArray()};
        SqlServerScopedLegacyReview.CarryPromotion(report,promoted);
        SqlServerExistingDefaultApply.Remember(promoted,candidate);
        SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
        return state with{Report=promoted,DefaultReplacement=candidate};
    }
    private static async Task RevalidateExistingDefault(SqlServerExistingDefaultReplacementCandidate candidate,string a,string b,CancellationToken token)
    {
        var source=await CaptureCatalog(a,token,candidate.Constraint);var target=await CaptureCatalog(b,token,candidate.Constraint);
        if(source.DefaultEvidence is null||target.DefaultEvidence is null||!candidate.MatchesBefore(source.Snapshot,target.Snapshot,
            new(source.Snapshot.Fingerprint,target.Snapshot.Fingerprint,source.Drop,target.Drop,source.DefaultEvidence,target.DefaultEvidence)))
            throw new PlanBlockedException("stale_default_review","Existing DEFAULT catalog or physical observation changed; compare again");
    }
    private static async Task<SqlServerAddNullableDefaultEvidence.Review?> CaptureAddDefaultReview(string a,string b,SqlServerAddNullableDefaultProposal proposal,DropObservation? sourceExpected,DropObservation? targetExpected,CancellationToken token)
    {
        if(sourceExpected is null||targetExpected is null)return null;
        async Task<SqlServerAddNullableDefaultEvidence.Bound?> Capture(string connection,DropObservation expected,bool present)
        {
            try
            {
                await using var db=new SqlConnection(connection);await db.OpenAsync(token);
                await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
                var bound=await SqlServerAddNullableDefaultEvidence.Read(db,tx,proposal.Table,proposal.Seed,proposal.Column,proposal.Constraint,present,token);
                await tx.CommitAsync(token);return bound is not null&&SqlServerDropExport.SameObservation(expected,bound.Physical)?bound:null;
            }
            catch(SqlException){return null;}
            catch(InvalidOperationException){return null;}
        }
        var source=await Capture(a,sourceExpected,true);var target=await Capture(b,targetExpected,false);
        return SqlServerAddNullableDefaultEvidence.Bind(source,target,proposal.Column,proposal.Constraint);
    }
    internal static State PromoteAddDefault(State state,SqlServerAddNullableDefaultEvidence.Review review)
    {
        var old=state.Report;var p=review.Proposal;
        if(old.SourceFingerprint!=review.Source.Catalog.Fingerprint||old.TargetFingerprint!=review.Target.Catalog.Fingerprint||
            old.Differences.SingleOrDefault(x=>x.Id==p.Column.Id) is not {Action:ChangeAction.Add,ExportSupported:false}||
            old.Differences.SingleOrDefault(x=>x.Id==p.Constraint.Id) is not {Action:ChangeAction.Add,ExportSupported:false})return state;
        var promoted=old with{Differences=old.Differences.Select(d=>d.Id==p.Column.Id?d with{ExportSupported=true,SourceDefinition=SqlServerAddNullableDefaultApply.Artifact(review),UnsupportedReason=null,
            Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=SqlServerAddNullableDefaultApply.Granularity,
            Components=[new NativeComponent("Column",p.Column.DisplayName,"Add",false,0),new NativeComponent("Constraint",p.Constraint.DisplayName,"Add",false,1)]}:d).ToImmutableArray()};
        SqlServerScopedLegacyReview.CarryPromotion(old,promoted);
        SqlServerAddNullableDefaultApply.Remember(promoted,review);SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
        return state with{Report=promoted,AddDefaultReview=review};
    }
    private static async Task<SqlServerRemoveDefaultEvidence.Review?> CaptureRemoveDefault(string a,string b,RemoveDefaultProposal p,CancellationToken token)
    {
        async Task<SqlServerRemoveDefaultEvidence.Bound?> Capture(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var observed=await SqlServerRemoveDefaultEvidence.Read(db,tx,p.Constraint,p.Column,present,token);
            await tx.CommitAsync(token);return observed;
        }
        try{return SqlServerRemoveDefaultEvidence.Bind(await Capture(a,false),await Capture(b,true),p.Constraint);}
        catch(SqlException){return null;}
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
    private static async Task<SqlServerModuloCheckEvidence.Review?> CaptureModuloCheck(string a,string b,ModuloCheckProposal p,CancellationToken token)
    {
        async Task<SqlServerModuloCheckEvidence.Bound?> Capture(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var observed=await SqlServerModuloCheckEvidence.Read(db,tx,p.Constraint,p.Column,present,token);
            await tx.CommitAsync(token);return observed;
        }
        try{return SqlServerModuloCheckEvidence.Bind(await Capture(a,true),await Capture(b,false),p.Constraint);}
        catch(SqlException){return null;}
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
    private static async Task<SqlServerDateDefaultEvidence.Review?> CaptureDateDefault(string a,string b,DateDefaultProposal p,CancellationToken token)
    {
        async Task<SqlServerDateDefaultEvidence.Bound?> Capture(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var observed=await SqlServerDateDefaultEvidence.Read(db,tx,p.Constraint,p.Column,present,token);
            await tx.CommitAsync(token);return observed;
        }
        try{return SqlServerDateDefaultEvidence.Bind(await Capture(a,true),await Capture(b,false),p.Constraint);}
        catch(SqlException){return null;}
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
    private static async Task<SqlServerAbsDefaultClosedReview.Review?> CaptureAbsDefault(string a,string b,AbsDefaultProposal p,CancellationToken token)
    {
        async Task<SqlServerDateDefaultEvidence.Bound?> Capture(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var observed=await SqlServerDateDefaultEvidence.Read(db,tx,p.Constraint,p.Column,present,token);
            await tx.CommitAsync(token);return observed;
        }
        try{return SqlServerAbsDefaultClosedReview.Bind(await Capture(a,true),await Capture(b,false),p.Constraint);}
        catch(SqlException){return null;}
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
    private static async Task<State> ObserveRemoveDefault(State state,string a,string b,CancellationToken token)
    {
        var report=state.Report;
        var candidates=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Constraint&&d.Action==ChangeAction.Remove&&!d.ExportSupported)
            .Select(d=>SqlServerExistingDefaultReview.AnalyzeRemoval(report.Source,report.Target,d.Key)).OfType<RemoveDefaultProposal>().ToArray();
        foreach(var p in candidates)
        {
            report=state.Report;
            var observed=await CaptureRemoveDefault(a,b,p,token);
            if(observed is null||!SqlServerDropExport.SameObservation(state.SourceDrop,observed.Source.Physical)||
                !SqlServerDropExport.SameObservation(state.TargetDrop,observed.Target.Physical))continue;
            var reviewed=SqlServerRemoveDefaultCandidate.Prepare(report,new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[p.Constraint.Id],false,true,report.SourceEndpoint,report.TargetEndpoint),observed);
            if(reviewed is null)continue;
            var promoted=report with{Differences=report.Differences.Select(d=>d.Id==p.Constraint.Id?d with{ExportSupported=true,UnsupportedReason=null,
                Risks=[Risk.Locking,Risk.Dependency,Risk.Security,Risk.PossibleDataLoss],SelectionGranularity=SqlServerRemoveDefaultApply.Granularity}:d).ToImmutableArray()};
            SqlServerScopedLegacyReview.CarryPromotion(report,promoted);
            SqlServerRemoveDefaultApply.Remember(promoted,reviewed);
            SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
            state=state with{Report=promoted};
        }
        return state;
    }
    private static async Task<State> ObserveDateDefault(State state,string a,string b,CancellationToken token)
    {
        var report=state.Report;
        var candidates=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Constraint&&d.Action==ChangeAction.Add&&!d.ExportSupported)
            .Select(d=>SqlServerExistingDefaultReview.AnalyzeDateDefault(report.Source,report.Target,d.Key)).OfType<DateDefaultProposal>().ToArray();
        foreach(var p in candidates)
        {
            report=state.Report;
            var observed=await CaptureDateDefault(a,b,p,token);
            if(observed is null||!SqlServerDropExport.SameObservation(state.SourceDrop,observed.Source.Physical)||
                !SqlServerDropExport.SameObservation(state.TargetDrop,observed.Target.Physical))continue;
            var reviewed=SqlServerDateDefaultCandidate.Prepare(report,new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[p.Constraint.Id],false,false,report.SourceEndpoint,report.TargetEndpoint),observed);
            if(reviewed is null)continue;
            var promoted=report with{Differences=report.Differences.Select(d=>d.Id==p.Constraint.Id?d with{ExportSupported=true,UnsupportedReason=null,SourceDefinition=SqlServerDateDefaultApply.Artifact(reviewed),
                Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=SqlServerDateDefaultApply.Granularity}:d).ToImmutableArray()};
            SqlServerScopedLegacyReview.CarryPromotion(report,promoted);
            SqlServerDateDefaultApply.Remember(promoted,reviewed);
            SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
            state=state with{Report=promoted};
        }
        return state;
    }
    private static async Task<State> ObserveAbsDefault(State state,string a,string b,CancellationToken token)
    {
        var report=state.Report;
        var candidates=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Constraint&&d.Action==ChangeAction.Add&&!d.ExportSupported)
            .Select(d=>SqlServerExistingDefaultReview.AnalyzeAbsDefault(report.Source,report.Target,d.Key)).OfType<AbsDefaultProposal>().ToArray();
        foreach(var p in candidates)
        {
            report=state.Report;
            var observed=await CaptureAbsDefault(a,b,p,token);
            if(observed is null||!SqlServerDropExport.SameObservation(state.SourceDrop,observed.Source.Physical)||
                !SqlServerDropExport.SameObservation(state.TargetDrop,observed.Target.Physical))continue;
            var reviewed=SqlServerAbsDefaultCandidate.Prepare(report,new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[p.Constraint.Id],false,false,report.SourceEndpoint,report.TargetEndpoint),observed);
            if(reviewed is null)continue;
            var promoted=report with{Differences=report.Differences.Select(d=>d.Id==p.Constraint.Id?d with{ExportSupported=true,UnsupportedReason=null,SourceDefinition=SqlServerAbsDefaultApply.Artifact(reviewed),
                Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=SqlServerAbsDefaultApply.Granularity}:d).ToImmutableArray()};
            SqlServerScopedLegacyReview.CarryPromotion(report,promoted);
            SqlServerAbsDefaultApply.Remember(promoted,reviewed);
            SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
            state=state with{Report=promoted};
        }
        return state;
    }
    private static async Task<State> ObserveModuloCheck(State state,string a,string b,CancellationToken token)
    {
        var report=state.Report;
        var candidates=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Constraint&&d.Action==ChangeAction.Add&&!d.ExportSupported)
            .Select(d=>SqlServerExistingDefaultReview.AnalyzeModuloCheck(report.Source,report.Target,d.Key)).OfType<ModuloCheckProposal>().ToArray();
        foreach(var p in candidates)
        {
            report=state.Report;
            var observed=await CaptureModuloCheck(a,b,p,token);
            if(observed is null||!SqlServerDropExport.SameObservation(state.SourceDrop,observed.Source.Physical)||
                !SqlServerDropExport.SameObservation(state.TargetDrop,observed.Target.Physical))continue;
            var reviewed=SqlServerModuloCheckCandidate.Prepare(report,new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[p.Constraint.Id],false,false,report.SourceEndpoint,report.TargetEndpoint),observed);
            if(reviewed is null)continue;
            var promoted=report with{Differences=report.Differences.Select(d=>d.Id==p.Constraint.Id?d with{ExportSupported=true,UnsupportedReason=null,SourceDefinition=SqlServerModuloCheckApply.Artifact(reviewed),
                Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=SqlServerModuloCheckApply.Granularity}:d).ToImmutableArray()};
            SqlServerScopedLegacyReview.CarryPromotion(report,promoted);
            SqlServerModuloCheckApply.Remember(promoted,reviewed);
            SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
            state=state with{Report=promoted};
        }
        return state;
    }
    private static async Task<SqlServerAddRequiredDefaultEvidence.Review?> CaptureRequiredDefaultReview(string a,string b,SqlServerAddRequiredDefaultProposal proposal,DropObservation? sourceExpected,DropObservation? targetExpected,CancellationToken token)
    {
        if(sourceExpected is null||targetExpected is null)return null;
        async Task<SqlServerAddNullableDefaultEvidence.Bound?> Capture(string connection,DropObservation expected,bool present)
        {
            try
            {
                await using var db=new SqlConnection(connection);await db.OpenAsync(token);
                await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
                var bound=await SqlServerAddNullableDefaultEvidence.Read(db,tx,proposal.Table,proposal.Seed,proposal.Column,proposal.Constraint,present,token);
                await tx.CommitAsync(token);return bound is not null&&SqlServerDropExport.SameObservation(expected,bound.Physical)?bound:null;
            }
            catch(SqlException){return null;}
            catch(PlanBlockedException){return null;}
            catch(InvalidOperationException){return null;}
        }
        var source=await Capture(a,sourceExpected,true);var target=await Capture(b,targetExpected,false);
        var review=SqlServerAddRequiredDefaultEvidence.Bind(source,target,proposal.Column,proposal.Constraint);
        return review is not null&&review.Proposal.ValueType==proposal.ValueType&&review.Proposal.Literal==proposal.Literal&&review.Proposal.Sql==proposal.Sql?review:null;
    }
    internal static State PromoteRequiredDefault(State state,SqlServerAddRequiredDefaultEvidence.Review review)
    {
        var old=state.Report;var p=review.Proposal;
        if(old.SourceFingerprint!=review.Source.Catalog.Fingerprint||old.TargetFingerprint!=review.Target.Catalog.Fingerprint||
            old.Differences.SingleOrDefault(x=>x.Id==p.Column.Id) is not {Action:ChangeAction.Add,ExportSupported:false}||
            old.Differences.SingleOrDefault(x=>x.Id==p.Constraint.Id) is not {Action:ChangeAction.Add,ExportSupported:false})return state;
        var request=new SelectionRequest(old.SourceFingerprint,old.TargetFingerprint,[p.Column.Id],SourceEndpoint:old.SourceEndpoint,TargetEndpoint:old.TargetEndpoint);
        var artifact=SqlServerAddRequiredDefaultDraft.SyntheticReview(review,old,request);if(artifact is null)return state;
        var promoted=old with{Differences=old.Differences.Select(d=>d.Id==p.Column.Id?d with{ExportSupported=true,SourceDefinition=artifact.Script,UnsupportedReason=null,
            Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=SqlServerAddRequiredDefaultApply.GranularityFor(p.ValueType),
            Components=[new NativeComponent("Column",p.Column.DisplayName,"Add",false,0),new NativeComponent("Constraint",p.Constraint.DisplayName,"Add",false,1)]}:d).ToImmutableArray()};
        SqlServerScopedLegacyReview.CarryPromotion(old,promoted);
        SqlServerAddRequiredDefaultApply.Remember(promoted,review);SqlServerNullabilityApply.Remember(promoted,state.SourceDrop,state.TargetDrop);
        return state with{Report=promoted,RequiredDefaultReview=review};
    }
    private static async Task<SqlServerWideningStatisticsReview.Review?> CaptureWideningReview(string a,string b,ObjectKey table,DropObservation? sourceExpected,DropObservation? targetExpected,CancellationToken token)
    {
        if(sourceExpected is null||targetExpected is null)return null;
        async Task<SqlServerWideningStatisticsReview.Bound?> Capture(string connection,DropObservation expected)
        {
            try
            {
                await using var db=new SqlConnection(connection);await db.OpenAsync(token);
                await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
                var bound=await SqlServerWideningStatisticsReview.Capture(db,tx,table,Kind,token,expected);
                await tx.CommitAsync(token);return bound;
            }
            catch(SqlException){return null;}
            catch(InvalidOperationException){return null;}
        }
        var source=await Capture(a,sourceExpected);var target=await Capture(b,targetExpected);
        return SqlServerWideningStatisticsReview.Make(source,target);
    }
    private static async Task<bool> Revalidate(State state,string a,string b,CancellationToken token,bool requirePhysical)
    {
        var ac=await CaptureCatalog(a,token);var bc=await CaptureCatalog(b,token);
        Planning.VerifyUnchanged(state.Report,ac.Snapshot,bc.Snapshot);
        var needsPhysical=state.DropSql.Count!=0||state.ModuleSql.Values.Any(x=>x.RequiresPhysicalObservation)||
            state.Report.Differences.Any(x=>x.UnsupportedReason?.StartsWith(SqlServerExistingDefaultReview.Blocked,StringComparison.Ordinal)==true||x.SelectionGranularity==SqlServerSchemaTableApply.PreviewLabel);
        var stable=!needsPhysical||(SqlServerDropExport.SameObservation(state.SourceDrop,ac.Drop)&&SqlServerDropExport.SameObservation(state.TargetDrop,bc.Drop));
        if(requirePhysical&&!stable)throw new PlanBlockedException("stale_drop_identity","Physical identities or object metadata changed during guarded manual review");
        return stable;
    }
    public static bool IsReorderPreview(ExportPlan plan) =>
        plan.Engine==Engine.SqlServer && plan.Changes.Any(c=>c.SelectionGranularity==SqlServerReorderDraft.PreviewLabel);

    private static async Task<(ExportPlan Plan, SqlServerReorderDraft.Review Review)> ObserveReorderReview(State state, SelectionRequest selection,
        string sourceConnection, string targetConnection, CancellationToken token, Endpoint? restoredBackup=null)
    {
        var included=Planning.CloseSelection(state.Report,selection);
        if(included is not [var id] || selection.ObjectIds.Length!=1 || selection.AllowDestructive || selection.IncludeDependencies ||
            !state.Report.Differences.Any(c=>c.Id==id&&c.SelectionGranularity==SqlServerReorderDraft.PreviewLabel))
            throw new PlanBlockedException("reorder_scope","Select one ordinary table reorder only, without dependencies or destructive options.");
        var table=state.Report.Differences.Single(c=>c.Id==id).Key;
        var mapping=SqlServerReorderDraft.Candidate(state.Report.Source,state.Report.Target,state.SourceDrop,state.TargetDrop,table)
            ??throw new PlanBlockedException("reorder_scope","Ordinary reorder catalog evidence unavailable.");
        var source=await CaptureCatalog(sourceConnection,token);
        if(source.Snapshot.Fingerprint!=state.Report.SourceFingerprint || !SqlServerDropExport.SameObservation(source.Drop,state.SourceDrop))
            throw new PlanBlockedException("reorder_stale","Source catalog or observed identity changed.");
        await using var db=new SqlConnection(targetConnection);
        await db.OpenAsync(token);
        await using var tran=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,token);
        var target=await ObserveCatalogInTransaction(db,tran,token);
        if(target.Snapshot.Fingerprint!=state.Report.TargetFingerprint || !SqlServerDropExport.SameObservation(target.Drop,state.TargetDrop))
            throw new PlanBlockedException("reorder_stale","Target catalog or observed identity changed.");
        var rows=await ReadReorderRows(db,tran,table,mapping,token);
        var after=await ObserveCatalogInTransaction(db,tran,token);
        if(after.Snapshot.Fingerprint!=target.Snapshot.Fingerprint || !SqlServerDropExport.SameObservation(target.Drop,after.Drop))
            throw new PlanBlockedException("reorder_stale","Target catalog or observed identity changed during read.");
        // Retain the validated logical endpoints in the export plan; bind the
        // internal row review to independently observed physical identities.
        var a=source.Drop.Identity!;var b=target.Drop.Identity!;
        var physical=selection with { SourceEndpoint=new EndpointIdentity(a.Server,a.Database), TargetEndpoint=new EndpointIdentity(b.Server,b.Database) };
        var review=SqlServerReorderDraft.Plan(source.Snapshot,target.Snapshot,source.Drop,target.Drop,physical,
            new(table,b,target.Drop.Objects[id].ObjectId,target.Snapshot.Fingerprint,rows.Length,rows,null))
            ??throw new PlanBlockedException("reorder_read_scope","Ordinary reorder read could not be bound to exact catalog observations.");
        if(restoredBackup is not null)
        {
            await using var recoveryDb=new SqlConnection(ConnectionString(restoredBackup));
            await recoveryDb.OpenAsync(token);
            await using var recoveryTran=(SqlTransaction)await recoveryDb.BeginTransactionAsync(IsolationLevel.Serializable,token);
            var recovered=await ObserveCatalogInTransaction(recoveryDb,recoveryTran,token);
            if(!SqlServerReorderDraft.RecoveryScope(target.Snapshot,source.Drop,target.Drop,recovered.Snapshot,recovered.Drop,table))
                throw new PlanBlockedException("reorder_recovery_scope","Recovery copy is not distinct or the selected table metadata does not match.");
            var recoveryRows=await ReadReorderRows(recoveryDb,recoveryTran,table,mapping,token);
            var recoveryAfter=await ObserveCatalogInTransaction(recoveryDb,recoveryTran,token);
            if(recoveryAfter.Snapshot.Fingerprint!=recovered.Snapshot.Fingerprint||!SqlServerDropExport.SameObservation(recoveryAfter.Drop,recovered.Drop))
                throw new PlanBlockedException("reorder_recovery_stale","Recovery copy observation changed during read.");
            await recoveryTran.CommitAsync(token);
            review=SqlServerReorderDraft.BindRecovery(review,target.Snapshot,source.Drop,target.Drop,recovered.Snapshot,recovered.Drop,recoveryRows)
                ??throw new PlanBlockedException("reorder_recovery_rows","Recovery copy rows do not match the reviewed target table.");
        }
        var targetAfter=await ObserveCatalogInTransaction(db,tran,token);
        if(targetAfter.Snapshot.Fingerprint!=target.Snapshot.Fingerprint||!SqlServerDropExport.SameObservation(targetAfter.Drop,target.Drop))
            throw new PlanBlockedException("reorder_stale","Target catalog or observed identity changed during read.");
        await tran.CommitAsync(token);
        var sourceAfter=await CaptureCatalog(sourceConnection,token);
        if(sourceAfter.Snapshot.Fingerprint!=source.Snapshot.Fingerprint || !SqlServerDropExport.SameObservation(source.Drop,sourceAfter.Drop))
            throw new PlanBlockedException("reorder_stale","Source catalog or observed identity changed during read.");
        return (SqlServerReorderDraft.PreviewPlan(state.Report,selection,review),review);
    }

    internal static async Task<ImmutableArray<SqlServerReorderDraft.Row>> ReadReorderRows(SqlConnection db,SqlTransaction tran,
        ObjectKey table,(SqlServerReorderDraft.Mapping First,SqlServerReorderDraft.Mapping Second) mapping,CancellationToken token)
    {
        var rows=ImmutableArray.CreateBuilder<SqlServerReorderDraft.Row>();
        await using var read=new SqlCommand("SELECT TOP (10001) "+Q(mapping.Second.Name)+", "+Q(mapping.First.Name)+" FROM "+Qualified(table)+";",db,tran);
        read.CommandTimeout=15;
        await using var reader=await read.ExecuteReaderAsync(token);
        while(await reader.ReadAsync(token))
        {
            if(rows.Count>=10000||reader.IsDBNull(0)||reader.IsDBNull(1))
                throw new PlanBlockedException("reorder_read_bound","Preview requires at most 10 000 complete int pairs.");
            rows.Add(new(reader.GetInt32(0),reader.GetInt32(1)));
        }
        return rows.ToImmutable();
    }

    // Separate preparation review derives a typed candidate only; writer
    // admission is independently checked in the protected transaction.
    internal async Task<SqlServerReorderPreparation?> PrepareReorderTrialAsync(Endpoint source,Endpoint target,
        Endpoint restoredBackup,SelectionRequest selection,ExportPlan approved,CancellationToken token)
    {
        if(!IsReorderPreview(approved))return null;
        var state=await BuildState(source,target,token);
        var fresh=await ObserveReorderReview(state,selection,ConnectionString(source),ConnectionString(target),token,restoredBackup);
        return SqlServerReorderPreparation.Bind(approved,fresh.Plan,fresh.Review);
    }

    internal async Task<(ExportPlan Plan,SqlServerReorderPreparation? Trial)> ReviewReorderTrialAsync(Endpoint source,Endpoint target,
        Endpoint restoredBackup,SelectionRequest selection,CancellationToken token)
    {
        var state=await BuildState(source,target,token);
        var fresh=await ObserveReorderReview(state,selection,ConnectionString(source),ConnectionString(target),token,restoredBackup);
        return (fresh.Plan,SqlServerReorderPreparation.Bind(fresh.Plan,fresh.Plan,fresh.Review));
    }

    // Explicit read-only preview for a selected reorder, no generic fallthrough.
    public async Task<ExportPlan> ExportReorderRecoveryAsync(Endpoint source,Endpoint target,Endpoint restoredBackup,SelectionRequest selection,CancellationToken token)
    {
        var state=await BuildState(source,target,token);
        return (await ObserveReorderReview(state,selection,ConnectionString(source),ConnectionString(target),token,restoredBackup)).Plan;
    }

    public async Task<ComparisonReport> CompareAsync(Endpoint source,Endpoint target,CancellationToken cancellationToken) =>
        (await BuildState(source,target,cancellationToken)).Report;
    public async Task<ExportPlan> ExportAsync(Endpoint source,Endpoint target,SelectionRequest selection,CancellationToken cancellationToken)
    {
        var state=await BuildState(source,target,cancellationToken);
        if(selection.HistoricalDefaultIntent is not null&&SqlServerMixedMaxSuffixReview.Owns(state.Report,selection.ObjectIds))
            throw new PlanBlockedException("mixed_max_selection","Alternate historical intent cannot split the mixed MAX suffix.");
        if(selection.HistoricalDefaultIntent is not null)
        {
            var reviewed=SqlServerNullableWithValuesReview.Plan(state.Report,selection,state.SourceDrop,state.TargetDrop);
            var sourceCs=ConnectionString(source);var targetCs=ConnectionString(target);
            if(!await Revalidate(state,sourceCs,targetCs,cancellationToken,true))
                throw new PlanBlockedException("nullable_with_values_stale","Exact comparison or physical evidence changed; recompare.");
            return await SqlServerNullableWithValuesReview.Qualify(reviewed,sourceCs,targetCs,cancellationToken);
        }
        if(state.Report.Differences.Any(d=>selection.ObjectIds.Contains(d.Id)&&d.SelectionGranularity==SqlServerReorderDraft.PreviewLabel))
            return (await ObserveReorderReview(state,selection,ConnectionString(source),ConnectionString(target),cancellationToken)).Plan;
        var plan=PlanCatalog(state,selection);
        var a=ConnectionString(source);var b=ConnectionString(target);
        await RevalidateCompositionManualReview(state,plan,a,b,cancellationToken);
        var stable=await Revalidate(state,a,b,cancellationToken,plan.Included.Any(id=>state.DropSql.ContainsKey(id)||state.ModuleSql.TryGetValue(id,out var m)&&m.RequiresPhysicalObservation||state.Report.Differences.Any(d=>d.Id==id&&d.SelectionGranularity==SqlServerSchemaTableApply.PreviewLabel)));
        if(plan.Included.Select(id=>SqlServerExistingDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } candidate)
            await RevalidateExistingDefault(candidate,a,b,cancellationToken);
        if(plan.Included.Select(id=>SqlServerAddNullableDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } add)
        {
            var fresh=await CaptureAddDefaultReview(a,b,add.Proposal,state.SourceDrop,state.TargetDrop,cancellationToken);
            if(fresh?.Digest!=add.Digest)throw new PlanBlockedException("stale_add_default_review","ADD DEFAULT catalog or physical evidence changed; compare again");
        }
        if(plan.Included.Select(id=>SqlServerRemoveDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } removal)
        {
            var observed=await CaptureRemoveDefault(a,b,removal.Proposal,cancellationToken);
            if(observed is null||observed.Digest!=removal.Evidence.Digest)
                throw new PlanBlockedException("stale_remove_default_review","Catalog or physical observation changed; compare again.");
        }
        if(plan.Included.Select(id=>SqlServerDateDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } dateDefault)
        {
            var observed=await CaptureDateDefault(a,b,dateDefault.Proposal,cancellationToken);
            if(observed is null||observed.Digest!=dateDefault.Evidence.Digest)
                throw new PlanBlockedException("stale_date_default_review","Catalog or physical observation changed; compare again.");
        }
        if(plan.Included.Select(id=>SqlServerAbsDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } absDefault)
        {
            var observed=await CaptureAbsDefault(a,b,absDefault.Proposal,cancellationToken);
            if(observed is null||observed.Digest!=absDefault.Evidence.Digest)
                throw new PlanBlockedException("stale_abs_default_review","Catalog or physical observation changed; compare again.");
        }
        if(plan.Included.Select(id=>SqlServerModuloCheckApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } moduloCheck)
        {
            var observed=await CaptureModuloCheck(a,b,moduloCheck.Proposal,cancellationToken);
            if(observed is null||observed.Digest!=moduloCheck.Evidence.Digest)
                throw new PlanBlockedException("stale_modulo_check_review","Catalog or physical observation changed; compare again.");
        }
        if(plan.Included.Select(id=>SqlServerAddRequiredDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } required)
        {
            var fresh=await CaptureRequiredDefaultReview(a,b,required.Proposal,state.SourceDrop,state.TargetDrop,cancellationToken);
            if(fresh?.Digest!=required.Digest)throw new PlanBlockedException("stale_required_default_review","Required DEFAULT catalog or physical evidence changed; compare again");
        }
        // An eligible widening must be bound to the exact fresh preview plan,
        // not just an earlier comparison. Unavailable or changed observations
        // leave this manual export unchanged and incapable of automatic apply.
        var widening=plan.Included.Length==1?SqlServerWideningStatisticsReview.ForSelection(state.Report,plan.Included[0]):null;
        if(stable&&widening is not null&&plan.Changes.Length==1&&plan.Included.Length==1&&
            plan.Changes[0].Action==ChangeAction.Change&&plan.Changes[0].Key.Kind==ObjectKind.Column&&
            plan.Changes[0].Key.Schema==widening.Source.Table.Schema&&plan.Changes[0].Key.Parent==widening.Source.Table.Name&&
            SqlServerWideningExport.Build(state.Report.Source,state.Report.Target).ContainsKey(plan.Included[0]))
        {
            var fresh=await CaptureWideningReview(a,b,widening.Source.Table,state.SourceDrop,state.TargetDrop,cancellationToken);
            if(SqlServerWideningStatisticsReview.SameReview(widening,fresh))SqlServerWideningStatisticsReview.RememberPlan(plan,fresh);
        }
        var clustered=SqlServerClusteredPrimaryKeyApply.For(state.Report);
        if(stable&&clustered is not null&&plan.Included.Length==1&&plan.Included[0]==clustered.Candidate.Constraint.Id)
        {
            var fresh=await SqlServerClusteredPrimaryKeyApply.Capture(a,b,state.Report,state.SourceDrop,state.TargetDrop,cancellationToken);
            if(SqlServerClusteredPrimaryKeyApply.SameReview(clustered,fresh))SqlServerClusteredPrimaryKeyApply.RememberPlan(plan,clustered);
        }
        var checkedTable=SqlServerNamedCheckTableApply.For(state.Report);
        if(stable&&checkedTable is not null&&plan.Included.Length==1&&plan.Included[0]==checkedTable.Candidate.Table.Id)
        {
            var fresh=await SqlServerNamedCheckTableApply.Capture(a,b,state.Report,state.SourceDrop,state.TargetDrop,cancellationToken);
            if(SqlServerNamedCheckTableApply.SameReview(checkedTable,fresh))SqlServerNamedCheckTableApply.RememberPlan(plan,checkedTable);
        }
        if(stable&&SqlServerMixedMaxSuffixReview.IsScope(plan))
            return await SqlServerMixedMaxSuffixReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerMixedAdditionalSuffixReview.IsScope(plan))
            return await SqlServerMixedAdditionalSuffixReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerMultiDefaultAppendReview.IsScope(plan))
            return await SqlServerMultiDefaultAppendReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerAdditionalDefaultReview.IsScope(plan))
            return await SqlServerAdditionalDefaultReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerTypedDefaultReview.IsScope(plan))
            return await SqlServerTypedDefaultReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerIntegerDefaultReview.IsScope(plan))
            return await SqlServerIntegerDefaultReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerRequiredEmptyAppendReview.IsScope(plan))
            return await SqlServerRequiredEmptyAppendReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerAdditionalRequiredEmptyAppendReview.IsScope(plan))
            return await SqlServerAdditionalRequiredEmptyAppendReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerAdditionalAppendReview.IsScope(plan))
            return await SqlServerAdditionalAppendReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerAppendNullableReview.IsScope(plan))
            return await SqlServerAppendNullableReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerNativeNullabilityReview.IsScope(plan))
            return await SqlServerNativeNullabilityReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerNativeWideningReview.IsScope(plan))
            return await SqlServerNativeWideningReview.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerVariableTableCreate.For(plan) is not null)
            return await SqlServerVariableTableCreate.Qualify(plan,a,b,cancellationToken);
        if(stable&&SqlServerCompoundTableCreate.For(plan) is not null)
            return await SqlServerCompoundTableCreate.Qualify(plan,a,b,cancellationToken);
        return plan;
    }
    internal static ExportPlan PlanCatalog(State state,SelectionRequest selection)
    {
        if(SqlServerMixedMaxSuffixReview.Owns(state.Report,selection.ObjectIds))
        {
            if(selection.HistoricalDefaultIntent is not null)throw new PlanBlockedException("mixed_max_selection","Alternate historical intent cannot split the mixed MAX suffix.");
            return SqlServerMixedMaxSuffixReview.Plan(state.Report,selection,Planning.CloseSelection(state.Report,selection),state.SourceDrop,state.TargetDrop);
        }
        if(SqlServerMixedAdditionalSuffixReview.Owns(state.Report,selection.ObjectIds))
        {
            if(selection.HistoricalDefaultIntent is not null)throw new PlanBlockedException("mixed_extra_selection","Alternate historical intent cannot split the mixed native suffix.");
            return SqlServerMixedAdditionalSuffixReview.Plan(state.Report,selection,Planning.CloseSelection(state.Report,selection),state.SourceDrop,state.TargetDrop);
        }
        if(selection.HistoricalDefaultIntent is not null)
            return SqlServerNullableWithValuesReview.Plan(state.Report,selection,state.SourceDrop,state.TargetDrop);
        var selected=Planning.CloseSelection(state.Report,selection);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerMultiDefaultAppendReview.DraftLabel))
            return SqlServerMultiDefaultAppendReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerAdditionalDefaultReview.DraftLabel))
            return SqlServerAdditionalDefaultReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerTypedDefaultReview.DraftLabel))
            return SqlServerTypedDefaultReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerIntegerDefaultReview.DraftLabel))
            return SqlServerIntegerDefaultReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerRequiredEmptyAppendReview.DraftLabel))
            return SqlServerRequiredEmptyAppendReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerAdditionalRequiredEmptyAppendReview.DraftLabel))
            return SqlServerAdditionalRequiredEmptyAppendReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerAdditionalAppendReview.DraftLabel))
            return SqlServerAdditionalAppendReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerAppendNullableColumns.DraftLabel))
            return SqlServerAppendNullableReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerAdditionalDirectNullReview.DraftLabel))
            return SqlServerAdditionalDirectNullReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerNativeNullabilityReview.DraftLabel))
            return SqlServerNativeNullabilityReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerNativeWideningReview.DraftLabel))
            return SqlServerNativeWideningReview.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerVariableTableCreate.DraftLabel))
            return SqlServerVariableTableCreate.Plan(state.Report,selection,selected,state.SourceDrop,state.TargetDrop);
        if(PlanCompositionManualReview(state,selection,selected) is { } composition)return composition;
        if(state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerReorderDraft.PreviewLabel))
            throw new PlanBlockedException("reorder_read_scope","Reorder requires explicit bounded destination read for non-executable preview.");
        var groupDrafts=state.Report.Differences.Where(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SqlServerSchemaTableApply.PreviewLabel).ToArray();
        if(groupDrafts.Length!=0)
        {
            if(groupDrafts.Length!=1)throw new PlanBlockedException("schema_table_review_scope","Review exactly one schema/table group");
            var table=state.Report.Source.Objects.Single(o=>o.Id==groupDrafts[0].Id);
            var draft=SqlServerSchemaTableApply.CatalogDraft(state.Report.Source,state.Report.Target,table,state.SourceDrop,state.TargetDrop)
                ??throw new PlanBlockedException("schema_table_review_scope","Schema/table draft evidence changed");
            var stopped=SqlServerSchemaTableApply.Preview(draft,state.Report,selection,selected);
            SqlServerSchemaTableTransaction.RememberStoppedPlan(stopped,state.Report,state.SourceDrop,state.TargetDrop);
            return stopped;
        }
        if(selected.Select(id=>SqlServerExistingDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } replacement)
            return SqlServerExistingDefaultApply.Plan(state.Report,selection,selected,replacement);
        if(selected.Select(id=>SqlServerAddNullableDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } add)
            return SqlServerAddNullableDefaultApply.Plan(state.Report,selection,selected,add);
        if(selected.Select(id=>SqlServerRemoveDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } removal)
            return SqlServerRemoveDefaultApply.Plan(state.Report,selection,selected,removal);
        if(selected.Select(id=>SqlServerDateDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } dateDefault)
            return SqlServerDateDefaultApply.Plan(state.Report,selection,selected,dateDefault);
        if(selected.Select(id=>SqlServerAbsDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } absDefault)
            return SqlServerAbsDefaultApply.Plan(state.Report,selection,selected,absDefault);
        if(selected.Select(id=>SqlServerModuloCheckApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } moduloCheck)
            return SqlServerModuloCheckApply.Plan(state.Report,selection,selected,moduloCheck);
        if(selected.Select(id=>SqlServerAddRequiredDefaultApply.For(state.Report,id)).FirstOrDefault(x=>x is not null) is { } required)
            return SqlServerAddRequiredDefaultApply.Plan(state.Report,selection,selected,required);
        string script;
        string[] warnings;
        if(selected.Any(id=>state.ModuleSql.TryGetValue(id,out var m)&&m.RequiresPhysicalObservation))
        {
            if(selected.Length!=1)throw new PlanBlockedException("mixed_guarded_relaxation","Review each guarded nullability change separately");
            script=SqlServerModuleExport.Script(state.Report.TargetEndpoint!.Database,selected,state.ModuleSql);
            warnings=state.ModuleSql[selected[0]].AutoNullabilityTighten
                ?["Reviewed single-column SQL Server 2022 int/bigint NULL to NOT NULL tightening only. Automatic execution requires a distinct legitimate writer, reviewed physical identity, backup and maintenance approval.","Native SQL Server tightening requires existing effective UPDATE permission on the selected table, in addition to the legitimate SELECT and ALTER rights. Bluegate never grants permissions. Existing NULL values reject the operation under the exclusive table lock; native ALTER validates the column again. No values are filled or converted by Bluegate. Future NULL writes will fail; external callers remain the operator’s responsibility.","Exclusive table locks, complete metadata, no enabled DDL triggers, physical object/dependency revalidation and selected/unselected catalog postconditions are required before commit."]
                :state.ModuleSql[selected[0]].AutoNullabilityTable is not null
                ?["Reviewed single-column SQL Server 2022 int/bigint NOT NULL to NULL relaxation only. Automatic execution requires a distinct legitimate writer, reviewed physical identity, backup and maintenance approval.","The exact existing type and rows are preserved; NULL becomes permitted for future writes. No permission grants, type conversion or nullability tightening. External callers remain the operator's responsibility.","Exclusive table locks, complete metadata, no enabled DDL triggers, physical object/dependency revalidation and selected/unselected catalog postconditions are required before commit."]
                :["Manual single-column NOT NULL to NULL relaxation only. Verify current backup, exclusive maintenance window and exact physical destination; no automatic execution.",
                "Only native integers on a verified independent ordinary heap. No type conversion, data rewrite or tightening; external application callers remain operator responsibility.",
                "Script rechecks physical target/object identity, complete server/catalog metadata, DDL triggers and dependencies, and verifies the intended nullability before commit. Guards do not replace exclusive maintenance."];
        }
        else if(selected.Any(id=>state.DropSql.ContainsKey(id)))
        {
            if(selected.Any(id=>!state.DropSql.ContainsKey(id))||state.TargetDrop is null)
                throw new PlanBlockedException("mixed_destructive_export","Destructive manual drops must be reviewed separately");
            script=SqlServerDropExport.Script(state.TargetDrop,selected,state.DropSql);
            warnings=["DESTRUCTIVE manual export only. Confirm current backup, maintenance window and exact physical destination; never execute against the source.",
                "Only independent target-only schema/sequence/view objects. A sequence's allocator state is lost on DROP. External application callers remain the operator's responsibility.",
                "Script rechecks physical identity, object identity/date, visible dependency and DDL trigger metadata before DROP. SQL transaction does not certify all application semantics."];
        }
        else if(selected.Any(id=>state.ModuleSql.ContainsKey(id)))
        {
            if(selected.Any(id=>!state.ModuleSql.ContainsKey(id)))throw new PlanBlockedException("mixed_catalog_export","Export module/index changes separately from structural changes; recompare before selecting further changes");
            var dbName=state.Report.TargetEndpoint!.Database;
            script=SqlServerModuleExport.Script(dbName,selected,state.ModuleSql);
            var arithmeticCheck=selected.Any(id=>state.Report.Source.Objects.Any(o=>o.Id==id&&SqlServerConstraintExport.IsArithmeticCheck(o)));
            if(arithmeticCheck&&selected.Length!=1)throw new PlanBlockedException("arithmetic_check_selection","Review one named arithmetic CHECK separately.");
            var nullableVarchar=selected.Length==1&&SqlServerWideningStatisticsReview.ForSelection(state.Report,selected[0]) is { } vwReview&&
                state.Report.Source.Objects.SingleOrDefault(o=>o.Id==selected[0]) is { } vwSource&&state.Report.Target.Objects.SingleOrDefault(o=>o.Id==selected[0]) is { } vwTarget&&
                SqlServerFiniteWideningApply.Classify(state.Report.Source,state.Report.Target,vwSource,vwTarget,vwReview.Source.Table) is SqlServerFiniteWideningApply.Scope.NullableVarchar or SqlServerFiniteWideningApply.Scope.NullableVarcharGeneral;
            warnings=arithmeticCheck
                ?["One named trusted SQL Server 2022 CHECK over a single independent nullable int column, one bounded +, -, *, or positive-modulo operand and one bounded integer comparison. WITH CHECK validates existing rows; no data is changed.","Native arithmetic overflow or a false comparison can reject existing or future values; NULL follows SQL Server CHECK semantics. Review exact SQL, backup and exclusive maintenance. Existing writer needs legitimate ALTER, complete metadata, locks and postconditions; no grants."]
                :nullableVarchar
                ?["Reviewed SQL Server 2022 nullable finite varchar widening only: preserves type, collation, NULLability and exact existing bytes. Independent heap, observed empty statistics and fresh physical evidence required.","Maximum 10000 rows and 8 MiB of existing native bytes for exact before/after verification; larger witnesses are rejected, not truncated. Review backup, exclusive maintenance, distinct authorized writer and potential locking; no grants, conversion or replacement."]
                :selected.Length==1&&SqlServerClusteredPrimaryKeyApply.For(state.Report) is { } compositeCluster&&compositeCluster.Candidate.SecondColumn is not null&&selected[0]==compositeCluster.Candidate.Constraint.Id
                ?[$"A named SQL Server 2022 two-column int NOT NULL {(compositeCluster.Candidate.Kind==SqlServerClusteredPrimaryKeyApply.ConstraintKind.PrimaryKey?"PRIMARY KEY":"UNIQUE")} CLUSTERED ({(compositeCluster.Candidate.Descending?"DESC":"ASC")}, {(compositeCluster.Candidate.SecondDescending?"DESC":"ASC")}) converts the reviewed independent heap physical layout. This is a storage reorganisation, not a metadata-only change; allow time, log and disk space in the exclusive maintenance window.","Existing complete tuples must survive unchanged. Review backup, maintenance, native authorization, key order and directions, identity, dependencies and fresh exact catalog/row postconditions; no grants or ownership changes."]
                :selected.Length==1&&SqlServerClusteredPrimaryKeyApply.For(state.Report) is { } clusteredDesc&&clusteredDesc.Candidate.Descending&&selected[0]==clusteredDesc.Candidate.Constraint.Id
                ?[$"A single named SQL Server 2022 {(clusteredDesc.Candidate.Kind==SqlServerClusteredPrimaryKeyApply.ConstraintKind.PrimaryKey ? "PRIMARY KEY" : "UNIQUE")} CLUSTERED DESC on the reviewed existing independent int NOT NULL heap converts physical layout. This is a storage reorganisation, not a metadata-only change; allow time, log and disk space in the exclusive maintenance window.",
                    "Existing values must survive the rewrite unchanged. Review the exact key direction, backup, maintenance, native authorization, identity and dependency evidence; no grants or ownership changes. Application additionally requires the fresh native review and complete selected/unselected catalog and row postconditions."]
                :selected.Any(id=>state.Report.Differences.Any(d=>d.Id==id&&d.SelectionGranularity?.StartsWith("Catalog-verified extended table creation",StringComparison.Ordinal)==true))
                ?["Manual extended table creation is atomic: all shown columns and proven named literal DEFAULT/CHECK/PK/UNIQUE constraints and identity seed/increment configuration are created together. No data or live identity allocator state is copied.","Recheck SQL, backup and exclusive maintenance window. Script checks target DB context, schema ownership/permissions, metadata visibility and absence of enabled DDL triggers. Never automatically applied. No grants copied."]
                :selected.All(id=>state.ModuleSql[id].AutoViewTable is not null)
                ?["Only source-only direct projection views over identical ordinary tables; CREATE (never ALTER), reviewed destination, table locks and postcondition required before commit.","DDL can expose data to principals; review permissions, backup and maintenance window. No grants copied."]
                :selected.All(id=>state.ModuleSql[id].AutoConstraintTable is not null)
                    ?["Only reviewed independent named DEFAULT literal, trusted CHECK, exact nonclustered key or trusted NO ACTION FK creation on ordinary existing tables. Existing rows are not backfilled; key/FK/CHECK validate current rows. Nonclustered key includes its backing index; FK referenced table is locked.", "Destination table locks, complete metadata, writer identity, trigger checks and exact selected/unselected catalogue postconditions required; review backup and locking."]
                    :selected.All(id=>state.ModuleSql[id].AutoEmptySchema)
                        ?(selected.Any(id=>state.ModuleSql[id].Sql.EndsWith(" AUTHORIZATION [dbo];",StringComparison.Ordinal))
                            ?["Only source-only independently empty schemas with a matching observed SQL user owner; the existing destination writer must already be that effective database user. CREATE SCHEMA never replaces a namespace; no grants, users or objects copied.", "SQL Server 2022 dbo-owned candidate requires the existing authenticated database owner SQL login, neither sysadmin nor CONTROL SERVER, and effective dbo with CREATE SCHEMA; no application role switch, impersonation or permission changes. Automatic dbo-owned creation applies to exactly one independently empty schema; a grouped selection remains manual export only.", "Reviewed writer, identity, complete metadata, namespace locking, no DDL triggers and exact selected/unselected catalogue postconditions are required. Review backup and maintenance window."]
                            :["Only source-only independently empty schemas with a matching observed SQL user owner; the existing destination writer must already be that effective database user. CREATE SCHEMA never replaces a namespace; no grants, users or objects copied.", "Reviewed writer, identity, complete metadata, namespace locking, no DDL triggers and exact selected/unselected catalogue postconditions are required. Review backup and maintenance window."])
                    :selected.Length==1&&state.ModuleSql[selected[0]].AutoUniqueIndexComposite
                        ?["Only one standalone source-only ordinary unfiltered UNIQUE nonclustered index on exactly two distinct existing NOT NULL int columns of a matching independent SQL Server 2022 heap, preserving ASC key order. IGNORE_DUP_KEY is explicitly OFF; duplicate tuples roll back, no row or nullability is changed.","Existing writer needs legitimate ALTER, reviewed SQL and exclusive lock, complete metadata, trigger checks, backup/maintenance and exact selected/unselected catalogue and dependency evidence postconditions."]
                    :selected.Length==1&&state.ModuleSql[selected[0]].AutoUniqueIndexGuid&&state.ModuleSql[selected[0]].AutoUniqueIndexNullable
                        ?["One standalone unfiltered UNIQUE nonclustered index on one existing nullable native uniqueidentifier ASC key of a matching independent SQL Server 2022 heap. IGNORE_DUP_KEY is explicitly OFF. The key permits at most one NULL and duplicates reject CREATE.","The existing writer needs ALTER, reviewed SQL and an exclusive table lock. Complete metadata, trigger checks, backup/maintenance and exact selected and unselected catalogue and dependency postconditions are required."]
                    :selected.Length==1&&state.ModuleSql[selected[0]].AutoUniqueIndexGuid
                        ?["Only one standalone source-only ordinary unfiltered UNIQUE nonclustered index on an existing native NOT NULL uniqueidentifier column of a matching independent SQL Server 2022 heap, preserving ASC key order. IGNORE_DUP_KEY is explicitly OFF; duplicates roll back, no row or nullability is changed.","Existing writer needs legitimate ALTER, reviewed SQL and exclusive lock, complete metadata, trigger checks, backup/maintenance and exact selected/unselected catalogue and dependency evidence postconditions."]
                    :selected.Length==1&&state.ModuleSql[selected[0]].AutoUniqueIndex
                        ?["Only one standalone source-only ordinary unfiltered UNIQUE nonclustered index on an existing native NOT NULL int, smallint or bigint column of a matching independent SQL Server 2022 heap, preserving observed ASC or DESC order. IGNORE_DUP_KEY is explicitly OFF; duplicates roll back, no row or nullability is changed.","Existing writer needs legitimate ALTER, reviewed SQL and exclusive lock, complete metadata, trigger checks, backup/maintenance and exact selected/unselected catalogue and dependency evidence postconditions."]
                    :selected.All(id=>state.ModuleSql[id].AutoIndexTable is not null&&!state.ModuleSql[id].AutoUniqueIndex)
                        ?["Only standalone source-only ordinary unfiltered nonunique nonclustered indexes on matching simple heaps; no INCLUDE, constraints, expressions, uniqueness or special index options.", "Creating indexes changes physical storage and optimiser choices; exclusive table lock, exact DDL, verified backup/maintenance and selected/unselected catalogue postconditions required."]
                    :["Catalog-derived SQL structural/module/index export only; review dependencies, effects, permissions and backup before manual execution. No automatic execution by Bluegate.","Existing database objects are not dropped; ALTER can change behaviour of callers. Transactions do not validate application semantics. New sequences start at the configured START WITH, not the live source counter. ALTER SEQUENCE only changes verified configuration, never RESTART, and can change future numbering cadence/cache. Key constraints include their backing index and trusted constraints validate existing rows. Clustered keys on an untouched heap can rearrange pages; widening can still lock or depend on application callers. No grants or owners are copied."];
        }
        else if(selected.All(id=>state.TypedColumnSql.ContainsKey(id)))
        {
            var dbName=state.Report.TargetEndpoint!.Database;
            var hasTables=selected.Any(id=>state.Report.Source.Objects.Single(o=>o.Id==id).Key.Kind==ObjectKind.Table);
            script=(hasTables?"-- SQL Server reviewed typed table/column export\n":"-- SQL Server reviewed independent nullable-column export\n")+"SET XACT_ABORT ON;\nIF DB_NAME() <> "+SqlLiteral(dbName)+" THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\n"+
                string.Join("\n",selected.Select(id=>state.Report.Source.Objects.Single(o=>o.Id==id)).OrderBy(o=>o.Key.Schema,StringComparer.Ordinal).ThenBy(o=>o.Key.Parent??o.Key.Name,StringComparer.Ordinal).ThenBy(o=>o.Key.Kind==ObjectKind.Table?0:ColumnOrdinal(o)).Select(o=>state.TypedColumnSql[o.Id]))+"\nCOMMIT;\n";
            warnings=hasTables?["Typed simple table creation includes all columns and supported PK/unique constraints as one atomic selection; not raw SQLCMD.","SQL Server appends columns: selective order can leave ordinal drift, no table rebuild is attempted.","DDL transaction; review target and locking."]:["Independent nullable-column selection generated from typed catalog, not inferred from an unverified DDL delta.","SQL Server appends columns: selective order can leave ordinal drift, no table rebuild is attempted.","DDL transaction; review target and locking."];
        }
        else throw new PlanBlockedException("catalog_export_unsupported","Selected DDL is outside the catalog-only verified export policy");
        var plan=Planning.CreatePlan(state.Report,selection,selected,script,warnings);
        SqlServerCompoundTableCreate.Remember(plan,state.Report,state.SourceDrop,state.TargetDrop);
        return plan;
    }
}
