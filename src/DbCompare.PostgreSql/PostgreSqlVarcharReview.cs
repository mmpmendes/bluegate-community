using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private static bool VarcharSelection(ComparisonReport report,SelectionRequest request,out ObjectKey column)
    {
        column=null!;
        if(report.Engine!=Engine.PostgreSql||report.Filter!=AlignmentFilter.All||
           request.IncludeDependencies||request.AllowDestructive||request.ObjectIds.IsDefault||request.ObjectIds.Length!=1||
           request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||
           request.SourceEndpoint is null||request.TargetEndpoint is null||request.SourceEndpoint==request.TargetEndpoint||
           request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint)return false;
        var id=request.ObjectIds[0];
        if(report.Differences.Where(x=>x.Id==id).ToArray() is not
           [{Action:ChangeAction.Change,Key:{Kind:ObjectKind.Column,Parent:not null} key} difference]||
           key.Id!=id||Compare(report.Source,report.Target).Differences.Where(x=>x.Id==id).ToArray() is not [var actual]||
           ModelJson.Serialize(difference)!=ModelJson.Serialize(actual))return false;
        column=key;
        return true;
    }

    // Only already-open reader connections. Any query failure aborts review.
    internal static async Task<VarcharWideningDraft?> ReviewVarcharAsync(ComparisonReport report,SelectionRequest request,
        NpgsqlConnection source,NpgsqlConnection target,CancellationToken token)
    {
        if(!VarcharSelection(report,request,out var key))return null;
        static EndpointIdentity EndpointOf(NpgsqlConnection db)=>new(db.Host+":"+db.Port,db.Database);
        if(EndpointOf(source)!=request.SourceEndpoint||EndpointOf(target)!=request.TargetEndpoint)return null;
        await using var left=await source.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using var right=await target.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        async Task<CatalogSnapshot> Full(NpgsqlConnection db,NpgsqlTransaction tx)
        {
            await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx);
            await setup.ExecuteNonQueryAsync(token);
            return await CatalogInTransaction(db,tx,token);
        }
        var fresh=Compare(await Full(source,left),await Full(target,right)) with
            {SourceEndpoint=EndpointOf(source),TargetEndpoint=EndpointOf(target)};
        if(!VarcharSelection(fresh,request,out var observed)||observed!=key)return null;
        var pair=await VarcharPair(source,left,target,right,key,token);
        if(pair.Source is not { } a||pair.Target is not { } b||
           DescribeVarcharWideningDraft(fresh,request,[],a,b) is not { } shape)return null;
        return DescribeVarcharWideningDraft(fresh,request,await VarcharValues(target,right,shape,token),a,b);
    }

    private static async Task<(VarcharWideningNative? Source,VarcharWideningNative? Target)> VarcharPair(
        NpgsqlConnection source,NpgsqlTransaction left,NpgsqlConnection target,NpgsqlTransaction right,
        ObjectKey key,CancellationToken token)
    {
        static EndpointIdentity EndpointOf(NpgsqlConnection db)=>new(db.Host+":"+db.Port,db.Database);
        async Task<VarcharWideningNative?> Observe(NpgsqlConnection db,NpgsqlTransaction tx)
        {
            await using var cmd=new NpgsqlCommand(VarcharMetadata,db,tx);
            cmd.Parameters.AddWithValue("schema",key.Schema);
            cmd.Parameters.AddWithValue("relation",key.Parent!);
            cmd.Parameters.AddWithValue("column",key.Name);
            await using var r=await cmd.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||r.GetString(0)!=db.Database||
               !ulong.TryParse(r.GetString(2),out var system)||r.IsDBNull(15)||
               NativeIdentityAttributeVersion(r.GetInt32(14),r.GetFieldValue<string[]>(15)) is not { } version)return null;
            var result=new VarcharWideningNative(EndpointOf(db),key,r.GetString(1),system,r.GetFieldValue<uint>(3),
                r.GetFieldValue<uint>(4),r.GetFieldValue<uint>(5),r.GetInt32(6),r.GetFieldValue<uint>(7),r.GetInt32(8),
                r.GetFieldValue<uint>(9),r.GetString(10),r.GetString(11),r.GetString(12),r.IsDBNull(13)?null:r.GetString(13),true,true,
                r.GetBoolean(16),r.GetBoolean(17),r.GetInt32(14),version,r.GetFieldValue<uint>(18),
                r.GetFieldValue<uint>(19),r.GetFieldValue<uint>(20),r.GetFieldValue<uint>(21));
            return await r.ReadAsync(token)?null:result;
        }
        var a=await Observe(source,left);
        var b=await Observe(target,right);
        return (a,b);
    }

    private static async Task<ImmutableArray<string?>> VarcharValues(NpgsqlConnection target,NpgsqlTransaction right,
        VarcharWideningDraft shape,CancellationToken token)
    {
        var key=shape.Column;
        // Identifiers are quoted from the verified catalog. One overflow row rejects the entire observation.
        await using var values=new NpgsqlCommand("SELECT "+Q(key.Name)+" FROM ONLY "+Name(shape.Table)+" LIMIT 10001",target,right);
        await using var rows=await values.ExecuteReaderAsync(token);
        var destination=ImmutableArray.CreateBuilder<string?>();
        long bytes=0;var utf8=new System.Text.UTF8Encoding(false,true);
        while(await rows.ReadAsync(token))
        {
            if(destination.Count>=10000)throw VarcharBlocked();
            var value=rows.IsDBNull(0)?null:rows.GetString(0);
            if(value is not null&&(bytes+=utf8.GetByteCount(value))>320000)throw VarcharBlocked();
            destination.Add(value);
        }
        return destination.ToImmutable();
    }

    // Complements the mandatory full snapshots and outbound/type coverage in the draft.
    private const string VarcharMetadata="""
SELECT current_database(),pg_get_userbyid(c.relowner),sys.system_identifier::text,d.oid,c.oid,
 pg_relation_filenode(c.oid),a.attnum::int,a.atttypid,a.atttypmod,a.attcollation,
 d.datcollate,d.datctype,d.datlocprovider::text,d.datcollversion,current_setting('server_version_num')::int,
 a.attoptions,a.atthasmissing,a.atthasdef,n.oid,c.relowner,t.oid,t.typarray
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
JOIN pg_attribute a ON a.attrelid=c.oid JOIN pg_type t ON t.oid=c.reltype
JOIN pg_database d ON d.datname=current_database() CROSS JOIN pg_control_system() sys
WHERE n.nspname::text=@schema AND c.relname::text=@relation AND a.attname::text=@column
 AND d.datcollversion IS NOT DISTINCT FROM pg_database_collation_actual_version(d.oid)
 AND current_setting('client_encoding')='UTF8' AND current_setting('server_encoding')='UTF8'
 AND c.relkind='r' AND c.relpersistence='p' AND c.relnatts=1 AND c.reltablespace=0
 AND c.reltoastrelid=0 AND NOT c.relispartition AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity
 AND a.attnum=1 AND NOT a.attisdropped AND a.attacl IS NULL AND a.attmissingval IS NULL
 AND NOT EXISTS(SELECT FROM pg_constraint WHERE conrelid=c.oid OR confrelid=c.oid)
 AND NOT EXISTS(SELECT FROM pg_publication)
 AND NOT EXISTS(SELECT FROM pg_depend x WHERE
   (x.refclassid='pg_class'::regclass AND x.refobjid=c.oid AND NOT
    (x.classid='pg_type'::regclass AND x.objid=t.oid AND x.deptype='i' AND x.objsubid=0 AND x.refobjsubid=0))
   OR (x.refclassid='pg_type'::regclass AND x.refobjid IN (t.oid,t.typarray) AND NOT
    (x.refobjid=t.oid AND x.classid='pg_type'::regclass AND x.objid=t.typarray AND x.deptype='i'
     AND x.objsubid=0 AND x.refobjsubid=0)))
""";
}
