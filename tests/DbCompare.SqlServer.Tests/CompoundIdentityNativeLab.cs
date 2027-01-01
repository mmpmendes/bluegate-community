using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Dedicated disposable fixture only. Executes the actual reviewed provider
// command through its native transaction guards, not a public-gate bypass.
// Require the new recuts to remain closed during this qualification.
internal static class CompoundIdentityNativeLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string IdentityType,long Seed,long Increment,
        string SourceMarker,string TargetMarker);
    private static readonly HashSet<string> Tables=["bg_id_tiny0","bg_id_tinymax","bg_id_smallneg","bg_id_smallmin","bg_id_intzero",
        "bg_id_intmax","bg_id_bigmin","bg_id_bigmax","bg_id_bigstep","bg_id_bigstepmin"];
    static void Need(bool ok,string label){if(!ok)throw new InvalidOperationException(label);}
    static void Pass(string label)=>Console.WriteLine("PASS "+label);
    static Endpoint Local(string raw,string principal)
    {
        var b=new SqlConnectionStringBuilder(raw);
        var p=b.DataSource.Split(',');
        Need(p.Length==2&&p[0]=="127.0.0.1"&&int.TryParse(p[1],out int port)&&port is >=1024 and <=65535&&
             b.InitialCatalog=="dbcmp"&&b.UserID==principal&&!b.IntegratedSecurity&&string.IsNullOrEmpty(b.AttachDBFilename)&&!string.IsNullOrEmpty(b.Password),"disposable_connection_required");
        return new(Engine.SqlServer,b.ConnectionString,true);
    }
    static bool MarkerText(string x)=>Regex.IsMatch(x,"^[0-9a-f]{32,64}$",RegexOptions.CultureInvariant);
    static async Task Marker(DataSession s,string expected,CancellationToken token)
    {
        await using var q=s.Connection.CreateCommand();q.Transaction=s.Transaction;q.CommandText="SELECT marker FROM dbo.bg_identity_lab_marker;";
        await using var r=await q.ExecuteReaderAsync(token);
        Need(await r.ReadAsync(token)&&!r.IsDBNull(0)&&r.GetString(0)==expected&&!await r.ReadAsync(token),"fixture_marker_mismatch");
    }
    static async Task<SqlServerCompoundTableCreate.Review> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var adapter=new SqlServerAdapter();
        var report=await adapter.CompareAsync(src,dst,token);
        var key=new ObjectKey(ObjectKind.Table,"dbo",i.Table);
        var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[key.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var plan=await adapter.ExportAsync(src,dst,selection,token);
        var scope=SqlServerCompoundTableCreate.For(plan);
        Need(scope is not null&&scope.Parameters.ExtendedValid&&!scope.Parameters.Valid&&
             scope.Parameters.Identity==new SqlServerCompoundIdentity(i.IdentityType,i.Seed,i.Increment)&&scope.Parameters.Default==7&&scope.Parameters.Minimum==0&&
             scope.ExtendedSpecSha256 is {Length:64}&&scope.Expected.Length==5&&scope.Default.Name=="df_"+i.Table&&scope.Check.Name=="ck_"+i.Table,
             "exact_expanded_compound_review_required");
        Need(!SqlServerCompoundTableCreate.ExtendedIdentityGatePassed&&!SqlServerCompoundTableCreate.IsAdmitted(scope!)&&
             SqlServerCompoundTableCreate.Prepare(plan,report) is null,"new_identity_public_gate_must_remain_closed");
        var review=await SqlServerCompoundTableCreate.CaptureReview(scope!,src.GetConnectionString(),dst.GetConnectionString(),token);
        Need(review is not null&&SqlServerCompoundTableCreate.Digest(review).Length==64&&review.Source.Object?.IdentityLastValue is not null&&
            SqlServerCompoundTableCreate.MatchesFreshPlan(review,plan),"independent_exact_native_review_required");
        return review!;
    }
    static async Task Attempt(SqlServerCompoundTableCreate.Review review,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_principal");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            SqlServerCompoundTableCreate.Witness witness;
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");
                await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerCompoundTableCreate.VerifyBefore(review,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            await w.ExecuteApproved(review.Scope.Body,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");
                await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerCompoundTableCreate.VerifyAfter(review,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(dst,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");
        await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        var after=await SqlServerCompoundTableCreate.Read((SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,review.Scope,!rollback,!rollback,token);
        await using var sourceRead=await DataSession.Open(src,true,token);
        Need(await sourceRead.ActualIdentity(token)==sa,"source_identity_changed");
        await Marker(sourceRead,i.SourceMarker,token);await sourceRead.CheckDdlTriggerSafety(token);
        var left=await SqlServerCompoundTableCreate.Read((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,review.Scope,true,false,token);
        Need(SqlServerCompoundTableCreate.SameReview(review,left,rollback?after:review.Before),"source_or_rollback_catalog_changed");
        if(!rollback)Need(SqlServerCompoundTableCreate.MatchesAfter(review,after),"committed_target_exact_postcondition");
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_COMPOUND_IDENTITY_NATIVE_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!Tables.Contains(i.Table)||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||
                !new SqlServerCompoundIdentity(i.IdentityType,i.Seed,i.Increment).Valid)return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(200));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            await using(var read=await DataSession.Open(src,true,token))await Marker(read,i.SourceMarker,token);
            await using(var read=await DataSession.Open(dst,true,token))await Marker(read,i.TargetMarker,token);
            Pass("distinct disposable source/target marker and ordinary writer endpoints");
            var r=await Capture(src,dst,i,token);
            Pass("exact compound catalog/AST/common typed spec and native metadata, new public gate closed");
            await Attempt(r,src,dst,writer,i,true,token);
            Pass("actual typed CREATE inside serializable writer then complete verified rollback");
            var fresh=await Capture(src,dst,i,token);
            Need(SqlServerCompoundTableCreate.Digest(r)==SqlServerCompoundTableCreate.Digest(fresh),"review_after_rollback_changed");
            Pass("fresh exact native review after rollback");
            await Attempt(fresh,src,dst,writer,i,false,token);
            Pass("actual typed CREATE committed and independently verified empty target with unused allocator");
            var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(!report.Differences.Any(d=>r.Scope.Expected.Any(o=>o.Id==d.Id)),"fresh_recompare_not_equal");
            Pass("all five selected source and destination logical objects recompare equal");return 0;
        }
        catch(SqlException e){Console.WriteLine("compound_identity_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("compound_identity_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("compound_identity_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
