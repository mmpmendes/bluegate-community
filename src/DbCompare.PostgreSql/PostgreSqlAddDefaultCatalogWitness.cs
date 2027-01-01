using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

// Server-owned, read-only, bounded journal of the *actual* catalog query path.
// Neither the collector nor the replay accepts query text from clients. This
// remains draft until the fresh under-lock observation is proven natively.
public sealed class PostgreSqlAddDefaultCatalogWitness
{
    internal sealed record Cell(string Type,string? Value);
    internal sealed record Entry(string TypedSql,string RawSql,int ExpressionIndex,string ObservationHash,int Rows);
    private readonly ImmutableArray<Entry> entries;
    [System.Text.Json.Serialization.JsonIgnore] public CatalogSnapshot Catalog{get;}
    public string Digest{get;}
    internal PostgreSqlAddDefaultCatalogWitness(CatalogSnapshot catalog,ImmutableArray<Entry> entries)
    {Catalog=catalog;this.entries=entries;Digest=ModelJson.Hash(ModelJson.Serialize(new{catalog.Fingerprint,entries}));}
    internal static (string Sql,int Index) RawQuery(string sql)
    {
        const string needle="pg_get_expr(ad.adbin,ad.adrelid,true)";
        if(!sql.Contains(needle,StringComparison.Ordinal))return(sql,-1);
        if(sql.IndexOf(needle,StringComparison.Ordinal)!=sql.LastIndexOf(needle,StringComparison.Ordinal))throw new PlanBlockedException("pg_add_default_witness_projection","Unrecognized DEFAULT expression projection");
        // Exactly the two known catalog projections, never arbitrary rewriting.
        var index=sql.StartsWith("SELECT a.attrelid::bigint,a.attnum::int,a.attname,",StringComparison.Ordinal)?6:
            sql.StartsWith("SELECT ad.adrelid::bigint,ad.adnum::int,",StringComparison.Ordinal)?2:-1;
        if(index<0)throw new PlanBlockedException("pg_add_default_witness_projection","Unrecognized DEFAULT expression projection");
        return(sql.Replace(needle,"ad.adbin::text",StringComparison.Ordinal),index);
    }
    private static string Value(object o)=>o switch
    {
        string s=>s,bool b=>b?"true":"false",byte n=>n.ToString(CultureInfo.InvariantCulture),sbyte n=>n.ToString(CultureInfo.InvariantCulture),
        ushort n=>n.ToString(CultureInfo.InvariantCulture),short n=>n.ToString(CultureInfo.InvariantCulture),uint n=>n.ToString(CultureInfo.InvariantCulture),
        int n=>n.ToString(CultureInfo.InvariantCulture),ulong n=>n.ToString(CultureInfo.InvariantCulture),long n=>n.ToString(CultureInfo.InvariantCulture),
        float n=>BitConverter.SingleToInt32Bits(n).ToString("x8",CultureInfo.InvariantCulture),double n=>BitConverter.DoubleToInt64Bits(n).ToString("x16",CultureInfo.InvariantCulture),
        decimal n=>string.Join(":",decimal.GetBits(n).Select(v=>v.ToString("x8",CultureInfo.InvariantCulture))),byte[] a=>Convert.ToHexString(a),
        DateTime t=>t.Ticks.ToString(CultureInfo.InvariantCulture)+":"+(int)t.Kind,DateTimeOffset t=>t.Ticks.ToString(CultureInfo.InvariantCulture)+":"+t.Offset.Ticks.ToString(CultureInfo.InvariantCulture),
        _=>throw new PlanBlockedException("pg_add_default_witness_cell","Unsupported lossless catalog value type")
    };
    private static async Task<Cell[][]> Read(NpgsqlConnection db,NpgsqlTransaction tx,string sql,CancellationToken token)
    {
        if(!sql.StartsWith("SELECT ",StringComparison.Ordinal))throw new PlanBlockedException("pg_add_default_witness_query","Catalog witness only admits native SELECT projections");
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=5};await using var r=await q.ExecuteReaderAsync(token);
        if(r.FieldCount>128)throw new PlanBlockedException("pg_add_default_witness_bound","Catalog witness field limit exceeded");
        var rows=new List<Cell[]>();long bytes=0;
        while(await r.ReadAsync(token))
        {
            if(rows.Count>=4096)throw new PlanBlockedException("pg_add_default_witness_bound","Catalog witness row limit exceeded");
            var row=new Cell[r.FieldCount];for(int i=0;i<row.Length;i++)
            {
                var type=r.GetDataTypeName(i);var value=r.IsDBNull(i)?null:Value(r.GetValue(i));
                bytes+=Encoding.UTF8.GetByteCount(type)+(value is null?0:Encoding.UTF8.GetByteCount(value));
                if(bytes>8*1024*1024)throw new PlanBlockedException("pg_add_default_witness_bound","Catalog witness byte limit exceeded");
                row[i]=new(type,value);
            }
            rows.Add(row);
        }
        return rows.ToArray();
    }
    internal static bool NoDefaults(Cell[][] rows,int expressionIndex)=>expressionIndex>=0&&rows.All(row=>row.Length>expressionIndex&&row[expressionIndex].Value is null);
    internal static bool SameProjection(Cell[][] typed,Cell[][] raw,int expressionIndex)=>NoDefaults(typed,expressionIndex)&&NoDefaults(raw,expressionIndex)&&
        typed.Length==raw.Length&&typed.Zip(raw).All(x=>x.First.SequenceEqual(x.Second));
    // Narrow initial proof: no current DEFAULT in either global target
    // expression projection. Do not generalize the existing scoped AST proof
    // to other defaults. Additional non-NULL expressions reject the candidate.
    internal sealed class Capture
    {
        private readonly List<Entry> entries=[];private long rows;
        internal async Task Observe(NpgsqlConnection db,NpgsqlTransaction tx,string sql,CancellationToken token)
        {
            if(entries.Count>=64)throw new PlanBlockedException("pg_add_default_witness_bound","Catalog witness query count exceeded");
            var (raw,index)=RawQuery(sql);var values=await Read(db,tx,raw,token);rows+=values.Length;
            if(rows>32768)throw new PlanBlockedException("pg_add_default_witness_bound","Catalog witness total row limit exceeded");
            if(index>=0&&!SameProjection(await Read(db,tx,sql,token),values,index))throw new PlanBlockedException("pg_add_default_global_defaults","ADD DEFAULT requires complete no-DEFAULT target projection evidence; other global defaults remain unsupported in this recut");
            entries.Add(new(sql,raw,index,ModelJson.Hash(ModelJson.Serialize(values)),values.Length));
        }
        internal PostgreSqlAddDefaultCatalogWitness Complete(CatalogSnapshot snapshot)
        {
            // Both deparse call sites must have actually executed. All other
            // calls observed by the ordinary catalog method are retained in
            // order, including conditional probes and their guard results.
            if(entries.Count<20||entries.Count(x=>x.ExpressionIndex==6)!=1||entries.Count(x=>x.ExpressionIndex==2)!=1||entries.Select(x=>x.TypedSql).Distinct(StringComparer.Ordinal).Count()!=entries.Count)
                throw new PlanBlockedException("pg_add_default_witness_scope","Complete catalog query path is unavailable");
            return new(snapshot,entries.ToImmutableArray());
        }
    }
    private static async Task RequireReadSnapshot(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel is not(IsolationLevel.RepeatableRead or IsolationLevel.Serializable))
            throw new PlanBlockedException("pg_add_default_witness_snapshot","Independent read-only snapshot required");
        await using var q=new NpgsqlCommand("SELECT current_setting('transaction_read_only')='on' AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on' AND current_setting('server_version_num')::int BETWEEN 170000 AND 179999 AND has_table_privilege('pg_catalog.pg_attrdef','SELECT')",db,tx){CommandTimeout=5};
        if(await q.ExecuteScalarAsync(token) is not true)throw new PlanBlockedException("pg_add_default_witness_snapshot","Canonical read-only snapshot and DEFAULT catalog visibility required");
    }
    internal static Task RequireCaptureSnapshot(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)=>RequireReadSnapshot(db,tx,token);
    // Fresh snapshot while the original writer holds the table lock. Compare
    // every captured query result, using only the two admitted substitutions.
    // Any drift/timeout/permission error blocks. This is not a proof against
    // arbitrary concurrent DDL after the boundary; exclusive maintenance is
    // still required and native validation is independently mandatory.
    public async Task<bool> MatchesFresh(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        await RequireReadSnapshot(db,tx,token);
        if(Digest!=ModelJson.Hash(ModelJson.Serialize(new{Catalog.Fingerprint,entries})))return false;
        long rows=0;
        foreach(var e in entries)
        {
            if(RawQuery(e.TypedSql)!=(e.RawSql,e.ExpressionIndex))return false;
            var values=await Read(db,tx,e.RawSql,token);rows+=values.Length;
            if(rows>32768||values.Length!=e.Rows||e.ExpressionIndex>=0&&!NoDefaults(values,e.ExpressionIndex)||ModelJson.Hash(ModelJson.Serialize(values))!=e.ObservationHash)return false;
        }
        return true;
    }
}
public sealed partial class PostgreSqlAdapter
{
    public static async Task<PostgreSqlAddDefaultCatalogWitness> CaptureAddDefaultCatalogWitness(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        if(!AddDefaultCatalogWitnessNativeGatePassed)throw new PlanBlockedException("pg_add_default_witness_gate","Global ADD DEFAULT witness is not admitted until native validation");
        await PostgreSqlAddDefaultCatalogWitness.RequireCaptureSnapshot(db,tx,token);
        var capture=new PostgreSqlAddDefaultCatalogWitness.Capture();
        var catalog=await CatalogInTransactionCore(db,tx,token,capture);
        return capture.Complete(catalog);
    }
    public static bool AddDefaultCatalogWitnessNativeGatePassed=>false;
}
