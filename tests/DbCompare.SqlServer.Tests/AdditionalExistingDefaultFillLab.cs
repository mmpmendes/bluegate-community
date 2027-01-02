using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using System.Text.Json.Nodes;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class AdditionalExistingDefaultFillLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,int ExpectedNulls=0,bool ExpectRejected=false);
    sealed record Case(A.Kind Kind,string Literal,bool Reject=false);
    static readonly Dictionary<string,Case> Tables=new(StringComparer.Ordinal)
    {
        ["bg_af_real"]=new(A.Kind.Real,"(-1.25)"),
        ["bg_af_float"]=new(A.Kind.Float53,"(9007199254740992)"),
        ["bg_af_money"]=new(A.Kind.Money,"(-922337203685477.5808)"),
        ["bg_af_smallmoney"]=new(A.Kind.SmallMoney,"(214748.3647)"),
        ["bg_af_datetime"]=new(A.Kind.DateTime,"('1753-01-01T00:00:00.010')"),
        ["bg_af_smalldatetime"]=new(A.Kind.SmallDateTime,"('2079-06-06T23:59:00')"),
        ["bg_af_vmax"]=new(A.Kind.VarCharMax,"('ASCII '') ')"),
        ["bg_af_nvmax"]=new(A.Kind.NVarCharMax,"(N'Å漢𝄞 ')"),
        ["bg_af_bmax"]=new(A.Kind.VarBinaryMax,"(0x00AF)"),
        ["bg_af_round_real"]=new(A.Kind.Real,"(0.1)",true),
        ["bg_af_round_dt"]=new(A.Kind.DateTime,"('2024-01-01T00:00:00.003')",true),
        ["bg_af_expr"]=new(A.Kind.Money,"(ABS(-7))",true),
        ["bg_af_no_null"]=new(A.Kind.Money,"(7)",true)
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
    static async Task<SqlServerAdditionalExistingDefaultFill.Review?> Capture(Endpoint src,Endpoint dst,Endpoint owner,Input i,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var column=new ObjectKey(ObjectKind.Column,"dbo","n",i.Table);
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        await using var a=await DataSession.Open(src,true,token);await Marker(a,i.SourceMarker,token);await a.CheckDdlTriggerSafety(token);
        await using var b=await DataSession.Open(owner,true,token);await Marker(b,i.TargetMarker,token);await b.CheckDdlTriggerSafety(token);
        var review=await SqlServerAdditionalExistingDefaultFill.Capture(report,request,column,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,
            (SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        Need(!SqlServerAdditionalExistingDefaultFill.NativeGatePassed&&(review is null||!review.CanApply),"closed_native_fill_review_required");
        return review;
    }
    static async Task Attempt(SqlServerAdditionalExistingDefaultFill.Review r,Endpoint src,Endpoint dst,Endpoint owner,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerAdditionalExistingDefaultFill.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                var approved=new SqlServerAdditionalExistingDefaultFill.Approval(r.Digest,r.Effect.NullCount,true,true,true,true,r.Effect.Physical is not null);
                async Task Refuse(SqlServerAdditionalExistingDefaultFill.Approval value)
                {
                    bool blocked=false;
                    try{_=await SqlServerAdditionalExistingDefaultFill.VerifyBefore(r,value,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);}
                    catch(PlanBlockedException e) when(e.Code=="additional_fill_consent"){blocked=true;}
                    Need(blocked,"wrong_or_replayed_consent_not_refused");
                }
                if(rollback){await Refuse(approved with{HistoricalEffectConfirmed=false});await Refuse(approved with{PhysicalEffectConfirmed=!approved.PhysicalEffectConfirmed});}
                witness=await SqlServerAdditionalExistingDefaultFill.VerifyBefore(r,approved,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                if(rollback)await Refuse(approved);
            }
            await w.CheckDdlTriggerSafety(token);
            var affected=await w.ExecuteApproved(r.Proposal.Update,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerAdditionalExistingDefaultFill.VerifyUpdated(r,witness!,affected,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            await w.ExecuteApproved(r.Proposal.Tighten,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerAdditionalExistingDefaultFill.VerifyAfter(r,witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(owner,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerAdditionalExistingDefaultFill.VerifyRolledBack(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerAdditionalExistingDefaultFill.VerifyCommitted(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        await using var sourceRead=await DataSession.Open(src,true,token);await Marker(sourceRead,i.SourceMarker,token);await sourceRead.CheckDdlTriggerSafety(token);
        Need(SqlServerAdditionalExistingDefaultFill.Same(r.Source,await SqlServerAdditionalExistingDefaultFill.Read((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,r.Proposal.After,false,token)),"independent_source_unchanged");
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_ADDITIONAL_FILL_NATIVE_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||
                !Tables.TryGetValue(i.Table,out var expected)||expected.Reject!=i.ExpectRejected||i.ExpectedNulls<0||i.ExpectedNulls>10000||!expected.Reject&&i.ExpectedNulls==0)return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var owner=dst;
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            var o=new SqlConnectionStringBuilder(owner.GetConnectionString());
            Need(o.DataSource==b.DataSource,"fixture_owner_endpoint");
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);
            Pass("distinct actual native fixture identities and marker");
            var r=await Capture(src,dst,owner,i,token);
            if(expected.Reject)
            {
                Need(r is null,"negative_fill_unexpectedly_recognised");
                Pass("invalid or unneeded historical fill rejected before dispatch");
                var sourceNow=await Observe(src,i.SourceMarker,token);var targetNow=await Observe(dst,i.TargetMarker,token);
                Need(beforeSource.Snapshot.Fingerprint==sourceNow.Snapshot.Fingerprint&&beforeTarget.Snapshot.Fingerprint==targetNow.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(beforeSource.Drop,sourceNow.Drop)&&SqlServerDropExport.SameObservation(beforeTarget.Drop,targetNow.Drop),"negative_state_changed");
                Pass("independent source and target catalogues unchanged");return 0;
            }
            Need(r is not null&&r.Digest.Length==64&&r.Effect.NullCount==i.ExpectedNulls&&r.Proposal.Before.Literal.Shape.Kind==expected.Kind,"native_exact_fill_review_required");
            var cobj=r!.Proposal.Before.ColumnDefinition;var raw=JsonNode.Parse(cobj.Definition)!.AsObject();raw["defaultDefinition"]=expected.Literal;
            var literal=SqlServerAdditionalLiteralDefault.Parse(cobj with{Definition=raw.ToJsonString()},expected.Literal);
            Need(literal is not null&&literal.ValueSha256==r.Proposal.Before.Literal.ValueSha256,"native_exact_fill_literal");
            Pass("exact source/target physical, existing literal association, ACL and full reviewed rows");
            Need(!SqlServerAdditionalExistingDefaultFill.Accepts(r!,new(r!.Digest,r.Effect.NullCount,true,false,true,true))&&
                !SqlServerAdditionalExistingDefaultFill.Accepts(r,new(r.Digest,r.Effect.NullCount+1,true,true,true,true))&&
                !SqlServerAdditionalExistingDefaultFill.Accepts(r,new("wrong",r.Effect.NullCount,true,true,true,true))&&
                SqlServerAdditionalExistingDefaultFill.Accepts(r,new(r.Digest,r.Effect.NullCount,true,true,true,true,r.Effect.Physical is not null))&&
                !SqlServerAdditionalExistingDefaultFill.Accepts(r,new(r.Digest,r.Effect.NullCount,true,true,true,true,r.Effect.Physical is null)),"native_fill_consent_exact");
            Pass("exact review digest, affected NULL count and independent historical effect confirmation required");
            await Attempt(r!,src,dst,owner,writer,i,true,token);
            Pass("actual typed existing DEFAULT fill + NOT NULL then complete independently verified rollback including old row multiset");
            var fresh=await Capture(src,dst,owner,i,token);
            Need(SqlServerAdditionalExistingDefaultFill.FreshAfterRollback(r!,fresh),"fresh_review_changed_after_rollback");
            Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,owner,writer,i,false,token);
            Pass("actual typed existing DEFAULT fill + NOT NULL committed; independent native projection and full expected filled tuple multiset preserved");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(final.TargetFingerprint==fresh!.Proposal.ExpectedTarget.Fingerprint&&
                !final.Differences.Any(d=>d.Key==fresh.Proposal.Before.Column),"committed_recompare_differences");
            Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("additional_fill_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("additional_fill_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("additional_fill_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
