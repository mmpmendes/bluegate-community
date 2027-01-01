using System.Collections.Immutable;
using Npgsql;
using DbCompare.Core;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed independent ordinary heap widening, including bounded native
    // numeric and temporal precision. No default, missing value, dependency, identity, custom
    // collation or special table is assumed safe by type compatibility.
    internal static bool ScalarWidenNativeGatePassed=>false;
    internal sealed record ScalarWidenScope(IdentityEnvironment Environment,EndpointIdentity Endpoint,ObjectKey Table,uint RelationOid,uint FileNode,uint RowTypeOid,uint ArrayTypeOid,ImmutableArray<W.Observation> Columns);
    private const string ScalarWidenScopeSql="""
WITH t AS (
 SELECT c.*,n.nspowner,n.nspname,rt.typarray,rt.typname AS rowname,ar.typname AS arrayname
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
 AND c.relowner=n.nspowner AND c.relacl IS NULL AND c.relpersistence='p'
 AND c.relam=(SELECT oid FROM pg_catalog.pg_am WHERE amname='heap' AND oid<16384)
 AND c.reltablespace=0 AND c.reloptions IS NULL AND c.relreplident='d' AND c.reltoastrelid=0 AND c.relfilenode>0
 AND c.relnatts BETWEEN 1 AND 32 AND NOT c.relispartition AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity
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
    a.attnum<=c.relnatts AND a.atttypid IN(20,21,23,1043,1700,1083,1114,1184) AND p.typnamespace='pg_catalog'::regnamespace
    AND ((p.oid=20 AND p.typname='int8') OR (p.oid=21 AND p.typname='int2') OR (p.oid=23 AND p.typname='int4') OR (p.oid=1043 AND p.typname='varchar') OR (p.oid=1700 AND p.typname='numeric') OR (p.oid=1083 AND p.typname='time') OR (p.oid=1114 AND p.typname='timestamp') OR (p.oid=1184 AND p.typname='timestamptz'))
    AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0 AND ((p.oid=1043 AND p.typcategory='S') OR (p.oid IN(20,21,23,1700) AND p.typcategory='N') OR (p.oid IN(1083,1114,1184) AND p.typcategory='D'))
    AND ((p.oid=1043 AND a.atttypmod BETWEEN 5 AND 10485764 AND a.attcollation=100) OR (p.oid IN(20,21,23) AND a.atttypmod=-1 AND a.attcollation=0) OR (p.oid=1700 AND a.atttypmod>=4 AND a.attcollation=0) OR (p.oid IN(1083,1114,1184) AND a.atttypmod BETWEEN 0 AND 6 AND a.attcollation=0)) AND a.attndims=0 AND NOT a.attisdropped AND a.attacl IS NULL
    AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attmissingval IS NULL AND a.attidentity='' AND a.attgenerated=''
    AND a.attislocal AND a.attinhcount=0 AND (a.attstattarget IS NULL OR a.attstattarget=-1)
    AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage=p.typstorage AND ((p.oid=1043 AND p.typstorage='x') OR (p.oid=1700 AND p.typstorage='m') OR (p.oid IN(20,21,23,1083,1114,1184) AND p.typstorage='p')) AND a.attcompression=''
    AND (p.oid NOT IN(1700,1083,1114,1184) OR EXISTS(SELECT 1 FROM pg_catalog.pg_proc f
      WHERE f.oid=p.typsend AND f.oid<16384 AND f.pronamespace='pg_catalog'::regnamespace
      AND f.pronargs=1 AND f.proargtypes[0]=p.oid AND f.prorettype=17 AND NOT f.proretset
      AND f.proisstrict AND f.provolatile IN('i','s')
      AND f.proname=CASE p.oid WHEN 1700 THEN 'numeric_send' WHEN 1083 THEN 'time_send'
          WHEN 1114 THEN 'timestamp_send' WHEN 1184 THEN 'timestamptz_send' END))),false))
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

    internal static async Task<ScalarWidenScope?> ReadScalarWidenScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null||!ulong.TryParse(env.Database.Cluster,out var cluster)||env.Database.Oid>uint.MaxValue||env.NamespaceOid>uint.MaxValue)return null;
        uint oid,file,row,array;int count;
        await using(var q=new NpgsqlCommand(ScalarWidenScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=checked((uint)r.GetInt64(0));file=checked((uint)r.GetInt64(1));row=checked((uint)r.GetInt64(2));array=checked((uint)r.GetInt64(3));count=r.GetInt32(4);
            if(await r.ReadAsync(ct))return null;
        }
        var cols=ImmutableArray.CreateBuilder<W.Observation>();
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,p.oid::bigint,n.nspname,p.typname,a.atttypmod,pg_catalog.format_type(a.atttypid,a.atttypmod),
 p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,a.attcollation::bigint,a.attoptions,
 a.attstorage::text,a.attcompression::text,COALESCE(a.attstattarget,-1),a.attislocal,a.attinhcount,
 co.oid::bigint,cn.nspname,co.collname,co.collprovider::text,co.collencoding,co.collisdeterministic,
 to_jsonb(co)->>'colllocale',co.collcollate,co.collctype,to_jsonb(co)->>'collicurules',co.collversion,
 pg_catalog.pg_encoding_to_char(d.encoding),d.datlocprovider::text,d.datcollate,d.datctype,to_jsonb(d)->>'datlocale',to_jsonb(d)->>'daticurules',
 d.datcollversion,pg_catalog.pg_database_collation_actual_version(d.oid),to_jsonb(a)::text,to_jsonb(p)::text
FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_type p ON p.oid=a.atttypid JOIN pg_catalog.pg_namespace n ON n.oid=p.typnamespace
LEFT JOIN pg_catalog.pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_catalog.pg_namespace cn ON cn.oid=co.collnamespace
JOIN pg_catalog.pg_database d ON d.datname=current_database()
WHERE a.attrelid=@oid::oid AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("oid",(long)oid);
            await using var r=await q.ExecuteReaderAsync(ct);
            string? S(int i)=>r.IsDBNull(i)?null:r.GetString(i);
            while(await r.ReadAsync(ct))
            {
                var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(13)?null:r.GetFieldValue<string[]>(13));
                if(version is null)return null;
                W.EffectiveCollation? coll=null;
                if(r.GetInt64(12)!=0)
                {
                    if(r.IsDBNull(19)||r.GetInt64(19)!=100||r.GetString(22)!="d"||S(29) is not null)return null;
                    coll=new(checked((uint)r.GetInt64(19)),r.GetString(20),r.GetString(21),r.GetString(22),r.GetInt32(23),r.GetBoolean(24),
                        S(25),S(26),S(27),S(28),S(29),null,r.GetString(30),r.GetString(31),r.GetString(32),r.GetString(33),S(34),S(35),S(36),S(37));
                }
                var native=new W.NativeType(checked((uint)r.GetInt64(3)),r.GetString(4),r.GetString(5),r.GetInt32(6),r.GetString(7),
                    r.GetInt16(8),r.GetBoolean(9),r.GetString(10),checked((uint)r.GetInt64(11)),checked((uint)r.GetInt64(12)),coll);
                var key=new ObjectKey(ObjectKind.Column,table.Schema,r.GetString(0),table.Name);
                if(W.Decode(native) is null||r.GetInt32(1)!=cols.Count+1||!ValidIdentityName(key.Name))return null;
                var raw=ModelJson.Hash(ModelJson.Serialize(new{Attribute=r.GetString(38),Type=r.GetString(39),native}));
                cols.Add(new(key,native,r.GetInt32(1),!r.GetBoolean(2),r.GetString(14),r.GetString(15),r.GetInt32(16),null,r.GetBoolean(17),r.GetInt32(18),
                    false,false,false,false,false,170012,cluster,checked((uint)env.Database.Oid),checked((uint)env.NamespaceOid),oid,file,version.Value,raw));
            }
        }
        return count==cols.Count?new(env,new(db.Host+":"+db.Port,db.Database),table,oid,file,row,array,cols.ToImmutable()):null;
    }

    private static NativeScalarSpec? ScalarWidenSpec(W.NativeType native)
    {
        var shape=W.Decode(native);
        return shape?.Kind switch
        {
            W.Kind.SmallInt=>new(Engine.PostgreSql,NativeScalarKind.SmallInt),
            W.Kind.Int=>new(Engine.PostgreSql,NativeScalarKind.Int),
            W.Kind.BigInt=>new(Engine.PostgreSql,NativeScalarKind.BigInt),
            W.Kind.Numeric=>new(Engine.PostgreSql,NativeScalarKind.Numeric,Precision:shape.Precision,Scale:shape.Scale),
            W.Kind.Time=>new(Engine.PostgreSql,NativeScalarKind.Time,Scale:shape.Scale),
            W.Kind.Timestamp=>new(Engine.PostgreSql,NativeScalarKind.Timestamp,Scale:shape.Scale),
            W.Kind.TimestampTz=>new(Engine.PostgreSql,NativeScalarKind.TimestampTz,Scale:shape.Scale),
            W.Kind.VarChar when native.Collation is {} c=>new(Engine.PostgreSql,NativeScalarKind.VarChar,Length:shape.Length,
                Collation:new(c.Schema,c.Name,c.DatabaseProvider,c.DatabaseCollate+"|"+c.DatabaseCType,c.DatabaseCatalogVersion,c.Deterministic)),
            _=>null
        };
    }

    internal static ImmutableArray<NativeScalarColumn> ScalarWidenColumns(ScalarWidenScope scope)
        =>scope.Columns.Select(c=>NativeScalarContract.ValidateColumn(new NativeScalarColumn(c.Column,c.Position,ScalarWidenSpec(c.Native)!,c.Nullable,c.NativeEvidenceSha256))).ToImmutableArray();

    // Capture every selected-table cell, including unselected siblings,
    // duplicate rows, NULL, raw UTF-8, integers and exact native numeric/temporal wire cells. No CLR decimal/float cast.
    internal static async Task<NativeScalarRowWitness?> ReadScalarWidenRows(NpgsqlConnection db,NpgsqlTransaction tx,ScalarWidenScope scope,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db)||scope.Columns.IsDefaultOrEmpty)return null;
        var columns=ScalarWidenColumns(scope);
        var fields=string.Join(", ",columns.Select(c=>c.Type.Kind switch
        {
            NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt=>Q(c.Key.Name)+"::pg_catalog.int8",
            NativeScalarKind.VarChar=>"pg_catalog.convert_to("+Q(c.Key.Name)+", 'UTF8')",
            NativeScalarKind.Numeric=>"pg_catalog.numeric_send("+Q(c.Key.Name)+")",
            NativeScalarKind.Time=>"pg_catalog.time_send("+Q(c.Key.Name)+")",
            NativeScalarKind.Timestamp=>"pg_catalog.timestamp_send("+Q(c.Key.Name)+")",
            NativeScalarKind.TimestampTz=>"pg_catalog.timestamptz_send("+Q(c.Key.Name)+")",
            _=>throw new PlanBlockedException("pg_scalar_widen_row_type","No native value witness for this type.")
        }));
        var rows=new List<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+fields+" FROM ONLY "+Name(scope.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var cells=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<columns.Length;i++)
            {
                if(r.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;}
                else if(NativeScalarContract.IsInteger(columns[i].Type.Kind)){cells.Add(NativeScalarValue.Integer(r.GetInt64(i)));bytes+=25;}
                else
                {
                    var value=r.GetFieldValue<byte[]>(i);bytes+=value.Length+5L;
                    var cell=columns[i].Type.Kind==NativeScalarKind.VarChar?NativeScalarValue.NativeBytes(value.ToImmutableArray()):
                        PostgreSqlWidenWireValue.Decode(columns[i].Type,value);
                    if(cell is null)return null;cells.Add(cell);
                }
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(cells.ToImmutable());
        }
        try{return NativeScalarWitness.Capture(columns,rows);}catch(PlanBlockedException){return null;}
    }
}
