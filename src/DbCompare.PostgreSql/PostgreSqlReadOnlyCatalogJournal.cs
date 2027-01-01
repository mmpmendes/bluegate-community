using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Private diagnostic journal for the actual normal read-only catalog path.
    // No Apply/preview caller and no admission/authority bit. A successful
    // comparison is a statement about one observed unchanged snapshot only.
    internal sealed class ReadOnlyCatalogJournal
    {
        internal enum RowOrder { Exact, Multiset }
        private sealed record Entry(string Original,string Replay,RowOrder Ordering,int Rows,string Hash);

        // Fixed SQL identities from the actual catalog path on this revision.
        // If a guarded query is not executed (including insufficient catalog
        // privileges), no inference from the number of unrelated queries is made.
        private const string GlobalColumnId="a1542a3a6b9bd693b99ed7f3f06a0a1d961318e9d0e8a0438681e7eb8efe1f9b";
        private const string LiteralDefaultId="9ef83a0b62e0533dca768e926efacb7d89755b5394882d4b330f12dbcdb23a53";
        private const string CheckId="532bafc0e85ec5b49d3c0e59a195ef2f0085a8320492a9bc2f36fceefa2f0203";
        private const string StrictCheckId="ffdec0139a18ebd27d54840e26af24a8d2aec530a515fdf674017b193ea52c87";
        private const string SignedCheckId="78a66d4dd9ea2b79d85b505a3c996f07ebc1d2ed8688d374555a087c488830e3";
        private const string DateDefaultId="dee1810e358a45a978be90f54c48da996e5b4daecccbfbbc9e725eae77b324c4";
        internal static ImmutableArray<string> RequiredIds => [GlobalColumnId,CheckId,StrictCheckId,SignedCheckId,LiteralDefaultId,DateDefaultId];
        internal static bool KnownQueryDefinitions()=>
            ModelJson.Hash(PostgreSqlCheckComparisonObservation.CatalogObservationSql)==CheckId&&
            ModelJson.Hash(PostgreSqlStrictCheckComparisonObservation.CatalogObservationSql)==StrictCheckId&&
            ModelJson.Hash(PostgreSqlSignedCheckComparisonObservation.CatalogObservationSql)==SignedCheckId&&
            ModelJson.Hash(DateFunctionDefaultObservationSql)==DateDefaultId;
        internal static bool ManifestValidIds(IEnumerable<string> observed)
        {
            var ids=observed.ToArray();var required=RequiredIds;
            return KnownQueryDefinitions()&&ids.Length>=20&&required.Distinct(StringComparer.Ordinal).Count()==required.Length&&
                ids.Where(id=>required.Contains(id,StringComparer.Ordinal)).SequenceEqual(required,StringComparer.Ordinal);
        }
        internal static RowOrder Ordering(string sql)
        {
            var id=ModelJson.Hash(sql);var required=RequiredIds;
            // These fixed results feed grouped/identity-keyed evidence and
            // canonical coverage, so their row order is immaterial. The global
            // column projection and every unclassified query remain exact-order;
            // this may reject unstable results but never silently ignores order.
            return id==LiteralDefaultId||id==required[1]||id==required[2]||id==required[3]||id==required[5]
                ?RowOrder.Multiset:RowOrder.Exact;
        }
        private readonly ImmutableArray<Entry> entries;
        private readonly GlobalDefaultProjectionContract.Observation defaults;
        internal string Fingerprint=>defaults.Fingerprint;
        internal int QueryCount=>entries.Length;
        internal IdentityDatabase Physical=>defaults.Physical;
        internal EndpointIdentity Endpoint=>defaults.Endpoint;
        internal string Digest=>digest;
        internal int DateProjectionRows=>entries.Where(e=>e.Original==DateFunctionDefaultObservationSql).Sum(e=>e.Rows);
        private readonly string digest;
        private ReadOnlyCatalogJournal(GlobalDefaultProjectionContract.Observation defaults,ImmutableArray<Entry> entries)
        {
            this.defaults=defaults;this.entries=entries;
            digest=ModelJson.Hash(ModelJson.Serialize(new{defaults.Digest,Entries=entries}));
        }

        private static string ReplaySql(string sql)
        {
            // The only third qualified deparser in the DEFAULT projection.
            // Rewriting is limited to fixed server-owned queries.
            if(sql==DateFunctionDefaultObservationSql)
                return sql.Replace("pg_catalog.pg_get_expr(ad.adbin,ad.adrelid,true)","ad.adbin::text",StringComparison.Ordinal);
            return PostgreSqlAddDefaultCatalogWitness.RawQuery(sql).Sql;
        }

        private static string Value(object value)=>value switch
        {
            string s=>s,bool b=>b?"true":"false",
            short n=>n.ToString(CultureInfo.InvariantCulture),int n=>n.ToString(CultureInfo.InvariantCulture),
            long n=>n.ToString(CultureInfo.InvariantCulture),uint n=>n.ToString(CultureInfo.InvariantCulture),
            ulong n=>n.ToString(CultureInfo.InvariantCulture),byte n=>n.ToString(CultureInfo.InvariantCulture),
            sbyte n=>n.ToString(CultureInfo.InvariantCulture),ushort n=>n.ToString(CultureInfo.InvariantCulture),
            char c=>c.ToString(),byte[] b=>Convert.ToHexString(b),
            decimal n=>string.Join(":",decimal.GetBits(n).Select(v=>v.ToString("x8",CultureInfo.InvariantCulture))),
            float n=>BitConverter.SingleToInt32Bits(n).ToString("x8",CultureInfo.InvariantCulture),
            double n=>BitConverter.DoubleToInt64Bits(n).ToString("x16",CultureInfo.InvariantCulture),
            DateTime d=>d.Ticks.ToString(CultureInfo.InvariantCulture)+":"+(int)d.Kind,
            DateTimeOffset d=>d.Ticks.ToString(CultureInfo.InvariantCulture)+":"+d.Offset.Ticks.ToString(CultureInfo.InvariantCulture),
            Array a when a.Rank==1&&a.Length<=4096=>ModelJson.Serialize(a.Cast<object?>().Select(v=>v is null?null:Value(v)).ToArray()),
            _=>throw new InvalidOperationException("unsupported native catalog cell")
        };
        private static async Task<PostgreSqlAddDefaultCatalogWitness.Cell[][]> Read(
            NpgsqlConnection db,NpgsqlTransaction tx,string sql,CancellationToken ct)
        {
            if(!sql.StartsWith("SELECT ",StringComparison.Ordinal))throw new InvalidOperationException("non-catalog query");
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=8};
            await using var r=await q.ExecuteReaderAsync(ct);
            if(r.FieldCount>128)throw new InvalidOperationException("catalog row shape limit");
            var rows=new List<PostgreSqlAddDefaultCatalogWitness.Cell[]>();
            long bytes=0;
            while(await r.ReadAsync(ct)){
                if(rows.Count>=4096)throw new InvalidOperationException("catalog row count limit");
                var row=new PostgreSqlAddDefaultCatalogWitness.Cell[r.FieldCount];
                for(int i=0;i<row.Length;i++){
                    var t=r.GetDataTypeName(i);var v=r.IsDBNull(i)?null:Value(r.GetValue(i));
                    bytes+=Encoding.UTF8.GetByteCount(t)+(v is null?0:Encoding.UTF8.GetByteCount(v));
                    if(bytes>8*1024*1024)throw new InvalidOperationException("catalog byte limit");
                    row[i]=new(t,v);
                }
                rows.Add(row);
            }
            return rows.ToArray();
        }
        // Both policies retain duplicate rows. Unclassified queries are exact
        // order by default; only the fixed identities above use a multiset.
        internal static string HashRows(RowOrder order,PostgreSqlAddDefaultCatalogWitness.Cell[][] rows)
        {
            var hashes=rows.Select(r=>ModelJson.Hash(ModelJson.Serialize(r)));
            if(order==RowOrder.Multiset)hashes=hashes.Order(StringComparer.Ordinal);
            else if(order!=RowOrder.Exact)throw new InvalidOperationException("unknown catalog row order policy");
            return ModelJson.Hash(ModelJson.Serialize(hashes.ToArray()));
        }

        internal sealed class Capture
        {
            private readonly GlobalDefaultProjectionContract.Observation defaults;
            private readonly List<Entry> entries=[];
            private int count;
            internal Capture(GlobalDefaultProjectionContract.Observation defaults)=>this.defaults=defaults;
            internal async Task Observe(NpgsqlConnection db,NpgsqlTransaction tx,string sql,CancellationToken ct)
            {
                if(entries.Count>=128)throw new InvalidOperationException("catalog journal query limit");
                var replay=ReplaySql(sql);var rows=await Read(db,tx,replay,ct);
                count+=rows.Length;
                if(count>32768)throw new InvalidOperationException("catalog journal total row limit");
                if(sql==DateFunctionDefaultObservationSql)
                {
                    var normal=await Read(db,tx,sql,ct);
                    var byKey=defaults.Columns.ToDictionary(c=>(c.Projection.Raw[0].Value,c.Projection.Raw[1].Value));
                    var raw=rows.ToDictionary(r=>(r[0].Value,r[1].Value));
                    if(normal.Length!=raw.Count||normal.Length!=rows.Length)throw new InvalidOperationException("date projection count differs");
                    var seen=new HashSet<(string?,string?)>();
                    foreach(var n in normal){
                        if(n.Length!=3||!seen.Add((n[0].Value,n[1].Value))||
                           !raw.TryGetValue((n[0].Value,n[1].Value),out var r)||r.Length!=3||
                           !byKey.TryGetValue((n[0].Value,n[1].Value),out var c)||
                           n[0]!=r[0]||n[1]!=r[1]||n[2]!=c.Projection.Normal[6]||r[2]!=c.Projection.Raw[6])
                            throw new InvalidOperationException("date raw and normal projection differ");
                    }
                }
                var ordering=Ordering(sql);entries.Add(new(sql,replay,ordering,rows.Length,HashRows(ordering,rows)));
            }
            internal ReadOnlyCatalogJournal Complete(CatalogSnapshot normal)
            {
                if(normal.Fingerprint!=defaults.Fingerprint||!ManifestValidIds(entries.Select(e=>ModelJson.Hash(e.Original)))||
                   entries.Count(e=>e.Original!=e.Replay)!=3)
                    throw new InvalidOperationException("uncaptured catalog path");
                return new(defaults,entries.ToImmutableArray());
            }
        }

        internal async Task<bool> Matches(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            if(!await MatchesRawDefaultProjection(db,tx,defaults,ct))return false;
            if(digest!=ModelJson.Hash(ModelJson.Serialize(new{defaults.Digest,Entries=entries}))||
               !ManifestValidIds(entries.Select(e=>ModelJson.Hash(e.Original))))return false;
            try{
                var count=0;
                foreach(var e in entries){
                    if(ReplaySql(e.Original)!=e.Replay||Ordering(e.Original)!=e.Ordering)return false;
                    var rows=await Read(db,tx,e.Replay,ct);count+=rows.Length;
                    if(count>32768||rows.Length!=e.Rows||HashRows(e.Ordering,rows)!=e.Hash)return false;
                }
                return true;
            }
            catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException or FormatException){return false;}
        }
    }

    internal static async Task<ReadOnlyCatalogJournal?> CaptureReadOnlyCatalogJournal(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
    {
        var baseline=await ObserveGlobalDefaultProjection(db,tx,ct);
        if(baseline is null)return null;
        try{
            var capture=new ReadOnlyCatalogJournal.Capture(baseline.Observation);
            var catalog=await CatalogInTransactionCore(db,tx,ct,null,catalogJournal:capture);
            return capture.Complete(catalog);
        }
        catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException or FormatException){return null;}
    }
}
