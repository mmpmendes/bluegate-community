using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlBroadDirectNullability;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool BroadDirectNullNativeGatePassed=>false;
    private static string BroadNullHash(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    // Reuse the complete broad-append type/send and internal TOAST
    // proof, with explicitly retained native ACL/owner edges.
    private const string BroadDirectScopeSql="""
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
  AND NOT(d.refclassid='pg_authid'::regclass AND ((d.objsubid=0 AND d.refobjid=t.relowner AND d.deptype='o') OR (d.classid='pg_class'::regclass AND d.objid=t.oid AND d.objsubid BETWEEN 0 AND t.relnatts AND d.deptype='a' AND EXISTS(SELECT 1 FROM pg_roles rr WHERE rr.oid=d.refobjid)))))
""";
    internal static async Task<(BroadAppendScope Native,ImmutableArray<PostgreSqlCatalogTupleRevision> Revisions)?> ObserveBroadDirectScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long oid,file,row,array,toastOid;int count;
        await using(var q=new NpgsqlCommand(BroadDirectScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);toastOid=r.GetInt64(5);
            if(await r.ReadAsync(ct))return null;
        }
        var toast=toastOid==0?null:await ObserveBroadAppendToast(db,tx,oid,toastOid,ct);if(toastOid!=0&&toast is null)return null;
        var columns=ImmutableArray.CreateBuilder<BroadAppendColumn>();
        var revisions=ImmutableArray.CreateBuilder<PostgreSqlCatalogTupleRevision>();
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,p.oid::bigint,n.nspname,p.typname,a.atttypmod,pg_catalog.format_type(a.atttypid,a.atttypmod),
 p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,a.attcollation::bigint,a.attoptions,
 co.oid::bigint,cn.nspname,co.collname,co.collprovider::text,co.collencoding,co.collisdeterministic,
 to_jsonb(co)->>'colllocale',co.collcollate,co.collctype,to_jsonb(co)->>'collicurules',co.collversion,
 pg_catalog.pg_encoding_to_char(d.encoding),d.datlocprovider::text,d.datcollate,d.datctype,to_jsonb(d)->>'datlocale',to_jsonb(d)->>'daticurules',
 d.datcollversion,pg_catalog.pg_database_collation_actual_version(d.oid),
 f.oid::bigint,fn.nspname,f.proname,f.proargtypes[0]::bigint,f.prorettype::bigint,(f.oid<16384 AND f.pronargs=1 AND NOT f.proretset AND f.proisstrict AND f.provolatile IN('i','s')),
 to_jsonb(a)::text,to_jsonb(p)::text,to_jsonb(f)::text,a.xmin::text,a.ctid::text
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
                if(PostgreSqlCatalogTupleRevision.Parse(r.GetString(42),r.GetString(43)) is not {} revision)return null;
                revisions.Add(revision);
                columns.Add(new(key,r.GetInt32(1),!r.GetBoolean(2),observation,declared,version.Value,sha));
            }
        }
        return count==columns.Count?(new BroadAppendScope(env,new(db.Host+":"+db.Port,db.Database),table,oid,file,row,array,toast,columns.ToImmutable()),revisions.ToImmutable()):null;
    }

    internal static async Task<B.Scope?> ReadBroadDirectScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey selected,CatalogSnapshot catalog,CancellationToken ct)
    {
        if(selected.Kind!=ObjectKind.Column||selected.Parent is null||!ValidIdentityName(selected.Name))return null;
        var table=new ObjectKey(ObjectKind.Table,selected.Schema,selected.Parent);var observed=await ObserveBroadDirectScope(db,tx,table,ct);
        if(observed is not {} actual||actual.Native.Columns.Count(c=>c.Key==selected)!=1)return null;var native=actual.Native;
        var obj=catalog.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        if(!obj.TryGetValue(table.Id,out var tr)||!tr.Supported||Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
            !obj.TryGetValue(schema.Id,out var sr)||!sr.Supported||!obj.TryGetValue(tp.Id,out var tpr)||!obj.TryGetValue(sp.Id,out var spr)||
            Parse<PermissionDef>(tpr.Definition).Owner!=native.Environment.Owner||Parse<PermissionDef>(spr.Definition).Owner!=native.Environment.Owner||
            OwnerRole(catalog,native.Environment.Owner) is null)return null;
        var children=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(children.Count(c=>c.Key.Kind==ObjectKind.Column)!=native.Columns.Length||children.Any(c=>c.Key.Kind is not(ObjectKind.Column or ObjectKind.Permission)))return null;
        foreach(var col in native.Columns)
        {
            if(!obj.TryGetValue(col.Key.Id,out var c)||!c.Supported||!c.Dependencies.SequenceEqual([table.Id]))return null;
            var d=Parse<ColumnDef>(c.Definition);
            if(d.Position!=col.Ordinal||d.Type!=col.Declaration.Canonical||d.TypeSchema!="pg_catalog"||d.NotNull==col.Nullable||
                d.Default is not null||d.Identity!=""||d.Generated!=""||d.Collation is not null||d.CollationSchema is not null||
                d.Storage!=col.Native.Native.Storage||d.TypeStorage!=col.Native.Native.Storage||d.Compression!=""||d.StatisticsTarget!=-1||d.Options is not null||!d.IsLocal||d.InheritanceCount!=0)return null;
        }
        var logical=BroadNullHash(new{Table=tr,Schema=sr,TablePermission=tpr,SchemaPermission=spr,Owner=OwnerRole(catalog,native.Environment.Owner),
            Columns=children.OrderBy(o=>o.Id,StringComparer.Ordinal).Select(o=>o.Key==selected?o with{Definition=ModelJson.Serialize(Parse<ColumnDef>(o.Definition) with{NotNull=false})}:o)});
        var raw=await NullRawDigest(db,tx,checked((uint)native.RelationOid),native.Columns.Single(c=>c.Key==selected).Ordinal,checked((uint)(native.Toast?.Oid??0)),ct);
        var permission=BroadNullHash(new{TablePermission=tpr,SchemaPermission=spr,ColumnPermissions=children.Where(o=>o.Key.Kind==ObjectKind.Permission).OrderBy(o=>o.Id,StringComparer.Ordinal),Raw=raw});
        return new(native,selected,logical,raw,permission,actual.Revisions);
    }

    // ACL capture needs the exact relation and ordered column identities.
    // This view adapts observed native type data, not direct-nullability
    // eligibility; the broad descriptor remains independently validated.
    private static NullNativeScope BroadNullAclScope(B.Scope s)
    {
        var native=s.Native;
        var cols=native.Columns.Select(c=>
        {
            var n=c.Native.Native;var col=n.Collation is {} l?new N.Collation(l.Oid,l.Schema,l.Name,l.Provider,l.Encoding,l.Deterministic,l.DatabaseEncoding,
                l.DatabaseProvider,l.DatabaseCollate,l.DatabaseCType,l.DatabaseLocale,l.DatabaseIcuRules,l.DatabaseCatalogVersion,l.DatabaseActualVersion,BroadNullHash(l)):null;
            var actual=new N.NativeType(n.Oid,n.Schema,n.Name,n.Typmod,n.FormatType,n.Length,n.ByValue,n.Storage,n.TypeCollationOid,n.AttributeCollationOid,col);
            return new NullNativeColumn(new(c.Key,c.Ordinal,c.Declaration.Type,c.Nullable,c.NativeSha256),actual,c.AttributeVersion,c.NativeSha256);
        }).ToImmutableArray();
        return new(native.Environment,native.Endpoint,native.Table,s.Selected,checked((uint)native.RelationOid),checked((uint)native.FileNode),
            checked((uint)native.RowTypeOid),checked((uint)native.ArrayTypeOid),checked((uint)(native.Toast?.Oid??0)),cols,s.LogicalShape,
            cols.Single(c=>c.Scalar.Key==s.Selected).Scalar.NativeDefinitionSha256,s.OtherRaw,s.PermissionRaw);
    }
    internal static Task<N.Privileges?> ReadBroadNullPrivileges(NpgsqlConnection db,NpgsqlTransaction tx,B.Scope scope,CancellationToken ct)
        =>ReadNullPrivileges(db,tx,BroadNullAclScope(scope),ct);

    internal static async Task<B.Rows?> ReadBroadNullRows(NpgsqlConnection db,NpgsqlTransaction tx,B.Scope scope,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||scope.Native.Columns.IsDefaultOrEmpty)return null;
        var cols=BroadAppendColumns(scope.Native,scope.Native.Columns.Length);var ordinal=cols.Single(c=>c.Key==scope.Selected).Ordinal-1;
        var select=string.Join(", ",scope.Native.Columns.Select(c=>c.Declaration.SendSql+"("+Q(c.Key.Name)+")"));
        var rows=new List<ImmutableArray<NativeScalarValue>>();long bytes=0;int nulls=0;
        await using var q=new NpgsqlCommand("SELECT "+select+" FROM ONLY "+Name(scope.Native.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var cells=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<cols.Length;i++)
            {
                if(r.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;if(i==ordinal)nulls++;}
                else{var v=r.GetFieldValue<byte[]>(i);bytes+=v.Length+5L;cells.Add(NativeScalarValue.NativeBytes(v.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(cells.ToImmutable());
        }
        try
        {
            var witness=NativeScalarWitness.Capture(cols,rows,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
            return new(B.ScopeDigest(scope),witness,nulls,BroadNullHash(new{witness,nulls,Scope=B.ScopeDigest(scope)}));
        }
        catch(PlanBlockedException){return null;}
    }
}
