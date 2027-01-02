using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using DbCompare.Core;
using Npgsql;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool NativeDirectNullabilityGatePassed=>false;
    internal sealed record NullNativeColumn(NativeScalarColumn Scalar,N.NativeType Native,ulong Version,string RawAttribute,PostgreSqlCatalogTupleRevision? TupleRevision=null);
    internal sealed record NullNativeScope(IdentityEnvironment Environment,EndpointIdentity Endpoint,ObjectKey Table,ObjectKey Selected,
        uint RelationOid,uint FileNode,uint RowTypeOid,uint ArrayTypeOid,uint ToastOid,ImmutableArray<NullNativeColumn> Columns,
        string LogicalShape,string SelectedShape,string OtherRaw,string PermissionRaw);
    internal sealed record NullNativeRows(NativeScalarRowWitness All,long SelectedNulls,string Evidence);
    private static string NullHash(object o)=>ModelJson.Hash(ModelJson.Serialize(o));
    private const string NullNativeScopeSql="""
WITH t AS (
 SELECT c.*,n.nspowner,n.nspname,rt.typarray,rt.typname AS rowname,ar.typname AS arrayname
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
 AND c.relowner=n.nspowner AND c.relpersistence='p'
 AND c.relam=(SELECT oid FROM pg_catalog.pg_am WHERE amname='heap' AND oid<16384)
 AND c.reltablespace=0 AND c.reloptions IS NULL AND c.relreplident='d' AND c.relfilenode>0 AND (c.reltoastrelid=0 OR EXISTS(SELECT 1 FROM pg_catalog.pg_class z JOIN pg_catalog.pg_namespace zn ON zn.oid=z.relnamespace WHERE z.oid=c.reltoastrelid AND z.relkind='t' AND zn.nspname='pg_toast' AND z.relowner=c.relowner AND z.relpersistence='p' AND z.relacl IS NULL AND z.relfilenode>0 AND (SELECT count(*) FROM pg_catalog.pg_index zi WHERE zi.indrelid=z.oid AND zi.indisvalid AND zi.indisready AND zi.indislive AND zi.indisunique)=1 AND (SELECT count(*) FROM pg_catalog.pg_index zi WHERE zi.indrelid=z.oid)=1))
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
    a.attnum<=c.relnatts AND a.atttypid IN(20,21,23,16,25) AND p.typnamespace='pg_catalog'::regnamespace
    AND ((p.oid=20 AND p.typname='int8') OR (p.oid=21 AND p.typname='int2') OR (p.oid=23 AND p.typname='int4') OR (p.oid=16 AND p.typname='bool') OR (p.oid=25 AND p.typname='text'))
    AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0 AND ((p.oid=25 AND p.typcategory='S') OR (p.oid=16 AND p.typcategory='B') OR (p.oid IN(20,21,23) AND p.typcategory='N'))
    AND a.atttypmod=-1 AND ((p.oid=25 AND a.attcollation=100) OR (p.oid<>25 AND a.attcollation=0)) AND a.attndims=0 AND NOT a.attisdropped
    AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attmissingval IS NULL AND a.attidentity='' AND a.attgenerated=''
    AND a.attislocal AND a.attinhcount=0 AND (a.attstattarget IS NULL OR a.attstattarget=-1)
    AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage=p.typstorage AND ((p.oid=25 AND p.typstorage='x') OR (p.oid<>25 AND p.typstorage='p')) AND a.attcompression=''),false))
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

    private static async Task<string> NullRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,uint relation,int ordinal,uint toast,CancellationToken ct)
    {
        var hashes=new List<string>();int count=0;long bytes=0;
        // Global raw ledger plus selected heap's internal toast relation and
        // index physical rows. Only selected attnotnull and the independently
        // validated pg_attver-only options are normalized.
        var extra=new[]{
            "SELECT to_jsonb(c)::text FROM pg_class c WHERE c.oid::bigint=@toast OR c.oid IN(SELECT i.indexrelid FROM pg_index i WHERE i.indrelid::bigint=@toast)",
            "SELECT to_jsonb(a)::text FROM pg_attribute a WHERE a.attrelid::bigint=@toast OR a.attrelid IN(SELECT i.indexrelid FROM pg_index i WHERE i.indrelid::bigint=@toast)"};
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p").Concat(extra))
        {
            var sql=template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)?
                template.Replace("to_jsonb(a)::text","(CASE WHEN a.attrelid::bigint=@selected AND a.attnum=@ordinal THEN to_jsonb(a)-ARRAY['attnotnull','attoptions'] ELSE to_jsonb(a) END)::text",StringComparison.Ordinal):template;
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",(long)relation);
            if(sql.Contains("@ordinal",StringComparison.Ordinal))q.Parameters.AddWithValue("ordinal",ordinal);
            if(sql.Contains("@toast",StringComparison.Ordinal))q.Parameters.AddWithValue("toast",(long)toast);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",Array.Empty<long>());
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireNativeNull(!r.IsDBNull(0)&&++count<=65536,"pg_direct_null_raw_scope");
                var text=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(text);
                RequireNativeNull(bytes<=16*1024*1024,"pg_direct_null_raw_scope");rows.Add(ModelJson.Hash(text));
            }
            hashes.Add(NullHash(rows.Order(StringComparer.Ordinal).ToArray()));
        }
        return NullHash(hashes);
    }
    // Native ACL and role observations are acquired from the actual current
    // session; only a separately authenticated owner read is eligible for
    // N.PermissionDigest. Independent metadata readers still capture the
    // identical raw ACL/role ledger.
    internal static Task<N.Privileges?> ReadNullPrivileges(NpgsqlConnection db,NpgsqlTransaction tx,NullNativeScope scope,CancellationToken ct)
        =>ReadNullPrivileges(db,tx,scope.RelationOid,scope.Columns.Single(c=>c.Scalar.Key==scope.Selected).Scalar.Ordinal,ct);
    // The catalog ACL query refers only to the independently observed native
    // relation and ordinal, never to a CLR or common scalar representation.
    private static async Task<N.Privileges?> ReadNullPrivileges(NpgsqlConnection db,NpgsqlTransaction tx,uint relationOid,int ordinal,CancellationToken ct)
    {
        if(relationOid==0||ordinal is <1 or >128)return null;
        uint dbOid,ns,owner,schemaOwner,dbOwner,principal,session;
        bool ownerUsage,schemaUsage,select,update;
        await using(var q=new NpgsqlCommand("""
