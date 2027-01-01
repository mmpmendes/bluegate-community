using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using C=DbCompare.PostgreSql.PostgreSqlAdapter.GlobalDefaultProjectionContract;
using Cell=DbCompare.PostgreSql.PostgreSqlAddDefaultCatalogWitness.Cell;

// Test assembly only. No planner, writer, or Apply path consumes this result.
internal static class PgGlobalDefaultProjectionNativeLab
{
    private sealed class FixtureFailure(string message):Exception(message);
    private sealed record Request(string Source,string Target,string Nonce);
    private sealed record ReadResult(CatalogSnapshot Catalog,C.Observation Observation,PostgreSqlAdapter.ReadOnlyCatalogJournal Journal);
    private static void Require(bool ok,string message){if(!ok)throw new FixtureFailure(message);}
    private static NpgsqlConnection Open(string connection)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Port>0&&b.Database=="dbcmp"&&b.Username=="postgres","disposable local endpoint required");
        return new(b.ConnectionString);
    }
    private static async Task<ReadResult> Read(string connection,string nonce,string side,CancellationToken ct)
    {
        await using var db=Open(connection);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var init=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))await init.ExecuteNonQueryAsync(ct);
        await using(var marker=new NpgsqlCommand("SELECT marker FROM public.bg_projection_marker",db,tx))
        await using(var r=await marker.ExecuteReaderAsync(ct))Require(await r.ReadAsync(ct)&&r.GetString(0)==nonce+":"+side&&!await r.ReadAsync(ct),"disposable fixture marker mismatch");
        var result=await PostgreSqlAdapter.ObserveGlobalDefaultProjection(db,tx,ct);
        Require(result is not null,"read-only catalog observation unavailable");
        var observation=result!.Observation;
        // Fixed ordinary fixture proves opaque neighboring defaults remain represented.
        var opaque=observation.Columns.SingleOrDefault(x=>x.Key.Schema=="public"&&x.Key.Parent=="bg_projection"&&x.Key.Name=="opaque");
        Require(opaque is not null&&opaque.Projection.Normal[6].Value is { } v&&v.Contains("upper(",StringComparison.Ordinal)&&opaque.Projection.Raw[6].Value is {Length:>0},"opaque fixture DEFAULT not observed");
        string? DefaultOf(string table,string column)=>observation.Columns.Single(x=>x.Key.Schema=="public"&&x.Key.Parent==table&&x.Key.Name==column).Projection.Normal[6].Value;
        Require(DefaultOf("bg_projection","n")=="7"&&DefaultOf("bg_projection","flag")=="false"&&
            DefaultOf("bg_projection","none") is null&&DefaultOf("bg_keep","n")=="19"&&observation.LiteralProofRows.Length>=2,
            "ordinary and unselected literal fixture defaults missing");
        var journal=await PostgreSqlAdapter.CaptureReadOnlyCatalogJournal(db,tx,ct);
        Require(journal is not null&&journal.QueryCount>=20&&journal.DateProjectionRows>0&&journal.Fingerprint==result.Catalog.Fingerprint,"read-only journal did not capture the normal catalog path");
        await tx.CommitAsync(ct);return new(result.Catalog,observation,journal!);
    }
    // A diagnostic only; the fixed ordinary lab queries read no table data.
    // The full collector remains untouched and the execution gate stays closed.
    private static async Task<string> Probe(string connection,string sql,CancellationToken ct)
    {
        await using var db=Open(connection);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var init=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on; SET LOCAL statement_timeout='5s';",db,tx))
            await init.ExecuteNonQueryAsync(ct);
        try{
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=8};
            await using(var r=await q.ExecuteReaderAsync(ct)){
                var count=0;while(await r.ReadAsync(ct)){count++;for(int i=0;i<r.FieldCount;i++)if(!r.IsDBNull(i))_ = r.GetValue(i);}
                Require(count>0,"diagnostic query returned no rows");
            }
            await tx.CommitAsync(ct);return "completed";
        }catch(PostgresException e) when(e.SqlState=="57014"||e.SqlState=="55P03"){return "timeout";}
        catch(NpgsqlException){return "unavailable";}
    }
    // Independent, fresh raw read in this test assembly only. The expected
    // raw cells originate in the preceding real normal catalog snapshot.
    // No claim about uncommitted changes or any execution authority.
    private static async Task VerifyRawProjection(string connection,string nonce,C.Observation expected,PostgreSqlAdapter.ReadOnlyCatalogJournal journal,CancellationToken ct)
    {
        await using var db=Open(connection);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var init=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on; SET LOCAL statement_timeout='5s';",db,tx))
            await init.ExecuteNonQueryAsync(ct);
        await using(var marker=new NpgsqlCommand("SELECT marker FROM public.bg_projection_marker",db,tx))
            Require(await marker.ExecuteScalarAsync(ct) is string s&&s==nonce+":target","independent raw endpoint marker mismatch");
        Require(await PostgreSqlAdapter.MatchesRawDefaultProjection(db,tx,expected,ct),"complete independent raw DEFAULT projections unavailable");
        Require(!await PostgreSqlAdapter.MatchesRawDefaultProjection(db,tx,expected with{Digest="invalid"},ct),"invalid raw observation digest admitted");
        Require(await journal.Matches(db,tx,ct),"independent read-only catalog query journal could not be replayed");
        await tx.CommitAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try{
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_GLOBAL_DEFAULT_READONLY_ONLY")=="1"&&!PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed,"dedicated closed observation required");
            var selectors=Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                .Where(x=>x.Key is string k&&k.StartsWith("BLUEGATE_",StringComparison.Ordinal)&&k.EndsWith("_ONLY",StringComparison.Ordinal)&&x.Value is string v&&v=="1")
                .Select(x=>(string)x.Key).ToArray();
            Require(selectors.Length==1&&selectors[0]=="BLUEGATE_PG_GLOBAL_DEFAULT_READONLY_ONLY","mixed selectors forbidden");
            var request=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(request is not null&&System.Text.RegularExpressions.Regex.IsMatch(request.Nonce,"^[a-f0-9]{48}$"),"fixture nonce required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));var ct=timeout.Token;
            var source=await Read(request!.Source,request.Nonce,"source",ct);var target=await Read(request.Target,request.Nonce,"target",ct);
            Console.WriteLine("PASS global native: same-row DEFAULT projections match normal catalog on both endpoints");
            Require(source.Observation.Columns.Length>=5&&target.Observation.Columns.Length>=5,"ordinary fixture columns missing");
            Console.WriteLine("PASS global native: opaque and unselected DEFAULTs retained");
            var report=PostgreSqlAdapter.Compare(source.Catalog,target.Catalog) with{SourceEndpoint=source.Observation.Endpoint,TargetEndpoint=target.Observation.Endpoint};
            string Digest(C.Observation o)=>ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_global_default_projection_observed_v1",
                o.Physical,o.Endpoint,Fingerprint=o.Fingerprint,Columns=o.Columns,LiteralProofRows=o.LiteralProofRows}));
            Require(source.Observation.Fingerprint==report.SourceFingerprint&&target.Observation.Fingerprint==report.TargetFingerprint&&
                source.Observation.Physical!=target.Observation.Physical&&source.Observation.Endpoint!=target.Observation.Endpoint&&
                source.Observation.Digest==Digest(source.Observation)&&target.Observation.Digest==Digest(target.Observation),"physical pair or fingerprints differ");
            Console.WriteLine("PASS global native: observations bind physical identity and catalog fingerprints");

            // Positive observation only. The lock transaction belongs to the
            // initial account of the marked disposable lab. It never writes.
            await using var locker=Open(request.Target);
            await locker.OpenAsync(ct);
            await using var lockTx=await locker.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await using(var mark=new NpgsqlCommand("SELECT marker FROM public.bg_projection_marker",locker,lockTx))
                Require(await mark.ExecuteScalarAsync(ct) is string marker&&marker==request.Nonce+":target","lock endpoint marker mismatch");
            await using(var locked=new NpgsqlCommand("SET LOCAL lock_timeout='3s'; LOCK TABLE public.bg_projection IN ACCESS EXCLUSIVE MODE",locker,lockTx){CommandTimeout=5})
                await locked.ExecuteNonQueryAsync(ct);
            await using(var witness=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_locks WHERE pid=pg_backend_pid() AND locktype='relation' AND relation='public.bg_projection'::regclass AND mode='AccessExclusiveLock' AND granted)",locker,lockTx))
                Require(await witness.ExecuteScalarAsync(ct) is true,"ordinary target relation lock not held");
            const string raw="SELECT d.oid::bigint,d.adbin::text FROM pg_attrdef d JOIN pg_class c ON c.oid=d.adrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relname='bg_projection' ORDER BY d.oid";
            const string deparsed="SELECT d.oid::bigint,pg_get_expr(d.adbin,d.adrelid,true) FROM pg_attrdef d JOIN pg_class c ON c.oid=d.adrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relname='bg_projection' ORDER BY d.oid";
            var rawLocked=await Probe(request.Target,raw,ct);
            var deparsedLocked=await Probe(request.Target,deparsed,ct);
            var globalLocked=await Probe(request.Target,PostgreSqlAdapter.GlobalSql,ct);
            var literalLocked=await Probe(request.Target,PostgreSqlAdapter.LiteralSql,ct);
            Require(rawLocked=="completed","raw catalog projection unavailable under ordinary lock");
            await VerifyRawProjection(request.Target,request.Nonce,target.Observation,target.Journal,ct);
            await using(var witness=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_locks WHERE pid=pg_backend_pid() AND locktype='relation' AND relation='public.bg_projection'::regclass AND mode='AccessExclusiveLock' AND granted)",locker,lockTx))
                Require(await witness.ExecuteScalarAsync(ct) is true,"ordinary target relation lock released too early");
            await lockTx.RollbackAsync(ct);
            Require(await Probe(request.Target,raw,ct)=="completed"&&await Probe(request.Target,deparsed,ct)=="completed"&&
                await Probe(request.Target,PostgreSqlAdapter.GlobalSql,ct)=="completed"&&await Probe(request.Target,PostgreSqlAdapter.LiteralSql,ct)=="completed",
                "ordinary unlocked control projection unavailable");
            Console.WriteLine("PASS global native: raw projection accessible while original relation lock held");
            Console.WriteLine("PASS global native: complete two raw DEFAULT projections match prior snapshot under original lock");
            Console.WriteLine("PASS global native: actual normal catalog query journal matches in independent read-only snapshot under original lock");
            Console.WriteLine($"DIAGNOSTIC deparsed={deparsedLocked};global={globalLocked};literal={literalLocked};unlocked=completed");
            return 0;
        }catch(Exception e){Console.Error.WriteLine("Closed read-only projection stopped: "+(e is FixtureFailure?e.Message:e.GetType().Name));return 1;}
    }
}
