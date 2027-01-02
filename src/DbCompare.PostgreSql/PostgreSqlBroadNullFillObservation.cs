using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using D=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using F=DbCompare.PostgreSql.PostgreSqlBroadNullFillEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool BroadNullFillNativeGatePassed=>false;
    internal sealed record BroadFillScope(BroadAppendScope Physical,ObjectKey Selected,F.Scope Effect,NullNativeScope AclScope);
    private static string BroadFillHash(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    // Known broad binary-send scope with exact primitive attrdef auto
    // dependencies and actual explicit ACL inventory, no arbitrary defaults.
    private const string BroadFillScopeSql="""
WITH t AS (
 SELECT c.*,n.nspowner,n.nspname,rt.typarray,rt.typname AS rowname,ar.typname AS arrayname
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
 AND c.relowner=n.nspowner AND c.relpersistence='p'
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
    AND a.attndims=0 AND NOT a.attisdropped
    AND a.atthasdef=(EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef d WHERE d.adrelid=c.oid AND d.adnum=a.attnum))
    AND a.atthasmissing=(a.attmissingval IS NOT NULL) AND a.attidentity='' AND a.attgenerated=''
    AND a.attislocal AND a.attinhcount=0 AND (a.attstattarget IS NULL OR a.attstattarget=-1)
    AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage=p.typstorage AND a.attcompression=''),false))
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
 UNION ALL SELECT 'pg_attrdef'::regclass::oid,d.oid FROM t JOIN pg_catalog.pg_attrdef d ON d.adrelid=t.oid
), expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (
 SELECT 'pg_class'::regclass::oid,oid,0,'pg_namespace'::regclass::oid,relnamespace,0,'n'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,reltype,0,'pg_class'::regclass::oid,oid,0,'i'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,typarray,0,'pg_type'::regclass::oid,reltype,0,'i'::"char" FROM t
 UNION ALL SELECT 'pg_class'::regclass::oid,reltoastrelid,0,'pg_class'::regclass::oid,oid,0,'i'::"char" FROM t WHERE reltoastrelid<>0
 UNION ALL SELECT 'pg_attrdef'::regclass::oid,d.oid,0,'pg_class'::regclass::oid,t.oid,d.adnum::int,'a'::"char" FROM t JOIN pg_catalog.pg_attrdef d ON d.adrelid=t.oid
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
  AND NOT(d.refclassid='pg_authid'::regclass AND ((d.objsubid=0 AND d.refobjid=t.relowner AND d.deptype='o') OR (d.classid='pg_class'::regclass AND d.objid=t.oid AND d.objsubid BETWEEN 0 AND t.relnatts AND d.deptype='a' AND EXISTS(SELECT 1 FROM pg_roles rr WHERE rr.oid=d.refobjid)))))
""";
    internal static async Task<BroadAppendScope?> ObserveBroadFillTable(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadFillIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long oid,file,row,array,toastOid;int count;
        await using(var q=new NpgsqlCommand(BroadFillScopeSql,db,tx){CommandTimeout=45})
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


    internal static async Task<BroadDefaultColumnObservation?> ObserveBroadFillDefaultColumn(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey column,T.Observation type,CancellationToken ct,bool captureRevision=false)
    {
        if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel is not(System.Data.IsolationLevel.RepeatableRead or System.Data.IsolationLevel.Serializable)||
            column.Kind!=ObjectKind.Column||column.Parent is null||!ValidIdentityName(column.Name)||T.Describe(type) is not {} declaration)return null;
        var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent);
        var env=await ReadFillIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("""
SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')
 AND has_function_privilege('pg_catalog.array_send(anyarray)','EXECUTE')
""",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long relation,defaultOid;int ordinal;bool nullable,present;ulong version;string attrSha;ImmutableArray<byte> missing;string? tree,expression,defaultSha;PostgreSqlCatalogTupleRevision? attributeRevision=null,defaultRevision=null;
        await using(var q=new NpgsqlCommand("""
SELECT t.oid::bigint,a.attnum::int,a.attnotnull,a.attoptions,to_jsonb(a)::text,a.atthasmissing,
 CASE WHEN a.attmissingval IS NOT NULL THEN pg_catalog.array_send(a.attmissingval) END,
 COALESCE(d.oid,0)::bigint,d.adbin::text,pg_catalog.pg_get_expr(d.adbin,d.adrelid,true),to_jsonb(d)::text,a.xmin::text,a.ctid::text,d.xmin::text,d.ctid::text
FROM pg_catalog.pg_class t JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid JOIN pg_catalog.pg_type p ON p.oid=a.atttypid
JOIN pg_catalog.pg_proc f ON f.oid=p.typsend JOIN pg_catalog.pg_namespace fn ON fn.oid=f.pronamespace
LEFT JOIN pg_catalog.pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_catalog.pg_namespace cn ON cn.oid=co.collnamespace
JOIN pg_catalog.pg_database db ON db.datname=current_database()
LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=t.oid AND d.adnum=a.attnum
WHERE n.nspname=@schema AND t.relname=@table AND a.attname=@column
 AND t.relkind='r' AND t.relpersistence='p' AND t.relowner=n.nspowner AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity
 AND a.attnum>0 AND NOT a.attisdropped AND a.attidentity='' AND a.attgenerated='' AND a.attislocal AND a.attinhcount=0
 AND a.attndims=0 AND a.attfdwoptions IS NULL AND a.attstorage=p.typstorage AND a.attcompression='' AND (a.attstattarget IS NULL OR a.attstattarget=-1)
 AND a.atttypid=@type::oid AND a.atttypmod=@typmod AND a.attcollation=@collation::oid
 AND p.typnamespace='pg_catalog'::regnamespace AND p.typname=@typeName AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0
 AND p.typlen=@len AND p.typbyval=@byValue AND p.typstorage::text=@storage AND p.typcollation=@typeCollation::oid
 AND pg_catalog.format_type(a.atttypid,a.atttypmod)=@format
 AND (a.attcollation=0 OR (co.oid=100 AND cn.nspname='pg_catalog' AND co.collname='default' AND co.collprovider='d' AND co.collencoding=-1 AND co.collisdeterministic
   AND co.collcollate IS NULL AND co.collctype IS NULL AND co.collversion IS NULL AND to_jsonb(co)->>'colllocale' IS NULL AND to_jsonb(co)->>'collicurules' IS NULL
   AND pg_catalog.pg_encoding_to_char(db.encoding)='UTF8' AND db.datlocprovider='c' AND db.datcollate=@dbCollate AND db.datctype=@dbCtype
   AND db.datcollversion IS NOT DISTINCT FROM @dbVersion AND db.datcollversion IS NOT DISTINCT FROM pg_catalog.pg_database_collation_actual_version(db.oid)
   AND to_jsonb(db)->>'datlocale' IS NULL AND to_jsonb(db)->>'daticurules' IS NULL))
 AND f.oid=@send::oid AND f.oid<16384 AND fn.nspname='pg_catalog' AND f.proname=@sendName AND f.pronargs=1 AND f.proargtypes[0]=p.oid AND f.prorettype='bytea'::regtype
 AND NOT f.proretset AND f.proisstrict AND f.provolatile IN ('i','s')
 AND a.atthasdef=(d.oid IS NOT NULL) AND a.atthasmissing=(a.attmissingval IS NOT NULL)
 AND (d.oid IS NULL OR ((SELECT count(*) FROM pg_depend dep WHERE dep.classid='pg_attrdef'::regclass AND dep.objid=d.oid)=1
   AND EXISTS(SELECT 1 FROM pg_depend dep WHERE dep.classid='pg_attrdef'::regclass AND dep.objid=d.oid AND dep.objsubid=0
   AND dep.refclassid='pg_class'::regclass AND dep.refobjid=t.oid AND dep.refobjsubid=a.attnum AND dep.deptype='a')
   AND NOT EXISTS(SELECT 1 FROM pg_depend dep WHERE dep.refclassid='pg_attrdef'::regclass AND dep.refobjid=d.oid)))
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);q.Parameters.AddWithValue("column",column.Name);
            q.Parameters.AddWithValue("type",(long)type.Native.Oid);q.Parameters.AddWithValue("typmod",type.Native.Typmod);q.Parameters.AddWithValue("collation",(long)type.Native.AttributeCollationOid);
            q.Parameters.AddWithValue("typeName",type.Native.Name);q.Parameters.AddWithValue("len",type.Native.Length);q.Parameters.AddWithValue("byValue",type.Native.ByValue);
            q.Parameters.AddWithValue("storage",type.Native.Storage);q.Parameters.AddWithValue("typeCollation",(long)type.Native.TypeCollationOid);q.Parameters.AddWithValue("format",type.Native.FormatType);
            q.Parameters.AddWithValue("dbCollate",NpgsqlTypes.NpgsqlDbType.Text,(object?)type.Native.Collation?.DatabaseCollate??DBNull.Value);
            q.Parameters.AddWithValue("dbCtype",NpgsqlTypes.NpgsqlDbType.Text,(object?)type.Native.Collation?.DatabaseCType??DBNull.Value);
            q.Parameters.AddWithValue("dbVersion",NpgsqlTypes.NpgsqlDbType.Text,(object?)type.Native.Collation?.DatabaseCatalogVersion??DBNull.Value);
            q.Parameters.AddWithValue("send",(long)type.SendOid);q.Parameters.AddWithValue("sendName",type.SendName);
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct)||NativeIdentityAttributeVersion(170012,r.IsDBNull(3)?null:r.GetFieldValue<string[]>(3)) is not {} observedVersion)return null;
            relation=r.GetInt64(0);ordinal=r.GetInt32(1);nullable=!r.GetBoolean(2);version=observedVersion;attrSha=ModelJson.Hash(r.GetString(4));present=r.GetBoolean(5);
            missing=r.IsDBNull(6)?ImmutableArray<byte>.Empty:r.GetFieldValue<byte[]>(6).ToImmutableArray();defaultOid=r.GetInt64(7);tree=r.IsDBNull(8)?null:r.GetString(8);
            expression=r.IsDBNull(9)?null:r.GetString(9);defaultSha=r.IsDBNull(10)?null:ModelJson.Hash(r.GetString(10));
            if(captureRevision)
            {
                attributeRevision=PostgreSqlCatalogTupleRevision.Parse(r.GetString(11),r.GetString(12));
                defaultRevision=r.IsDBNull(13)||r.IsDBNull(14)?null:PostgreSqlCatalogTupleRevision.Parse(r.GetString(13),r.GetString(14));
                if(attributeRevision is null||defaultRevision is null||defaultOid<=0)return null;
                attrSha=ModelJson.Hash(ModelJson.Serialize(new{attrSha,attributeRevision,defaultRevision}));
            }
            if(await r.ReadAsync(ct))return null;
        }
        // Bind same physical attribute and actual historical bytes separately
        // from mutable DEFAULT expression and attribute version. SET DEFAULT
        // is not allowed to substitute its new literal for this value.
        var rawHistory=new L.NativeMissing(present,missing,ModelJson.Hash(ModelJson.Serialize(new{env.Database,relation,ordinal,column,present,missing})));
        if(L.DecodeMissing(type,rawHistory) is null)return null;
        L.BoundDefault? current=null;
        if(defaultOid>0)
        {
            if(tree is null||expression is null||defaultSha is null||await NormalizeObservedBroadDefault(db,tx,column,type,tree,ct) is not {} normalized)return null;
            // Only our own closed, escaped literal is evaluated, never the
            // original deparse/AST string. Native send confirms cast semantics.
            await using var cmd=new NpgsqlCommand("SELECT "+declaration.SendSql+"("+normalized.Literal.Sql+")",db,tx){CommandTimeout=10};
            if(await cmd.ExecuteScalarAsync(ct) is not byte[] actual)return null;
            var measured=Convert.ToHexString(actual).ToLowerInvariant();
            current=L.Bind(type,new L.NativeDefault(defaultOid,tree,expression,measured,defaultSha,normalized.CoercionEvidence));if(current is null)return null;
        }
        else if(tree is not null||expression is not null||defaultSha is not null)return null;
        return new(column,relation,ordinal,nullable,version,type,current,rawHistory,attrSha,
            ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_broad_default_observation_v1",env,column,relation,ordinal,nullable,version,type,current,rawHistory,attrSha,attributeRevision,defaultRevision})),attributeRevision,defaultRevision);
    }

    internal static async Task<BroadFillScope?> ReadBroadFillScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey selected,CatalogSnapshot catalog,CancellationToken ct)
    {
        if(selected.Kind!=ObjectKind.Column||selected.Parent is null||!ValidIdentityName(selected.Name))return null;
        var table=new ObjectKey(ObjectKind.Table,selected.Schema,selected.Parent);var native=await ObserveBroadFillTable(db,tx,table,ct);
        if(native is null||native.Columns.Count(c=>c.Key==selected)!=1)return null;
        var obj=catalog.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        if(!obj.TryGetValue(table.Id,out var tr)||!tr.Supported||Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
            !obj.TryGetValue(schema.Id,out var sr)||!sr.Supported||!obj.TryGetValue(tp.Id,out var tpr)||!obj.TryGetValue(sp.Id,out var spr)||
            Parse<PermissionDef>(tpr.Definition).Owner!=native.Environment.Owner||Parse<PermissionDef>(spr.Definition).Owner!=native.Environment.Owner||
            OwnerRole(catalog,native.Environment.Owner) is null)return null;
        var children=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(children.Count(c=>c.Key.Kind==ObjectKind.Column)!=native.Columns.Length||children.Any(c=>c.Key.Kind is not(ObjectKind.Column or ObjectKind.Permission)))return null;
        var columns=ImmutableArray.CreateBuilder<D.Column>();var aclCols=ImmutableArray.CreateBuilder<NullNativeColumn>();
        foreach(var col in native.Columns)
        {
            if(!obj.TryGetValue(col.Key.Id,out var item)||!item.Supported||!item.Dependencies.SequenceEqual([table.Id]))return null;
            var def=Parse<ColumnDef>(item.Definition);
            if(def.Position!=col.Ordinal||def.Type!=col.Declaration.Canonical||def.TypeSchema!="pg_catalog"||def.NotNull==col.Nullable||
                def.Identity!=""||def.Generated!=""||def.Collation is not null||def.CollationSchema is not null||def.Storage!=col.Native.Native.Storage||
                def.TypeStorage!=col.Native.Native.Storage||def.Compression!=""||def.StatisticsTarget!=-1||def.Options is not null||!def.IsLocal||def.InheritanceCount!=0)return null;
            var observed=await ObserveBroadFillDefaultColumn(db,tx,col.Key,col.Native,ct,captureRevision:col.Key==selected);
            if(observed is null||observed.Key!=col.Key||observed.TableOid!=native.RelationOid||observed.Ordinal!=col.Ordinal||
                observed.Nullable!=col.Nullable||observed.AttributeVersion!=col.AttributeVersion||observed.Current?.Native.DeparsedExpression!=def.Default)return null;
            var logical=col.Key==selected?ModelJson.Hash(ModelJson.Serialize(def with{NotNull=false})):ModelJson.Hash(item.Definition);
            var scalar=NativeScalarContract.ValidateColumn(new(col.Key,col.Ordinal,col.Declaration.Type,col.Nullable,logical));
            columns.Add(new(scalar,col.Native,observed.Current,observed.Historical,col.AttributeVersion,observed.AttributeSha256,true,false,false,false,false,observed.TupleRevision,observed.DefaultRevision));
            // ACL query view uses only real table/column identities. All broad
            // type/default eligibility remains independently proved above.
            var n=col.Native.Native;var c=n.Collation is {} l?new N.Collation(l.Oid,l.Schema,l.Name,l.Provider,l.Encoding,l.Deterministic,l.DatabaseEncoding,
                l.DatabaseProvider,l.DatabaseCollate,l.DatabaseCType,l.DatabaseLocale,l.DatabaseIcuRules,l.DatabaseCatalogVersion,l.DatabaseActualVersion,BroadFillHash(l)):null;
            aclCols.Add(new(scalar,new(n.Oid,n.Schema,n.Name,n.Typmod,n.FormatType,n.Length,n.ByValue,n.Storage,n.TypeCollationOid,n.AttributeCollationOid,c),
                col.AttributeVersion,observed.AttributeSha256));
        }
        var cols=columns.ToImmutable();var selectedColumn=cols.Single(c=>c.Scalar.Key==selected);
        if(selectedColumn.CurrentDefault is null)return null;
        var logicalShape=BroadFillHash(new{Table=tr,Schema=sr,TablePermission=tpr,SchemaPermission=spr,Owner=OwnerRole(catalog,native.Environment.Owner),
            Columns=children.OrderBy(o=>o.Id,StringComparer.Ordinal).Select(o=>o.Key==selected?o with{Definition=ModelJson.Serialize(Parse<ColumnDef>(o.Definition) with{NotNull=false})}:o)});
        // Raw ledger includes every default association/edge, old attributes
        // and internal TOAST; only selected attnotnull/pg_attver normalized.
        var raw=await NullRawDigest(db,tx,checked((uint)native.RelationOid),selectedColumn.Scalar.Ordinal,checked((uint)(native.Toast?.Oid??0)),ct);
        var permission=BroadFillHash(new{TablePermission=tpr,SchemaPermission=spr,ColumnPermissions=children.Where(o=>o.Key.Kind==ObjectKind.Permission).OrderBy(o=>o.Id,StringComparer.Ordinal),Raw=raw});
        var full=BroadFillHash(new{native,cols,logicalShape,raw,permission});
        var effectTable=new D.Table(table,native.Environment.Database.Cluster,native.Environment.Database.Oid,native.Environment.NamespaceOid,native.RelationOid,native.FileNode,
            native.RowTypeOid,native.ArrayTypeOid,native.Environment.Owner,cols,true,false,170012,logicalShape,raw,permission,full);
        var aclScope=new NullNativeScope(native.Environment,native.Endpoint,table,selected,checked((uint)native.RelationOid),checked((uint)native.FileNode),
            checked((uint)native.RowTypeOid),checked((uint)native.ArrayTypeOid),checked((uint)(native.Toast?.Oid??0)),aclCols.ToImmutable(),logicalShape,selectedColumn.Scalar.NativeDefinitionSha256,raw,permission);
        return new(native,selected,new(effectTable,native.Toast),aclScope);
    }

    internal static async Task<D.Rows?> ReadBroadFillRows(NpgsqlConnection db,NpgsqlTransaction tx,BroadFillScope scope,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db)||scope.Effect.Table.Columns.IsDefaultOrEmpty)return null;
        var fields=string.Join(", ",scope.Physical.Columns.Select(c=>c.Declaration.SendSql+"("+Q(c.Key.Name)+")"));
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+fields+" FROM ONLY "+Name(scope.Physical.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var values=ImmutableArray.CreateBuilder<NativeScalarValue>(scope.Physical.Columns.Length);
            for(int i=0;i<scope.Physical.Columns.Length;i++)
            {
                if(r.IsDBNull(i)){values.Add(NativeScalarValue.Null);bytes+=5;}
                else{var b=r.GetFieldValue<byte[]>(i);bytes+=b.Length+5L;values.Add(NativeScalarValue.NativeBytes(b.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(values.ToImmutable());
        }
        try
        {
            var cells=rows.ToImmutable();var witness=NativeScalarWitness.Capture(scope.Effect.Table.Columns.Select(c=>c.Scalar).ToImmutableArray(),cells,
                mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
            return new(scope.Physical.RelationOid,scope.Effect.Table.MetadataSha256,cells,true,BroadFillHash(new{scope.Effect.Table.MetadataSha256,witness}));
        }
        catch(PlanBlockedException){return null;}
    }
}