SELECT d.oid::bigint,n.oid::bigint,c.relowner::bigint,n.nspowner::bigint,d.datdba::bigint,
 current_user::regrole::oid::bigint,session_user::regrole::oid::bigint,
 pg_has_role(current_user,c.relowner,'USAGE'),has_schema_privilege(n.oid,'USAGE'),
 has_table_privilege(c.oid,'SELECT'),has_column_privilege(c.oid,@ordinal::pg_catalog.int2,'UPDATE')
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_database d ON d.datname=current_database()
WHERE c.oid=@oid::oid
""",db,tx){CommandTimeout=20})
        {
            q.Parameters.AddWithValue("oid",(long)relationOid);q.Parameters.AddWithValue("ordinal",ordinal);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            uint U(int i)=>checked((uint)r.GetInt64(i));
            dbOid=U(0);ns=U(1);owner=U(2);schemaOwner=U(3);dbOwner=U(4);principal=U(5);session=U(6);
            ownerUsage=r.GetBoolean(7);schemaUsage=r.GetBoolean(8);select=r.GetBoolean(9);update=r.GetBoolean(10);
            if(await r.ReadAsync(ct))return null;
        }
        var roles=ImmutableArray.CreateBuilder<N.Role>();var roleRaw=new List<string>();
        await using(var q=new NpgsqlCommand("""
SELECT r.oid::bigint,r.rolname,r.rolcanlogin,r.rolsuper,r.rolcreaterole,r.rolcreatedb,r.rolreplication,r.rolbypassrls,(to_jsonb(r)-'rolpassword')::text FROM pg_roles r ORDER BY r.oid
""",db,tx){CommandTimeout=20})
        await using(var r=await q.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct))
        {
            if(roles.Count>=8192)return null;
            roles.Add(new(checked((uint)r.GetInt64(0)),r.GetString(1),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),r.GetBoolean(6),r.GetBoolean(7)));roleRaw.Add(r.GetString(8));
        }
        var membership=ImmutableArray.CreateBuilder<N.Membership>();
        await using(var q=new NpgsqlCommand("""
SELECT m.member::bigint,m.roleid::bigint,m.grantor::bigint,m.inherit_option,m.set_option,m.admin_option,to_jsonb(m)::text FROM pg_auth_members m ORDER BY m.member,m.roleid,m.grantor
""",db,tx){CommandTimeout=20})
        await using(var r=await q.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct))
        {
            if(membership.Count>=32768)return null;
            membership.Add(new(checked((uint)r.GetInt64(0)),checked((uint)r.GetInt64(1)),checked((uint)r.GetInt64(2)),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5)));roleRaw.Add(r.GetString(6));
        }
        var acls=new Dictionary<(N.AclScope,uint,int),(bool,string,List<N.Grant>)>();
        await using(var q=new NpgsqlCommand("""
