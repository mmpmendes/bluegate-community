using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    internal static bool AdditionalNullableAppendNativeGatePassed=>false;
    internal static bool AdditionalEmptyRequiredAppendNativeGatePassed=>false;
    internal sealed record AdditionalAppendColumn(ObjectKey Key,int Ordinal,bool Nullable,T.Observation Native,T.Declaration? Common,S.Descriptor? Extra,ulong AttributeVersion,string NativeSha256)
    {
        internal string Canonical=>Common?.Canonical??Extra!.Canonical;
        internal string SendSql=>Common?.SendSql??Extra!.SendFunction;
        internal string Sql=>Common?.Sql??(Extra!.Kind switch{
            S.Kind.Real=>"pg_catalog.float4",S.Kind.DoublePrecision=>"pg_catalog.float8",
            S.Kind.TimeWithZone=>Extra.Canonical,S.Kind.Interval=>Extra.Canonical,_=>throw new ArgumentException("Unknown native scalar.")});
    }
    internal sealed record AdditionalAppendScope(IdentityEnvironment Environment,EndpointIdentity Endpoint,ObjectKey Table,long RelationOid,long FileNode,long RowTypeOid,long ArrayTypeOid,
        BroadAppendToast? Toast,ImmutableArray<AdditionalAppendColumn> Columns);
    // Exactly one additional native type predicate; existing broad gates and
    // original query are unchanged. No user SQL or declaration interpolated.
    private static readonly string AdditionalAppendScopeSql=BroadAppendScopeSql.Replace(
        "a.atttypid IN(16,17,20,21,23,25,1042,1043,1082,1083,1114,1184,1700,2950)",
        "a.atttypid IN(16,17,20,21,23,25,700,701,1042,1043,1082,1083,1114,1184,1186,1266,1700,2950)",StringComparison.Ordinal);
    private static readonly string AdditionalDefaultScopeSql=BroadDefaultTableScopeSql.Replace(
        "a.atttypid IN(16,17,20,21,23,25,1042,1043,1082,1083,1114,1184,1700,2950)",
        "a.atttypid IN(16,17,20,21,23,25,700,701,1042,1043,1082,1083,1114,1184,1186,1266,1700,2950)",StringComparison.Ordinal);
    internal static Task<AdditionalAppendScope?> ObserveAdditionalAppendScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)=>
        ObserveAdditionalScope(db,tx,table,false,ct);
    private static async Task<AdditionalAppendScope?> ObserveAdditionalScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,bool defaults,CancellationToken ct)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long oid,file,row,array,toastOid;int count;
        await using(var q=new NpgsqlCommand(defaults?AdditionalDefaultScopeSql:AdditionalAppendScopeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            oid=r.GetInt64(0);file=r.GetInt64(1);row=r.GetInt64(2);array=r.GetInt64(3);count=r.GetInt32(4);toastOid=r.GetInt64(5);
            if(await r.ReadAsync(ct))return null;
        }
        var toast=toastOid==0?null:await ObserveBroadAppendToast(db,tx,oid,toastOid,ct);if(toastOid!=0&&toast is null)return null;
        var columns=ImmutableArray.CreateBuilder<AdditionalAppendColumn>();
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
                var declared=T.Describe(observation);var extra=PostgreSqlAdditionalScalar.Describe(observation);var key=new ObjectKey(ObjectKind.Column,table.Schema,r.GetString(0),table.Name);
                if((declared is null)==(extra is null)||r.GetInt32(1)!=columns.Count+1||!ValidIdentityName(key.Name))return null;
                var sha=ModelJson.Hash(ModelJson.Serialize(new{Attribute=r.GetString(39),Type=r.GetString(40),Send=r.GetString(41),observation}));
                columns.Add(new(key,r.GetInt32(1),!r.GetBoolean(2),observation,declared,extra,version.Value,sha));
            }
        }
        return count==columns.Count?new(env,new(db.Host+":"+db.Port,db.Database),table,oid,file,row,array,toast,columns.ToImmutable()):null;
    }

    // The desired logical typed shape includes the complete final suffix. A
    // pre-state row is extended only with virtual NULL cells; post-state
    // actually observes every new column IS NULL before constructing the
    // identical mixed native binary tuple. Physical native attr versions and
    // raw metadata remain independently bound by the scope/ledger.
    internal static ImmutableArray<S.Column> AdditionalAppendProjection(AdditionalAppendScope desired)=>desired.Columns
        .Select(c=>new S.Column(c.Key,c.Ordinal,c.Native,c.Nullable,ModelJson.Hash(ModelJson.Serialize(new{c.Key,c.Ordinal,c.Nullable,c.Native,c.Canonical}))))
        .ToImmutableArray();
    internal static async Task<S.RowWitness?> ReadAdditionalAppendRows(NpgsqlConnection db,NpgsqlTransaction tx,AdditionalAppendScope actual,AdditionalAppendScope desired,int original,CancellationToken ct,bool emptyRequired=false)
    {
        if(!ReferenceEquals(tx.Connection,db)||original<1||original>actual.Columns.Length||actual.Columns.Length>desired.Columns.Length||
            !actual.Columns.Select(AdditionalLogical).SequenceEqual(desired.Columns.Take(actual.Columns.Length).Select(AdditionalLogical))||
            desired.Columns.Skip(original).Any(c=>c.Nullable==emptyRequired))return null;
        var columns=AdditionalAppendProjection(desired);
        var select=string.Join(", ",actual.Columns.Take(original).Select(c=>c.SendSql+"("+Q(c.Key.Name)+")").Concat(
            actual.Columns.Skip(original).Select(c=>Q(c.Key.Name)+" IS NULL")));
        var rows=new List<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+select+" FROM ONLY "+Name(actual.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var reader=await q.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            if(emptyRequired||rows.Count==10000)return null;
            var cells=ImmutableArray.CreateBuilder<NativeScalarValue>(desired.Columns.Length);
            for(int i=0;i<original;i++)
            {
                if(reader.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;}
                else{var v=reader.GetFieldValue<byte[]>(i);bytes+=v.Length+5L;cells.Add(NativeScalarValue.NativeBytes(v.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            for(int i=original;i<actual.Columns.Length;i++)if(!reader.GetBoolean(i))return null;
            for(int i=original;i<desired.Columns.Length;i++){cells.Add(NativeScalarValue.Null);bytes+=5;}
            if(bytes>16*1024*1024)return null;
            rows.Add(cells.ToImmutable());
        }
        try{return S.Capture(columns,rows);}
        catch(PlanBlockedException){return null;}
    }
}
