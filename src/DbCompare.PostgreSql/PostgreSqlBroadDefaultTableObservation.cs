using System.Text;
using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record BroadDefaultNativeTable(BroadAppendScope Scope,E.Table Effect,ImmutableArray<BroadDefaultColumnObservation> Defaults);
    private const string BroadDefaultTableScopeSql="""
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
    AND a.attidentity='' AND a.attgenerated=''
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
), expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (
 SELECT 'pg_class'::regclass::oid,oid,0,'pg_namespace'::regclass::oid,relnamespace,0,'n'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,reltype,0,'pg_class'::regclass::oid,oid,0,'i'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,typarray,0,'pg_type'::regclass::oid,reltype,0,'i'::"char" FROM t
 UNION ALL SELECT 'pg_class'::regclass::oid,reltoastrelid,0,'pg_class'::regclass::oid,oid,0,'i'::"char" FROM t WHERE reltoastrelid<>0
 UNION ALL SELECT 'pg_attrdef'::regclass::oid,d.oid,0,'pg_class'::regclass::oid,d.adrelid,d.adnum::int,'a'::"char" FROM pg_catalog.pg_attrdef d JOIN t ON t.oid=d.adrelid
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

    internal static async Task<BroadAppendScope?> ObserveBroadDefaultTableScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long oid,file,row,array,toastOid;int count;
        await using(var q=new NpgsqlCommand(BroadDefaultTableScopeSql,db,tx){CommandTimeout=45})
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

    private static async Task<string> BroadDefaultRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,BroadAppendScope native,int originalColumnCount,bool toastTransition,bool normalizeNew,ImmutableArray<BroadDefaultColumnObservation> defaults,int? futureOrdinal,CancellationToken ct)
    {
        var count=0;long bytes=0;var hashes=new List<string>();
        var created=toastTransition&&normalizeNew&&native.Toast is {} t?new[]{t.Oid,t.IndexOid}:Array.Empty<long>();
        var normalizedDefaults=defaults.Where(x=>x.Current is not null&&((futureOrdinal is int pos&&x.Ordinal==pos)||(normalizeNew&&futureOrdinal is null&&x.Ordinal>originalColumnCount)))
            .Select(x=>x.Current!.Native.Oid).ToArray();
        const string allToast="""
SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname='pg_toast' AND NOT(c.oid::bigint=ANY(@tables)) AND (EXISTS(
 SELECT 1 FROM pg_class p JOIN pg_namespace own ON own.oid=p.relnamespace WHERE p.reltoastrelid=c.oid AND own.nspname NOT IN('pg_catalog','information_schema') AND own.nspname !~ '^pg_')
 OR EXISTS(SELECT 1 FROM pg_index i JOIN pg_class p ON p.reltoastrelid=i.indrelid JOIN pg_namespace own ON own.oid=p.relnamespace WHERE i.indexrelid=c.oid AND own.nspname NOT IN('pg_catalog','information_schema') AND own.nspname !~ '^pg_'))