WITH acls(scope,oid,ordinal,acl) AS (
 SELECT 0,d.oid,0,d.datacl FROM pg_database d WHERE d.datname=current_database()
 UNION ALL SELECT 1,n.oid,0,n.nspacl FROM pg_namespace n WHERE n.oid=@ns::oid
 UNION ALL SELECT 2,c.oid,0,c.relacl FROM pg_class c WHERE c.oid=@oid::oid
 UNION ALL SELECT 3,a.attrelid,a.attnum::int,a.attacl FROM pg_attribute a WHERE a.attrelid=@oid::oid AND a.attnum>0
)
SELECT a.scope,a.oid::bigint,a.ordinal,a.acl IS NULL,a.acl::text,g.grantor::bigint,g.grantee::bigint,g.privilege_type,g.is_grantable
FROM acls a LEFT JOIN LATERAL aclexplode(a.acl) g ON true ORDER BY a.scope,a.oid,a.ordinal,g.grantor,g.grantee,g.privilege_type
""",db,tx){CommandTimeout=20})
        {
            q.Parameters.AddWithValue("ns",(long)ns);q.Parameters.AddWithValue("oid",(long)relationOid);
            await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                var key=((N.AclScope)r.GetInt32(0),checked((uint)r.GetInt64(1)),r.GetInt32(2));
                var isNull=r.GetBoolean(3);var raw=NullHash(new{IsNull=isNull,Text=r.IsDBNull(4)?null:r.GetString(4)});
                if(!acls.TryGetValue(key,out var item)){item=(isNull,raw,new());acls.Add(key,item);}
                if(item.Item1!=isNull||item.Item2!=raw||item.Item3.Count>=32768)return null;
                if(!r.IsDBNull(5))item.Item3.Add(new(checked((uint)r.GetInt64(5)),checked((uint)r.GetInt64(6)),r.GetString(7),r.GetBoolean(8)));
            }
        }
        var defaults=new List<string>();
        await using(var q=new NpgsqlCommand("SELECT to_jsonb(d)::text FROM pg_default_acl d ORDER BY d.oid",db,tx){CommandTimeout=20})
        await using(var r=await q.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct)){if(defaults.Count>=8192)return null;defaults.Add(r.GetString(0));}
        var roleDigest=NullHash(roleRaw);var defaultDigest=NullHash(defaults);
        var all=acls.OrderBy(x=>x.Key.Item1).ThenBy(x=>x.Key.Item2).ThenBy(x=>x.Key.Item3).Select(x=>new N.Acl(x.Key.Item1,x.Key.Item2,x.Key.Item3,x.Value.Item1,x.Value.Item3.ToImmutableArray(),x.Value.Item2)).ToImmutableArray();
        return new(dbOid,ns,relationOid,owner,schemaOwner,dbOwner,principal,session,roles.ToImmutable(),membership.ToImmutable(),all,
            true,true,ownerUsage,schemaUsage,select,update,roleDigest,defaultDigest,NullHash(new{dbOid,ns,RelationOid=relationOid,owner,schemaOwner,dbOwner,principal,session,all,roleDigest,defaultDigest,ownerUsage,schemaUsage,select,update}));
    }

    internal static async Task<NullNativeScope?> ReadNullNativeScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey selected,CatalogSnapshot catalog,CancellationToken ct)
    {
        if(selected.Kind!=ObjectKind.Column||selected.Parent is null||!ValidIdentityName(selected.Name)||!ValidIdentityName(selected.Parent)||!ValidIdentityName("_"+selected.Parent))return null;
        var table=new ObjectKey(ObjectKind.Table,selected.Schema,selected.Parent);var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);
        if(env is null)return null;
        uint oid,file,row,array,toast;int count;
        await using(var q=new NpgsqlCommand(NullNativeScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=checked((uint)r.GetInt64(0));file=checked((uint)r.GetInt64(1));row=checked((uint)r.GetInt64(2));array=checked((uint)r.GetInt64(3));count=r.GetInt32(4);toast=checked((uint)r.GetInt64(5));
            if(await r.ReadAsync(ct))return null;
        }
        var objects=catalog.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);
        var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        if(!objects.TryGetValue(table.Id,out var tr)||!tr.Supported||!objects.TryGetValue(schema.Id,out var sr)||!sr.Supported||
            !objects.TryGetValue(tp.Id,out var tpr)||!objects.TryGetValue(sp.Id,out var spr)||OwnerRole(catalog,env.Owner) is null||
            Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
            Parse<PermissionDef>(tpr.Definition).Owner!=env.Owner||Parse<PermissionDef>(spr.Definition).Owner!=env.Owner)return null;
        var cols=ImmutableArray.CreateBuilder<NullNativeColumn>();string? selectedShape=null;
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,p.oid::bigint,n.nspname,p.typname,a.atttypmod,pg_catalog.format_type(a.atttypid,a.atttypmod),
 p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,a.attcollation::bigint,a.attoptions,
 co.oid::bigint,cn.nspname,co.collname,co.collprovider::text,co.collencoding,co.collisdeterministic,
 pg_encoding_to_char(d.encoding),d.datlocprovider::text,d.datcollate,d.datctype,to_jsonb(d)->>'datlocale',to_jsonb(d)->>'daticurules',
 d.datcollversion,pg_database_collation_actual_version(d.oid),to_jsonb(a)::text,to_jsonb(co)::text,to_jsonb(p)::text,a.xmin::text,a.ctid::text
FROM pg_attribute a JOIN pg_type p ON p.oid=a.atttypid JOIN pg_namespace n ON n.oid=p.typnamespace
LEFT JOIN pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_namespace cn ON cn.oid=co.collnamespace
JOIN pg_database d ON d.datname=current_database()
WHERE a.attrelid=@oid::oid AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("oid",(long)oid);await using var r=await q.ExecuteReaderAsync(ct);string? S(int i)=>r.IsDBNull(i)?null:r.GetString(i);
            while(await r.ReadAsync(ct))
            {
                var name=r.GetString(0);var pos=r.GetInt32(1);var key=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
                var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(13)?null:r.GetFieldValue<string[]>(13));
                var revision=key==selected?PostgreSqlCatalogTupleRevision.Parse(r.GetString(31),r.GetString(32)):null;
                if(version is null||key==selected&&revision is null||pos!=cols.Count+1||!objects.TryGetValue(key.Id,out var obj)||!obj.Supported||!obj.Dependencies.SequenceEqual([table.Id]))return null;
                N.Collation? coll=null;
                if(r.GetInt64(12)!=0)
                {
                    if(r.IsDBNull(14)||r.IsDBNull(29)||r.GetInt64(14)!=100||r.GetString(17)!="d")return null;
                    coll=new(checked((uint)r.GetInt64(14)),r.GetString(15),r.GetString(16),r.GetString(17),r.GetInt32(18),r.GetBoolean(19),
                        r.GetString(20),r.GetString(21),r.GetString(22),r.GetString(23),S(24),S(25),S(26),S(27),ModelJson.Hash(r.GetString(29)));
                }
                var native=new N.NativeType(checked((uint)r.GetInt64(3)),r.GetString(4),r.GetString(5),r.GetInt32(6),r.GetString(7),r.GetInt16(8),r.GetBoolean(9),
                    r.GetString(10),checked((uint)r.GetInt64(11)),checked((uint)r.GetInt64(12)),coll);
                var type=PostgreSqlNativeScalarLink.Type(native);
                var def=Parse<ColumnDef>(obj.Definition);
                if(type is null||def.Position!=pos||def.NotNull!=r.GetBoolean(2)||def.Type!=native.FormatType||def.TypeSchema!="pg_catalog"||
                    def.Default is not null||def.Identity!=""||def.Generated!=""||def.Collation is not null||def.CollationSchema is not null||
                    def.Storage!=native.Storage||def.TypeStorage!=native.Storage||def.Compression!=""||def.StatisticsTarget!=-1||def.Options is not null||!def.IsLocal||def.InheritanceCount!=0)return null;
                // Selected logical definition normalized only for nullability;
                // all raw native attribute fields still bound by raw ledger.
                var colLogical=key==selected?ModelJson.Hash(ModelJson.Serialize(def with{NotNull=false})):ModelJson.Hash(obj.Definition);
                if(key==selected)selectedShape=colLogical;
                cols.Add(new(NativeScalarContract.ValidateColumn(new(key,pos,type,!def.NotNull,colLogical)),native,version.Value,
                    NullHash(new{Attribute=r.GetString(28),Type=r.GetString(30),native,revision}),revision));
            }
        }
        if(cols.Count!=count||selectedShape is null)return null;
        var columns=cols.ToImmutable();var selectedColumn=columns.Single(c=>c.Scalar.Key==selected);
        // Include existing column permissions and metadata, but not unrelated
        // source differences. Normalize only selected generic NotNull field.
        var children=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(children.Count(c=>c.Key.Kind==ObjectKind.Column)!=count||children.Any(c=>c.Key.Kind is not(ObjectKind.Column or ObjectKind.Permission)))return null;
        var logical=NullHash(new{Table=tr,Schema=sr,TablePermission=tpr,SchemaPermission=spr,
            Columns=children.OrderBy(o=>o.Id,StringComparer.Ordinal).Select(o=>o.Key==selected?o with{Definition=ModelJson.Serialize(Parse<ColumnDef>(o.Definition) with{NotNull=false})}:o)});
        var raw=await NullRawDigest(db,tx,oid,selectedColumn.Scalar.Ordinal,toast,ct);
        var permissionRaw=NullHash(new{TablePermission=tpr,SchemaPermission=spr,ColumnPermissions=children.Where(o=>o.Key.Kind==ObjectKind.Permission).OrderBy(o=>o.Id,StringComparer.Ordinal),Raw=raw});
        return new(env,new(db.Host+":"+db.Port,db.Database),table,selected,oid,file,row,array,toast,columns,logical,selectedShape,raw,permissionRaw);
    }

    internal static N.Observation NullObservation(NullNativeScope scope,string permissionDigest)
    {
        var c=scope.Columns.Single(x=>x.Scalar.Key==scope.Selected);var scalar=c.Scalar;
        return new(scalar.Key,c.Native,scalar.Ordinal,scope.Columns.Length,scalar.Nullable,c.Native.Storage,"",-1,null,true,0,false,"",false,false,false,
            null,true,true,false,false,false,false,scope.LogicalShape,scope.SelectedShape,scope.OtherRaw,permissionDigest,170012,
            ulong.Parse(scope.Environment.Database.Cluster,CultureInfo.InvariantCulture),checked((uint)scope.Environment.Database.Oid),checked((uint)scope.Environment.NamespaceOid),
            scope.RelationOid,scope.FileNode,c.Version,c.RawAttribute,c.TupleRevision);
    }

    internal static async Task<NullNativeRows?> ReadNullNativeRows(NpgsqlConnection db,NpgsqlTransaction tx,NullNativeScope scope,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||scope.Columns.IsDefaultOrEmpty)return null;
        var columns=scope.Columns.Select(x=>x.Scalar).ToImmutableArray();var ordinal=columns.Single(c=>c.Key==scope.Selected).Ordinal-1;
        var fields=string.Join(", ",columns.Select(c=>NativeScalarContract.IsInteger(c.Type.Kind)?Q(c.Key.Name)+"::pg_catalog.int8":
            c.Type.Kind==NativeScalarKind.Boolean?Q(c.Key.Name):"pg_catalog.convert_to("+Q(c.Key.Name)+", 'UTF8')"));
        var rows=new List<ImmutableArray<NativeScalarValue>>();long bytes=0,nulls=0;
        await using var q=new NpgsqlCommand("SELECT "+fields+" FROM ONLY "+Name(scope.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var cells=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<columns.Length;i++)
            {
                if(r.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;if(i==ordinal)nulls++;}
                else if(NativeScalarContract.IsInteger(columns[i].Type.Kind)){cells.Add(NativeScalarValue.Integer(r.GetInt64(i)));bytes+=25;}
                else if(columns[i].Type.Kind==NativeScalarKind.Boolean){cells.Add(NativeScalarValue.Boolean(r.GetBoolean(i)));bytes+=6;}
                else{var b=r.GetFieldValue<byte[]>(i);bytes+=b.Length+5L;cells.Add(NativeScalarValue.NativeBytes(b.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(cells.ToImmutable());
        }
        try
        {
            var witness=NativeScalarWitness.Capture(columns,rows);
            return new(witness,nulls,NullHash(new{witness,nulls,scope.RelationOid,SelectedVersion=scope.Columns[ordinal].Version,SelectedTuple=scope.Columns[ordinal].TupleRevision}));
        }
        catch(PlanBlockedException){return null;}
    }
    internal static N.Rows NullRows(NullNativeScope scope,NullNativeRows rows)=>new(scope.RelationOid,
        scope.Columns.Single(c=>c.Scalar.Key==scope.Selected).Version,rows.All.RowCount,rows.SelectedNulls,rows.All.ValueSha256,true,rows.Evidence);
}
