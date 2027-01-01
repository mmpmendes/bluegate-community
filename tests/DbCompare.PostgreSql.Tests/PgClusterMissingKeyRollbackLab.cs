using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgClusterMissingKeyRollbackLab
{
    private sealed record Request(string Source,string Target,string Owner,string Nonce,string Schema,string Table,string Column,string Constraint,string Kind);
    private sealed class FixtureFailure(string message):Exception(message);
    private static void Require(bool ok,string reason){if(!ok)throw new FixtureFailure(reason);}
    private static NpgsqlConnection Open(string input,string user)
    {
        var b=new NpgsqlConnectionStringBuilder(input);
        Require(b.Host=="127.0.0.1"&&b.Port>0&&b.Database=="dbcmp"&&b.Username==user&&!string.IsNullOrEmpty(b.Password)&&
            string.IsNullOrEmpty(b.Options),"disposable loopback profile required");
        b.Pooling=false;b.Timeout=5;return new(b.ConnectionString);
    }
    private static async Task VerifyMarker(NpgsqlConnection db,NpgsqlTransaction tx,string expected,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_review_marker",db,tx){CommandTimeout=8};
        await using var r=await cmd.ExecuteReaderAsync(ct);
        Require(await r.ReadAsync(ct)&&r.GetString(0)==expected&&!await r.ReadAsync(ct),"exact disposable fixture marker required");
    }
    private static async Task<NpgsqlTransaction> Tx(NpgsqlConnection db,string marker,CancellationToken ct)
    {
        var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var q=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx);
            await q.ExecuteNonQueryAsync(ct);await VerifyMarker(db,tx,marker,ct);return tx;
        }
        catch{await tx.DisposeAsync();throw;}
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&
                Environment.GetEnvironmentVariable("BLUEGATE_PG_CLUSTER_MISSING_KEY_ROLLBACK_ONLY")=="1"&&!ClusterMissingKeyWriterNativeGatePassed,
                "closed isolated rollback-only lab required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&
                r.Kind is "p" or "u"&&new[]{r.Schema,r.Table,r.Column,r.Constraint}.All(n=>Regex.IsMatch(n,"^[a-z][a-z0-9_]{0,62}$")),
                "bounded fixture request required");
            var kind=r!.Kind=="p"?ClusterKeyKind.PrimaryKey:ClusterKeyKind.UniqueConstraint;
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));var ct=timeout.Token;
            await using var a=Open(r.Source,"dbcmp_reader");await using var b=Open(r.Target,"dbcmp_reader");await using var o=Open(r.Owner,"dbcmp_writer");
            var sourcePort=new NpgsqlConnectionStringBuilder(r.Source).Port;
            var targetPort=new NpgsqlConnectionStringBuilder(r.Target).Port;
            Require(sourcePort!=targetPort&&new NpgsqlConnectionStringBuilder(r.Owner).Port==targetPort,"distinct source and target; writer on target only");
            await a.OpenAsync(ct);await b.OpenAsync(ct);await o.OpenAsync(ct);
            await using(var ot=await Tx(o,r.Nonce+":target",ct)){await ot.CommitAsync(ct);}
            var key=new ObjectKey(ObjectKind.Constraint,r.Schema,r.Constraint,r.Table);
            var source=new Endpoint(Engine.PostgreSql,a.ConnectionString,true);
            var target=new Endpoint(Engine.PostgreSql,b.ConnectionString,true);
            var owner=new Endpoint(Engine.PostgreSql,o.ConnectionString,true);
            // Npgsql redacts passwords after open unless PersistSecurityInfo was
            // supplied: carry the validated original strings, never log them.
            source=new(Engine.PostgreSql,r.Source,true);target=new(Engine.PostgreSql,r.Target,true);owner=new(Engine.PostgreSql,r.Owner,true);
            var adapter=new PostgreSqlAdapter();
            var report=await adapter.CompareAsync(source,target,ct);
            ClusterPreferenceObservation? marked;
            ClusterMissingHeapObservation? empty;
            await using(var at=await Tx(a,r.Nonce+":source",ct))
            await using(var bt=await Tx(b,r.Nonce+":target",ct))
            {
                marked=await ObserveClusterPreference(a,at,key,ct);
                empty=await ObserveClusterMissingHeap(b,bt,key,r.Column,ct);
                await at.CommitAsync(ct);await bt.CommitAsync(ct);
            }
            Require(marked is {Clustered:true}&&marked.KeyKind==kind&&empty is not null,"qualified source and missing destination observations required");
            Console.WriteLine("PASS actual source marked and destination key absent");
            var draft=PrepareClusterKeyCreationDraft(report,marked!,empty!,kind);
            Require(draft is not null&&!draft.CanApply,"logical typed draft unavailable");
            Console.WriteLine("PASS actual closed typed preparation");
            var approval=new ClusterMissingKeyApproval(draft!.ReviewSha256,true,true,true,true);
            var stale=await RunClusterMissingKeyRollbackLab(source,target,owner,report,key,r.Column,kind,approval with {ReviewSha256="other"},ct);
            Require(stale.Outcome==ClusterMissingKeyOutcome.Rejected,"stale approval must reject before dispatch");
            Console.WriteLine("PASS stale approval rejected");
            var result=await RunClusterMissingKeyRollbackLab(source,target,owner,report,key,r.Column,kind,approval,ct);
            Require(result.Outcome==ClusterMissingKeyOutcome.RolledBack&&result.Code=="cluster_missing_key_rollback_verified","native typed rollback failed: "+result.Code);
            Console.WriteLine("PASS real typed logical creation, locked catalog/row projection, rollback and independent readback");
            var after=await adapter.CompareAsync(source,target,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==report.TargetFingerprint,"comparison unchanged after verified rollback");
            Console.WriteLine("PASS original comparison preserved");
            return 0;
        }
        catch(FixtureFailure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception){Console.WriteLine("FAIL native missing clustered-key rollback lab");return 1;}
    }
}
