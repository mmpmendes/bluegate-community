using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class NativeWideningLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,bool RewriteConfirmed=false,string? MatrixScope=null);
    static readonly HashSet<string> Tables=["bg_sql_widen_varchar","bg_sql_widen_nvarchar","bg_sql_widen_varbinary","bg_sql_widen_smallint","bg_sql_widen_bigint","bg_sql_widen_decimal","bg_sql_widen_numeric38","bg_sql_widen_time","bg_sql_widen_datetime","bg_sql_widen_offset"];
    static readonly Dictionary<string,(NativeScalarKind Before,NativeScalarKind After)> ExtraIntegerTables=new(StringComparer.Ordinal)
    {
        ["bg_sql_widen_tiny_small"]=(NativeScalarKind.TinyInt,NativeScalarKind.SmallInt),
        ["bg_sql_widen_tiny_int"]=(NativeScalarKind.TinyInt,NativeScalarKind.Int),
        ["bg_sql_widen_tiny_big"]=(NativeScalarKind.TinyInt,NativeScalarKind.BigInt),
        ["bg_sql_widen_small_big"]=(NativeScalarKind.SmallInt,NativeScalarKind.BigInt)
    };
    internal static bool FixtureScope(string? table,string? scope,bool rewrite)=>
        table is not null&&(scope=="extra-integer"?
            rewrite&&ExtraIntegerTables.ContainsKey(table):
            scope is null or "first"&&Tables.Contains(table)&&rewrite==(table is not ("bg_sql_widen_varchar" or "bg_sql_widen_nvarchar" or "bg_sql_widen_varbinary")));
    internal static bool ExtraIntegerProposal(string? table,SqlServerClosedWideningContract.Proposal? p)=>
        table is not null&&p is not null&&ExtraIntegerTables.TryGetValue(table,out var pair)&&p.Table.Name==table&&p.Table.Schema=="dbo"&&
        p.Before.Column.Key.Name=="payload"&&p.After.Column.Key.Name=="payload"&&
        pair==(p.Before.Column.Type.Kind,p.After.Column.Type.Kind)&&
        SqlServerNativeWideningWriter.Scope(p)&&SqlServerNativeWideningReview.ExtraIntegerScope(p)&&
        p.Rewrite==SqlServerClosedWideningContract.RewriteClass.MayRewrite;
    static void Need(bool ok,string code){if(!ok)throw new InvalidOperationException(code);}
    static void Pass(string label)=>Console.WriteLine("PASS "+label);
    static bool MarkerText(string x)=>Regex.IsMatch(x,"^[0-9a-f]{32,64}$",RegexOptions.CultureInvariant);
    static Endpoint Local(string raw,string user)
    {
        var b=new SqlConnectionStringBuilder(raw);var p=b.DataSource.Split(',');
        Need(p.Length==2&&p[0]=="127.0.0.1"&&int.TryParse(p[1],out int port)&&port is >=1024 and <=65535&&
            b.InitialCatalog=="dbcmp"&&b.UserID==user&&!b.IntegratedSecurity&&string.IsNullOrEmpty(b.AttachDBFilename)&&!string.IsNullOrEmpty(b.Password),"disposable_endpoint_required");
        return new(Engine.SqlServer,b.ConnectionString,true);
    }
    static async Task Marker(DataSession s,string expected,CancellationToken token)
    {
        await using var q=s.Connection.CreateCommand();q.Transaction=s.Transaction;q.CommandText="SELECT marker FROM dbo.bg_identity_lab_marker;";
        await using var r=await q.ExecuteReaderAsync(token);
        Need(await r.ReadAsync(token)&&!r.IsDBNull(0)&&r.GetString(0)==expected&&!await r.ReadAsync(token),"fixture_marker_mismatch");
    }
    static async Task<SqlServerAdapter.ObservedCatalog> Observe(Endpoint e,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(e,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token);
    }
    static async Task<SqlServerNativeWideningWriter.Review?> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var column=new ObjectKey(ObjectKind.Column,"dbo","payload",i.Table);
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        await using var a=await DataSession.Open(src,true,token);await Marker(a,i.SourceMarker,token);await a.CheckDdlTriggerSafety(token);
        await using var b=await DataSession.Open(dst,true,token);await Marker(b,i.TargetMarker,token);await b.CheckDdlTriggerSafety(token);
        var review=await SqlServerNativeWideningWriter.Capture(report,request,column,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,
            (SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        Need(review is not null&&review.Contract.Proposal.CanApply==false,"closed_native_widen_review_required");
        if(i.MatrixScope=="extra-integer")
        {
            // Previous finite and integer pairs are already admitted. The
            // actual new pair must still be independently gate-closed.
            Need(!SqlServerNativeWideningReview.ExtraIntegerNativeGatePassed&&ExtraIntegerProposal(i.Table,review!.Contract.Proposal)&&
                !SqlServerNativeWideningReview.Admitted(review.Contract.Proposal),"closed_extra_integer_widen_review_required");
        }
        else Need(!SqlServerNativeWideningWriter.NativeGatePassed,"closed_native_widen_review_required");
        return review;
    }
    static async Task Attempt(SqlServerNativeWideningWriter.Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerNativeWideningWriter.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerNativeWideningWriter.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,i.RewriteConfirmed,token);
            }
            await w.CheckDdlTriggerSafety(token);
            await w.ExecuteApproved(r.Contract.Proposal.Sql,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerNativeWideningWriter.VerifyAfter(r,witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(dst,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerNativeWideningWriter.VerifyRolledBack(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerNativeWideningWriter.VerifyCommitted(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_NATIVE_WIDENING_ONLY")!="1"){Console.WriteLine("native_widen_lab_selector_required");return 2;}
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||!FixtureScope(i.Table,i.MatrixScope,i.RewriteConfirmed))
            {Console.WriteLine("native_widen_fixture_scope_refused");return 2;}
            if(i.MatrixScope=="extra-integer"&&SqlServerNativeWideningReview.ExtraIntegerNativeGatePassed)
            {Console.WriteLine("native_widen_extra_integer_gate_open");return 2;}
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);
            Pass("distinct actual native fixture identities and marker");
            var r=await Capture(src,dst,i,token);
            Need(r is not null&&SqlServerNativeWideningWriter.Digest(r).Length==64,"native_exact_widen_review_required");
            Pass("exact source/target physical, declared shape, empty statistics and deterministic typed widening review, public gate closed");
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("actual typed widening then complete independently verified rollback including old row multiset");
            var fresh=await Capture(src,dst,i,token);
            Need(fresh is not null&&SqlServerNativeWideningWriter.Digest(fresh)==SqlServerNativeWideningWriter.Digest(r!),"fresh_review_changed_after_rollback");
            Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed widening committed; independent native projection and old row multiset preserved");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(final.TargetFingerprint==fresh!.Contract.Proposal.ExpectedTarget.Fingerprint&&
                !final.Differences.Any(d=>d.Key==fresh.Contract.Proposal.After.Column.Key),"committed_recompare_differences");
            Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("native_widen_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("native_widen_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("native_widen_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
