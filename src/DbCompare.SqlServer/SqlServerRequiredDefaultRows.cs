using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Dormant draft witness: the proposal proves exactly one pre-existing bigint
// NOT NULL column. A complete bounded multiset can be retained without a key.
// Capture within the writer lock and bind to the exact review and transaction.
internal static class SqlServerRequiredDefaultRows
{
    internal const int MaximumRows=10000;
    internal sealed record Snapshot(ImmutableArray<long> SeedValues,SqlConnection Connection,SqlTransaction Transaction,
        string ReviewDigest,ObjectKey Table,ObjectKey Seed,ObjectKey NewColumn,long Literal,RequiredDefaultValueType ValueType);
    internal static bool Equivalent(ImmutableArray<long> before,ImmutableArray<long> after)=>
        !before.IsDefault&&!after.IsDefault&&before.Length<=MaximumRows&&after.Length<=MaximumRows&&
        before.SequenceEqual(after)&&before.SequenceEqual(before.Order())&&after.SequenceEqual(after.Order());
    // A complete bounded scan does not need a database sort. Normalize only
    // the finite set retained by the writer, without dropping duplicates.
    internal static ImmutableArray<long> Canonicalize(ImmutableArray<long> rows)=>
        rows.IsDefault||rows.Length>MaximumRows?default:rows.Order().ToImmutableArray();
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static void Active(SqlConnection db,SqlTransaction tx)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("required_default_transaction","An active serializable writer transaction is required.");
    }
    internal static async Task<Snapshot> Before(SqlConnection db,SqlTransaction tx,SqlServerAddRequiredDefaultEvidence.Review review,CancellationToken token)
    {
        Active(db,tx);var p=review.Proposal;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="SELECT TOP (@limit) "+Q(p.Seed.Name)+" FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+" WITH (TABLOCKX,HOLDLOCK);";
        q.Parameters.Add("@limit",SqlDbType.Int).Value=MaximumRows+1;
        var rows=ImmutableArray.CreateBuilder<long>();await using var r=await q.ExecuteReaderAsync(token);
        while(await r.ReadAsync(token))
        {
            if(r.IsDBNull(0)||rows.Count>=MaximumRows)throw new PlanBlockedException("required_default_row_limit","Old data are unavailable or exceed the 10000-row verification limit.");
            rows.Add(r.GetInt64(0));
        }
        var ordered=Canonicalize(rows.ToImmutable());
        if(!Equivalent(ordered,ordered))throw new PlanBlockedException("required_default_rows","The complete old-value multiset is unavailable.");
        return new(ordered,db,tx,review.Digest,p.Table,p.Seed,p.Column,p.Literal,p.ValueType);
    }
    internal static async Task VerifyAfter(SqlConnection db,SqlTransaction tx,SqlServerAddRequiredDefaultEvidence.Review review,Snapshot before,CancellationToken token)
    {
        Active(db,tx);
        var p=review.Proposal;
        if(!ReferenceEquals(before.Connection,db)||!ReferenceEquals(before.Transaction,tx))throw new PlanBlockedException("required_default_transaction","The row witness belongs to another transaction.");
        if(before.ReviewDigest!=review.Digest||before.Table!=p.Table||before.Seed!=p.Seed||before.NewColumn!=p.Column||before.Literal!=p.Literal||before.ValueType!=p.ValueType||!Equivalent(before.SeedValues,before.SeedValues))
            throw new PlanBlockedException("required_default_review","The bounded row witness differs from the exact reviewed column/effect.");await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="SELECT TOP (@limit) "+Q(p.Seed.Name)+","+Q(p.Column.Name)+" FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+" WITH (TABLOCKX,HOLDLOCK);";
        q.Parameters.Add("@limit",SqlDbType.Int).Value=MaximumRows+1;
        var rows=ImmutableArray.CreateBuilder<long>();await using var r=await q.ExecuteReaderAsync(token);
        if(r.GetFieldType(0)!=typeof(long)||r.GetFieldType(1)!=(p.ValueType==RequiredDefaultValueType.Int64?typeof(long):typeof(int)))
            throw new PlanBlockedException("required_default_rows","Native row types differ from the reviewed seed and new column type.");
        while(await r.ReadAsync(token))
        {
            if(r.IsDBNull(0)||r.IsDBNull(1)||rows.Count>=MaximumRows)throw new PlanBlockedException("required_default_rows","The new values or bounded row count differ from the review.");
            var actual=p.ValueType==RequiredDefaultValueType.Int64?r.GetInt64(1):r.GetInt32(1);
            if(actual!=p.Literal)throw new PlanBlockedException("required_default_rows","The new values differ from the exact typed literal review.");
            rows.Add(r.GetInt64(0));
        }
        if(!Equivalent(before.SeedValues,Canonicalize(rows.ToImmutable())))throw new PlanBlockedException("required_default_rows","The multiset of old values changed.");
    }
}
