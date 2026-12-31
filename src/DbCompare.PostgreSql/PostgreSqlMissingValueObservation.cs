using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Scoped, read-only preparation for future reviewed policies. This method
    // is not called by ordinary comparison, planning or any DDL writer.
    // The caller must separately establish physical endpoint identity, complete
    // scope visibility and freshness; this observation does not authorize DDL.
    internal sealed record DefaultAttributeMetadata(int? StatisticsTarget,string? InternalVersionOption);
    private sealed record ScopedMissingValueObservation(MissingValueEvidence Evidence,DefaultAttributeMetadata Metadata);
    // Only the separately reviewed existing-DEFAULT observation may use the
    // pinned PG17 metadata representation. Preserve the raw accepted metadata;
    // never discard arbitrary options as though they were default settings.
    internal static DefaultAttributeMetadata? ClassifyDefaultAttributeMetadata(int? stats,string[]? options)
    {
        if(stats is not (null or -1))return null;
        if(options is null)return new(stats,null);
        if(options.Length!=1||options[0] is not { } option||!option.StartsWith("pg_attver=",StringComparison.Ordinal))return null;
        var text=option["pg_attver=".Length..];
        if(!uint.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var number)||number==0||number.ToString(CultureInfo.InvariantCulture)!=text)return null;
        return new(stats,option);
    }
    private static bool ValidDefaultAttributeMetadata(DefaultAttributeMetadata? metadata)=>metadata is not null&&
        ClassifyDefaultAttributeMetadata(metadata.StatisticsTarget,metadata.InternalVersionOption is null?null:[metadata.InternalVersionOption])==metadata;
    internal static async Task<MissingValueEvidence?> ReadScopedMissingValue(
        NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey column,CancellationToken token)=>
        (await ReadScopedMissingValueMetadata(db,tx,column,false,token))?.Evidence;
    private static async Task<ScopedMissingValueObservation?> ReadScopedMissingValueMetadata(
        NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey column,bool allowObservedDefaultMetadata,CancellationToken token)
    {
        if(column.Kind!=ObjectKind.Column||column.Parent is null)return null;
        await using(var gate=db.CreateCommand())
        {
            gate.Transaction=tx;gate.CommandTimeout=45;
            gate.CommandText="""
SELECT current_setting('server_version_num')::int BETWEEN 170000 AND 179999
 AND has_table_privilege('pg_catalog.pg_attribute','SELECT')
 AND has_table_privilege('pg_catalog.pg_class','SELECT')
 AND has_table_privilege('pg_catalog.pg_namespace','SELECT')
 AND has_table_privilege('pg_catalog.pg_type','SELECT')
 AND has_table_privilege('pg_catalog.pg_am','SELECT')
 AND has_table_privilege('pg_catalog.pg_inherits','SELECT')
 AND COALESCE(has_function_privilege(to_regprocedure('pg_catalog.array_send(anyarray)'),'EXECUTE'),false)
""";
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        }
        await using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandTimeout=45;
        cmd.CommandText="""
SELECT c.oid::bigint,a.attnum::int,a.atthasmissing,
 CASE WHEN a.attmissingval IS NOT NULL THEN pg_catalog.array_send(a.attmissingval) END,a.attstattarget,a.attoptions
FROM pg_catalog.pg_attribute a
JOIN pg_catalog.pg_class c ON c.oid=a.attrelid
JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
JOIN pg_catalog.pg_type t ON t.oid=a.atttypid
JOIN pg_catalog.pg_am am ON am.oid=c.relam
WHERE n.nspname=@schema AND c.relname=@table AND a.attname=@column
 AND a.attnum>0 AND NOT a.attisdropped AND a.atttypid=23 AND a.atttypmod=-1
 AND a.attidentity='' AND a.attgenerated='' AND a.attacl IS NULL
 AND (@allowObservedDefaultMetadata OR (a.attstattarget=-1 AND a.attoptions IS NULL)) AND a.attislocal AND a.attinhcount=0
 AND a.attstorage=t.typstorage AND a.attcompression=''
 AND c.relkind='r' AND c.relpersistence='p' AND NOT c.relispartition
 AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity AND c.reloptions IS NULL
 AND c.reltablespace=0 AND c.relreplident='d' AND am.amname='heap'
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits i WHERE i.inhrelid=c.oid OR i.inhparent=c.oid)
""";
        cmd.Parameters.AddWithValue("schema",column.Schema);
        cmd.Parameters.AddWithValue("table",column.Parent);
        cmd.Parameters.AddWithValue("column",column.Name);
        cmd.Parameters.AddWithValue("allowObservedDefaultMetadata",allowObservedDefaultMetadata);
        await using var reader=await cmd.ExecuteReaderAsync(token);
        if(!await reader.ReadAsync(token))return null;
        var result=ObserveMissingValue(column,reader.GetInt64(0),reader.GetInt32(1),true,
            reader.IsDBNull(2)?null:reader.GetBoolean(2),reader.IsDBNull(3)?null:reader.GetFieldValue<byte[]>(3));
        var metadata=ClassifyDefaultAttributeMetadata(reader.IsDBNull(4)?null:reader.GetInt32(4),reader.IsDBNull(5)?null:reader.GetFieldValue<string[]>(5));
        if(result is null||metadata is null)return null;
        // The preexisting strict scoped method cannot use this new metadata representation.
        if(!allowObservedDefaultMetadata&&(metadata.StatisticsTarget!=-1||metadata.InternalVersionOption is not null))return null;
        return await reader.ReadAsync(token)?null:new(result,metadata);
    }
}
