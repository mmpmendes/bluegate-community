using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Existing ordinary owner-only NULL ACL scope cannot give a different
    // role row SELECT. Accept only the pre-existing built-in read-only data
    // membership for the explicitly selected historical-NULL Web path.
    // Never grant anything, never enable a writer or broaden other routes.
    // This query accesses only catalogs and OID-based ACL functions so it
    // can also reprove the actual reader while the owner holds the heap lock.
    internal static async Task<string?> PreserveHistoryTargetReaderPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel is not(System.Data.IsolationLevel.RepeatableRead or System.Data.IsolationLevel.Serializable)||
            table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Schema)||!ValidIdentityName(table.Name))return null;
        await using var q=new NpgsqlCommand("""
SELECT r.rolname::text
FROM pg_catalog.pg_roles r
JOIN pg_catalog.pg_auth_members m ON m.member=r.oid
JOIN pg_catalog.pg_roles g ON g.oid=m.roleid
JOIN pg_catalog.pg_roles grantor ON grantor.oid=m.grantor
JOIN pg_catalog.pg_namespace n ON n.nspname=@schema
JOIN pg_catalog.pg_class c ON c.relnamespace=n.oid AND c.relname=@table
WHERE current_setting('server_version_num')='170012' AND current_setting('transaction_read_only')='on'
 AND r.rolname=current_user AND current_user=session_user AND r.rolcanlogin AND r.rolinherit
 AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls
 AND g.oid<16384 AND g.rolname='pg_read_all_data' AND NOT g.rolcanlogin AND NOT g.rolsuper AND NOT g.rolcreatedb AND NOT g.rolcreaterole AND NOT g.rolreplication AND NOT g.rolbypassrls
 AND grantor.rolsuper AND m.inherit_option AND NOT m.set_option AND NOT m.admin_option
 AND (SELECT count(*) FROM pg_catalog.pg_auth_members x WHERE x.member=r.oid)=1
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members x WHERE x.member=g.oid OR x.roleid=r.oid OR x.grantor=r.oid)
 AND n.nspacl IS NULL AND c.relacl IS NULL AND c.relkind='r' AND c.relowner=n.nspowner AND c.relowner<>r.oid AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity
 AND has_schema_privilege(n.oid,'USAGE') AND NOT has_schema_privilege(n.oid,'CREATE') AND NOT has_database_privilege(current_database(),'CREATE')
 AND has_table_privilege(c.oid,'SELECT') AND NOT has_table_privilege(c.oid,'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
""",db,tx){CommandTimeout=10};q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
        await using var rows=await q.ExecuteReaderAsync(ct);if(!await rows.ReadAsync(ct)||rows.IsDBNull(0))return null;
        var principal=rows.GetString(0);return await rows.ReadAsync(ct)?null:principal;
    }
}
