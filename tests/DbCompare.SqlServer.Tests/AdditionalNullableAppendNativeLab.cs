using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class AdditionalNullableAppendNativeLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string[] Columns,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    static readonly Dictionary<string,string[]> Positives=new(StringComparer.Ordinal)
    {
        ["bg_additional_append_plain"]=["tail_real","tail_float","tail_money","tail_smallmoney","tail_datetime","tail_smalldatetime","tail_vmax","tail_nvmax","tail_bmax"],
        ["bg_additional_append"]=["tail_real","tail_float","tail_money","tail_smallmoney","tail_datetime","tail_smalldatetime","tail_vmax","tail_nvmax","tail_bmax"]
    };
    static readonly HashSet<string> Negatives=["bg_extra_append_middle","bg_extra_append_highwater"];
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
    static async Task<SqlServerAdditionalNullableAppendNative.Review?> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var a=await Observe(src,i.SourceMarker,token);var b=await Observe(dst,i.TargetMarker,token);
        Need(a.Snapshot.Fingerprint==report.SourceFingerprint&&b.Snapshot.Fingerprint==report.TargetFingerprint,"actual_comparison_changed");
        var t=new ObjectKey(ObjectKind.Table,"dbo",i.Table);
        var ids=i.Columns.Select(n=>new ObjectKey(ObjectKind.Column,"dbo",n,t.Name).Id).ToImmutableArray();
        var scope=SqlServerAdditionalNullableAppendNative.Describe(a.Snapshot,b.Snapshot,t,ids,a.Drop,b.Drop);
        if(scope is null)return null;
        Need(!scope.Proposal.CanApply&&!SqlServerAdditionalNullableAppendNative.NativeGatePassed&&scope.Proposal.Added.Select(c=>c.Key.Name).SequenceEqual(i.Columns)&&
            scope.Proposal.Added.All(c=>c.Nullable)&&scope.Proposal.ExpectedSelected.Length==ids.Length+1,"closed_exact_append_scope_required");
        return await SqlServerAdditionalNullableAppendNative.CaptureReview(scope,src.GetConnectionString(),dst.GetConnectionString(),token);
    }
    static async Task Attempt(SqlServerAdditionalNullableAppendNative.Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerAdditionalNullableAppendNative.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerAdditionalNullableAppendNative.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            await SqlServerAdditionalNullableAppendNative.Execute(witness!,token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerAdditionalNullableAppendNative.VerifyAfter(witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(dst,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerAdditionalNullableAppendNative.VerifyRolledBack(witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerAdditionalNullableAppendNative.VerifyCommitted(witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_ADDITIONAL_NULLABLE_APPEND_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||i.Columns is null||
                (i.ExpectRejected?!Negatives.Contains(i.Table)||!i.Columns.SequenceEqual(["tail_real"]):
                 !Positives.TryGetValue(i.Table,out var allowed)||!i.Columns.SequenceEqual(allowed)))return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);
            Pass("distinct actual native fixture identities and marker");
            var r=await Capture(src,dst,i,token);
            if(i.ExpectRejected)
            {
                Need(r is null,"ordinal_candidate_unexpectedly_qualified");
                Pass("middle/skipped/native high-water ordinal refused without dispatch");
                var sourceAgain=await Observe(src,i.SourceMarker,token);var targetAgain=await Observe(dst,i.TargetMarker,token);
                Need(sourceAgain.Snapshot.Fingerprint==beforeSource.Snapshot.Fingerprint&&targetAgain.Snapshot.Fingerprint==beforeTarget.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sourceAgain.Drop,beforeSource.Drop)&&SqlServerDropExport.SameObservation(targetAgain.Drop,beforeTarget.Drop),"rejected_native_state_changed");
                Pass("independent source and destination native catalogs unchanged");return 0;
            }
            Need(r is not null&&r.Bound.BoundSha256.Length==64,"native_exact_append_review_required");
            Pass("exact source/target native identity, shape, high-water and deterministic typed suffix review, public gate closed");
            await using(var read=await DataSession.Open(src,true,token))
            await using(var insufficient=new SqlConnection(dst.GetConnectionString()))
            {
                await insufficient.OpenAsync(token);
                await using var tx=(SqlTransaction)await insufficient.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,token);
                bool rejected=false;
                try{await SqlServerAdditionalNullableAppendNative.VerifyBefore(r!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,insufficient,tx,token);}
                catch(PlanBlockedException e) when(e.Code=="append_nullable_writer"){rejected=true;}
                Need(rejected,"missing_alter_not_rejected");await tx.RollbackAsync(token);
            }
            Pass("separate insufficient reader rejected before actual dispatch");
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("actual typed ordered ADD then complete independently verified rollback including old row multiset");
            var fresh=await Capture(src,dst,i,token);
            Need(fresh is not null&&fresh.Bound.BoundSha256==r!.Bound.BoundSha256,"fresh_review_changed_after_rollback");
            Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed ADD committed; independent exact native projection and old rows plus NULL checked");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(final.TargetFingerprint==fresh!.Scope.Proposal.ExpectedTarget.Fingerprint&&
                !final.Differences.Any(d=>fresh.Scope.Proposal.Added.Any(x=>x.Key.Id==d.Id)),"committed_recompare_differences");
            Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("append_nullable_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("append_nullable_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("append_nullable_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
