using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Dedicated disposable fixture only. Executes the actual reviewed provider
// command through its native transaction guards, not a public-gate bypass.
// Require the new recuts to remain closed during this qualification.
internal static class VariableTableNativeLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker);
    private static readonly HashSet<string> Tables=["bg_vtbl_three","bg_vtbl_five"];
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
    static async Task<SqlServerVariableTableCreate.Review> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var adapter=new SqlServerAdapter();
        var report=await adapter.CompareAsync(src,dst,token);
        var key=new ObjectKey(ObjectKind.Table,"dbo",i.Table);
        var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[key.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var plan=await adapter.ExportAsync(src,dst,selection,token);
        var scope=SqlServerVariableTableCreate.For(plan);
        var three=i.Table=="bg_vtbl_three";
        var expected=new OrdinaryTableIdentity(OrdinaryIdentityMode.SqlServer,three?-7:-3,three?-2:2);
        Need(scope is not null&&scope.Spec.Columns.Length==(three?3:5)&&scope.Expected.Length==(three?11:13)&&
             scope.Spec.Columns[0].Type==(three?OrdinaryIntegerType.SmallInt:OrdinaryIntegerType.BigInt)&&scope.Spec.Columns[0].Identity==expected&&
             scope.Spec.Columns[1].Default?.Value==-3&&scope.Spec.Checks is [var check]&&check.Operator==OrdinaryIntegerComparison.GreaterOrEqual&&check.Value==-7&&
             scope.Spec.Keys.Length==2&&scope.Spec.Indexes.Length==1&&scope.Commands.Commands.Length==2&&scope.Structural.ReviewSha256.Length==64,
             "exact_variable_table_review_required");
        Need(!SqlServerVariableTableCreate.NativeGatePassed&&SqlServerVariableTableCreate.Prepare(plan,report) is null,"variable_table_public_gate_must_remain_closed");
        var review=await SqlServerVariableTableCreate.CaptureReview(scope!,src.GetConnectionString(),dst.GetConnectionString(),token);
        Need(review is not null&&SqlServerVariableTableCreate.Digest(review).Length==64&&review.Source.Table?.Columns.Single(c=>c.Identity).Last is not null,
            "independent_exact_native_review_required");
        return review!;
    }
    static async Task Attempt(SqlServerVariableTableCreate.Review review,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        bool completed=false;SqlServerVariableTableCreate.Witness? witness=null;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_principal");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");
                await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerVariableTableCreate.VerifyBefore(review,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            foreach(var command in review.Scope.Commands.Commands)
            {
                await w.CheckDdlTriggerSafety(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
                Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","writer_between_commands");
                await w.ExecuteApproved(command.Sql,[],token);
            }
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");
                await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerVariableTableCreate.VerifyAfter(review,witness!,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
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
        var after=await SqlServerVariableTableCreate.Read((SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,review.Scope,!rollback,!rollback,token);
        await using var sourceRead=await DataSession.Open(src,true,token);
        Need(await sourceRead.ActualIdentity(token)==sa,"source_identity_changed");
        await Marker(sourceRead,i.SourceMarker,token);await sourceRead.CheckDdlTriggerSafety(token);
        var left=await SqlServerVariableTableCreate.Read((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,review.Scope,true,false,token);
        Need(SqlServerVariableTableCreate.SameReview(review,left,rollback?after:review.Before),"source_or_rollback_catalog_changed");
        if(!rollback)await SqlServerVariableTableCreate.VerifyCommitted(review,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_VARIABLE_TABLE_NATIVE_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!Tables.Contains(i.Table)||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker)return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(200));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            await using(var read=await DataSession.Open(src,true,token))await Marker(read,i.SourceMarker,token);
            await using(var read=await DataSession.Open(dst,true,token))await Marker(read,i.TargetMarker,token);
            Pass("distinct disposable source/target marker and ordinary writer endpoints");
            var r=await Capture(src,dst,i,token);
            Pass("exact variable table catalog/typed command/ordinary scoped spec and native metadata, new public gate closed");
            await Attempt(r,src,dst,writer,i,true,token);
            Pass("actual typed CREATE inside serializable writer then complete verified rollback");
            var fresh=await Capture(src,dst,i,token);
            Need(SqlServerVariableTableCreate.Digest(r)==SqlServerVariableTableCreate.Digest(fresh),"review_after_rollback_changed");
            Pass("fresh exact native review after rollback");
            await Attempt(fresh,src,dst,writer,i,false,token);
            Pass("actual typed CREATE committed and independently verified empty target with unused allocator");
            var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(!report.Differences.Any(d=>r.Scope.Expected.Any(o=>o.Id==d.Id)),"fresh_recompare_not_equal");
            Pass("all selected source and destination logical objects recompare equal");return 0;
        }
        catch(SqlException e){Console.WriteLine("variable_table_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("variable_table_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("variable_table_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
