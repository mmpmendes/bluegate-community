using System.Collections.Immutable;
using Npgsql;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Exact dependency/attribute scope for this first append recorte. A later
    // qualified constrained-table extension must account for its own raw edges.
    // The source and target are independently observed; no rows or OIDs copied.
    private const string NullableAppendScopeSql="""
WITH t AS (
 SELECT c.*,n.nspowner,n.nspname,rt.typarray,rt.typname AS rowname,ar.typname AS arrayname
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
 AND c.relowner=n.nspowner AND c.relacl IS NULL AND c.relpersistence='p'
 AND c.relam=(SELECT oid FROM pg_catalog.pg_am WHERE amname='heap' AND oid<16384)
 AND c.reltablespace=0 AND c.reloptions IS NULL AND c.relreplident='d' AND c.reltoastrelid=0 AND c.relfilenode>0
 AND c.relnatts BETWEEN 1 AND 40 AND NOT c.relispartition AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity
 AND NOT c.relhasrules AND NOT c.relhastriggers AND NOT c.relhassubclass AND NOT c.relhasindex
 AND rt.typname=c.relname AND rt.typnamespace=n.oid AND rt.typrelid=c.oid AND rt.typtype='c' AND rt.typcategory='C'
 AND rt.typowner=c.relowner AND rt.typacl IS NULL AND rt.typisdefined AND rt.typlen=-1 AND rt.typelem=0
 AND NOT rt.typnotnull AND rt.typdefault IS NULL AND rt.typdefaultbin IS NULL
 AND ar.typname='_'||c.relname::text AND ar.typnamespace=n.oid AND ar.typrelid=0 AND ar.typtype='b' AND ar.typcategory='A'
 AND ar.typelem=rt.oid AND ar.typarray=0 AND ar.typowner=c.relowner AND ar.typacl IS NULL AND ar.typisdefined AND ar.typlen=-1
 AND NOT ar.typnotnull AND ar.typdefault IS NULL AND ar.typdefaultbin IS NULL
 AND (SELECT count(*) FROM pg_catalog.pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0)=c.relnatts
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attribute a LEFT JOIN pg_catalog.pg_type p ON p.oid=a.atttypid
   WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT COALESCE((
    a.attnum<=c.relnatts AND a.atttypid IN(20,21,23) AND p.typnamespace='pg_catalog'::regnamespace
    AND ((p.oid=20 AND p.typname='int8') OR (p.oid=21 AND p.typname='int2') OR (p.oid=23 AND p.typname='int4'))
    AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0 AND p.typcategory='N'
    AND a.atttypmod=-1 AND a.attndims=0 AND a.attcollation=0 AND NOT a.attisdropped AND a.attacl IS NULL
    AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attmissingval IS NULL AND a.attidentity='' AND a.attgenerated=''
    AND a.attislocal AND a.attinhcount=0 AND (a.attstattarget IS NULL OR a.attstattarget=-1)
    AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage='p' AND p.typstorage='p' AND a.attcompression=''),false))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef d WHERE d.adrelid=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conrelid=c.oid OR k.confrelid=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_index i WHERE i.indrelid=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_trigger g WHERE g.tgrelid=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_policy p WHERE p.polrelid=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_rewrite w WHERE w.ev_class=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits i WHERE i.inhrelid=c.oid OR i.inhparent=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_statistic_ext x WHERE x.stxrelid=c.oid)
), scope(cls,id) AS (
 SELECT 'pg_class'::regclass::oid,oid FROM t UNION ALL
 SELECT 'pg_type'::regclass::oid,reltype FROM t UNION ALL
 SELECT 'pg_type'::regclass::oid,typarray FROM t
), expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (
 SELECT 'pg_class'::regclass::oid,oid,0,'pg_namespace'::regclass::oid,relnamespace,0,'n'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,reltype,0,'pg_class'::regclass::oid,oid,0,'i'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,typarray,0,'pg_type'::regclass::oid,reltype,0,'i'::"char" FROM t
), observed AS (
 SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype FROM pg_catalog.pg_depend d
 WHERE EXISTS(SELECT 1 FROM scope s WHERE (s.cls=d.classid AND s.id=d.objid) OR (s.cls=d.refclassid AND s.id=d.refobjid))
)
SELECT t.oid::bigint,t.relfilenode::bigint,t.reltype::bigint,t.typarray::bigint,t.relnatts::int
FROM t
WHERE NOT EXISTS((SELECT * FROM observed EXCEPT ALL SELECT * FROM expected) UNION ALL (SELECT * FROM expected EXCEPT ALL SELECT * FROM observed))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d JOIN scope s ON s.cls=d.classoid AND s.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d JOIN scope s ON s.cls=d.classoid AND s.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_shdepend d JOIN scope s ON s.cls=d.classid AND s.id=d.objid
  WHERE d.dbid=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database())
  AND NOT(d.objsubid=0 AND d.refclassid='pg_authid'::regclass AND d.refobjid=t.relowner AND d.deptype='o'))
""";

    internal static async Task<NullableAppendNative?> ReadNullableAppendNative(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        long oid,file,row,array;int count;
        await using(var q=new NpgsqlCommand(NullableAppendScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);
            if(await r.ReadAsync(ct))return null;
        }
        var cols=ImmutableArray.CreateBuilder<NullableAppendColumn>();
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.atttypid::bigint,pg_catalog.format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attoptions
FROM pg_catalog.pg_attribute a WHERE a.attrelid=@oid::oid AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("oid",oid);
            await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(5)?null:r.GetFieldValue<string[]>(5));if(version is null)return null;
                cols.Add(new(r.GetString(0),r.GetInt32(1),r.GetInt64(2),r.GetString(3),r.GetBoolean(4),version.Value));
            }
        }
        var endpoint=new EndpointIdentity(db.Host+":"+db.Port,db.Database);
        var result=new NullableAppendNative(env,endpoint,table,oid,file,row,array,cols.ToImmutable());
        return count==cols.Count&&ValidNullableAppendNative(result)?result:null;
    }

    // The caller must first observe the native shape inside the same snapshot
    // (and hold the writer lock before treating the witness as authorization).
    internal static async Task<NullableAppendRows?> ReadNullableAppendRows(NpgsqlConnection db,NpgsqlTransaction tx,NullableAppendNative native,int originalColumnCount,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||!ValidNullableAppendNative(native)||originalColumnCount is <1 or >32||
            native.Columns.Length-originalColumnCount is <0 or >8)return null;
        var old=native.Columns.Take(originalColumnCount).ToImmutableArray();var rows=ImmutableArray.CreateBuilder<ImmutableArray<long?>>();
        // LIMIT N+1 rejects oversize rather than silently sampling.
        var fields=string.Join(", ",native.Columns.Select(c=>Q(c.Name)+"::pg_catalog.int8"));
        await using var q=new NpgsqlCommand("SELECT "+fields+" FROM ONLY "+Name(native.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;
            var cells=ImmutableArray.CreateBuilder<long?>(native.Columns.Length);
            for(int i=0;i<native.Columns.Length;i++)cells.Add(r.IsDBNull(i)?null:r.GetInt64(i));
            rows.Add(cells.ToImmutable());
        }
        return MakeNullableAppendRows(rows.ToImmutable(),old,native.Columns.Length-originalColumnCount);
    }
}
