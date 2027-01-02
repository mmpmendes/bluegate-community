using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using static DbCompare.SqlServer.SqlServerTypedDefaultNative;

internal static class TypedDefaultNativeLab
{
    private sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    private sealed record Case(NativeScalarSpec Type,string Literal,bool Required,bool Reject=false);
    private static NativeScalarSpec T(NativeScalarKind k,int? length=null,int? precision=null,int? scale=null,NativeScalarCollation? coll=null)=>new(Engine.SqlServer,k,Length:length,Precision:precision,Scale:scale,Collation:coll);
    private static readonly NativeScalarCollation Collation=new("","Latin1_General_100_CI_AS_SC");
    private static readonly NativeScalarCollation Utf8Collation=new("","Latin1_General_100_CI_AS_SC_UTF8");
    private static readonly Dictionary<string,Case> Cases=new(StringComparer.Ordinal)
    {
        ["bg_td_bit_req"]=new(T(NativeScalarKind.Bit),"(1)",true),
        ["bg_td_guid_req"]=new(T(NativeScalarKind.UniqueIdentifier),"('ffffffff-ffff-ffff-ffff-ffffffffffff')",true),
        ["bg_td_nv_req"]=new(T(NativeScalarKind.NVarChar,8,coll:Collation),"(N'Å漢𝄞 ')",true),
        ["bg_td_bin_req"]=new(T(NativeScalarKind.VarBinary,8),"(0x00AF)",true),
        ["bg_td_dec_req"]=new(T(NativeScalarKind.Decimal,precision:38,scale:4),"(-9999999999999999999999999999999999.9999)",true),
        ["bg_td_date_req"]=new(T(NativeScalarKind.Date),"('20240229')",true),
        ["bg_td_time_req"]=new(T(NativeScalarKind.Time,scale:7),"('23:59:59.9999999')",true),
        ["bg_td_dt_req"]=new(T(NativeScalarKind.DateTime2,scale:3),"('2024-02-29T12:30:41.123')",true),
        ["bg_td_dto_req"]=new(T(NativeScalarKind.DateTimeOffset,scale:6),"('2024-02-29T12:30:41.123456+05:30')",true),
        ["bg_td_nv_null"]=new(T(NativeScalarKind.NVarChar,8,coll:Collation),"(N'Å漢𝄞 ')",false),
        ["bg_td_bin_null"]=new(T(NativeScalarKind.VarBinary,8),"(0x00AF)",false),
        ["bg_td_dec_null"]=new(T(NativeScalarKind.Decimal,precision:18,scale:4),"(-0.0001)",false),
        ["bg_td_guid_null"]=new(T(NativeScalarKind.UniqueIdentifier),"('00000000-0000-0000-0000-000000000000')",false),
        ["bg_td_bit_null"]=new(T(NativeScalarKind.Bit),"(0)",false),
        ["bg_td_date_null"]=new(T(NativeScalarKind.Date),"('20240229')",false),
        ["bg_td_tiny_req"]=new(T(NativeScalarKind.TinyInt),"(255)",true),
        ["bg_td_tiny_null"]=new(T(NativeScalarKind.TinyInt),"(0)",false),
        ["bg_td_small_req"]=new(T(NativeScalarKind.SmallInt),"(-32768)",true),
        ["bg_td_small_null"]=new(T(NativeScalarKind.SmallInt),"(32767)",false),
        ["bg_td_char_req"]=new(T(NativeScalarKind.Char,4,coll:Collation),"('A''B ')",true),
        ["bg_td_char_null"]=new(T(NativeScalarKind.Char,4,coll:Collation),"('X   ')",false),
        ["bg_td_vc_req"]=new(T(NativeScalarKind.VarChar,8,coll:Collation),"('ASCII ')",true,true),
        ["bg_td_vc_req_exact"]=new(T(NativeScalarKind.VarChar,8,coll:Collation),"('A SCI')",true),
        ["bg_td_vc_null"]=new(T(NativeScalarKind.VarChar,8,coll:Collation),"('A''B ')",false),
        ["bg_td_nchar_req"]=new(T(NativeScalarKind.NChar,6,coll:Collation),"(N'Å漢𝄞  ')",true),
        ["bg_td_nchar_null"]=new(T(NativeScalarKind.NChar,6,coll:Collation),"(N'other ')",false),
        ["bg_td_binary_req"]=new(T(NativeScalarKind.Binary,4),"(0x00AF00FF)",true),
        ["bg_td_binary_null"]=new(T(NativeScalarKind.Binary,4),"(0xFF000011)",false),
        ["bg_td_numeric_req"]=new(T(NativeScalarKind.Numeric,precision:12,scale:3),"(-123.450)",true),
        ["bg_td_numeric_null"]=new(T(NativeScalarKind.Numeric,precision:12,scale:3),"(0.001)",false),
        ["bg_td_time_null"]=new(T(NativeScalarKind.Time,scale:0),"('23:59:59')",false),
        ["bg_td_dt_null"]=new(T(NativeScalarKind.DateTime2,scale:7),"('2024-02-29T12:30:41.1234567')",false),
        ["bg_td_dto_null"]=new(T(NativeScalarKind.DateTimeOffset,scale:7),"('2024-02-29T12:30:41.1234567-04:00')",false),
        ["bg_td_utf8_req"]=new(T(NativeScalarKind.VarChar,8,coll:Utf8Collation),"('ASCII ')",true,true),
        ["bg_td_utf8_req_exact"]=new(T(NativeScalarKind.VarChar,8,coll:Utf8Collation),"('A SCI')",true),
        ["bg_td_utf8_vc_null"]=new(T(NativeScalarKind.VarChar,8,coll:Utf8Collation),"('ASCII ')",false),
        ["bg_td_utf8_null"]=new(T(NativeScalarKind.Char,4,coll:Utf8Collation),"('A''B ')",false),
        ["bg_td_literal_null"]=new(T(NativeScalarKind.NVarChar,8,coll:Collation),"(NULL)",false),
        ["bg_td_round_num"]=new(T(NativeScalarKind.Decimal,precision:6,scale:2),"(1.234)",true,true),
        ["bg_td_pad_char"]=new(T(NativeScalarKind.Char,4,coll:Collation),"('A')",true,true),
        ["bg_td_nonascii"]=new(T(NativeScalarKind.VarChar,8,coll:Collation),"('é')",true,true),
        ["bg_td_collision"]=new(T(NativeScalarKind.Bit),"(1)",true,true),
        ["bg_td_expr"]=new(T(NativeScalarKind.Bit),"(ABS(-1))",true,true)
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
        var literal=SqlServerTypedLiteralDefault.Parse(expected.Type,!expected.Required,expected.Literal);
        Need(!p.CanApply&&!NativeGatePassed&&OperationAllowed(p)&&!WebQualified(p)&&p.Effect.Column.Type==expected.Type&&literal is not null&&
            p.Effect.Literal.ValueSha256==literal.ValueSha256&&p.Effect.RequiresHistoricalConfirmation==expected.Required,"closed_fixture_exact_literal");
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[col.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var a=await ReadSide(src,i.SourceMarker,p,true,token);var b=await ReadSide(dst,i.TargetMarker,p,false,token);
        return Bind(report,request,p,a,b);
    }
    private static async Task Attempt(Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        bool complete=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);await w.LockTable(new("dbo",i.Table),token);
            Witness witness;
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                bool required=r.Proposal.Effect.RequiresHistoricalConfirmation;
                if(rollback)
                {
                    bool refused=false;
                    try{_=await VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                        required?null:"unrequested_effect",!required,token);}
                    catch(PlanBlockedException e) when(e.Code=="typed_default_native_consent_or_identity"){refused=true;}
                    Need(refused,"wrong_or_missing_effect_consent_not_refused");
                }
                witness=await VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                    r.Historical.ConfirmationSha256,required,token);
            }
            foreach(var command in r.Proposal.Effect.Commands){await w.CheckDdlTriggerSafety(token);await w.ExecuteApproved(command,[],token);}
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await VerifyAfter(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);complete=true;
        }
        finally{if(!complete&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        var target=await ReadSide(dst,i.TargetMarker,r.Proposal,!rollback,token);
        var source=await ReadSide(src,i.SourceMarker,r.Proposal,true,token);
        Need(Same(r.Source,source,r.Proposal.Effect.Table)&&(rollback?Same(r.Target,target,r.Proposal.Effect.Table):After(r,target)),"independent_native_postcondition");
    }
    private static async Task<SqlServerAdapter.ObservedCatalog> Catalog(Endpoint endpoint,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(endpoint,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||Environment.GetEnvironmentVariable("BLUEGATE_SQL_TYPED_DEFAULT_NATIVE_ONLY")!="1")return 2;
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
                Pass("unsupported historical literal, expression or namespace collision rejected before dispatch");
                var sf=await Catalog(src,i.SourceMarker,token);var tf=await Catalog(dst,i.TargetMarker,token);
                Need(sa.Snapshot.Fingerprint==sf.Snapshot.Fingerprint&&tb.Snapshot.Fingerprint==tf.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sa.Drop,sf.Drop)&&SqlServerDropExport.SameObservation(tb.Drop,tf.Drop),"negative_state_changed");
                Pass("independent native source and target catalogues unchanged");return 0;
            }
            Need(r is not null&&(r.Historical.ConfirmationSha256 is not null)==expected.Required,"exact_native_typed_review_required");
            Pass("closed exact native typed DEFAULT with codepage and historical effect");
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("wrong or missing effect consent refused; actual native rollback and independent exact state");
            var fresh=await Capture(src,dst,i,expected,token);
            Need(fresh is not null&&fresh.ReviewSha256==r!.ReviewSha256,"fresh_review_changed_after_rollback");
            Pass("fresh independent exact native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed native commit, exact old tuple/effect and independent readback, ACL and counters");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            var p=fresh!.Proposal;var e=p.Effect;
            Need(final.TargetFingerprint==p.ExpectedTarget.Fingerprint&&!final.Differences.Any(d=>d.Id==e.Column.Key.Id||d.Id==e.Constraint.Id||d.Id==e.Table.Id),
                "fresh_committed_comparison_projection");
            Pass("fresh actual comparison exact selected catalogue projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("typed_default_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("typed_default_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("typed_default_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
