using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using N=DbCompare.SqlServer.SqlServerTypedDefaultNative;
using W=DbCompare.SqlServer.SqlServerNullableWithValuesClosed;


internal static class NullableWithValuesNativeLab
{
    private sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    private sealed record Case(NativeScalarSpec Type,string Literal,bool Reject=false,bool Late=false);
    private static NativeScalarSpec T(NativeScalarKind k,int? length=null,int? precision=null,int? scale=null,NativeScalarCollation? coll=null)=>new(Engine.SqlServer,k,Length:length,Precision:precision,Scale:scale,Collation:coll);
    private static readonly NativeScalarCollation Collation=new("","Latin1_General_100_CI_AS_SC");
    private static readonly Dictionary<string,Case> Cases=new(StringComparer.Ordinal)
    {
        ["bg_wv_int"]=new(T(NativeScalarKind.Int),"(-7)"),
        ["bg_wv_bigint"]=new(T(NativeScalarKind.BigInt),"(-9223372036854775808.)"),
        ["bg_wv_bit"]=new(T(NativeScalarKind.Bit),"(0)"),
        ["bg_wv_nvarchar"]=new(T(NativeScalarKind.NVarChar,8,coll:Collation),"(N'Å漢𝄞 ')"),
        ["bg_wv_bin"]=new(T(NativeScalarKind.VarBinary,8),"(0x00AF)"),
        ["bg_wv_decimal"]=new(T(NativeScalarKind.Decimal,precision:18,scale:4),"(-0.0001)"),
        ["bg_wv_date"]=new(T(NativeScalarKind.Date),"('20240229')"),
        ["bg_wv_null"]=new(T(NativeScalarKind.Int),"(NULL)",true),
        ["bg_wv_expr"]=new(T(NativeScalarKind.Int),"(ABS(-1))",true),
        ["bg_wv_empty"]=new(T(NativeScalarKind.Int),"(-7)",true),
        ["bg_wv_late"]=new(T(NativeScalarKind.Int),"(-7)",false,true)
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
    private static async Task<W.Side?> ReadSide(Endpoint e,string marker,N.Proposal p,bool present,CancellationToken token)
    {
        await using var s=await DataSession.Open(e,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await W.Read((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,p,present,false,token);
    }
    private static async Task<W.Review?> Capture(Endpoint src,Endpoint dst,Input i,Case expected,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var col=new ObjectKey(ObjectKind.Column,"dbo","n",i.Table);var def=new ObjectKey(ObjectKind.Constraint,"dbo","DF_"+i.Table,i.Table);
        var p=N.DescribeWithValues(report.Source,report.Target,col,def);
        if(p is null)return null;
        var literal=SqlServerTypedLiteralDefault.Parse(expected.Type,true,expected.Literal);
        Need(!p.CanApply&&!W.NativeGatePassed&&W.Scope(p)&&!N.OperationAllowed(p)&&!N.WebQualified(p)&&p.Effect.Column.Type==expected.Type&&literal is not null&&
            p.Effect.Literal.ValueSha256==literal.ValueSha256&&p.Effect.RequiresHistoricalConfirmation&&p.Effect.Column.Nullable,"closed_fixture_exact_literal");
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[col.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var a=await ReadSide(src,i.SourceMarker,p,true,token);var b=await ReadSide(dst,i.TargetMarker,p,false,token);
        return W.Bind(report,request,p,a,b);
    }
    private static async Task Attempt(W.Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        bool complete=false;W.Witness? witness=null;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);await w.LockTable(new("dbo",i.Table),token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                if(rollback)
                {
                    bool refused=false;
                    try{_=await W.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,null,true,token);}
                    catch(PlanBlockedException e) when(e.Code=="nullable_with_values_consent"){refused=true;}
                    Need(refused,"missing_effect_consent_not_refused");
                    refused=false;
                    try{_=await W.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,r.HistoricalFillConfirmationSha256,false,token);}
                    catch(PlanBlockedException e) when(e.Code=="nullable_with_values_consent"){refused=true;}
                    Need(refused,"unconfirmed_effect_not_refused");
                }
                witness=await W.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                    r.HistoricalFillConfirmationSha256,true,token);
                var sql=await W.BeginDispatch(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                Need(sql==r.Native.Proposal.Effect.Commands.Single()&&sql.EndsWith(" WITH VALUES;",StringComparison.Ordinal),"explicit_with_values_command_required");
                await w.CheckDdlTriggerSafety(token);await w.ExecuteApproved(sql,[],token);
            }
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await W.VerifyAfter(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);complete=true;
        }
        finally{if(!complete&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using(var reader=await DataSession.Open(dst,true,token))
        {
            Need(await reader.ActualIdentity(token)==tb,"target_identity_changed");await Marker(reader,i.TargetMarker,token);await reader.CheckDdlTriggerSafety(token);
            if(rollback)await W.VerifiedRollback(r,witness!,(SqlConnection)reader.Connection,(SqlTransaction)reader.Transaction,token);
            else await W.VerifiedCommit(r,witness!,(SqlConnection)reader.Connection,(SqlTransaction)reader.Transaction,token);
        }
        var actualSource=await ReadSide(src,i.SourceMarker,r.Native.Proposal,true,token);
        Need(actualSource is not null&&actualSource.Physical==r.Source.Physical&&N.Same(r.Source.Native,actualSource.Native,r.Native.Proposal.Effect.Table),"independent_source_state_changed");
    }
    private static async Task<SqlServerAdapter.ObservedCatalog> Catalog(Endpoint endpoint,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(endpoint,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||Environment.GetEnvironmentVariable("BLUEGATE_SQL_NULLABLE_WITH_VALUES_NATIVE_ONLY")!="1")return 2;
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
                Pass("NULL literal, expression, or empty-target explicit fill rejected before dispatch");
                var sf=await Catalog(src,i.SourceMarker,token);var tf=await Catalog(dst,i.TargetMarker,token);
                Need(sa.Snapshot.Fingerprint==sf.Snapshot.Fingerprint&&tb.Snapshot.Fingerprint==tf.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sa.Drop,sf.Drop)&&SqlServerDropExport.SameObservation(tb.Drop,tf.Drop),"negative_state_changed");
                Pass("independent native source and target catalogues unchanged");return 0;
            }
            Need(r is not null&&r.HistoricalRows==3&&r.HistoricalFillConfirmationSha256.Length==64,"exact_native_typed_review_required");
            Pass("closed exact typed nullable WITH VALUES, full historical count/effect and physical allocation");
            if(expected.Late)
            {
                await using(var w=await DataSession.Open(writer,true,token,write:true))
                {
                    await w.PrepareWrite(token);await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
                    await w.ExecuteApproved("INSERT dbo.bg_wv_late(seed) VALUES (17);",[],token);await w.Commit(token);
                }
                bool refused=false;
                try{await Attempt(r!,src,dst,writer,i,true,token);}
                catch(PlanBlockedException stale) when(stale.Code=="typed_default_native_stale"){refused=true;}
                Need(refused,"late_history_not_refused");
                var current=await ReadSide(dst,i.TargetMarker,r!.Native.Proposal,false,token);
                Need(current is not null&&current.Native.RowsWitness.RowCount==4&&current.Physical==r.Target.Physical&&
                    current.Native.Bound.Catalog.Fingerprint==tb.Snapshot.Fingerprint,"late_history_catalog_or_layout_changed");
                Pass("late legitimate row invalidates exact historical consent before ALTER, target retained");return 0;
            }
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("wrong or missing effect consent refused; actual native rollback and independent exact state");
            var fresh=await Capture(src,dst,i,expected,token);
            Need(fresh is not null&&fresh.HistoricalFillConfirmationSha256==r!.HistoricalFillConfirmationSha256,"fresh_review_changed_after_rollback");
            Pass("fresh independent exact native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed native commit, exact old tuple/effect and independent readback, ACL and counters");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            var p=fresh!.Native.Proposal;var e=p.Effect;
            Need(final.TargetFingerprint==p.ExpectedTarget.Fingerprint&&!final.Differences.Any(d=>d.Id==e.Column.Key.Id||d.Id==e.Constraint.Id||d.Id==e.Table.Id),
                "fresh_committed_comparison_projection");
            Pass("fresh actual comparison exact selected catalogue projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("nullable_with_values_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("nullable_with_values_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("nullable_with_values_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
