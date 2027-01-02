using System.Data;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;

// Only the two fixed disposable marked drivers call this diagnostic after
// validating both endpoint nonces. No changes to data or native metadata.
internal static class PgFillLockedReaderLab
{
    internal static async Task Verify(string writer,string reader,PostgreSqlAdapter.FillProductLockedReader expected,string principal,string fingerprint,CancellationToken ct)
    {
        void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        var key=expected.Scope.Selected;var table=expected.Scope.Table;
        var w=new NpgsqlConnectionStringBuilder(writer){Pooling=false};var r=new NpgsqlConnectionStringBuilder(reader){Pooling=false};
        Require(w.Host=="127.0.0.1"&&r.Host=="127.0.0.1"&&w.Database=="dbcmp"&&r.Database=="dbcmp"&&
            w.Port==r.Port&&w.Username=="dbcmp_writer"&&r.Username=="dbcmp_reader"&&principal==r.Username&&table.Schema=="bg_id_scope","marked disposable fill lock diagnostic endpoints");
        static string Q(string value)=>"\""+value.Replace("\"","\"\"")+"\"";
        await using var owner=new NpgsqlConnection(w.ConnectionString);await owner.OpenAsync(ct);
        await using var lockTx=await owner.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using(var q=new NpgsqlCommand("SET LOCAL lock_timeout='2s'; LOCK TABLE ONLY "+Q(table.Schema)+"."+Q(table.Name)+" IN ACCESS EXCLUSIVE MODE",owner,lockTx){CommandTimeout=5})
            await q.ExecuteNonQueryAsync(ct);
        // Deliberately reproduce the original deparser self-block on the
        // selected existing DEFAULT while the independent writer holds the
        // table lock. Statement is bounded and rolled back before raw replay.
        await using(var independent=new NpgsqlConnection(r.ConnectionString))
        {
            await independent.OpenAsync(ct);await using var tx=await independent.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL lock_timeout='200ms'; SET LOCAL search_path TO pg_catalog;",independent,tx){CommandTimeout=5})
                await setup.ExecuteNonQueryAsync(ct);
            bool blocked=false;
            await using(var q=new NpgsqlCommand("""
SELECT pg_catalog.pg_get_expr(d.adbin,d.adrelid,true)
FROM pg_catalog.pg_attrdef d
JOIN pg_catalog.pg_class c ON c.oid=d.adrelid
JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=d.adrelid AND a.attnum=d.adnum
WHERE n.nspname=@schema AND c.relname=@table AND a.attname=@column
""",independent,tx){CommandTimeout=5})
            {
                q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);q.Parameters.AddWithValue("column",key.Name);
                try{_=await q.ExecuteScalarAsync(ct);}catch(PostgresException e) when(e.SqlState=="55P03"){blocked=true;}
            }
            Require(blocked,"exact target DEFAULT deparser waits on writer's exclusive lock");
            await tx.RollbackAsync(ct);
        }
        Require(await PostgreSqlAdapter.MatchesFillLockedReader(r,expected,principal,fingerprint,ct),"exact reader journal+selected raw/physical identity succeeds under same lock");
        Require(!await PostgreSqlAdapter.MatchesFillLockedReader(r,expected with{SelectedRaw=ModelJson.Hash("different selected raw")},principal,fingerprint,ct),
            "detached raw witness digest rejected");
        Require(!await PostgreSqlAdapter.MatchesFillLockedReader(r,expected,"wrong_reader",fingerprint,ct),"wrong reader rejected");
        await lockTx.RollbackAsync(ct);
    }
}
