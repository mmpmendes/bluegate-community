using System.Collections.Immutable;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Widening-specific evidence; this does not authorize or execute DDL. Callers
// must hold the reviewed table lock while capturing and comparing observations.
internal static class SqlServerWideningStatistics
{
    internal sealed record Row(int? StatisticsId,string? StatisticsName,bool? AutoCreated,bool? UserCreated,int? StatisticsColumnId,int? ColumnId,string? ColumnName,bool? NoRecompute=null,bool? HasFilter=null,bool? IndexBacked=null);
    internal sealed record Observation(int ObjectId,string Schema,string Table,ImmutableArray<Row> Rows);

    // Missing or malformed evidence never means an empty inventory. Requiring an
    // empty TABLE rather than just an empty column also rejects index statistics.
    internal static bool Empty(Observation? value,ObjectKey table)
    {
        if(value is null||table.Kind!=ObjectKind.Table||value.ObjectId<=0||
            !StringComparer.Ordinal.Equals(value.Schema,table.Schema)||!StringComparer.Ordinal.Equals(value.Table,table.Name)||value.Rows.IsDefault||value.Rows.Length!=1)return false;
        var row=value.Rows[0];
        return row.StatisticsId is null&&row.StatisticsName is null&&row.AutoCreated is null&&row.UserCreated is null&&
            row.StatisticsColumnId is null&&row.ColumnId is null&&row.ColumnName is null&&row.NoRecompute is null&&row.HasFilter is null&&row.IndexBacked is null;
    }

    // Identity is part of the proof so a drop/recreate cannot look unchanged.
    internal static bool SameEmptyTable(Observation? before,Observation? after,ObjectKey table)=>
        Empty(before,table)&&Empty(after,table)&&before!.ObjectId==after!.ObjectId;

    // Capture on the caller's existing transaction; the caller must independently
    // establish the reviewed database identity and take the exclusive table lock.
    // Strict metadata and SELECT checks intentionally fail closed. No grants,
    // statistics updates, or DDL are performed by this observation.
    internal static async Task<Observation?> Read(SqlConnection db,SqlTransaction tx,ObjectKey table,CancellationToken token,bool additionalFill=false)
    {
        if(table.Kind!=ObjectKind.Table)return null;
        await using(var visibility=db.CreateCommand())
        {
            visibility.Transaction=tx;
            visibility.CommandText="SELECT CASE WHEN CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND ("+
                SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.stats_columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1"+
                (additionalFill?" AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1":"")+" THEN 1 ELSE 0 END";
            if(Convert.ToInt32(await visibility.ExecuteScalarAsync(token))!=1)return null;
        }
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="""
SELECT t.object_id,s.name,t.name,st.stats_id,st.name,st.auto_created,st.user_created,
       sc.stats_column_id,sc.column_id,c.name
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
LEFT JOIN sys.stats st ON st.object_id=t.object_id
LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id
LEFT JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id
WHERE t.is_ms_shipped=0 AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),@schema)
 AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),@table)
ORDER BY st.stats_id,sc.stats_column_id;
""";
        if(additionalFill)q.CommandText=q.CommandText.Replace("sc.stats_column_id,sc.column_id,c.name",
            "sc.stats_column_id,sc.column_id,c.name,st.no_recompute,st.has_filter, CASE WHEN st.stats_id IS NULL THEN NULL WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=st.object_id AND i.index_id=st.stats_id) THEN CONVERT(bit,1) ELSE CONVERT(bit,0) END",StringComparison.Ordinal);
        q.Parameters.Add(new SqlParameter("@schema",System.Data.SqlDbType.NVarChar,128){Value=table.Schema});
        q.Parameters.Add(new SqlParameter("@table",System.Data.SqlDbType.NVarChar,128){Value=table.Name});
        var rows=ImmutableArray.CreateBuilder<Row>();int? id=null;string? schema=null,name=null;
        await using var reader=await q.ExecuteReaderAsync(token);
        while(await reader.ReadAsync(token))
        {
            var next=reader.GetInt32(0);var nextSchema=reader.GetString(1);var nextName=reader.GetString(2);
            if(id is not null&&(id!=next||schema!=nextSchema||name!=nextName))return null;
            id=next;schema=nextSchema;name=nextName;
            rows.Add(new(reader.IsDBNull(3)?null:reader.GetInt32(3),reader.IsDBNull(4)?null:reader.GetString(4),
                reader.IsDBNull(5)?null:reader.GetBoolean(5),reader.IsDBNull(6)?null:reader.GetBoolean(6),
                reader.IsDBNull(7)?null:reader.GetInt32(7),reader.IsDBNull(8)?null:reader.GetInt32(8),reader.IsDBNull(9)?null:reader.GetString(9),
                !additionalFill||reader.IsDBNull(10)?null:reader.GetBoolean(10),!additionalFill||reader.IsDBNull(11)?null:reader.GetBoolean(11),!additionalFill||reader.IsDBNull(12)?null:reader.GetBoolean(12)));
        }
        return id is null?null:new(id.Value,schema!,name!,rows.ToImmutable());
    }
}
