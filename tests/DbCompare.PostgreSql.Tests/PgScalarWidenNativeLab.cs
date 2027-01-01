using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgScalarWidenNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string Owner,string Nonce,string Table);
    private static readonly IReadOnlyDictionary<string,(string Before,string After,bool Rewrite)> Cases=
        new Dictionary<string,(string,string,bool)>(StringComparer.Ordinal)
        {
            ["bg_col_widen_int"]=("smallint","integer",true),
            ["bg_col_widen_varchar"]=("character varying(8)","character varying(32)",false),
            ["bg_col_widen_numeric"]=("numeric(10,2)","numeric(14,4)",true),
            ["bg_col_widen_numeric_neg"]=("numeric(4,-2)","numeric(8,1)",true),
            ["bg_col_widen_numeric_pos"]=("numeric(3,5)","numeric(5,6)",true),
            ["bg_col_widen_time"]=("time(3) without time zone","time(6) without time zone",false),
            ["bg_col_widen_timestamp"]=("timestamp(3) without time zone","timestamp(6) without time zone",false),
            ["bg_col_widen_timestamptz"]=("timestamp(3) with time zone","timestamp(6) with time zone",false)
        };
    private sealed class Failure(string reason):Exception(reason);
    private static void Require(bool condition,string reason){if(!condition)throw new Failure(reason);}
    private static int Port(string connection)=>new NpgsqlConnectionStringBuilder(connection).Port;
    private static async Task Verify(string connection,string user,string marker,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username==user&&b.Port>0&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"disposable marked connection only");
        b.Pooling=false;b.Timeout=5;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using(var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_compound_marker",db,tx){CommandTimeout=8})
        await using(var reader=await cmd.ExecuteReaderAsync(ct))Require(await reader.ReadAsync(ct)&&reader.GetString(0)==marker&&!await reader.ReadAsync(ct),"exact fixture nonce required");
        await tx.CommitAsync(ct);
    }
    private static async Task<(ScalarWidenScope Native,NativeScalarRowWitness Rows)> RestoreWitness(string ownerConnection,string restoreConnection,ObjectKey table,CancellationToken ct)
    {
        var owner=new NpgsqlConnectionStringBuilder(ownerConnection){Host="127.0.0.1",Port=Port(restoreConnection),Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        var native=await ReadScalarWidenScope(db,tx,table,ct);Require(native is not null,"actual restored ordinary table scope");
        var rows=await ReadScalarWidenRows(db,tx,native!,ct);Require(rows is not null,"actual restored exact data");
        await tx.CommitAsync(ct);return(native!,rows!);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_SCALAR_WIDEN_NATIVE_ONLY")=="1"&&
                !ScalarWidenNativeGatePassed,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&Cases.ContainsKey(r.Table),"fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var column=new ObjectKey(ObjectKind.Column,table.Schema,"payload",table.Name);var adapter=new PostgreSqlAdapter();
            var report=await adapter.CompareAsync(source,target,ct);var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<ScalarWidenExecutionReview> Review()=>PrepareScalarWidenExecutionReviewAsync(source,target,owner,report,selection,ct);
            ScalarWidenApproval Approval(ScalarWidenExecutionReview review)=>new(review.Hash,true,true,true,review.Draft.ExpectedRewrite);
            Task<ScalarWidenResult> Execute(ScalarWidenExecutionReview rev,ScalarWidenApproval approved,Endpoint writer,bool rollback)=>ExecuteScalarWidenNativeAsync(rev,approved,source,target,writer,rollback,ct);
            var rejected=await Review();var draft=rejected.Draft;var expected=Cases[r.Table];bool rewrite=expected.Rewrite;
            Require(draft.Column==column&&draft.Target.Columns[1].Column==column&&draft.OriginalRows.RowCount>=2&&draft.ExpectedRewrite==rewrite&&
                draft.Rule.OldType.CanonicalType==expected.Before&&draft.Rule.NewType.CanonicalType==expected.After&&!draft.CanApply,
                "exact native type range and explicit rewrite determination");
            Console.WriteLine("PASS native widening review binds type, ordinal, values and expected rewrite");
            var restore=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(NativeScalarWitness.SameValues(restore.Rows,draft.OriginalRows)&&restore.Native.Environment.Database.Cluster!=draft.Target.Environment.Database.Cluster&&
                restore.Native.Environment.Database.Cluster!=draft.Source.Environment.Database.Cluster&&restore.Native.Environment.Owner==draft.Owner&&
                restore.Native.Columns.Select(c=>(c.Column,c.Position,c.Native,c.Nullable)).SequenceEqual(draft.Target.Columns.Select(c=>(c.Column,c.Position,c.Native,c.Nullable))),
                "independent physically restored old row and typed shape");
            Console.WriteLine("PASS exact actual independently restored target values and declarations");
            Require((await Execute(rejected,Approval(rejected) with{BackupConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing consent and consumed review");
            if(rewrite)
            {
                var extra=await Review();Require((await Execute(extra,Approval(extra) with{RewriteConfirmed=false},owner,true)).State=="rejected"&&
                    (await Execute(extra,Approval(extra),owner,true)).State=="rejected","missing explicit rewrite consent");
            }
            Console.WriteLine("PASS missing consent and required rewrite confirmation reject and consume review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","metadata reader cannot write");
            Console.WriteLine("PASS metadata reader denied");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code=="pg_scalar_widen_rollback_verified","rollback: "+rolled.Code);
            Console.WriteLine("PASS typed rollback restores original rows and native file identity");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="pg_scalar_widen_commit_verified","commit: "+committed.Code);
            Console.WriteLine("PASS typed commit verifies exact catalogue, all values and expected physical rewrite");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                after.Rows.Single(x=>x.Id==column.Id).State==AlignmentState.Equal&&restore.Rows==restoredAfter.Rows&&
                ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restoredAfter.Native),"fresh comparison and independent backup intact");
            Console.WriteLine("PASS fresh normal comparison and actual restored backup unchanged");return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL scalar widening lab: "+e.GetType().Name);return 1;}
    }
}
