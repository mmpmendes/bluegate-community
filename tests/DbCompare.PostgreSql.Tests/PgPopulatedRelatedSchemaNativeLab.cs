using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgPopulatedRelatedSchemaNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string Owner,string Nonce,string Schema,int Count,bool ExpectMismatch=false);
    private sealed class Failure(string reason):Exception(reason);
    private static void Require(bool condition,string reason){if(!condition)throw new Failure(reason);}
    private static int Port(string connection)=>new NpgsqlConnectionStringBuilder(connection).Port;
    private static async Task Verify(string connection,string user,string marker,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username==user&&b.Port>0&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"disposable marked connection only");
        b.Pooling=false;b.Timeout=5;await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using(var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_schema_marker",db,tx){CommandTimeout=8})
        await using(var reader=await cmd.ExecuteReaderAsync(ct))Require(await reader.ReadAsync(ct)&&reader.GetString(0)==marker&&!await reader.ReadAsync(ct),"exact fixture nonce required");
        await tx.CommitAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_POPULATED_RELATED_SCHEMA_NATIVE_ONLY")=="1"&&!PopulatedRelatedSchemaWriterQualified,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Schema=="bg_compose_populated"&&r.Count is >=2 and <=32,"explicit fixed fixture request");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Restore,"dbcmp_writer",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var key=new ObjectKey(ObjectKind.Schema,r.Schema,r.Schema);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            async Task<PopulatedRelatedSchemaExecutionReview> Review()=>await PreparePopulatedRelatedSchemaExecutionReviewAsync(source,target,restore,owner,report,key.Id,ct);
            if(r.ExpectMismatch)
            {
                try { await Review(); }
                catch(PlanBlockedException e) when(e.Code=="pg_populated_related_restored_rows")
                { Console.WriteLine("PASS structurally matching restore with divergent parent rows rejected before dispatch");return 0; }
                throw new Failure("divergent restore was not rejected by parent witness");
            }
            RelatedSchemaApproval Approval(PopulatedRelatedSchemaExecutionReview review)=>new(review.Hash,true,true,true);
            async Task<RelatedSchemaResult> Execute(PopulatedRelatedSchemaExecutionReview review,RelatedSchemaApproval approved,Endpoint writer,bool rollback)=>await ExecutePopulatedRelatedSchemaNativeAsync(review,approved,source,target,restore,writer,rollback,ct);
            var rejected=await Review();Require(rejected.Draft.Graph.Ordered.Single(n=>n.Id==key.Id).State==OrdinarySchemaState.Equivalent&&
                rejected.Draft.Graph.Ordered.Count(n=>n.Kind==OrdinarySchemaKind.Table&&n.State==OrdinarySchemaState.Equivalent)==1&&
                rejected.Draft.Graph.Ordered.Count(n=>n.Kind==OrdinarySchemaKind.Table&&n.State==OrdinarySchemaState.Absent)==r.Count-1&&
                rejected.Draft.Commands.Length==3*(r.Count-1)+2*(r.Count==2?r.Count-1:r.Count-2)&&rejected.Draft.Commands.All(q=>!q.StartsWith("CREATE SCHEMA ",StringComparison.Ordinal)),"exact existing parent and new related child graph");
            Console.WriteLine("PASS existing parent equivalent and only new related commands");
            Console.WriteLine("PASS native scope and exact graph with independent restored backup");
            Require((await Execute(rejected,Approval(rejected) with{MaintenanceConfirmed=false},owner,true)).State=="rejected"&&(await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing confirmation and consumed review");
            Console.WriteLine("PASS missing consent rejects and consumes review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot execute");Console.WriteLine("PASS reader cannot execute");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);Require(rolled.State=="rolled_back"&&rolled.Code=="pg_populated_related_rollback_verified","rollback: "+rolled.Code);Console.WriteLine("PASS typed rollback with independent raw and catalog readback");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);Require(committed.State=="committed"&&committed.Code=="pg_populated_related_commit_verified","commit: "+committed.Code);Console.WriteLine("PASS typed commit with independent raw and catalog readback");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");Console.WriteLine("PASS committed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&commit.Draft.Graph.Ordered.All(n=>after.Rows.Single(x=>x.Id==n.Id).State==AlignmentState.Equal),"fresh logical comparison of graph");Console.WriteLine("PASS fresh normal comparison finds schema and every ordinary member equal");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native related SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL native related schema lab: "+e.GetType().Name);return 1;}
    }
}
