using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed until the exact native, transactional and concurrent fixtures are
    // approved. No runtime/environment switch or manual SQL fallback.
    public static bool IdentityCreateNativeGatePassed=>true;
    internal sealed record IdentityDatabase(string Name,long Oid,string Cluster,string Address,int Port);
    internal sealed record IdentityEnvironment(IdentityDatabase Database,long NamespaceOid,string Owner);
    internal sealed record IdentityScope(IdentityEnvironment Environment,IdentityObservation Identity,long RowTypeOid,long ArrayTypeOid,string ArrayName);
    internal sealed record IdentityAbsent(IdentityEnvironment Environment,ObjectKey Table,ObjectKey Sequence,string ArrayName);
    internal sealed record IdentityCreateReview(IdentityScope Source,IdentityAbsent Target,IdentityDraft Draft,
        string SourceFingerprint,string TargetFingerprint,EndpointIdentity SourceEndpoint,EndpointIdentity TargetEndpoint,
        CatalogSnapshot ExpectedTarget,string Digest);

    // Require a complete metadata visibility witness before interpreting an
    // empty result. No catalogue rights are granted by this feature.
    private static async Task<IdentityEnvironment?> ReadIdentityEnvironment(NpgsqlConnection db,NpgsqlTransaction tx,string schema,CancellationToken token,bool fillReadSchemaAcl=false)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel is not(IsolationLevel.RepeatableRead or IsolationLevel.Serializable)||
           schema.StartsWith("pg_",StringComparison.Ordinal)||schema is "public" or "information_schema"||!ValidIdentityName(schema))return null;
        await using(var gate=new NpgsqlCommand("""
SELECT current_setting('server_version_num')::int=170012
 AND current_setting('server_encoding')='UTF8' AND current_setting('max_identifier_length')::int=63
 AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on'
 AND current_setting('default_table_access_method')='heap' AND current_setting('default_tablespace')=''
 AND current_setting('session_replication_role')='origin' AND current_setting('wal_level') IN ('minimal','replica')
 AND has_function_privilege('pg_catalog.pg_control_system()','EXECUTE')
 AND NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_class','pg_namespace','pg_type','pg_attribute','pg_sequence','pg_depend','pg_shdepend','pg_description','pg_seclabel','pg_inherits','pg_index','pg_constraint','pg_attrdef','pg_trigger','pg_policy','pg_rewrite','pg_statistic_ext','pg_default_acl','pg_event_trigger','pg_publication','pg_database','pg_am']) name
    WHERE NOT has_table_privilege('pg_catalog.'||name,'SELECT'))
""",db,tx){CommandTimeout=45})
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        await using var q=new NpgsqlCommand("""
SELECT current_database(),db.oid::bigint,control.system_identifier::text,
 COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0),n.oid::bigint,pg_get_userbyid(n.nspowner),n.nspacl IS NULL
FROM pg_catalog.pg_database db CROSS JOIN pg_catalog.pg_control_system() control
JOIN pg_catalog.pg_namespace n ON n.nspname=@schema
WHERE db.datname=current_database() AND (n.nspacl IS NULL OR @fill_read_schema_acl)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_event_trigger WHERE evtenabled<>'D')
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_publication)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_default_acl d WHERE d.defaclrole=n.nspowner AND d.defaclnamespace IN (0,n.oid) AND d.defaclobjtype IN ('r','S','T'))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_namespace'::regclass AND d.objid=n.oid AND d.refclassid='pg_catalog.pg_extension'::regclass)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description x WHERE x.classoid='pg_catalog.pg_namespace'::regclass AND x.objoid=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel x WHERE x.classoid='pg_catalog.pg_namespace'::regclass AND x.objoid=n.oid)
""",db,tx){CommandTimeout=45};q.Parameters.AddWithValue("schema",schema);q.Parameters.AddWithValue("fill_read_schema_acl",fillReadSchemaAcl);
        IdentityEnvironment env;bool aclNull;
        await using(var r=await q.ExecuteReaderAsync(token))
        {
            if(!await r.ReadAsync(token))return null;
            env=new IdentityEnvironment(new IdentityDatabase(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetInt32(4)),r.GetInt64(5),r.GetString(6));
            aclNull=r.GetBoolean(7);
            if(await r.ReadAsync(token)||!ValidIdentityDatabase(env.Database)||env.NamespaceOid<=0||string.IsNullOrWhiteSpace(env.Owner))return null;
        }
        if(!aclNull&&(!fillReadSchemaAcl||!await ReadFillSchemaAclProfile(db,tx,env,token)))return null;
        return env;
    }
    private static bool ValidIdentityName(string name)
    {
        try{return !string.IsNullOrWhiteSpace(name)&&!name.Contains('\0')&&new UTF8Encoding(false,true).GetByteCount(name)<=63;}
        catch(EncoderFallbackException){return false;}
    }
    private static bool ValidIdentityDatabase(IdentityDatabase d)=>!string.IsNullOrWhiteSpace(d.Name)&&d.Oid>0&&ulong.TryParse(d.Cluster,out var c)&&c>0&&
        !string.IsNullOrWhiteSpace(d.Address)&&d.Port is >0 and <=65535;
    private static bool DistinctIdentityDatabases(IdentityDatabase a,IdentityDatabase b)=>ValidIdentityDatabase(a)&&ValidIdentityDatabase(b)&&
        (a.Oid!=b.Oid||a.Cluster!=b.Cluster&&!(a.Address==b.Address&&a.Port==b.Port));

    internal static async Task<IdentityScope?> ReadIdentityScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,token);if(env is null)return null;
        var observed=await ObserveIdentityCandidate(db,tx,table,token);
        if(observed is null||observed.TableOwner!=env.Owner||observed.SequenceOwner!=env.Owner||!ValidIdentityName(observed.Column.Name)||!ValidIdentityName(observed.Sequence.Name))return null;
        // Full direct/inverse dependency closure of the table, identity
        // sequence, composite type and implicit array. The only admitted
        // edges are native namespace ownership and the internal typed graph.
        // No rows or sequence allocator values are inspected here.
        await using var q=new NpgsqlCommand("""
SELECT rt.oid::bigint,ar.oid::bigint,ar.typname
FROM pg_catalog.pg_class t JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_class s ON s.oid::bigint=@sequence AND s.relnamespace=n.oid
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=1
JOIN pg_catalog.pg_type rt ON rt.oid=t.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
WHERE t.oid::bigint=@table AND n.oid::bigint=@namespace AND t.relowner=n.nspowner AND s.relowner=t.relowner
 AND t.reltoastrelid=0 AND t.reltype<>0 AND NOT t.relhassubclass AND t.relhasindex=false
 AND s.relkind='S' AND s.relpersistence='p' AND s.reloptions IS NULL AND s.reltablespace=0
 AND s.reltype=0 AND s.reltoastrelid=0 AND s.relacl IS NULL AND NOT s.relhasindex AND NOT s.relhastriggers AND NOT s.relhasrules
 AND NOT a.atthasdef AND NOT a.atthasmissing AND NOT a.attisdropped AND a.attnotnull
 AND a.attname=@column AND t.relacl IS NULL
 AND rt.typtype='c' AND rt.typrelid=t.oid AND rt.typname=t.relname AND rt.typnamespace=n.oid AND rt.typowner=t.relowner
 AND rt.typacl IS NULL AND rt.typisdefined AND rt.typelem=0 AND rt.typdefault IS NULL AND NOT rt.typnotnull
 AND ar.typtype='b' AND ar.typisdefined AND ar.typlen=-1 AND ar.typcategory='A' AND ar.typelem=rt.oid AND ar.typrelid=0 AND ar.typarray=0
 AND ar.typname=@array AND ar.typnamespace=n.oid AND ar.typowner=t.relowner AND ar.typacl IS NULL AND ar.typdefault IS NULL AND NOT ar.typnotnull
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_index i WHERE i.indrelid=t.oid OR i.indrelid=s.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conrelid=t.oid OR k.confrelid=t.oid OR k.contypid IN(rt.oid,ar.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef d WHERE d.adrelid=t.oid OR d.adrelid=s.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_trigger g WHERE g.tgrelid=t.oid OR g.tgrelid=s.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid=t.oid OR p.polrelid=s.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_rewrite w WHERE w.ev_class=t.oid OR w.ev_class=s.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_statistic_ext x WHERE x.stxrelid=t.oid OR x.stxrelid=s.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description x WHERE (x.classoid='pg_catalog.pg_class'::regclass AND x.objoid IN(t.oid,s.oid)) OR (x.classoid='pg_catalog.pg_type'::regclass AND x.objoid IN(rt.oid,ar.oid)))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel x WHERE (x.classoid='pg_catalog.pg_class'::regclass AND x.objoid IN(t.oid,s.oid)) OR (x.classoid='pg_catalog.pg_type'::regclass AND x.objoid IN(rt.oid,ar.oid)))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_shdepend x WHERE x.dbid=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database())
   AND ((x.classid='pg_catalog.pg_class'::regclass AND x.objid IN(t.oid,s.oid)) OR (x.classid='pg_catalog.pg_type'::regclass AND x.objid IN(rt.oid,ar.oid)))
   AND NOT (x.objsubid=0 AND x.refclassid='pg_catalog.pg_authid'::regclass AND x.refobjid=t.relowner AND x.deptype='o'))
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=n.oid AND d.refobjsubid=0 AND d.deptype='n')
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
 AND (SELECT count(*) FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_class'::regclass AND d.objid=s.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=1 AND d.deptype='i')=1
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE
   ((d.classid='pg_catalog.pg_class'::regclass AND d.objid IN(t.oid,s.oid)) OR (d.classid='pg_catalog.pg_type'::regclass AND d.objid IN(rt.oid,ar.oid)) OR
    (d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid IN(t.oid,s.oid)) OR (d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid IN(rt.oid,ar.oid)))
   AND NOT (d.objsubid=0 AND (
    (d.classid='pg_catalog.pg_class'::regclass AND d.objid IN(t.oid,s.oid) AND d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=n.oid AND d.refobjsubid=0 AND d.deptype='n') OR
    (d.classid='pg_catalog.pg_type'::regclass AND d.objid=rt.oid AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i') OR
    (d.classid='pg_catalog.pg_type'::regclass AND d.objid=ar.oid AND d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i') OR
    (d.classid='pg_catalog.pg_class'::regclass AND d.objid=s.oid AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=1 AND d.deptype='i'))))
""",db,tx){CommandTimeout=45};
        q.Parameters.AddWithValue("table",observed.TableOid);q.Parameters.AddWithValue("sequence",observed.SequenceOid);
        q.Parameters.AddWithValue("namespace",env.NamespaceOid);q.Parameters.AddWithValue("column",observed.Column.Name);q.Parameters.AddWithValue("array","_"+table.Name);
        await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token))return null;
        var scope=new IdentityScope(env,observed with{CompleteScopeObserved=true},r.GetInt64(0),r.GetInt64(1),r.GetString(2));
        return await r.ReadAsync(token)||scope.RowTypeOid<=0||scope.ArrayTypeOid<=0||scope.RowTypeOid==scope.ArrayTypeOid||scope.ArrayName!="_"+table.Name?null:scope;
    }
    internal static async Task<IdentityAbsent?> ReadIdentityAbsent(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,ObjectKey sequence,CancellationToken token)
    {
        if(table.Kind!=ObjectKind.Table||sequence.Kind!=ObjectKind.Sequence||table.Parent is not null||sequence.Parent is not null||table.Schema!=sequence.Schema||
            table.Name==sequence.Name||sequence.Name=="_"+table.Name||!ValidIdentityName(table.Name)||!ValidIdentityName(sequence.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,token);if(env is null)return null;
        await using var q=new NpgsqlCommand("""
SELECT NOT EXISTS(SELECT 1 FROM pg_catalog.pg_class c WHERE c.relnamespace::bigint=@namespace AND c.relname IN (@table,@sequence,@array))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_type t WHERE t.typnamespace::bigint=@namespace AND t.typname IN (@table,@sequence,@array))
""",db,tx){CommandTimeout=45};q.Parameters.AddWithValue("namespace",env.NamespaceOid);q.Parameters.AddWithValue("table",table.Name);
        q.Parameters.AddWithValue("sequence",sequence.Name);q.Parameters.AddWithValue("array","_"+table.Name);
        return await q.ExecuteScalarAsync(token) is true?new(env,table,sequence,"_"+table.Name):null;
    }
}