""";
        var allToastAttributes=allToast.Replace("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace","SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace",StringComparison.Ordinal);
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p").Append(allToast).Append(allToastAttributes))
        {
            var sql=template switch
            {
                _ when template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace",StringComparison.Ordinal)&&template!=allToast
                    =>template.Replace("to_jsonb(c)::text",toastTransition?
                       "(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-ARRAY['relnatts','reltoastrelid'] ELSE to_jsonb(c) END)::text":
                       "(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-'relnatts' ELSE to_jsonb(c) END)::text",StringComparison.Ordinal),
                _ when template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)&&template!=allToastAttributes
                    =>futureOrdinal is not null?template.Replace("to_jsonb(a)::text","(CASE WHEN a.attrelid::bigint=@selected AND a.attnum=@future THEN to_jsonb(a)-ARRAY['atthasdef','attoptions'] ELSE to_jsonb(a) END)::text",StringComparison.Ordinal):
                    template+" AND NOT(a.attrelid::bigint=@selected AND a.attnum>@original)",
                "SELECT to_jsonb(a)::text FROM pg_attrdef a"=>"SELECT to_jsonb(a)::text FROM pg_attrdef a WHERE NOT(a.oid::bigint=ANY(@defaults))",
                _ when template.StartsWith("SELECT to_jsonb(d)::text FROM pg_depend d ",StringComparison.Ordinal)
                    =>template[..^1]+" OR (d.classid='pg_attrdef'::regclass AND d.objid::bigint=ANY(@defaults)))",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",native.RelationOid);
            if(sql.Contains("@future",StringComparison.Ordinal))q.Parameters.AddWithValue("future",futureOrdinal!.Value);
            if(sql.Contains("@defaults",StringComparison.Ordinal))q.Parameters.AddWithValue("defaults",normalizedDefaults);
            if(sql.Contains("@original",StringComparison.Ordinal))q.Parameters.AddWithValue("original",originalColumnCount);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",created);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireBroadDefault(!r.IsDBNull(0)&&++count<=65536,"pg_broad_default_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireBroadDefault(bytes<=16*1024*1024,"pg_broad_default_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }

    private static void RequireBroadDefault(bool value,string code)
    {if(!value)throw new PlanBlockedException(code,"Exact broad PostgreSQL DEFAULT native proof required. Recompare.");}
    internal static async Task<BroadDefaultNativeTable?> ReadBroadDefaultTable(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CatalogSnapshot catalog,int? originalCount,
        bool toastTransition,bool normalizeNew,int? futureOrdinal,CancellationToken ct)
    {
        var scope=await ObserveBroadDefaultTableScope(db,tx,table,ct);if(scope is null)return null;
        var original=originalCount??scope.Columns.Length;
        if(original<1||original>scope.Columns.Length||scope.Columns.Length-original>64)return null;
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);
        var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        var owner=scope.Environment.Owner;var objects=catalog.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(!objects.TryGetValue(table.Id,out var tr)||!tr.Supported||Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
           !objects.TryGetValue(schema.Id,out var sr)||!sr.Supported||!objects.TryGetValue(tp.Id,out var tpr)||!objects.TryGetValue(sp.Id,out var spr)||
           Parse<PermissionDef>(tpr.Definition)!=new PermissionDef("Table",owner,null)||Parse<PermissionDef>(spr.Definition)!=new PermissionDef("Schema",owner,null)||
           SafeTypeEnvironment(catalog) is not {ServerVersionNum:170012,HasActiveEventTriggers:false}||OwnerRole(catalog,owner) is not {} role)return null;
        var children=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(children.Length!=scope.Columns.Length||children.Any(o=>o.Key.Kind!=ObjectKind.Column||!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return null;
        var ids=children.Select(o=>o.Id).Append(table.Id).ToHashSet(StringComparer.Ordinal);
        if(catalog.Objects.Any(o=>!ids.Contains(o.Id)&&o.Id!=tp.Id&&o.Dependencies.Any(ids.Contains)))return null;
        var defaults=ImmutableArray.CreateBuilder<BroadDefaultColumnObservation>();var columns=ImmutableArray.CreateBuilder<E.Column>();
        foreach(var c in scope.Columns)
        {
            if(!objects.TryGetValue(c.Key.Id,out var obj))return null;var def=Parse<ColumnDef>(obj.Definition);
            var actual=await ObserveBroadDefaultColumn(db,tx,c.Key,c.Native,ct,captureRevision:futureOrdinal==c.Ordinal);
            if(actual is null||actual.TableOid!=scope.RelationOid||actual.Ordinal!=c.Ordinal||actual.Nullable!=c.Nullable||actual.AttributeVersion!=c.AttributeVersion||
               def!=new ColumnDef(c.Ordinal,c.Declaration.Canonical,"pg_catalog",!c.Nullable,actual.Current?.Native.DeparsedExpression,"","",null,null,false,c.Native.Native.Storage,c.Native.Native.Storage,"",-1,null,true,0))return null;
            var scalar=NativeScalarContract.ValidateColumn(new NativeScalarColumn(c.Key,c.Ordinal,c.Declaration.Type,c.Nullable,ModelJson.Hash(obj.Definition)));
            columns.Add(new(scalar,c.Native,actual.Current,actual.Historical,actual.AttributeVersion,actual.AttributeSha256,true,false,false,false,false,actual.TupleRevision,actual.DefaultRevision));
            defaults.Add(actual);
        }
        var native=defaults.ToImmutable();var cols=columns.ToImmutable();
        var raw=await BroadDefaultRawDigest(db,tx,scope,original,toastTransition,normalizeNew,native,futureOrdinal,ct);
        var logical=ModelJson.Hash(ModelJson.Serialize(new{tr.Definition,Schema=sr.Definition}));
        var perms=ModelJson.Hash(ModelJson.Serialize(new{Table=tpr.Definition,Schema=spr.Definition,role}));
        var metadata=ModelJson.Hash(ModelJson.Serialize(new{scope,cols,native,catalog.Fingerprint,raw,logical,perms}));
        var effect=new E.Table(table,scope.Environment.Database.Cluster,scope.Environment.Database.Oid,scope.Environment.NamespaceOid,scope.RelationOid,scope.FileNode,scope.RowTypeOid,scope.ArrayTypeOid,
            owner,cols,true,false,170012,logical,raw,perms,metadata);
        return new(scope,effect,native);
    }

    internal static async Task<E.Rows?> ReadBroadDefaultRows(NpgsqlConnection db,NpgsqlTransaction tx,BroadDefaultNativeTable table,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db)||table.Scope.Columns.IsDefaultOrEmpty)return null;
        var fields=table.Scope.Columns.Select(c=>c.Declaration.SendSql+"("+Q(c.Key.Name)+")");
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+string.Join(", ",fields)+" FROM ONLY "+Name(table.Scope.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var reader=await q.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var cells=ImmutableArray.CreateBuilder<NativeScalarValue>(table.Scope.Columns.Length);
            for(int i=0;i<table.Scope.Columns.Length;i++)
            {
                if(reader.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;}
                else{var v=reader.GetFieldValue<byte[]>(i);bytes+=v.Length+5L;cells.Add(NativeScalarValue.NativeBytes(v.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(cells.ToImmutable());
        }
        var observed=rows.ToImmutable();
        var witness=NativeScalarWitness.Capture(table.Effect.Columns.Select(c=>c.Scalar).ToImmutableArray(),observed,
            mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
        return new(table.Scope.RelationOid,table.Effect.MetadataSha256,observed,true,ModelJson.Hash(ModelJson.Serialize(new{table.Effect.MetadataSha256,witness})));
    }
}
