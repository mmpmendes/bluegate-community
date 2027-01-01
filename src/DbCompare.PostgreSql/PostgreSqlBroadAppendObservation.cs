using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool BroadNullableAppendNativeGatePassed=>false;
    internal sealed record BroadAppendColumn(ObjectKey Key,int Ordinal,bool Nullable,T.Observation Native,T.Declaration Declaration,ulong AttributeVersion,string NativeSha256);
    internal sealed record BroadAppendToast(long Oid,long File,long IndexOid,long IndexFile,string NativeDigest);
    internal sealed record BroadAppendScope(IdentityEnvironment Environment,EndpointIdentity Endpoint,ObjectKey Table,long RelationOid,long FileNode,long RowTypeOid,long ArrayTypeOid,
        BroadAppendToast? Toast,ImmutableArray<BroadAppendColumn> Columns);
    private const string BroadAppendScopeSql="""
WITH t AS (
 SELECT c.*,n.nspowner,n.nspname,rt.typarray,rt.typname AS rowname,ar.typname AS arrayname
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
 AND c.relowner=n.nspowner AND c.relacl IS NULL AND c.relpersistence='p'
 AND c.relam=(SELECT oid FROM pg_catalog.pg_am WHERE amname='heap' AND oid<16384)
 AND c.reltablespace=0 AND c.reloptions IS NULL AND c.relreplident='d' AND c.relfilenode>0
 AND c.relnatts BETWEEN 1 AND 128 AND NOT c.relispartition AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity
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
    a.attnum<=c.relnatts AND a.atttypid IN(16,17,20,21,23,25,1042,1043,1082,1083,1114,1184,1700,2950)
    AND p.typnamespace='pg_catalog'::regnamespace AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0
    AND a.attndims=0 AND NOT a.attisdropped AND a.attacl IS NULL
    AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attmissingval IS NULL AND a.attidentity='' AND a.attgenerated=''
    AND a.attislocal AND a.attinhcount=0 AND (a.attstattarget IS NULL OR a.attstattarget=-1)
    AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage=p.typstorage AND a.attcompression=''),false))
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
 UNION ALL SELECT 'pg_class'::regclass::oid,reltoastrelid,0,'pg_class'::regclass::oid,oid,0,'i'::"char" FROM t WHERE reltoastrelid<>0
), observed AS (
 SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype FROM pg_catalog.pg_depend d
 WHERE EXISTS(SELECT 1 FROM scope s WHERE (s.cls=d.classid AND s.id=d.objid) OR (s.cls=d.refclassid AND s.id=d.refobjid))
)
SELECT t.oid::bigint,t.relfilenode::bigint,t.reltype::bigint,t.typarray::bigint,t.relnatts::int,t.reltoastrelid::bigint
FROM t
WHERE NOT EXISTS((SELECT * FROM observed EXCEPT ALL SELECT * FROM expected) UNION ALL (SELECT * FROM expected EXCEPT ALL SELECT * FROM observed))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d JOIN scope s ON s.cls=d.classoid AND s.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d JOIN scope s ON s.cls=d.classoid AND s.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_shdepend d JOIN scope s ON s.cls=d.classid AND s.id=d.objid
  WHERE d.dbid=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database())
  AND NOT(d.objsubid=0 AND d.refclassid='pg_authid'::regclass AND d.refobjid=t.relowner AND d.deptype='o'))
""";

    // The toast relation has no user-facing catalog node. Native ownership,
    // exact heap/index topology and the permitted dependency edges are
    // independently observed; no arbitrary existing system relation ignored.
    private static async Task<BroadAppendToast?> ObserveBroadAppendToast(NpgsqlConnection db,NpgsqlTransaction tx,long tableOid,long toastOid,CancellationToken ct)
    {
        if(toastOid<=0)return null;
        await using var q=new NpgsqlCommand("""
SELECT t.oid::bigint,t.relfilenode::bigint,x.oid::bigint,x.relfilenode::bigint,
 to_jsonb(t)::text,to_jsonb(x)::text,to_jsonb(i)::text,
 (SELECT jsonb_agg(to_jsonb(a) ORDER BY a.attrelid,a.attnum)::text FROM pg_catalog.pg_attribute a WHERE a.attrelid IN(t.oid,x.oid)),
 (SELECT jsonb_agg(to_jsonb(d) ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype)::text
    FROM pg_catalog.pg_depend d WHERE (d.classid='pg_class'::regclass AND d.objid IN(t.oid,x.oid)) OR (d.refclassid='pg_class'::regclass AND d.refobjid IN(t.oid,x.oid)))
FROM pg_catalog.pg_class m JOIN pg_catalog.pg_class t ON t.oid=m.reltoastrelid
 JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace JOIN pg_catalog.pg_index i ON i.indrelid=t.oid
 JOIN pg_catalog.pg_class x ON x.oid=i.indexrelid
WHERE m.oid=@table::oid AND t.oid=@toast::oid AND n.nspname='pg_toast' AND t.relkind='t'
 AND t.relname='pg_toast_'||m.oid::text AND x.relname=t.relname::text||'_index' AND x.relnamespace=t.relnamespace AND x.relkind='i'
 AND t.relowner=m.relowner AND x.relowner=m.relowner AND t.relacl IS NULL AND x.relacl IS NULL
 AND t.relpersistence='p' AND x.relpersistence='p' AND t.reltype=0 AND t.reltoastrelid=0 AND t.relfilenode>0 AND x.relfilenode>0
 AND t.relam=(SELECT oid FROM pg_catalog.pg_am WHERE amname='heap' AND oid<16384)
 AND x.relam=(SELECT oid FROM pg_catalog.pg_am WHERE amname='btree' AND oid<16384)
 AND t.reltablespace=0 AND x.reltablespace=0 AND t.reloptions IS NULL AND x.reloptions IS NULL
 AND t.relhasindex AND NOT t.relhasrules AND NOT t.relhastriggers AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity
 AND t.relnatts=3 AND x.relnatts=2 AND (SELECT count(*) FROM pg_catalog.pg_index j WHERE j.indrelid=t.oid)=1
 AND (SELECT count(*) FROM pg_catalog.pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0)=3
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0 AND NOT
    ((a.attnum=1 AND a.attname='chunk_id' AND a.atttypid=26) OR (a.attnum=2 AND a.attname='chunk_seq' AND a.atttypid=23) OR
    (a.attnum=3 AND a.attname='chunk_data' AND a.atttypid=17)))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attribute a WHERE a.attrelid IN(t.oid,x.oid) AND a.attnum>0 AND
   (a.attisdropped OR a.attacl IS NOT NULL OR a.atthasdef OR a.atthasmissing OR a.attmissingval IS NOT NULL OR a.attidentity<>'' OR a.attgenerated<>''))
 AND i.indnatts=2 AND i.indnkeyatts=2 AND i.indkey::text='1 2' AND i.indisunique AND i.indisvalid AND i.indisready AND i.indislive
 AND i.indimmediate AND NOT i.indisexclusion AND NOT i.indisclustered AND NOT i.indisreplident AND i.indpred IS NULL AND i.indexprs IS NULL
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conrelid IN(t.oid,x.oid) OR k.confrelid IN(t.oid,x.oid) OR k.conindid=x.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_trigger g WHERE g.tgrelid IN(t.oid,x.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d WHERE d.classoid='pg_class'::regclass AND d.objoid IN(t.oid,x.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d WHERE d.classoid='pg_class'::regclass AND d.objoid IN(t.oid,x.oid))
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=m.oid AND d.refobjsubid=0 AND d.deptype='i')
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d
   WHERE ((d.classid='pg_class'::regclass AND d.objid IN(t.oid,x.oid)) OR (d.refclassid='pg_class'::regclass AND d.refobjid IN(t.oid,x.oid)))
   AND NOT(d.classid='pg_class'::regclass AND d.refclassid='pg_class'::regclass AND d.objsubid=0 AND
     ((d.objid=t.oid AND d.refobjid=m.oid AND d.refobjsubid=0 AND d.deptype='i') OR
      (d.objid=x.oid AND d.refobjid=t.oid AND ((d.refobjsubid IN(1,2) AND d.deptype='a') OR (d.refobjsubid=0 AND d.deptype='i'))))))
""",db,tx){CommandTimeout=45};
        q.Parameters.AddWithValue("table",tableOid);q.Parameters.AddWithValue("toast",toastOid);
        await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
        var value=new BroadAppendToast(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),
            ModelJson.Hash(ModelJson.Serialize(Enumerable.Range(4,5).Select(i=>r.IsDBNull(i)?null:r.GetString(i)).ToArray())));
        return await r.ReadAsync(ct)?null:value;
    }

    internal static async Task<BroadAppendScope?> ObserveBroadAppendScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long oid,file,row,array,toastOid;int count;
        await using(var q=new NpgsqlCommand(BroadAppendScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);toastOid=r.GetInt64(5);
            if(await r.ReadAsync(ct))return null;
        }
        var toast=toastOid==0?null:await ObserveBroadAppendToast(db,tx,oid,toastOid,ct);if(toastOid!=0&&toast is null)return null;
        var columns=ImmutableArray.CreateBuilder<BroadAppendColumn>();
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,p.oid::bigint,n.nspname,p.typname,a.atttypmod,pg_catalog.format_type(a.atttypid,a.atttypmod),
 p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,a.attcollation::bigint,a.attoptions,
 co.oid::bigint,cn.nspname,co.collname,co.collprovider::text,co.collencoding,co.collisdeterministic,
 to_jsonb(co)->>'colllocale',co.collcollate,co.collctype,to_jsonb(co)->>'collicurules',co.collversion,
 pg_catalog.pg_encoding_to_char(d.encoding),d.datlocprovider::text,d.datcollate,d.datctype,to_jsonb(d)->>'datlocale',to_jsonb(d)->>'daticurules',
 d.datcollversion,pg_catalog.pg_database_collation_actual_version(d.oid),
 f.oid::bigint,fn.nspname,f.proname,f.proargtypes[0]::bigint,f.prorettype::bigint,(f.oid<16384 AND f.pronargs=1 AND NOT f.proretset AND f.proisstrict AND f.provolatile IN('i','s')),
 to_jsonb(a)::text,to_jsonb(p)::text,to_jsonb(f)::text
FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_type p ON p.oid=a.atttypid JOIN pg_catalog.pg_namespace n ON n.oid=p.typnamespace
JOIN pg_catalog.pg_proc f ON f.oid=p.typsend JOIN pg_catalog.pg_namespace fn ON fn.oid=f.pronamespace
LEFT JOIN pg_catalog.pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_catalog.pg_namespace cn ON cn.oid=co.collnamespace
JOIN pg_catalog.pg_database d ON d.datname=current_database()
WHERE a.attrelid=@oid::oid AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("oid",oid);
            await using var r=await q.ExecuteReaderAsync(ct);string? S(int i)=>r.IsDBNull(i)?null:r.GetString(i);
            while(await r.ReadAsync(ct))
            {
                var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(13)?null:r.GetFieldValue<string[]>(13));if(version is null)return null;
                W.EffectiveCollation? coll=null;
                if(r.GetInt64(12)!=0)
                {
                    if(r.IsDBNull(14)||r.GetInt64(14)!=100||r.GetString(17)!="d"||S(24) is not null)return null;
                    coll=new(checked((uint)r.GetInt64(14)),r.GetString(15),r.GetString(16),r.GetString(17),r.GetInt32(18),r.GetBoolean(19),S(20),S(21),S(22),S(23),S(24),null,
                        r.GetString(25),r.GetString(26),r.GetString(27),r.GetString(28),S(29),S(30),S(31),S(32));
                }
                var native=new W.NativeType(checked((uint)r.GetInt64(3)),r.GetString(4),r.GetString(5),r.GetInt32(6),r.GetString(7),r.GetInt16(8),r.GetBoolean(9),r.GetString(10),
                    checked((uint)r.GetInt64(11)),checked((uint)r.GetInt64(12)),coll);
                var observation=new T.Observation(native,checked((uint)r.GetInt64(33)),r.GetString(34),r.GetString(35),checked((uint)r.GetInt64(36)),checked((uint)r.GetInt64(37)),r.GetBoolean(38),true,true,0,0);
                var declared=T.Describe(observation);var key=new ObjectKey(ObjectKind.Column,table.Schema,r.GetString(0),table.Name);
                if(declared is null||r.GetInt32(1)!=columns.Count+1||!ValidIdentityName(key.Name))return null;
                var sha=ModelJson.Hash(ModelJson.Serialize(new{Attribute=r.GetString(39),Type=r.GetString(40),Send=r.GetString(41),observation}));
                columns.Add(new(key,r.GetInt32(1),!r.GetBoolean(2),observation,declared,version.Value,sha));
            }
        }
        return count==columns.Count?new(env,new(db.Host+":"+db.Port,db.Database),table,oid,file,row,array,toast,columns.ToImmutable()):null;
    }

    internal static ImmutableArray<NativeScalarColumn> BroadAppendColumns(BroadAppendScope scope,int count)=>scope.Columns.Take(count)
        .Select(c=>NativeScalarContract.ValidateColumn(new NativeScalarColumn(c.Key,c.Ordinal,c.Declaration.Type,c.Nullable,c.NativeSha256))).ToImmutableArray();

    // Exact binary send bytes preserve values outside CLR numerical/temporal
    // range and bpchar padding, without conversion or text normalization.
    internal static async Task<NativeScalarRowWitness?> ReadBroadAppendRows(NpgsqlConnection db,NpgsqlTransaction tx,BroadAppendScope scope,int original,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db)||original<1||original>scope.Columns.Length)return null;
        var columns=BroadAppendColumns(scope,original);
        var fields=scope.Columns.Take(original).Select(c=>c.Declaration.SendSql+"("+Q(c.Key.Name)+")");
        var appended=scope.Columns.Skip(original).Select(c=>Q(c.Key.Name)+" IS NULL");
        var select=string.Join(", ",fields.Concat(appended));
        var rows=new List<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+select+" FROM ONLY "+Name(scope.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var reader=await q.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;
            var cells=ImmutableArray.CreateBuilder<NativeScalarValue>(original);
            for(int i=0;i<original;i++)
            {
                if(reader.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;}
                else{var v=reader.GetFieldValue<byte[]>(i);bytes+=v.Length+5L;cells.Add(NativeScalarValue.NativeBytes(v.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            for(int i=original;i<scope.Columns.Length;i++)if(!reader.GetBoolean(i))return null;
            rows.Add(cells.ToImmutable());
        }
        try{return NativeScalarWitness.Capture(columns,rows,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");}
        catch(PlanBlockedException){return null;}
    }
}
