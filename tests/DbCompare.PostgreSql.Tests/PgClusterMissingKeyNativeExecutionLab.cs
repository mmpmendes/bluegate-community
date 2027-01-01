using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgClusterMissingKeyNativeExecutionLab
{
    private sealed record Request(string Source,string Target,string Restore,string Owner,string Nonce,string Schema,string Table,string Column,string Constraint,string Kind);
    private sealed class Failure(string reason):Exception(reason);
    private static void Require(bool condition,string reason){if(!condition)throw new Failure(reason);}
    private static int Port(string connection)=>new NpgsqlConnectionStringBuilder(connection).Port;
    private static async Task Verify(string connection,string user,string marker,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username==user&&b.Port>0&&
            !string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"disposable marked connection only");
        b.Pooling=false;b.Timeout=5;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))
            await setup.ExecuteNonQueryAsync(ct);
        await using(var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_review_marker",db,tx){CommandTimeout=8})
        await using(var reader=await cmd.ExecuteReaderAsync(ct))
            Require(await reader.ReadAsync(ct)&&reader.GetString(0)==marker&&!await reader.ReadAsync(ct),"exact fixture nonce required");
        await tx.CommitAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&
                Environment.GetEnvironmentVariable("BLUEGATE_PG_CLUSTER_MISSING_KEY_NATIVE_EXECUTION_ONLY")=="1"&&!ClusterMissingKeyWriterNativeGatePassed,
                "closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Kind is "p" or "u"&&
                new[]{r.Schema,r.Table,r.Column,r.Constraint}.All(n=>Regex.IsMatch(n,"^[a-z][a-z0-9_]{0,62}$")),"explicit bounded fixture request");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable databases and direct target writer");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);
            await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);
            var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var kind=r.Kind=="p"?ClusterKeyKind.PrimaryKey:ClusterKeyKind.UniqueConstraint;
            var constraint=new ObjectKey(ObjectKind.Constraint,r.Schema,r.Constraint,r.Table);
            var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            async Task<ClusterMissingKeyNativeReview> Review()=>await PrepareClusterMissingKeyNativeReviewAsync(source,target,restore,report,constraint.Id,kind,ct);
            ClusterMissingKeyExecutionApproval Approval(ClusterMissingKeyNativeReview review)=>new(review.Hash,
                new(review.Draft.ReviewSha256,true,true,true,kind==ClusterKeyKind.PrimaryKey));
            async Task<ClusterMissingKeyExecutionResult> Execute(ClusterMissingKeyNativeReview review,ClusterMissingKeyExecutionApproval approval,Endpoint writer,bool rollback)=>
                await ExecuteClusterMissingKeyNativeTransactionAsync(review,approval,source,target,restore,writer,rollback,ct);
            var rejected=await Review();
            Require(rejected.Draft.Column==r.Column&&rejected.Draft.KeyKind==kind&&rejected.Source.Observation.Clustered,"actual marked source and exact logical key review");
            Console.WriteLine("PASS independent source, destination and actual restored reader observations");
            var invalid=Approval(rejected) with{Operation=Approval(rejected).Operation with {MaintenanceConfirmed=false}};
            Require((await Execute(rejected,invalid,owner,true)).State=="rejected","missing explicit maintenance confirmation must reject");
            Require((await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","rejected review must be consumed");
            Console.WriteLine("PASS missing confirmation rejects and consumes review");
            var wrong=await Review();
            Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot become writer");
            Console.WriteLine("PASS independent reader cannot execute");
            var rollback=await Review();
            var rollbackResult=await Execute(rollback,Approval(rollback),owner,true);
            Require(rollbackResult.State=="rolled_back"&&rollbackResult.Code=="cluster_missing_key_rollback_verified","typed real rollback failed: "+rollbackResult.Code);
            Console.WriteLine("PASS actual typed creation rolled back with independent raw and row readback");
            var commit=await Review();
            var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="cluster_missing_key_commit_verified","typed real commit failed: "+committed.Code);
            Console.WriteLine("PASS actual typed logical key committed with independent raw and row readback");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review must be consumed");
            Console.WriteLine("PASS committed review cannot send mutation again");
            var after=await adapter.CompareAsync(source,target,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.Expected.Fingerprint&&
                after.Rows.Single(x=>x.Id==constraint.Id).State==AlignmentState.Equal,"fresh exact logical comparison");
            Console.WriteLine("PASS fresh comparison finds logical constraint equal while physical preference remains separate");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception){Console.WriteLine("FAIL native missing key execution lab");return 1;}
    }
}
