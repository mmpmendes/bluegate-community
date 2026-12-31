using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// In the staged smallint -> int policy, prove all old destination values survive
// the physical rewrite. Only the admitted one-column ordinary heap is accepted
// by the caller. Reuse its existing writer and lock; no extra permissions.
internal static class SqlServerIntegerWideningRows
{
    internal const int MaximumRows=10000;
    internal sealed record Snapshot(ImmutableArray<int> Values,SqlConnection Connection,SqlTransaction Transaction,
        ObjectKey Table,ObjectKey Column,string EvidenceSha256);
    internal static bool Equivalent(ImmutableArray<int> before,ImmutableArray<int> after)=>
        !before.IsDefault&&!after.IsDefault&&before.Length<=MaximumRows&&after.Length<=MaximumRows&&
        before.All(x=>x is >=short.MinValue and <=short.MaxValue)&&
        before.SequenceEqual(before.Order())&&after.SequenceEqual(after.Order())&&before.SequenceEqual(after);

    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";

    private static void Validate(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable||
            table.Kind!=ObjectKind.Table||column.Kind!=ObjectKind.Column||column.Schema!=table.Schema||column.Parent!=table.Name)
            throw new PlanBlockedException("integer_widening_transaction","An active serializable writer transaction for the reviewed table and column is required.");
    }

    private static async Task<ImmutableArray<int>> Read(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column,bool widened,CancellationToken token)
    {
        Validate(db,tx,table,column);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="SELECT TOP (10001) "+Q(column.Name)+" FROM "+Q(table.Schema)+"."+Q(table.Name)+" WITH (TABLOCKX,HOLDLOCK) ORDER BY "+Q(column.Name)+";";
        var values=ImmutableArray.CreateBuilder<int>();
        await using var r=await q.ExecuteReaderAsync(token);
        while(await r.ReadAsync(token))
        {
            if(r.IsDBNull(0)||values.Count>=MaximumRows)
                throw new PlanBlockedException("integer_widening_row_limit","Destination data is unavailable or exceeds the 10000-row verification limit.");
            values.Add(widened?r.GetInt32(0):r.GetInt16(0));
        }
        return values.ToImmutable();
    }

    internal static async Task<Snapshot> Before(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column,string evidenceSha256,CancellationToken token)
    {
        var values=await Read(db,tx,table,column,false,token);
        if(!Equivalent(values,values))throw new PlanBlockedException("integer_widening_rows","Complete bounded old values could not be established.");
        return new(values,db,tx,table,column,evidenceSha256);
    }

    internal static async Task VerifyAfter(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey column,string evidenceSha256,Snapshot? before,CancellationToken token)
    {
        Validate(db,tx,table,column);
        if(before is null||!ReferenceEquals(before.Connection,db)||!ReferenceEquals(before.Transaction,tx)||
            before.Table!=table||before.Column!=column||before.EvidenceSha256!=evidenceSha256||!Equivalent(before.Values,before.Values))
            throw new PlanBlockedException("integer_widening_rows","The bounded old-value witness does not belong to this transaction and review.");
        if(!Equivalent(before.Values,await Read(db,tx,table,column,true,token)))
            throw new PlanBlockedException("integer_widening_rows","The widened destination does not preserve the exact multiset of old values.");
    }
}
