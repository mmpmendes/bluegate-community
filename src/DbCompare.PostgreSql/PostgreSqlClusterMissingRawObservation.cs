using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Local, bounded raw-catalog witness for future missing-key commit proof.
    // Existing target and source captures pass no new key. For an independently
    // observed newly created key, remove only its exact new class/constraint,
    // index attributes and already validated outgoing dependency edges.
    // Do not compare OIDs across databases. The common native key observer
    // and exact logical projection verify the excluded objects, including the
    // ownership, key definition, flags and dependency closure.
    private static readonly string[] MissingClusterRawQueries=
    [
        """
SELECT CASE WHEN @normalize AND c.oid::bigint=@heap THEN
  (to_jsonb(c)-ARRAY['relhasindex','relpages','reltuples','relallvisible','relallfrozen'])::text
 ELSE to_jsonb(c)::text END
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND c.oid::bigint<>@ix
""",
        """
SELECT to_jsonb(i)::text FROM pg_index i JOIN pg_class c ON c.oid=i.indrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND i.indexrelid::bigint<>@ix
""",
        """
SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND a.attrelid::bigint<>@ix
""",
        """
SELECT to_jsonb(c)::text FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND c.oid::bigint<>@ck
""",
        """
SELECT to_jsonb(t)::text FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace
 WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",
        "SELECT (to_jsonb(r)-'rolpassword')::text FROM pg_roles r",
        "SELECT to_jsonb(m)::text FROM pg_auth_members m",
        "SELECT to_jsonb(n)::text FROM pg_namespace n WHERE n.nspname !~ '^pg_temp_' AND n.nspname !~ '^pg_toast_temp_'",
        "SELECT to_jsonb(a)::text FROM pg_default_acl a",
        """
SELECT to_jsonb(d)::text FROM pg_depend d WHERE NOT
 ((d.classid='pg_class'::regclass AND d.objid::bigint=@ix) OR
  (d.classid='pg_constraint'::regclass AND d.objid::bigint=@ck))
""",
        "SELECT to_jsonb(s)::text FROM pg_shdepend s WHERE s.dbid=0 OR s.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())",
        "SELECT to_jsonb(e)::text FROM pg_event_trigger e",
        "SELECT to_jsonb(p)::text FROM pg_publication p",
        "SELECT to_jsonb(i)::text FROM pg_inherits i",
        "SELECT to_jsonb(p)::text FROM pg_policy p",
        "SELECT to_jsonb(t)::text FROM pg_trigger t",
        "SELECT to_jsonb(d)::text FROM pg_description d WHERE d.objoid>=16384",
        "SELECT to_jsonb(s)::text FROM pg_seclabel s",
        "SELECT (to_jsonb(d)-ARRAY['datfrozenxid','datminmxid'])::text FROM pg_database d WHERE d.datname=current_database()"
    ];
    private static async Task<string?> ReadMissingClusterRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,
        long tableOid,ClusterPhysicalIdentity? newKey,CancellationToken token,bool normalizeHeap=true)
    {
        if(!ReferenceEquals(db,tx.Connection)||tableOid<=0||newKey is not null&&(newKey.TableOid!=tableOid||
            newKey.IndexOid<=0||newKey.ConstraintOid<=0||newKey.IndexOid==tableOid))return null;
        var hashes=new List<string>();int count=0;long bytes=0;
        foreach(var sql in MissingClusterRawQueries)
        {
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=10};
            if(sql.Contains("@heap",StringComparison.Ordinal))q.Parameters.AddWithValue("heap",tableOid);
            if(sql.Contains("@normalize",StringComparison.Ordinal))q.Parameters.AddWithValue("normalize",normalizeHeap);
            if(sql.Contains("@ix",StringComparison.Ordinal))q.Parameters.AddWithValue("ix",newKey?.IndexOid??0L);
            if(sql.Contains("@ck",StringComparison.Ordinal))q.Parameters.AddWithValue("ck",newKey?.ConstraintOid??0L);
            var rows=new List<string>();
            await using var r=await q.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token))
            {
                if(r.FieldCount!=1||r.IsDBNull(0)||++count>65536)return null;
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);if(bytes>16*1024*1024)return null;
                rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
}
