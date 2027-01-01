using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using static DbCompare.SqlServer.SqlServerAdditionalDefaultNative;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using System.Text.Json.Nodes;

internal static class AdditionalDefaultNativeLab
{
    private sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    private sealed record Case(A.Kind Kind,string Literal,bool Required,bool Reject=false);
    private static readonly Dictionary<string,Case> Cases=new(StringComparer.Ordinal)
    {
        ["bg_ad_real_req"]=new(A.Kind.Real,"(-1.25)",true),
        ["bg_ad_real_null"]=new(A.Kind.Real,"(16.5)",false),
        ["bg_ad_float_req"]=new(A.Kind.Float53,"(9007199254740992)",true),
        ["bg_ad_float_null"]=new(A.Kind.Float53,"(-1024.125)",false),
        ["bg_ad_money_req"]=new(A.Kind.Money,"(-922337203685477.5808)",true),
        ["bg_ad_money_null"]=new(A.Kind.Money,"(0.0001)",false),
        ["bg_ad_smallmoney_req"]=new(A.Kind.SmallMoney,"(214748.3647)",true),
        ["bg_ad_smallmoney_null"]=new(A.Kind.SmallMoney,"(-214748.3648)",false),
        ["bg_ad_datetime_req"]=new(A.Kind.DateTime,"('1753-01-01T00:00:00.010')",true),
        ["bg_ad_datetime_null"]=new(A.Kind.DateTime,"('2024-02-29T23:59:59.990')",false),
        ["bg_ad_smalldatetime_req"]=new(A.Kind.SmallDateTime,"('2079-06-06T23:59:00')",true),
        ["bg_ad_smalldatetime_null"]=new(A.Kind.SmallDateTime,"('1900-01-01T00:00:00')",false),
        ["bg_ad_vmax_req"]=new(A.Kind.VarCharMax,"('ASCII '') ')",true),
        ["bg_ad_vmax_null"]=new(A.Kind.VarCharMax,"('')",false),
        ["bg_ad_nvmax_req"]=new(A.Kind.NVarCharMax,"(N'Å漢𝄞 ')",true),
        ["bg_ad_nvmax_null"]=new(A.Kind.NVarCharMax,"(N'尾')",false),
        ["bg_ad_bmax_req"]=new(A.Kind.VarBinaryMax,"(0x00AF)",true),
        ["bg_ad_bmax_null"]=new(A.Kind.VarBinaryMax,"(0x)",false),
        ["bg_ad_round_real"]=new(A.Kind.Real,"(0.1)",true,true),
        ["bg_ad_round_dt"]=new(A.Kind.DateTime,"('2024-01-01T00:00:00.003')",true,true),
        ["bg_ad_expr"]=new(A.Kind.Money,"(ABS(-7))",true,true)
    };
    private static void Need(bool ok,string code){if(!ok)throw new InvalidOperationException(code);}
    private static void Pass(string label)=>Console.WriteLine("PASS "+label);
    private static bool MarkerText(string x)=>Regex.IsMatch(x,"^[0-9a-f]{32,64}$",RegexOptions.CultureInvariant);
    private static Endpoint Local(string raw,string user)
    {
        var b=new SqlConnectionStringBuilder(raw);var p=b.DataSource.Split(',');
        Need(p.Length==2&&p[0]=="127.0.0.1"&&int.TryParse(p[1],out int port)&&port is >=1024 and <=65535&&
            b.InitialCatalog=="dbcmp"&&b.UserID==user&&!b.IntegratedSecurity&&string.IsNullOrEmpty(b.AttachDBFilename)&&!string.IsNullOrEmpty(b.Password),"disposable_endpoint_required");
        return new(Engine.SqlServer,b.ConnectionString,true);
    }
    private static async Task Marker(DataSession s,string expected,CancellationToken token)
    {
        await using var q=s.Connection.CreateCommand();q.Transaction=s.Transaction;q.CommandText="SELECT marker FROM dbo.bg_identity_lab_marker;";
        await using var r=await q.ExecuteReaderAsync(token);
        Need(await r.ReadAsync(token)&&!r.IsDBNull(0)&&r.GetString(0)==expected&&!await r.ReadAsync(token),"fixture_marker_mismatch");
    }
    private static async Task<Observation?> ReadSide(Endpoint e,string marker,Proposal p,bool present,CancellationToken token)
    {
        await using var s=await DataSession.Open(e,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await Read((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,p,present,false,token);
    }
    private static async Task<Review?> Capture(Endpoint src,Endpoint dst,Input i,Case expected,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var col=new ObjectKey(ObjectKind.Column,"dbo","n",i.Table);var def=new ObjectKey(ObjectKind.Constraint,"dbo","DF_"+i.Table,i.Table);
        var p=Describe(report.Source,report.Target,col,def,expected.Required);
        if(p is null)return null;
        var actual=p.ExpectedSelected.Single(x=>x.Key==p.Column);var raw=JsonNode.Parse(actual.Definition)!.AsObject();
        raw["defaultDefinition"]=expected.Literal;
        var literal=SqlServerAdditionalLiteralDefault.Parse(actual with{Definition=raw.ToJsonString()},expected.Literal);
        Need(!p.CanApply&&!NativeGatePassed&&!SqlServerAdditionalLiteralDefault.NativeGatePassed&&p.Literal.Shape.Kind==expected.Kind&&literal is not null&&
            p.Literal.ValueSha256==literal.ValueSha256&&p.Required==expected.Required,"closed_fixture_exact_literal");
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[col.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var a=await ReadSide(src,i.SourceMarker,p,true,token);var b=await ReadSide(dst,i.TargetMarker,p,false,token);
        return Bind(report,request,p,a,b);
    }
    private static async Task Attempt(Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        bool complete=false;Observation? inside=null;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);await w.LockTable(new("dbo",i.Table),token);
            Witness witness;
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                bool required=r.Proposal.Required;
                if(rollback)
                {
                    bool refused=false;
                    try{_=await VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                        required?null:"unrequested_effect",!required,token);}
                    catch(PlanBlockedException e) when(e.Code=="additional_default_native_consent_or_identity"){refused=true;}
                    Need(refused,"wrong_or_missing_effect_consent_not_refused");
                }
                witness=await VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                    r.EffectSha256,required,token);
            }
            await w.CheckDdlTriggerSafety(token);await w.ExecuteApproved(r.Proposal.Sql,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                inside=await VerifyAfter(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);complete=true;
        }
        finally{if(!complete&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        var target=await ReadSide(dst,i.TargetMarker,r.Proposal,!rollback,token);
        var source=await ReadSide(src,i.SourceMarker,r.Proposal,true,token);
        Need(Same(r.Source,source,r.Proposal.Table)&&(rollback?Same(r.Target,target,r.Proposal.Table):inside is not null&&After(r,target)&&Same(inside,target,r.Proposal.Table)),"independent_native_postcondition");
    }
    private static async Task<SqlServerAdapter.ObservedCatalog> Catalog(Endpoint endpoint,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(endpoint,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||Environment.GetEnvironmentVariable("BLUEGATE_SQL_ADDITIONAL_DEFAULT_NATIVE_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||
                !Cases.TryGetValue(i.Table,out var expected)||expected.Reject!=i.ExpectRejected)return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var sa=await Catalog(src,i.SourceMarker,token);var tb=await Catalog(dst,i.TargetMarker,token);
            Need(SqlServerDropExport.Distinct(sa.Drop.Identity,tb.Drop.Identity),"native_identity_distinct");
            Pass("actual native labelled identities and distinct markers");
            var r=await Capture(src,dst,i,expected,token);
            if(expected.Reject)
            {
                Need(r is null,"negative_candidate_unexpectedly_recognised");
                Pass("invalid literal expression or namespace collision rejected before dispatch");
                var sf=await Catalog(src,i.SourceMarker,token);var tf=await Catalog(dst,i.TargetMarker,token);
                Need(sa.Snapshot.Fingerprint==sf.Snapshot.Fingerprint&&tb.Snapshot.Fingerprint==tf.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sa.Drop,sf.Drop)&&SqlServerDropExport.SameObservation(tb.Drop,tf.Drop),"negative_state_changed");
                Pass("independent native source and target catalogues unchanged");return 0;
            }
            Need(r is not null&&(r.EffectSha256 is not null)==expected.Required,"exact_native_typed_review_required");
            Pass("closed exact native typed DEFAULT with codepage and historical effect");
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("wrong or missing effect consent refused; actual native rollback and independent exact state");
            var fresh=await Capture(src,dst,i,expected,token);
            Need(fresh is not null&&fresh.ReviewSha256==r!.ReviewSha256,"fresh_review_changed_after_rollback");
            Pass("fresh independent exact native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed native commit, exact old tuple/effect and independent readback, ACL and counters");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            var p=fresh!.Proposal;var e=p;
            Need(final.TargetFingerprint==p.ExpectedTarget.Fingerprint&&!final.Differences.Any(d=>d.Id==e.Column.Id||d.Id==e.Constraint.Id||d.Id==e.Table.Id),
                "fresh_committed_comparison_projection");
            Pass("fresh actual comparison exact selected catalogue projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("additional_default_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("additional_default_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("additional_default_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
