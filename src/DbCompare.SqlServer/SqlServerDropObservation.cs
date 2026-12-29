using System.Collections.Immutable;
using Microsoft.Data.SqlClient;
using DbCompare.Core;

namespace DbCompare.SqlServer;

internal static class SqlServerDropObservation
{
    // Same conservative effective-principal server metadata rule as DdlApply.
    internal const string CompleteServerMetadataQuery="""
SELECT CASE WHEN HAS_PERMS_BY_NAME(NULL,NULL,'VIEW ANY DEFINITION')=1
 AND NOT EXISTS(SELECT 1 FROM sys.server_permissions p JOIN sys.login_token tok ON tok.principal_id=p.grantee_principal_id
 WHERE p.state='D' AND p.permission_name IN ('VIEW ANY DEFINITION','VIEW ANY SECURITY DEFINITION','VIEW ANY PERFORMANCE DEFINITION','CONTROL SERVER'))
 THEN 1 ELSE 0 END
""";
    internal static async Task<DropObservation> Read(SqlConnection db,SqlTransaction tx,Func<string,ObjectKind> kind,CancellationToken token)
    {
        try{return await ReadCore(db,tx,kind,token);}
        catch(SqlException e) when(e.Number is 207 or 208 or 229 or 297 or 300 or 40515)
        {
            token.ThrowIfCancellationRequested();
            // Optional physical/destructive evidence unavailable on this
            // engine/principal: retain logical inventory, never enable DROP.
            return new(null,false,ImmutableDictionary<string,DropPhysicalObject>.Empty);
        }
    }
    private static async Task<DropObservation> ReadCore(SqlConnection db,SqlTransaction tx,Func<string,ObjectKind> kind,CancellationToken token)
    {
        SqlCommand Command(string sql){var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
        ObservedSqlDatabase? identity=null;
        bool ddlSafe=false;
        var objects=ImmutableDictionary.CreateBuilder<string,DropPhysicalObject>(StringComparer.Ordinal);
        await using(var q=Command("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')),DB_NAME(),CONVERT(int,DB_ID()),CONVERT(nvarchar(128),CONNECTIONPROPERTY('local_net_address')),CONVERT(int,CONNECTIONPROPERTY('local_tcp_port'))"))
        await using(var r=await q.ExecuteReaderAsync(token))
            if(await r.ReadAsync(token)&&Enumerable.Range(0,5).All(i=>!r.IsDBNull(i)))identity=new(r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetString(3),r.GetInt32(4));
        await using(var q=Command(CompleteServerMetadataQuery))
            if(Convert.ToInt32(await q.ExecuteScalarAsync(token))==1)
            {
                await using var c=Command("SELECT (SELECT COUNT_BIG(*) FROM sys.triggers WHERE parent_class=0 AND is_disabled=0)+(SELECT COUNT_BIG(*) FROM sys.server_triggers WHERE is_disabled=0)");
                ddlSafe=Convert.ToInt64(await c.ExecuteScalarAsync(token))==0;
            }
        if(identity is null||!ddlSafe)return new(identity,ddlSafe,objects.ToImmutable());
        await using(var q=Command("""
SELECT 'SCHEMA',s.name,s.name,CONVERT(nvarchar(128),NULL),s.schema_id,0,CONVERT(nvarchar(30),NULL),CONVERT(varchar(64),NULL),CONVERT(nvarchar(128),NULL)
FROM sys.schemas s
UNION ALL
SELECT RTRIM(o.type),s.name,o.name,CASE WHEN o.parent_object_id<>0 THEN OBJECT_NAME(o.parent_object_id) END,s.schema_id,o.object_id,CONVERT(nvarchar(30),o.modify_date,126),
 CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),OBJECT_DEFINITION(o.object_id))),2),CONVERT(nvarchar(128),sq.current_value)
FROM sys.objects o JOIN sys.schemas s ON o.schema_id=s.schema_id LEFT JOIN sys.sequences sq ON sq.object_id=o.object_id
WHERE o.is_ms_shipped=0 AND (o.parent_object_id=0 OR o.type IN ('TR','TA'))
"""))
        await using(var r=await q.ExecuteReaderAsync(token))
            while(await r.ReadAsync(token))
            {
                var raw=r.GetString(0);var k=kind(raw);if(k is not (ObjectKind.Schema or ObjectKind.Table or ObjectKind.View or ObjectKind.Sequence or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger))continue;
                var key=new ObjectKey(k,r.GetString(1),r.GetString(2),r.IsDBNull(3)?null:r.GetString(3));
                if(!objects.TryAdd(key.Id,new(key,r.GetInt32(4),r.GetInt32(5),raw,r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetString(8))))return new(identity,false,ImmutableDictionary<string,DropPhysicalObject>.Empty);
            }
        return new(identity,ddlSafe,objects.ToImmutable());
    }
}
