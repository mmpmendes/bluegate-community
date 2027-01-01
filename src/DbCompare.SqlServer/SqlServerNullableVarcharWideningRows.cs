using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A complete bounded destination byte/null multiset for the independently
// qualified ordinary finite nullable varchar widening policy. No grants,
// alternate writer, SQL predicates on user data, or changes to a legacy scope.
internal static class SqlServerNullableVarcharWideningRows
{
    internal const int MaximumRows=10000;
    internal const int OriginalMaximumBytes=10;
    internal const int MaximumTotalBytes=8*1024*1024;
    private static bool ValidCapacity(int bytes)=>bytes is >=1 and <=7999;
    internal sealed record Snapshot(ImmutableArray<string> Values,SqlConnection Connection,SqlTransaction Transaction,
        ObjectKey Table,ObjectKey Column,string EvidenceSha256,int Capacity);
    // N denotes NULL; V followed by uppercase hexadecimal bytes is an exact
    // non-null cell, including V alone for empty string. Ordinal comparison is
    // deliberately independent of SQL collation and trailing-space semantics.
    internal static string Encode(byte[]? value)=>value is null?"N":"V"+Convert.ToHexString(value);
    private static bool Valid(string value,int capacity)=>value=="N"||
        value is not null&&value.Length>=1&&value.Length<=1+2*capacity&&value[0]=='V'&&(value.Length-1)%2==0&&
        value.Skip(1).All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool WithinBound(ImmutableArray<string> values,int capacity)=>
        !values.IsDefault&&values.Length<=MaximumRows&&values.All(v=>Valid(v,capacity))&&
        values.Sum(v=>(long)(v.Length-1)/2)<=MaximumTotalBytes;
    internal static bool Equivalent(ImmutableArray<string> before,ImmutableArray<string> after,int capacity=OriginalMaximumBytes)=>
        ValidCapacity(capacity)&&WithinBound(before,capacity)&&WithinBound(after,capacity)&&
        before.SequenceEqual(before.Order(StringComparer.Ordinal))&&after.SequenceEqual(after.Order(StringComparer.Ordinal))&&before.SequenceEqual(after,StringComparer.Ordinal);

    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static void Validate(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable||
            table.Kind!=ObjectKind.Table||column.Kind!=ObjectKind.Column||column.Schema!=table.Schema||column.Parent!=table.Name)
            throw new PlanBlockedException("varchar_widening_transaction","An active serializable writer transaction for the reviewed table and column is required.");
    }
    private static async Task<ImmutableArray<string>> Read(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column,int capacity,CancellationToken token)
    {
        Validate(db,tx,table,column);
        if(!ValidCapacity(capacity))throw new PlanBlockedException("varchar_widening_capacity","Reviewed finite original varchar capacity missing or invalid.");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        // No predicate or SQL sorting on n. Preserve exact native bytes instead
        // of driver codepage conversion; collect all rows or reject >10000.
        q.CommandText="SELECT TOP (10001) CONVERT(varbinary(8000),"+Q(column.Name)+") FROM "+Q(table.Schema)+"."+Q(table.Name)+" WITH (TABLOCKX,HOLDLOCK);";
        var values=ImmutableArray.CreateBuilder<string>();var total=0L;
        await using var r=await q.ExecuteReaderAsync(token);
        if(r.GetFieldType(0)!=typeof(byte[]))
            throw new PlanBlockedException("varchar_widening_rows","Native byte observation unavailable.");
        while(await r.ReadAsync(token))
        {
            if(values.Count>=MaximumRows)
                throw new PlanBlockedException("varchar_widening_row_limit","Destination exceeds the 10000-row verification limit.");
            var bytes=r.IsDBNull(0)?null:r.GetFieldValue<byte[]>(0);
            if(bytes is not null&&bytes.Length>capacity)
                throw new PlanBlockedException("varchar_widening_rows","Destination contains a value outside the reviewed original byte capacity.");
            total+=bytes?.Length??0;
            if(total>MaximumTotalBytes)throw new PlanBlockedException("varchar_widening_byte_limit","Destination exceeds the bounded 8 MiB complete byte witness; no mutation performed by this read.");
            values.Add(Encode(bytes));
        }
        return values.ToImmutable().Order(StringComparer.Ordinal).ToImmutableArray();
    }
    internal static async Task<Snapshot> Before(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column,string evidenceSha256,int capacity,CancellationToken token)
    {
        var values=await Read(db,tx,table,column,capacity,token);
        if(!Equivalent(values,values,capacity))throw new PlanBlockedException("varchar_widening_rows","Complete bounded old values could not be established.");
        return new(values,db,tx,table,column,evidenceSha256,capacity);
    }
    internal static async Task VerifyAfter(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column,string evidenceSha256,int capacity,Snapshot? before,CancellationToken token)
    {
        Validate(db,tx,table,column);
        if(before is null||!ReferenceEquals(before.Connection,db)||!ReferenceEquals(before.Transaction,tx)||
            before.Table!=table||before.Column!=column||before.EvidenceSha256!=evidenceSha256||before.Capacity!=capacity||!Equivalent(before.Values,before.Values,capacity))
            throw new PlanBlockedException("varchar_widening_rows","The bounded old-value witness does not belong to this transaction and review.");
        if(!Equivalent(before.Values,await Read(db,tx,table,column,capacity,token),capacity))
            throw new PlanBlockedException("varchar_widening_rows","The widened destination does not preserve the exact multiset of old bytes and NULLs.");
    }
}
