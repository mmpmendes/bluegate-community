using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;
using Npgsql;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using F=DbCompare.PostgreSql.PostgreSqlNativeNullFillEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool NativeNullFillGatePassed=>false;
    internal sealed record FillNativeScope(IdentityEnvironment Environment,EndpointIdentity Endpoint,ObjectKey Selected,E.Table Table,NullNativeScope PermissionsScope);
    private static string FillHash(object o)=>ModelJson.Hash(ModelJson.Serialize(o));
    private const string FillNativeScopeSql="""
WITH t AS (
 SELECT c.*,n.nspowner,n.nspname,rt.typarray,rt.typname AS rowname,ar.typname AS arrayname
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
 AND c.relowner=n.nspowner AND c.relpersistence='p'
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
    AND a.atttypmod=-1 AND a.attndims=0 AND a.attcollation=0 AND NOT a.attisdropped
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
  AND NOT(d.refclassid='pg_authid'::regclass AND ((d.objsubid=0 AND d.refobjid=t.relowner AND d.deptype='o') OR (d.classid='pg_class'::regclass AND d.objid=t.oid AND d.objsubid BETWEEN 0 AND t.relnatts AND d.deptype='a' AND EXISTS(SELECT 1 FROM pg_roles rr WHERE rr.oid=d.refobjid)))))
""";

    internal static async Task<FillNativeScope?> ReadFillNativeScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey selected,CatalogSnapshot catalog,CancellationToken ct)
    {
        if(selected.Kind!=ObjectKind.Column||selected.Parent is null||!ValidIdentityName(selected.Name)||!ValidIdentityName(selected.Parent)||!ValidIdentityName("_"+selected.Parent))return null;
        var table=new ObjectKey(ObjectKind.Table,selected.Schema,selected.Parent);
        var env=await ReadFillIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        uint oid,file,row,array;int count;
        await using(var q=new NpgsqlCommand(FillNativeScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=checked((uint)r.GetInt64(0));file=checked((uint)r.GetInt64(1));row=checked((uint)r.GetInt64(2));array=checked((uint)r.GetInt64(3));count=r.GetInt32(4);
            if(await r.ReadAsync(ct))return null;
        }
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
        var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);
        var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        var objects=catalog.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(!objects.TryGetValue(table.Id,out var tr)||!tr.Supported||
            Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
            !objects.TryGetValue(schema.Id,out var sr)||!sr.Supported||!objects.TryGetValue(tp.Id,out var tpr)||!objects.TryGetValue(sp.Id,out var spr)||
            Parse<PermissionDef>(tpr.Definition).Owner!=env.Owner||Parse<PermissionDef>(spr.Definition).Owner!=env.Owner||OwnerRole(catalog,env.Owner) is null||
            SafeTypeEnvironment(catalog) is not {ServerVersionNum:170012,HasActiveEventTriggers:false})return null;
        var cols=ImmutableArray.CreateBuilder<E.Column>();var nativeCols=ImmutableArray.CreateBuilder<NullNativeColumn>();
        string? selectedShape=null;
        var int4=new N.NativeType(23,"pg_catalog","int4",-1,"integer",4,true,"p",0,0,null);
        if(PostgreSqlNativeScalarLink.Type(int4) is not {} mapped)return null;
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,a.attoptions,to_jsonb(a)::text,d.oid::bigint,d.adbin::text,
 pg_catalog.pg_get_expr(d.adbin,d.adrelid,true),to_jsonb(d)::text,a.atthasmissing,a.attmissingval::text,
 p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,pg_catalog.format_type(a.atttypid,a.atttypmod),a.xmin::text,a.ctid::text,d.xmin::text,d.ctid::text
FROM pg_catalog.pg_attribute a JOIN pg_type p ON p.oid=a.atttypid LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
WHERE a.attrelid=@oid::oid AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("oid",(long)oid);await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(3)?null:r.GetFieldValue<string[]>(3));if(version is null)return null;
                var name=r.GetString(0);var pos=r.GetInt32(1);var key=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
                if(pos!=cols.Count+1||!objects.TryGetValue(key.Id,out var obj)||!obj.Supported||!obj.Dependencies.SequenceEqual([table.Id])||
                    r.GetInt16(11)!=4||!r.GetBoolean(12)||r.GetString(13)!="p"||r.GetInt64(14)!=0||r.GetString(15)!="integer")return null;
                var def=Parse<ColumnDef>(obj.Definition);var literalText=r.IsDBNull(7)?null:r.GetString(7);
                if(!OrdinaryDefaultColumn(def)||def.Position!=pos||def.NotNull!=r.GetBoolean(2)||def.Default!=literalText)return null;
                E.NativeDefault? d=null;
                if(!r.IsDBNull(5))
                {
                    if(r.IsDBNull(6)||r.IsDBNull(7)||r.IsDBNull(8)||OrdinaryTableComponents.DecodeNativeInt4Constant(r.GetString(6)) is not int literal)return null;
                    var canonical=literal<0?"'"+literal.ToString(CultureInfo.InvariantCulture)+"'::integer":literal.ToString(CultureInfo.InvariantCulture);
                    if(literalText!=canonical)return null;
                    d=new(checked((uint)r.GetInt64(5)),literal,canonical,r.GetString(6),ModelJson.Hash(r.GetString(8)));
                }
                else if(!r.IsDBNull(6)||!r.IsDBNull(7)||!r.IsDBNull(8))return null;
                var rawMissing=r.IsDBNull(10)?null:r.GetString(10);if(!TryAddDefaultMissingLiteral(r.GetBoolean(9),rawMissing,out var missing))return null;
                var logical=key==selected?ModelJson.Hash(ModelJson.Serialize(def with{NotNull=false})):ModelJson.Hash(obj.Definition);
                PostgreSqlCatalogTupleRevision? revision=null,defaultRevision=null;
                if(key==selected)
                {
                    selectedShape=logical;
                    revision=PostgreSqlCatalogTupleRevision.Parse(r.GetString(16),r.GetString(17));
                    defaultRevision=r.IsDBNull(18)||r.IsDBNull(19)?null:PostgreSqlCatalogTupleRevision.Parse(r.GetString(18),r.GetString(19));
                    if(revision is null||defaultRevision is null||d is null)return null;
                }
                var scalar=NativeScalarContract.ValidateColumn(new(key,pos,mapped,!def.NotNull,logical));var raw=key==selected?FillHash(new{Attribute=r.GetString(4),revision,defaultRevision}):ModelJson.Hash(r.GetString(4));
                cols.Add(new(scalar,23,-1,true,false,false,false,false,version.Value,raw,d,new(r.GetBoolean(9),missing,rawMissing),revision,defaultRevision));
                nativeCols.Add(new(scalar,int4,version.Value,raw));
            }
        }
        if(cols.Count!=count||selectedShape is null)return null;
        var columns=cols.ToImmutable();var nativeColumns=nativeCols.ToImmutable();var desired=columns.Single(c=>c.Scalar.Key==selected);
        if(desired.CurrentDefault is null)return null;
        var children=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(children.Count(c=>c.Key.Kind==ObjectKind.Column)!=count||children.Any(c=>c.Key.Kind is not (ObjectKind.Column or ObjectKind.Permission)))return null;
        var logicalShape=FillHash(new{Table=tr,Schema=sr,TablePermission=tpr,SchemaPermission=spr,Owner=OwnerRole(catalog,env.Owner),
            Columns=children.OrderBy(o=>o.Id,StringComparer.Ordinal).Select(o=>o.Key==selected?o with{Definition=ModelJson.Serialize(Parse<ColumnDef>(o.Definition) with{NotNull=false})}:o)});
        // Existing defaults and every old attribute remain in the ledger;
        // only selected attnotnull and verified generation are normalized.
        var rawDigest=await NullRawDigest(db,tx,oid,desired.Scalar.Ordinal,0,ct);
        var permissionRaw=FillHash(new{TablePermission=tpr,SchemaPermission=spr,ColumnPermissions=children.Where(o=>o.Key.Kind==ObjectKind.Permission).OrderBy(o=>o.Id,StringComparer.Ordinal),Raw=rawDigest});
        var nativeHash=FillHash(new{env,oid,file,row,array,count,columns,rawDigest,logicalShape,permissionRaw});
        var ep=new EndpointIdentity(db.Host+":"+db.Port,db.Database);
        var nativeTable=new E.Table(table,ulong.Parse(env.Database.Cluster,CultureInfo.InvariantCulture),checked((uint)env.Database.Oid),checked((uint)env.NamespaceOid),
            oid,file,row,array,env.Owner,count,columns,true,true,false,170012,logicalShape,rawDigest,permissionRaw,nativeHash);
        var aclScope=new NullNativeScope(env,ep,table,selected,oid,file,row,array,0,nativeColumns,logicalShape,selectedShape,rawDigest,permissionRaw);
        return new(env,ep,selected,nativeTable,aclScope);
    }

    internal static async Task<E.RowCapture?> ReadFillNativeRows(NpgsqlConnection db,NpgsqlTransaction tx,FillNativeScope scope,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||scope.Table.Columns.IsDefaultOrEmpty)return null;
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();
        var fields=string.Join(", ",scope.Table.Columns.Select(c=>Q(c.Scalar.Key.Name)));
        await using var q=new NpgsqlCommand("SELECT "+fields+" FROM ONLY "+Name(scope.Table.Key)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var values=ImmutableArray.CreateBuilder<NativeScalarValue>(scope.Table.ColumnCount);
            for(int i=0;i<scope.Table.ColumnCount;i++)values.Add(r.IsDBNull(i)?NativeScalarValue.Null:NativeScalarValue.Integer(r.GetInt32(i)));
            rows.Add(values.ToImmutable());
        }
        var cells=rows.ToImmutable();var witness=NativeScalarWitness.Capture(scope.Table.Columns.Select(c=>c.Scalar).ToImmutableArray(),cells);
        return new(scope.Table.RelationOid,scope.Table.NativeEvidenceSha256,cells,true,FillHash(new{scope.Table.NativeEvidenceSha256,witness}));
    }
}
