using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal static bool AdditionalDirectNullNativeGatePassed=>false;
    private static string AdditionalDirectHash(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    // All ordinary-table, ACL, raw-object and dependency conditions from the
    // independently qualified broad direct route remain; only the four
    // pinned built-in additional type OIDs are added to the type predicate.
    private static readonly string AdditionalDirectScopeSql=BroadDirectScopeSql.Replace(
        "a.atttypid IN(16,17,20,21,23,25,1042,1043,1082,1083,1114,1184,1700,2950)",
        "a.atttypid IN(16,17,20,21,23,25,700,701,1042,1043,1082,1083,1114,1184,1186,1266,1700,2950)",StringComparison.Ordinal);
    private static readonly string AdditionalFillScopeSql=BroadFillScopeSql.Replace(
        "a.atttypid IN(16,17,20,21,23,25,1042,1043,1082,1083,1114,1184,1700,2950)",
        "a.atttypid IN(16,17,20,21,23,25,700,701,1042,1043,1082,1083,1114,1184,1186,1266,1700,2950)",StringComparison.Ordinal);
    internal static async Task<(AdditionalAppendScope Native,ImmutableArray<PostgreSqlCatalogTupleRevision> Revisions,ImmutableArray<string> Invariants)?> ObserveAdditionalDirectScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct,bool defaults=false)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=defaults?await ReadFillIdentityEnvironment(db,tx,table.Schema,ct):await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long oid,file,row,array,toastOid;int count;
        await using(var q=new NpgsqlCommand(defaults?AdditionalFillScopeSql:AdditionalDirectScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);toastOid=r.GetInt64(5);
            if(await r.ReadAsync(ct))return null;
        }
        var toast=toastOid==0?null:await ObserveBroadAppendToast(db,tx,oid,toastOid,ct);if(toastOid!=0&&toast is null)return null;
        var columns=ImmutableArray.CreateBuilder<AdditionalAppendColumn>();
        var revisions=ImmutableArray.CreateBuilder<PostgreSqlCatalogTupleRevision>();
        var invariants=ImmutableArray.CreateBuilder<string>();
        await using(var q=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,p.oid::bigint,n.nspname,p.typname,a.atttypmod,pg_catalog.format_type(a.atttypid,a.atttypmod),
 p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,a.attcollation::bigint,a.attoptions,
 co.oid::bigint,cn.nspname,co.collname,co.collprovider::text,co.collencoding,co.collisdeterministic,
 to_jsonb(co)->>'colllocale',co.collcollate,co.collctype,to_jsonb(co)->>'collicurules',co.collversion,
 pg_catalog.pg_encoding_to_char(d.encoding),d.datlocprovider::text,d.datcollate,d.datctype,to_jsonb(d)->>'datlocale',to_jsonb(d)->>'daticurules',
 d.datcollversion,pg_catalog.pg_database_collation_actual_version(d.oid),
 f.oid::bigint,fn.nspname,f.proname,f.proargtypes[0]::bigint,f.prorettype::bigint,(f.oid<16384 AND f.pronargs=1 AND NOT f.proretset AND f.proisstrict AND f.provolatile IN('i','s')),
 to_jsonb(a)::text,to_jsonb(p)::text,to_jsonb(f)::text,a.xmin::text,a.ctid::text,(to_jsonb(a)-'attnotnull')::text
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
                var declared=T.Describe(observation);var extra=PostgreSqlAdditionalScalar.Describe(observation);var key=new ObjectKey(ObjectKind.Column,table.Schema,r.GetString(0),table.Name);
                if((declared is null)==(extra is null)||r.GetInt32(1)!=columns.Count+1||!ValidIdentityName(key.Name))return null;
                var sha=ModelJson.Hash(ModelJson.Serialize(new{Attribute=r.GetString(39),Type=r.GetString(40),Send=r.GetString(41),observation}));
                if(PostgreSqlCatalogTupleRevision.Parse(r.GetString(42),r.GetString(43)) is not {} revision)return null;
                revisions.Add(revision);
                invariants.Add(ModelJson.Hash(ModelJson.Serialize(new{Attribute=r.GetString(44),Type=r.GetString(40),Send=r.GetString(41),observation})));
                columns.Add(new(key,r.GetInt32(1),!r.GetBoolean(2),observation,declared,extra,version.Value,sha));
            }
        }
        return count==columns.Count?(new AdditionalAppendScope(env,new(db.Host+":"+db.Port,db.Database),table,oid,file,row,array,toast,columns.ToImmutable()),revisions.ToImmutable(),invariants.ToImmutable()):null;
    }

    internal static async Task<E.Scope?> ReadAdditionalDirectScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey selected,CatalogSnapshot catalog,CancellationToken ct,bool defaults=false)
    {
        if(selected.Kind!=ObjectKind.Column||selected.Parent is null||!ValidIdentityName(selected.Name))return null;
        var table=new ObjectKey(ObjectKind.Table,selected.Schema,selected.Parent);var observed=await ObserveAdditionalDirectScope(db,tx,table,ct,defaults);
        if(observed is not {} actual||actual.Native.Columns.Count(c=>c.Key==selected)!=1)return null;var native=actual.Native;
        if(native.Columns.Single(c=>c.Key==selected).Extra is null)return null;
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
            if(d.Position!=col.Ordinal||d.Type!=col.Canonical||d.TypeSchema!="pg_catalog"||d.NotNull==col.Nullable||
                !defaults&&d.Default is not null||d.Identity!=""||d.Generated!=""||d.OwnedSequence||d.Collation is not null||d.CollationSchema is not null||
                d.Storage!=col.Native.Native.Storage||d.TypeStorage!=col.Native.Native.Storage||d.Compression!=""||d.StatisticsTarget!=-1||d.Options is not null||!d.IsLocal||d.InheritanceCount!=0)return null;
        }
        var logical=AdditionalDirectHash(new{Table=tr,Schema=sr,TablePermission=tpr,SchemaPermission=spr,Owner=OwnerRole(catalog,native.Environment.Owner),
            Columns=children.OrderBy(o=>o.Id,StringComparer.Ordinal).Select(o=>o.Key==selected?o with{Definition=ModelJson.Serialize(Parse<ColumnDef>(o.Definition) with{NotNull=false})}:o)});
        var raw=await NullRawDigest(db,tx,checked((uint)native.RelationOid),native.Columns.Single(c=>c.Key==selected).Ordinal,checked((uint)(native.Toast?.Oid??0)),ct);
        var permission=AdditionalDirectHash(new{TablePermission=tpr,SchemaPermission=spr,ColumnPermissions=children.Where(o=>o.Key.Kind==ObjectKind.Permission).OrderBy(o=>o.Id,StringComparer.Ordinal),Raw=raw});
        return new(native,selected,logical,raw,permission,actual.Revisions,actual.Invariants);
    }

    internal static Task<N.Privileges?> ReadAdditionalDirectPrivileges(NpgsqlConnection db,NpgsqlTransaction tx,E.Scope scope,CancellationToken ct)
        =>ReadNullPrivileges(db,tx,checked((uint)scope.Native.RelationOid),scope.Native.Columns.Single(c=>c.Key==scope.Selected).Ordinal,ct);
    internal static async Task<E.Rows?> ReadAdditionalDirectRows(NpgsqlConnection db,NpgsqlTransaction tx,E.Scope scope,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||scope.Native.Columns.IsDefaultOrEmpty)return null;
        var fields=scope.Native.Columns.Select(c=>c.SendSql+"("+Q(c.Key.Name)+")");
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+string.Join(", ",fields)+" FROM ONLY "+Name(scope.Native.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var reader=await q.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;
            var cells=ImmutableArray.CreateBuilder<NativeScalarValue>(scope.Native.Columns.Length);
            for(int i=0;i<scope.Native.Columns.Length;i++)
            {
                if(reader.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;}
                else{var v=reader.GetFieldValue<byte[]>(i);bytes+=v.Length+5L;cells.Add(NativeScalarValue.NativeBytes(v.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(cells.ToImmutable());
        }
        return E.Capture(scope,rows.ToImmutable());
    }
}
