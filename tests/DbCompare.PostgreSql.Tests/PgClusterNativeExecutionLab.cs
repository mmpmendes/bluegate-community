using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;

internal static class PgClusterNativeExecutionLab
{
    private sealed record Input(string Source,string Target,string Restored,string Writer,string Nonce,string Case);
    private static void Require(bool good,string code){if(!good)throw new InvalidOperationException(code);}
    private static void Pass(string code)=>Console.WriteLine("PASS native cluster writer: "+code);
    private static NpgsqlConnectionStringBuilder Local(string connection,string role)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Port>0&&b.Database=="dbcmp"&&b.Username==role&&!string.IsNullOrEmpty(b.Password)&&
            string.IsNullOrEmpty(b.Options)&&b.SslMode==SslMode.Disable&&!b.Multiplexing,"exact fixture connection required");
        return b;
    }
    private static async Task Marker(NpgsqlConnectionStringBuilder b,string value,CancellationToken ct)
    {
        b.Pooling=false;await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using var q=new NpgsqlCommand("SELECT current_user=session_user AND current_setting('server_version_num')::int=170012 AND (SELECT count(*)=1 AND min(marker)=@marker FROM bg_cluster_writer.fixture_marker)",db,tx){CommandTimeout=8};
        q.Parameters.AddWithValue("marker",value);Require(await q.ExecuteScalarAsync(ct) is true,"exact synthetic marker missing");
        await tx.CommitAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&
                Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().Where(x=>x.Key is string k&&k.StartsWith("BLUEGATE_",StringComparison.Ordinal)&&k.EndsWith("_ONLY",StringComparison.Ordinal)&&Equals(x.Value,"1")).Select(x=>(string)x.Key).ToHashSet().SetEquals(["BLUEGATE_PG_CLUSTER_NATIVE_WRITER_ONLY"])&&
                !PostgreSqlAdapter.ClusterPreferenceNativeGatePassed&&!PostgreSqlAdapter.ClusterPreferenceWriterNativeGatePassed,"both historical gates must remain closed");
            var input=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(input is not null&&Regex.IsMatch(input.Nonce,"\\A[0-9a-f]{48}\\z")&&
                input.Case is "pk-mark" or "unique-mark" or "pk-rewrite" or "unique-rewrite" or "pk-rewrite-marked" or "unique-rewrite-marked","fixed fixture required");
            var i=input!;
            var a=Local(i.Source,"dbcmp_reader");var b=Local(i.Target,"dbcmp_reader");var c=Local(i.Restored,"dbcmp_reader");var w=Local(i.Writer,"dbcmp_owner");
            Require(a.Port!=b.Port&&a.Port!=c.Port&&b.Port!=c.Port&&w.Port==b.Port,"three distinct owned loopback endpoints required");
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(220));var ct=deadline.Token;
            await Marker(a,i.Nonce+":source",ct);await Marker(b,i.Nonce+":target",ct);await Marker(c,i.Nonce+":target",ct);await Marker(w,i.Nonce+":target",ct);
            var s=new Endpoint(Engine.PostgreSql,a.ConnectionString,true);var t=new Endpoint(Engine.PostgreSql,b.ConnectionString,true);
            var backup=new Endpoint(Engine.PostgreSql,c.ConnectionString,true);var owner=new Endpoint(Engine.PostgreSql,w.ConnectionString,true);
            var action=i.Case.EndsWith("-mark",StringComparison.Ordinal)?PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference:PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce;
            var kind=i.Case.StartsWith("pk-",StringComparison.Ordinal)?PostgreSqlAdapter.ClusterKeyKind.PrimaryKey:PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint;
            var marked=i.Case.EndsWith("-marked",StringComparison.Ordinal);
            var selected=new ObjectKey(ObjectKind.Constraint,"bg_cluster_writer","selected_key","selected_table");
            var report=await new PostgreSqlAdapter().CompareAsync(s,t,ct);
            async Task<PostgreSqlAdapter.ClusterNativeExecutionReview> Prepare()
            {
                var review=await PostgreSqlAdapter.PrepareClusterNativeExecutionReviewAsync(s,t,backup,report,selected.Id,action,ct);
                Require(review.Draft.Operation.KeyKind==kind&&review.Source.Observation.Clustered&&review.Target.Observation.Clustered==marked&&
                    review.Restored.Observation.Clustered==marked&&review.Source.Observation.Rows.SequenceEqual([1,5,9])&&review.Target.Observation.Rows.SequenceEqual([2,6,8])&&
                    review.Restored.Observation.Rows.SequenceEqual([2,6,8]),"fixed reviewed key, independent rows and restored backup mismatch");
                var sql=action==PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference?
                    "ALTER TABLE \"bg_cluster_writer\".\"selected_table\" CLUSTER ON \"selected_key\";":
                    "CLUSTER \"bg_cluster_writer\".\"selected_table\" USING \"selected_key\";";
                Require(review.Draft.Operation.Command==sql&&!review.Draft.CanApply&&review.Hash.Length==64,"exact typed operation remains closed");
                return review;
            }
            PostgreSqlAdapter.ClusterExecutionApproval Approval(PostgreSqlAdapter.ClusterNativeExecutionReview r,bool reviewed=true)=>
                new(r.Hash,new(r.Draft.ApprovalHash,reviewed,true,true,true,true));
            var rejected=await Prepare();Pass("readers, restored snapshot, exact independent physical observations and typed review");
            Require((await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(rejected,Approval(rejected,false),s,t,backup,owner,true,ct)).State=="rejected"&&
                (await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(rejected,Approval(rejected),s,t,backup,owner,true,ct)).State=="rejected","missing explicit review or replay accepted");
            Pass("missing explicit approval rejected and review consumed");
            var wrong=await Prepare();
            Require((await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(wrong,Approval(wrong),s,t,backup,t,true,ct)).State=="rejected","nonowner writer accepted");
            Pass("independent reader cannot be used as writer");
            var stale=await Prepare();
            await using(var labOwner=new NpgsqlConnection(w.ConnectionString))
            {
                await labOwner.OpenAsync(ct);
                // Deliberate committed row change on the fixed labelled disposable
                // target only; a stale approved product review must not mutate.
                await using(var add=new NpgsqlCommand("INSERT INTO bg_cluster_writer.selected_table VALUES (2147483647);",labOwner))
                    Require(await add.ExecuteNonQueryAsync(ct)==1,"fixture stale-row setup failed");
                try
                {
                    var sr=await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(stale,Approval(stale),s,t,backup,owner,true,ct);
                    Require(sr is {State:"rejected",Code:"cluster_stale_review"},"stale review not rejected before dispatch: "+sr.Code);
                    await using var check=new NpgsqlCommand("SELECT count(*)=4 AND max(id)=2147483647 FROM bg_cluster_writer.selected_table",labOwner);
                    Require(await check.ExecuteScalarAsync(ct) is true,"stale rejection altered rows");
                }
                finally
                {
                    await using var cleanup=new NpgsqlCommand("DELETE FROM bg_cluster_writer.selected_table WHERE id=2147483647;",labOwner);
                    Require(await cleanup.ExecuteNonQueryAsync(CancellationToken.None)==1,"fixture stale-row cleanup failed");
                }
            }
            Pass("committed target row change after review rejected without mutation");
            var roll=await Prepare();var rr=await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(roll,Approval(roll),s,t,backup,owner,true,ct);
            Require(rr is {State:"rolled_back",Code:"cluster_rollback_verified"},"rollback qualification failed: "+rr.Code);
            Pass("actual native writer transaction rolled back with exact independent readback");
            var commit=await Prepare();var cr=await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(commit,Approval(commit),s,t,backup,owner,false,ct);
            Require(cr is {State:"committed",Code:"cluster_commit_verified"},"commit qualification failed: "+cr.Code);
            Pass("actual native writer transaction committed with exact independent readback");
            Require((await PostgreSqlAdapter.ExecuteClusterNativeTransactionAsync(commit,Approval(commit),s,t,backup,owner,false,ct)).State=="rejected","committed review reusable");
            Pass("committed review cannot resend mutation");
            return 0;
        }
        catch(Exception e)
        {
            Console.Error.WriteLine("Native cluster writer fixture stopped: "+(e is PlanBlockedException pb?pb.Code:e is InvalidOperationException?e.Message:e.GetType().Name));
            return 1;
        }
    }
}
