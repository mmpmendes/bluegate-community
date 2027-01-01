using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Read-only partial observation. It is not registered in comparison and does
// not assert complete namespace/dependency visibility or authorize a write.
internal static class SqlServerSchemaTableObservation
{
    internal sealed record Observation(ObservedSqlDatabase Database,string Fingerprint,int? SchemaId,
        string? OwnerSid,int SchemaObjects,int MatchingTable,int MatchingColumn,bool CompleteScope);

    internal static async Task<Observation?> Read(SqlConnection db,SqlTransaction tx,ObjectKey schema,ObjectKey table,ObjectKey column,CancellationToken token)
    {
        if(tx.Connection!=db||schema.Kind!=ObjectKind.Schema||schema.Parent is not null||schema.Name!=schema.Schema||
            table.Kind!=ObjectKind.Table||table.Parent is not null||table.Schema!=schema.Name||
            column.Kind!=ObjectKind.Column||column.Schema!=schema.Name||column.Parent!=table.Name)return null;
        try
        {
            var catalog=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
            if(catalog.Drop.Identity is null||!catalog.Drop.DdlSafe)return null;
            await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
            q.CommandText="""
SELECT s.schema_id,CONVERT(varchar(170),p.sid,2),
 (SELECT COUNT(*) FROM sys.objects o WHERE o.schema_id=s.schema_id),
 (SELECT COUNT(*) FROM sys.tables t WHERE t.schema_id=s.schema_id AND t.name=@table),
 (SELECT COUNT(*) FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE t.schema_id=s.schema_id AND t.name=@table AND c.name=@column)
FROM (SELECT 1 AS singleton) seed
LEFT JOIN sys.schemas s ON s.name=@schema
LEFT JOIN sys.database_principals p ON p.principal_id=s.principal_id
WHERE HAS_PERMS_BY_NAME('sys.schemas','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_principals','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1;
""";
            q.Parameters.Add("@schema",SqlDbType.NVarChar,128).Value=schema.Name;
            q.Parameters.Add("@table",SqlDbType.NVarChar,128).Value=table.Name;
            q.Parameters.Add("@column",SqlDbType.NVarChar,128).Value=column.Name;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||r.IsDBNull(2)||r.IsDBNull(3)||r.IsDBNull(4))return null;
            var row=new Observation(catalog.Drop.Identity,catalog.Snapshot.Fingerprint,r.IsDBNull(0)?null:r.GetInt32(0),
                r.IsDBNull(1)?null:r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),false);
            return await r.ReadAsync(token)?null:row;
        }
        catch(SqlException ex) when(ex.Number is 207 or 208 or 229 or 297 or 300 or 1222)
        {token.ThrowIfCancellationRequested();return null;}
        catch(PlanBlockedException){token.ThrowIfCancellationRequested();return null;}
    }
}
