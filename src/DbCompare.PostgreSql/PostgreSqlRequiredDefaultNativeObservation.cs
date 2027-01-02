using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using DbCompare.Core;
using Npgsql;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool RequiredDefaultNativeGatePassed=>false;
    // Independent heap scope. Exact attrdef auto-dependencies are the only
    // addition to the known nullable append relation/row/array graph.
    private const string RequiredDefaultScopeSql="""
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
    a.attnum<=c.relnatts AND a.atttypid=23 AND p.typnamespace='pg_catalog'::regnamespace AND p.oid=23 AND p.typname='int4'
    AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0 AND p.typcategory='N'
    AND a.atttypmod=-1 AND a.attndims=0 AND a.attcollation=0 AND NOT a.attisdropped AND a.attacl IS NULL
    AND a.atthasdef=(EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef d WHERE d.adrelid=c.oid AND d.adnum=a.attnum))
    AND a.atthasmissing=(a.attmissingval IS NOT NULL) AND a.attidentity='' AND a.attgenerated=''
    AND a.attislocal AND a.attinhcount=0 AND (a.attstattarget IS NULL OR a.attstattarget=-1)
    AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage='p' AND p.typstorage='p' AND a.attcompression=''),false))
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
 UNION ALL SELECT 'pg_attrdef'::regclass::oid,d.oid,0,'pg_class'::regclass::oid,t.oid,d.adnum::int,'a'::"char" FROM t JOIN pg_catalog.pg_attrdef d ON d.adrelid=t.oid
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

    internal sealed record RequiredDefaultNative(IdentityEnvironment Environment,EndpointIdentity Endpoint,E.Table Table);
    // This fresh raw physical observation is taken by the separate target
    // reader after the writer's table lock. No target relation scan, deparse
    // or name-to-relation lock is performed by this observer.
    internal sealed record RequiredDefaultLockedRaw(IdentityEnvironment Environment,EndpointIdentity Endpoint,
        long RelationOid,long FileNode,long RowTypeOid,long ArrayTypeOid,int ColumnCount,string FullRawDigest);
    internal static bool MatchesRequiredDefaultLockedRaw(RequiredDefaultNative expected,RequiredDefaultLockedRaw actual)=>
        expected.Environment==actual.Environment&&expected.Endpoint==actual.Endpoint&&
        expected.Table.RelationOid==actual.RelationOid&&expected.Table.RelationFileNode==actual.FileNode&&
        expected.Table.RowTypeOid==actual.RowTypeOid&&expected.Table.ArrayTypeOid==actual.ArrayTypeOid&&
        expected.Table.ColumnCount==actual.ColumnCount&&NativeScalarContract.IsDigest(actual.FullRawDigest)&&
        expected.Table.OtherRawMetadataSha256==actual.FullRawDigest;

    private static async Task<RequiredDefaultLockedRaw?> ReadRequiredDefaultLockedRaw(NpgsqlConnection db,NpgsqlTransaction tx,
        ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        long oid,file,row,array;int count;
        await using(var q=new NpgsqlCommand(RequiredDefaultScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);
            if(await r.ReadAsync(ct)||count is <1 or >40)return null;
        }
        // Matching count plus this unmodified pre-dispatch ledger includes all
        // selected attributes, pg_attver, missing values, raw default trees,
        // owner/ACL, all dependency edges and unselected catalog records.
        var raw=await RequiredDefaultRawDigest(db,tx,oid,count,Array.Empty<long>(),ct);
        return new(env,new(db.Host+":"+db.Port,db.Database),oid,file,row,array,count,raw);
    }

    private static string RequiredHash(object o)=>ModelJson.Hash(ModelJson.Serialize(o));

    private static async Task<string> RequiredDefaultRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,long relation,int original,
        long[] newDefaults,CancellationToken ct)
    {
        var count=0;long bytes=0;var hashes=new List<string>();
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p"))
        {
            var sql=template switch
            {
                _ when template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace",StringComparison.Ordinal)
                    =>template.Replace("to_jsonb(c)::text","(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-'relnatts' ELSE to_jsonb(c) END)::text",StringComparison.Ordinal),
                _ when template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)
                    =>template+" AND NOT(a.attrelid::bigint=@selected AND a.attnum>@original)",
                "SELECT to_jsonb(a)::text FROM pg_attrdef a"=>"SELECT to_jsonb(a)::text FROM pg_attrdef a WHERE NOT(a.oid::bigint=ANY(@newdefaults))",
                _ when template.StartsWith("SELECT to_jsonb(d)::text FROM pg_depend d ",StringComparison.Ordinal)
                    =>template[..^1]+" OR (d.classid='pg_attrdef'::regclass AND d.objid::bigint=ANY(@newdefaults)))",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",relation);
            if(sql.Contains("@original",StringComparison.Ordinal))q.Parameters.AddWithValue("original",original);
            if(sql.Contains("@newdefaults",StringComparison.Ordinal))q.Parameters.AddWithValue("newdefaults",newDefaults);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",Array.Empty<long>());
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireRequiredDefault(!r.IsDBNull(0)&&++count<=65536,"pg_required_default_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireRequiredDefault(bytes<=16*1024*1024,"pg_required_default_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(RequiredHash(rows.Order(StringComparer.Ordinal).ToArray()));
        }
        return RequiredHash(hashes);
    }

    internal static async Task<RequiredDefaultNative?> ReadRequiredDefaultNative(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,
        CatalogSnapshot catalog,int? originalCount,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        long oid,file,row,array;int count;
        await using(var q=new NpgsqlCommand(RequiredDefaultScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);
            if(await r.ReadAsync(ct))return null;
        }
        var original=originalCount??count;
        if(original<1||original>count||count-original>8||original>40)return null;
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
        var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);
        var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        var objects=catalog.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(!objects.TryGetValue(table.Id,out var tr)||!tr.Supported||Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
            !objects.TryGetValue(schema.Id,out var sr)||!sr.Supported||!objects.TryGetValue(tp.Id,out var tpr)||!objects.TryGetValue(sp.Id,out var spr)||
            Parse<PermissionDef>(tpr.Definition)!=new PermissionDef("Table",env.Owner,null)||Parse<PermissionDef>(spr.Definition)!=new PermissionDef("Schema",env.Owner,null)||
            SafeTypeEnvironment(catalog) is not {ServerVersionNum:170012,HasActiveEventTriggers:false}||OwnerRole(catalog,env.Owner) is null)return null;
        var cols=ImmutableArray.CreateBuilder<E.Column>();
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,a.attoptions,to_jsonb(a)::text,d.oid::bigint,d.adbin::text,
 pg_catalog.pg_get_expr(d.adbin,d.adrelid,true),to_jsonb(d)::text,a.atthasmissing,a.attmissingval::text
FROM pg_catalog.pg_attribute a LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
WHERE a.attrelid=@oid::oid AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("oid",oid);
            await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(3)?null:r.GetFieldValue<string[]>(3));if(version is null)return null;
                var name=r.GetString(0);var pos=r.GetInt32(1);var key=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
                if(pos!=cols.Count+1||!objects.TryGetValue(key.Id,out var obj)||!obj.Supported||!obj.Dependencies.SequenceEqual([table.Id]))return null;
                var def=Parse<ColumnDef>(obj.Definition);var literalText=r.IsDBNull(7)?null:r.GetString(7);
                if(!OrdinaryDefaultColumn(def)||def.Position!=pos||def.NotNull!=r.GetBoolean(2)||def.Default!=literalText||
                    !catalog.CoverageLimits.Contains(IndependentDefaultColumnEvidence(key),StringComparer.Ordinal))return null;
                E.NativeDefault? d=null;
                if(!r.IsDBNull(5))
                {
                    if(r.IsDBNull(6)||r.IsDBNull(7)||r.IsDBNull(8)||OrdinaryTableComponents.DecodeNativeInt4Constant(r.GetString(6)) is not int literal)return null;
                    var canonical=literal<0?"'"+literal.ToString(CultureInfo.InvariantCulture)+"'::integer":literal.ToString(CultureInfo.InvariantCulture);
                    if(literalText!=canonical)return null;
                    d=new(checked((uint)r.GetInt64(5)),literal,canonical,r.GetString(6),ModelJson.Hash(r.GetString(8)));
                }
                else if(!r.IsDBNull(6)||!r.IsDBNull(7)||!r.IsDBNull(8))return null;
                var rawMissing=r.IsDBNull(10)?null:r.GetString(10);
                if(!TryAddDefaultMissingLiteral(r.GetBoolean(9),rawMissing,out var missing))return null;
                var scalar=NativeScalarContract.ValidateColumn(new(key,pos,new(Engine.PostgreSql,NativeScalarKind.Int),!def.NotNull,ModelJson.Hash(obj.Definition)));
                cols.Add(new(scalar,23,-1,true,false,false,false,false,version.Value,ModelJson.Hash(r.GetString(4)),d,new(r.GetBoolean(9),missing,rawMissing)));
            }
        }
        if(cols.Count!=count)return null;
        var columnKeys=cols.Select(c=>c.Scalar.Key.Id).ToHashSet(StringComparer.Ordinal);
        var tableChildren=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(tableChildren.Length!=count||tableChildren.Any(c=>!columnKeys.Contains(c.Id)))return null;
        var nativeColumns=cols.ToImmutable();
        // Exclude only separately observed new attrdef IDs and attribute ordinals,
        // not the old historical records or arbitrary catalogue extras.
        var defaults=nativeColumns.Skip(original).Where(c=>c.CurrentDefault is not null).Select(c=>(long)c.CurrentDefault!.Oid).ToArray();
        var raw=await RequiredDefaultRawDigest(db,tx,oid,original,defaults,ct);
        var logical=RequiredHash(new{Table=tr,Schema=sr,TablePermission=tpr,SchemaPermission=spr,Owner=OwnerRole(catalog,env.Owner)});
        var permission=RequiredHash(new{TablePermission=tpr,SchemaPermission=spr,Owner=OwnerRole(catalog,env.Owner),Raw=raw});
        var full=RequiredHash(new{env,oid,file,row,array,count,nativeColumns,raw,logical,permission});
        var nativeTable=new E.Table(table,ulong.Parse(env.Database.Cluster,CultureInfo.InvariantCulture),checked((uint)env.Database.Oid),
            checked((uint)env.NamespaceOid),checked((uint)oid),checked((uint)file),checked((uint)row),checked((uint)array),env.Owner,count,nativeColumns,
            true,true,false,170012,logical,raw,permission,full);
        return new(env,new(db.Host+":"+db.Port,db.Database),nativeTable);
    }

    internal static async Task<E.RowCapture?> ReadRequiredDefaultRows(NpgsqlConnection db,NpgsqlTransaction tx,RequiredDefaultNative native,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||native.Table.Columns.IsDefaultOrEmpty||native.Table.Columns.Length>40)return null;
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();
        var fields=string.Join(", ",native.Table.Columns.Select(c=>Q(c.Scalar.Key.Name)));
        await using var q=new NpgsqlCommand("SELECT "+fields+" FROM ONLY "+Name(native.Table.Key)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;
            var cells=ImmutableArray.CreateBuilder<NativeScalarValue>(native.Table.ColumnCount);
            for(int i=0;i<native.Table.ColumnCount;i++)cells.Add(r.IsDBNull(i)?NativeScalarValue.Null:NativeScalarValue.Integer(r.GetInt32(i)));
            rows.Add(cells.ToImmutable());
        }
        var values=rows.ToImmutable();
        var witness=NativeScalarWitness.Capture(native.Table.Columns.Select(c=>c.Scalar).ToImmutableArray(),values);
        return new(native.Table.RelationOid,native.Table.NativeEvidenceSha256,values,true,RequiredHash(new{native.Table.NativeEvidenceSha256,witness}));
    }
}
