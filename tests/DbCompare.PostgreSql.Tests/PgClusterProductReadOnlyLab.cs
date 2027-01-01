using System.Data;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;

// Explicit disposable read-only test; never changes or opens a writer connection.
internal static class PgClusterProductReadOnlyLab
{
    private sealed record Request(string Source,string Target,string Nonce,bool Missing=false);
    private sealed class LabFailure(string message):Exception(message);
    private static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition,string detail){if(!condition)throw new LabFailure(detail);}
    private static void Pass(string detail)=>Console.WriteLine("PASS CLUSTER observer: "+detail);
    private static NpgsqlConnection Local(string raw)
    {
        var b=new NpgsqlConnectionStringBuilder(raw){Pooling=false,Timeout=5,IncludeErrorDetail=false,LogParameters=false};
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username=="dbcmp_reader"&&b.Port>=1024&&b.SslMode==SslMode.Disable&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"disposable reader profile required");
        return new(b.ConnectionString);
    }
    private static async Task<NpgsqlTransaction> ReadTx(NpgsqlConnection db,string marker,CancellationToken ct)
    {
        var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var q=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on",db,tx))await q.ExecuteNonQueryAsync(ct);
        await using var check=new NpgsqlCommand("SELECT current_user=session_user AND current_user='dbcmp_reader' AND NOT r.rolsuper AND NOT r.rolcreatedb AND NOT r.rolcreaterole AND NOT r.rolreplication AND NOT r.rolbypassrls AND (SELECT value FROM bg_cluster_review.marker)=@marker FROM pg_roles r WHERE r.rolname=current_user",db,tx);
        check.Parameters.AddWithValue("marker",marker);
        Require(await check.ExecuteScalarAsync(ct) is true,"disposable identity marker and ordinary reader required");return tx;
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_CLUSTER_OBSERVER_ONLY")=="1","dedicated only selector required");
            var req=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(req is not null&&System.Text.RegularExpressions.Regex.IsMatch(req.Nonce,"^[a-f0-9]{48}$"),"fixture marker required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=timeout.Token;
            await using var a=Local(req!.Source);await using var b=Local(req.Target);Require(new NpgsqlConnectionStringBuilder(req.Source).Port!=new NpgsqlConnectionStringBuilder(req.Target).Port,"distinct endpoints required");
            await a.OpenAsync(ct);await b.OpenAsync(ct);await using var at=await ReadTx(a,req.Nonce+":source",ct);await using var bt=await ReadTx(b,req.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,req.Source,true);var target=new Endpoint(Engine.PostgreSql,req.Target,true);
            var report=await new PostgreSqlAdapter().CompareAsync(source,target,ct);
            foreach(var (table,name,kind) in new[]{("pk_items","pk_items_key",PostgreSqlAdapter.ClusterKeyKind.PrimaryKey),("uq_items","uq_items_key",PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint)})
            {
                var key=new ObjectKey(ObjectKind.Constraint,"bg_cluster_review",name,table);
                var left=await PostgreSqlAdapter.ObserveClusterPreference(a,at,key,ct);
                if(req.Missing)
                {
                    var missing=await PostgreSqlAdapter.ObserveClusterMissingHeap(b,bt,key,"id",ct);
                    Require(left is not null&&missing is not null,kind+": source or target missing-key observation unavailable (source="+(left is not null)+", target="+(missing is not null)+")");
                    Require(left!.KeyKind==kind&&left.Clustered&&left.Physical.SystemIdentifier!=missing!.SystemIdentifier&&left.Rows.SequenceEqual([1,5,9])&&missing.Rows.SequenceEqual([2,6,8]),kind+": exact marked source and independent target heap");
                    Pass(kind+": marked source and independent exact missing heap observed");
                    Require(report.SourceFingerprint==left.Catalog.Fingerprint&&report.TargetFingerprint==missing.Catalog.Fingerprint,kind+": missing key comparison fingerprint differs");
                    Pass(kind+": missing heap tied to normal comparison fingerprints");
                    var logical=PostgreSqlAdapter.ClusterLogicalKeyProductReview(report,left,missing);
                    Require(logical is not null&&logical.KeyKind==kind&&logical.Command.Contains(" ADD CONSTRAINT ")&&!logical.Command.Contains("CLUSTER")&&logical.Action=="CreateLogicalKey"&&logical.SourceRows==3&&logical.TargetRows==3&&!logical.CanApply&&!logical.CanExport,kind+": typed logical-only review unavailable");
                    Pass(kind+": typed logical-only creation review, counts only, no Apply or physical command");
                    continue;
                }
                var right=await PostgreSqlAdapter.ObserveClusterPreference(b,bt,key,ct);
                Require(left is not null&&right is not null,kind+": complete actual read-only observations unavailable (source="+(left is not null)+", target="+(right is not null)+")");
                Require(left!.KeyKind==kind&&right!.KeyKind==kind&&left.Clustered&&!right.Clustered&&left.Physical.SystemIdentifier!=right.Physical.SystemIdentifier&&left.Rows.SequenceEqual([1,5,9])&&right.Rows.SequenceEqual([2,6,8]),kind+": markers, physical identities and distinct exact rows required");
                Pass(kind+": ordinary native marker, exact local physical identity and row preservation witness");
                Require(report.SourceFingerprint==left.Catalog.Fingerprint&&report.TargetFingerprint==right!.Catalog.Fingerprint,kind+": observer catalog differs from normal Compare");
                Pass(kind+": observer linked to normal comparison fingerprints");
                var mark=PostgreSqlAdapter.ClusterProductReview(report,left,right!,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference);
                var rewrite=PostgreSqlAdapter.ClusterProductReview(report,left,right!,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce);
                Require(mark is not null&&rewrite is not null&&mark.ReviewSha256!=rewrite.ReviewSha256&&mark.Command.StartsWith("ALTER TABLE ")&&rewrite.Command.StartsWith("CLUSTER ")&&mark.TargetRows==3&&rewrite.SourceRows==3&&!mark.CanApply&&!rewrite.CanApply&&!mark.CanExport&&!rewrite.CanExport,kind+": distinct typed review unavailable");
                Pass(kind+": exact typed mark/rewrite reviews, different digests, counts only, no apply");
            }
            await at.CommitAsync(ct);await bt.CommitAsync(ct);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine("CLUSTER observer stopped: "+(e is LabFailure?e.Message:e is PlanBlockedException pb?pb.Code:e.GetType().Name));return 1;}
    }
}
