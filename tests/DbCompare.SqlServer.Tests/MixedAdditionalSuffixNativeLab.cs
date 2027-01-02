using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using M=DbCompare.SqlServer.SqlServerMixedMaxSuffixClosed;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class MixedAdditionalSuffixNativeLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string[] Columns,string SourceMarker,string TargetMarker,int ExpectedRows=0,long ExpectedRequiredCells=0,bool ExpectRejected=false);
    const string MaxTable="bg_mixed_extra_max_large";
    static readonly string[] MaxColumns=["tail_n","tail_vmax","tail_nvmax","tail_bmax","tail_bit"];
    static readonly Dictionary<string,string[]> Positives=new(StringComparer.Ordinal)
    {
        ["bg_mixed_extra_scalar"]=["tail_i","tail_real","tail_money","tail_plain","tail_vc","tail_float","tail_smallmoney","tail_smdate"],
        ["bg_mixed_extra_plain"]=["tail_plain","tail_real","tail_vc"]
    };
    sealed record Entry(NativeScalarKind? Finite,SqlServerAdditionalScalar.Kind? Extra,bool Required,string? Literal);
    static readonly Dictionary<string,Entry[]> ExpectedEntries=new(StringComparer.Ordinal)
    {
        ["bg_mixed_extra_scalar"]=[
            new(NativeScalarKind.Int,null,true,"(-7)"),new(null,SqlServerAdditionalScalar.Kind.Real,true,"(-1.25)"),
            new(null,SqlServerAdditionalScalar.Kind.Money,false,"(12.3456)"),new(null,SqlServerAdditionalScalar.Kind.DateTime,false,null),
            new(NativeScalarKind.VarChar,null,true,"('A SCI')"),new(null,SqlServerAdditionalScalar.Kind.Float53,false,"(2.125)"),
            new(null,SqlServerAdditionalScalar.Kind.SmallMoney,true,"(-1.1250)"),new(null,SqlServerAdditionalScalar.Kind.SmallDateTime,true,"('2024-02-29T12:30:00')")],
        ["bg_mixed_extra_plain"]=[new(NativeScalarKind.SmallInt,null,false,null),new(null,SqlServerAdditionalScalar.Kind.Real,false,null),new(NativeScalarKind.VarChar,null,false,null)],
        [MaxTable]=[new(NativeScalarKind.SmallInt,null,true,"(-7)"),new(null,SqlServerAdditionalScalar.Kind.VarCharMax,false,"('A SCI')"),
            new(null,SqlServerAdditionalScalar.Kind.NVarCharMax,false,null),new(null,SqlServerAdditionalScalar.Kind.VarBinaryMax,true,"(0x00AF00FF)"),new(NativeScalarKind.Bit,null,false,null)]
    };
    static bool ExactEntry(SqlServerMixedAdditionalSuffix.Entry a,Entry e,string table)
    {
        if(a.Finite?.Type.Kind!=e.Finite||a.Extra?.Kind!=e.Extra||a.Nullable==e.Required||
            (a.Finite?.Type.Kind==NativeScalarKind.VarChar&&(a.Finite.Type.Length!=8||a.Finite.Type.Collation?.Name!="Latin1_General_100_CI_AS_SC_UTF8")))return false;
        if(e.Literal is null)return a.Constraint is null&&a.FiniteLiteral is null&&a.ExtraLiteral is null;
        if(a.Constraint?.Key.Name!="DF_"+table+"_"+a.Key.Name)return false;
        if(a.Finite is {} c)return SqlServerTypedLiteralDefault.Parse(c.Type,c.Nullable,e.Literal) is {} literal&&
            a.FiniteLiteral?.ValueSha256==literal.ValueSha256;
        var raw=System.Text.Json.Nodes.JsonNode.Parse(a.Raw.Definition)!.AsObject();raw["defaultDefinition"]=e.Literal;
        return SqlServerAdditionalLiteralDefault.Parse(a.Raw with{Definition=raw.ToJsonString()},e.Literal) is {} extra&&
            a.ExtraLiteral?.ValueSha256==extra.ValueSha256;
    }
    static readonly Dictionary<string,string[]> Negatives=new(StringComparer.Ordinal)
    {
        ["bg_mixed_extra_max"]=["tail_n","tail_vmax","tail_nvmax","tail_bmax","tail_bit"],
        ["bg_mixed_extra_scalar"]=["tail_real","tail_money","tail_plain","tail_vc","tail_float","tail_smallmoney","tail_smdate"]
    };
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
    static async Task<SqlServerMixedAdditionalSuffixNative.Review?> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var left=await Observe(src,i.SourceMarker,token);var right=await Observe(dst,i.TargetMarker,token);
        var t=new ObjectKey(ObjectKind.Table,"dbo",i.Table);
        var ids=i.Columns.Select(n=>new ObjectKey(ObjectKind.Column,"dbo",n,t.Name).Id).ToImmutableArray();
        var scope=i.Table==MaxTable?SqlServerMixedAdditionalSuffixNative.DescribeMax(left.Snapshot,right.Snapshot,t,ids,left.Drop,right.Drop):
            SqlServerMixedAdditionalSuffixNative.Describe(left.Snapshot,right.Snapshot,t,ids,left.Drop,right.Drop);
        if(scope is null)return null;
        await using var a=await DataSession.Open(src,true,token);await Marker(a,i.SourceMarker,token);await a.CheckDdlTriggerSafety(token);
        await using var b=await DataSession.Open(dst,true,token);await Marker(b,i.TargetMarker,token);await b.CheckDdlTriggerSafety(token);
        Need(i.Table==MaxTable?M.NativeGatePassed&&!M.WebGatePassed&&M.QualifiedReference is not null:!SqlServerMixedAdditionalSuffix.NativeGatePassed,"closed_mixed_suffix_gate_required");
        return await SqlServerMixedAdditionalSuffixNative.Capture(scope,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,
            (SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
    }
    static async Task Attempt(SqlServerMixedAdditionalSuffixNative.Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerMixedAdditionalSuffixNative.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                var consent=SqlServerMixedAdditionalSuffixNative.ExactConsent(r);
                if(rollback)
                {
                    bool refused=false;
                    try{_=await SqlServerMixedAdditionalSuffixNative.VerifyBefore(r,consent with{RowCount=consent.RowCount+1},(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);}
                    catch(PlanBlockedException e) when(e.Code=="mixed_suffix_consent"){refused=true;}
                    Need(refused,"wrong_count_not_refused");
                }
                witness=await SqlServerMixedAdditionalSuffixNative.VerifyBefore(r,consent,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                string sql=await SqlServerMixedAdditionalSuffixNative.BeginDispatch(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                Need(sql==r.Scope.Proposal.Sql,"exact_mixed_command_required");
                await w.CheckDdlTriggerSafety(token);await w.ExecuteApproved(sql,[],token);
            }
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerMixedAdditionalSuffixNative.VerifyAfter(r,witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(dst,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerMixedAdditionalSuffixNative.VerifyRolledBack(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerMixedAdditionalSuffixNative.VerifyCommitted(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        bool maxTrial=Environment.GetEnvironmentVariable("BLUEGATE_SQL_MIXED_MAX_SUFFIX_NATIVE_ONLY")=="1";
        bool ordinary=Environment.GetEnvironmentVariable("BLUEGATE_SQL_MIXED_ADDITIONAL_SUFFIX_NATIVE_ONLY")=="1";
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||maxTrial==ordinary)return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||i.Columns is null||
                (maxTrial?i.Table!=MaxTable||i.ExpectRejected||!i.Columns.SequenceEqual(MaxColumns)||i.ExpectedRows!=3||i.ExpectedRequiredCells!=6||
                    !M.NativeGatePassed||M.WebGatePassed||M.QualifiedReference is null:
                i.ExpectRejected?!Negatives.TryGetValue(i.Table,out var rejected)||!i.Columns.SequenceEqual(rejected):
                 !Positives.TryGetValue(i.Table,out var allowed)||!i.Columns.SequenceEqual(allowed)||!ExpectedEntries.TryGetValue(i.Table,out var entries)||
                 i.ExpectedRows!=3||i.ExpectedRequiredCells!=3*entries.Count(x=>x.Required)))return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);
            Pass("distinct actual native fixture identities and marker");
            var r=await Capture(src,dst,i,token);
            if(i.ExpectRejected)
            {
                Need(r is null,"unsupported_group_unexpectedly_qualified");
                Pass("partial/gapped selection or unproved MAX group refused without dispatch");
                var sourceAgain=await Observe(src,i.SourceMarker,token);var targetAgain=await Observe(dst,i.TargetMarker,token);
                Need(sourceAgain.Snapshot.Fingerprint==beforeSource.Snapshot.Fingerprint&&targetAgain.Snapshot.Fingerprint==beforeTarget.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sourceAgain.Drop,beforeSource.Drop)&&SqlServerDropExport.SameObservation(targetAgain.Drop,beforeTarget.Drop),"rejected_native_state_changed");
                Pass("independent source and destination native catalogs unchanged");return 0;
            }
            Need(r is not null&&r.Digest.Length==64&&r.Historical.Before.Count==i.ExpectedRows&&r.Historical.RequiredCells==i.ExpectedRequiredCells&&
                r.Scope.Proposal.Added.Select(x=>x.Key.Name).SequenceEqual(i.Columns)&&
                r.Scope.Proposal.Added.Zip(ExpectedEntries[i.Table]).All(x=>ExactEntry(x.First,x.Second,i.Table))&&!r.Scope.Proposal.CanApply&&(maxTrial?r.Physical is not null&&M.NativeGatePassed&&!M.WebGatePassed:!SqlServerMixedAdditionalSuffix.NativeGatePassed),
                "native_exact_mixed_suffix_review_required");
            var consent=SqlServerMixedAdditionalSuffixNative.ExactConsent(r!);
            Need(SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent)&&!SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent with{Digest="wrong"})&&
                !SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent with{RowCount=consent.RowCount+1})&&
                !SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent with{RequiredCells=consent.RequiredCells+1})&&
                !SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent with{HistoricalConfirmed=!consent.HistoricalConfirmed})&&
                !SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent with{PhysicalConfirmed=!consent.PhysicalConfirmed})&&
                !SqlServerMixedAdditionalSuffixNative.Accepts(r!,consent with{PhysicalEffectSha256="wrong"}),"exact_mixed_suffix_consent");
            Pass("one exact affected historical tuple/cell review and per-column default effect confirmation");
            Pass("exact source/target native identity, shape, high-water, named DEFAULT association and deterministic typed suffix review, gate closed");
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("actual typed ordered mixed DEFAULT ADD then complete independently verified rollback including old row multiset");
            var fresh=await Capture(src,dst,i,token);
            Need(fresh is not null&&fresh.Digest==r!.Digest,"fresh_review_changed_after_rollback");
            Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed ADD committed; independent exact native projection and exact old rows and each new historical literal/NULL checked");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(final.TargetFingerprint==fresh!.Scope.Proposal.ExpectedTarget.Fingerprint&&
                !final.Differences.Any(d=>fresh.Scope.Proposal.Added.Any(x=>x.Key.Id==d.Id)),"committed_recompare_differences");
            Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("mixed_suffix_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("mixed_suffix_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("mixed_suffix_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
