using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DbCompare.Core;
using Microsoft.Data.Sqlite;

namespace DbCompare.Data;
public sealed class DataComparison
{
    private sealed class Cursor(Engine engine,IAsyncEnumerator<DataRow> reader) : IAsyncDisposable
    {
        private ImmutableArray<Cell>? previous;
        private readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public DataRow? Current{get;private set;}
        public long Rows{get;private set;}
        public long LogicalBytes{get;private set;}
        public async Task Next()
        {
            if(!await reader.MoveNextAsync()){Current=null;return;}
            var row=reader.Current;
            if(previous is { } p&&DataRules.CompareKey(engine,p,row.Key)>=0)
                throw new PlanBlockedException("ordering_or_duplicate_key","Key order is not strictly increasing under the supported canonical comparator; no unsafe merge performed");
            previous=row.Key;Current=row;Rows++;
            foreach(var cell in row.Cells){DataRules.AppendCell(hash,cell);LogicalBytes+=5+(cell.Value is null?0:Encoding.UTF8.GetByteCount(cell.Value));}
        }
        public string Fingerprint()=>Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        public async ValueTask DisposeAsync(){hash.Dispose();await reader.DisposeAsync();}
    }
    internal static async Task<(long Count,string Fingerprint)> Fingerprint(DataSession session,TableShape shape,ImmutableArray<string> key,CancellationToken token)
    {
        await using var cursor=new Cursor(session.Engine,session.Rows(shape,key,token).GetAsyncEnumerator(token));
        await cursor.Next();while(cursor.Current is not null){token.ThrowIfCancellationRequested();await cursor.Next();}
        return(cursor.Rows,cursor.Fingerprint());
    }
    public async Task<DataManifest> CompareAsync(Endpoint source,Endpoint target,TableRef table,ImmutableArray<string> mappedKey,string job,
        bool allowLockingRead,CancellationToken token,long maxSpoolBytes=2L*1024*1024*1024,Action<long>? reportRows=null)
    {
        Planning.ValidateEndpoints(source.Engine,source,target);
        var full=Path.GetFullPath(job);if(Directory.Exists(full)||File.Exists(full))throw new PlanBlockedException("job_exists","Use a new private data job directory");
        var parent=Path.GetDirectoryName(full);if(parent is null||!Directory.Exists(parent))throw new PlanBlockedException("job_parent","Job parent must already exist");
        const long reserve=2L*1024*1024*1024;
        if(maxSpoolBytes<1024*1024||maxSpoolBytes>32L*1024*1024*1024)throw new PlanBlockedException("spool_limit","Spool limit must be between 1 MiB and 32 GiB");
        var available=RowStore.AvailableBytes(parent);
        var effectiveLimit=Math.Min(maxSpoolBytes,available-reserve);
        if(effectiveLimit<1024*1024)throw new PlanBlockedException("disk_headroom","At least 2 GiB free-storage reserve is required");
        var temp=Path.Combine(parent,".dbcompare-"+Guid.NewGuid().ToString("N"));
        if(OperatingSystem.IsWindows())Directory.CreateDirectory(temp);else Directory.CreateDirectory(temp,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        var timer=Stopwatch.StartNew();using var wire=new ProviderWireMetrics();
        try
        {
            await using var a=await DataSession.Open(source,allowLockingRead,token);
            await using var b=await DataSession.Open(target,allowLockingRead,token);
            var shapeA=await a.Inspect(table,token);var shapeB=await b.Inspect(table,token);
            var key=DataRules.ChooseKey(shapeA,shapeB,mappedKey);
            var reason=shapeA.SpecialTable||shapeB.SpecialTable?"Special/RLS/partitioned/foreign table; visibility or write semantics not certified (counts only)":
                !DataRules.ShapesCompatible(shapeA,shapeB)?"Column definitions/types/collations do not match; review schema first":
                shapeA.Columns.Any(c=>!c.Supported)||shapeB.Columns.Any(c=>!c.Supported)?"One or more types/columns are unsupported; only row counts shown":
                key.IsEmpty?"No matching supported enforced non-null primary/unique key; provide an explicit, validated mapping to compare rows":null;
            var warnings=ImmutableArray.CreateBuilder<string>();
            warnings.Add("Independent read-only source/destination snapshots; no global transaction across both servers.");
            if(!shapeA.CompleteDependencyMetadata||!shapeB.CompleteDependencyMetadata)
                warnings.Add("Dependency metadata may be incomplete (SQL Server VIEW DEFINITION required). Automatic application is blocked; manually review any exported SQL.");

            if(allowLockingRead)warnings.Add("Explicit locking-read fallback permitted; no database setting was changed.");
            warnings.Add("Byte-exact text/key comparison; database collation collisions are checked before INSERT preview.");
            warnings.Add("Binary cells >4 MiB, text >1 Mi-character or rows >8 MiB stop safely; no silent truncation.");
            warnings.Add("SQL export only; no application API. Provider bytes are protocol metrics, not TCP/IP overhead.");
            warnings.Add("Spool is capped and requires a 2 GiB free-storage reserve; unfinished jobs are removed on limit/disk errors.");
            if(shapeA.HasTriggers||shapeB.HasTriggers||shapeA.SpecialTable||shapeB.SpecialTable)warnings.Add("Triggers or special table features found; data changes are protected from export.");
            if(!key.IsEmpty&&mappedKey.Length!=0)warnings.Add("Mapped key is validated for NULLs and uniqueness in both read snapshots; no persistent uniqueness is assumed.");
            long srcCount,dstCount,logical=0;string srcHash,dstHash;var counts=new long[5];
            using(var spool=RowStore.Create(temp,effectiveLimit,reserve))
            {
                if(reason is not null)
                {
                    srcCount=await a.Count(table,token);dstCount=await b.Count(table,token);srcHash="not-compared";dstHash="not-compared";
                }
                else
                {
                    if(!mappedKey.IsEmpty){await a.ValidateKey(table,key,token);await b.ValidateKey(table,key,token);}
                    var effective=shapeA with{HasTriggers=shapeA.HasTriggers||shapeB.HasTriggers,SpecialTable=shapeA.SpecialTable||shapeB.SpecialTable};
                    await using var left=new Cursor(source.Engine,a.Rows(shapeA,key,token).GetAsyncEnumerator(token));
                    await using var right=new Cursor(target.Engine,b.Rows(shapeB,key,token).GetAsyncEnumerator(token));
                    await left.Next();await right.Next();long ordinal=0;
                    while(left.Current is not null||right.Current is not null)
                    {
                        token.ThrowIfCancellationRequested();
                        var cmp=left.Current is null?1:right.Current is null?-1:DataRules.CompareKey(source.Engine,left.Current.Key,right.Current.Key);
                        var row=DataRules.Align(effective,++ordinal,cmp<=0?left.Current:null,cmp>=0?right.Current:null);
                        counts[(int)row.State]++;spool.Add(row,token);
                        if((ordinal&2047)==0)reportRows?.Invoke(ordinal);
                        if(cmp<=0)await left.Next();if(cmp>=0)await right.Next();
                    }
                    reportRows?.Invoke(ordinal);srcCount=left.Rows;dstCount=right.Rows;logical=left.LogicalBytes+right.LogicalBytes;srcHash=left.Fingerprint();dstHash=right.Fingerprint();
                }
                spool.Complete();
            }
            var sp=Path.Combine(temp,RowStore.SpoolName);var spoolHash=RowStore.Sha(sp);
            var stats=source.Engine==Engine.SqlServer
                ? ((a.SqlWire().Read??0)+(b.SqlWire().Read??0),(a.SqlWire().Written??0)+(b.SqlWire().Written??0))
                : wire.Values;
            var metrics=new DataMetrics(timer.ElapsedMilliseconds,logical,stats.Item1,stats.Item2,Process.GetCurrentProcess().PeakWorkingSet64,new FileInfo(sp).Length,
                source.Engine==Engine.SqlServer?"SqlClient TDS provider BytesReceived/BytesSent (both sessions)":"Npgsql OpenTelemetry db.client.operation.npgsql.bytes_read/bytes_written; null if unavailable");
            var manifest=new DataManifest(source.Engine,a.Identity,b.Identity,shapeA,shapeB,key,!mappedKey.IsEmpty,reason is not null,reason,srcCount,dstCount,
                new(counts[(int)AlignmentState.Equal],counts[(int)AlignmentState.Different],counts[(int)AlignmentState.SourceOnly],counts[(int)AlignmentState.TargetOnly],counts[(int)AlignmentState.Indeterminate]),
                srcHash,dstHash,spoolHash,metrics,warnings.ToImmutable(),MaxSpoolBytes:effectiveLimit,DiskReserveBytes:reserve,
                SourceRelation:await a.ObserveRelation(table,token),TargetRelation:await b.ObserveRelation(table,token));
            token.ThrowIfCancellationRequested();RowStore.PrivateFile(Path.Combine(temp,RowStore.ManifestName),ModelJson.Serialize(manifest));
            Directory.Move(temp,full);return manifest;
        }
        catch(SqliteException ex) when(ex.SqliteErrorCode==13)
        {
            if(Directory.Exists(temp))Directory.Delete(temp,true);
            throw new PlanBlockedException("spool_limit","Comparison reached the configured spool/storage limit; unfinished job removed");
        }
        catch
        {
            // Only our newly-created, random temporary job is removed. No user job
            // and no database objects are deleted, even for cancellation/failure.
            if(Directory.Exists(temp))Directory.Delete(temp,true);
            throw;
        }
    }
    public static DataManifest Manifest(string job)
    {var (manifest,store)=RowStore.Open(job,false);using(store)return manifest;}
    public static DataPage Page(string job,AlignmentFilter filter,long after,int limit)
    {var (manifest,store)=RowStore.Open(job,false);using(store)return store.Page(manifest,filter,after,limit);}
}
