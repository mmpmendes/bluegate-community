using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using D=DbCompare.SqlServer.SqlServerAdditionalDirectNullability;

// Closed native-only qualification; exact synthetic names, loopback and
// independently checked marker required before any write.
internal static class AdditionalDirectNullabilityLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    sealed record Case(A.Kind Kind,bool Tighten,bool Reject=false);
    static readonly Dictionary<string,Case> Cases=BuildCases();
    static Dictionary<string,Case> BuildCases()
    {
        var result=new Dictionary<string,Case>(StringComparer.Ordinal);
        foreach(var (name,kind) in new[]{("real",A.Kind.Real),("float",A.Kind.Float53),("money",A.Kind.Money),("smallmoney",A.Kind.SmallMoney),("datetime",A.Kind.DateTime),("smalldatetime",A.Kind.SmallDateTime),("vmax",A.Kind.VarCharMax),("nvmax",A.Kind.NVarCharMax),("bmax",A.Kind.VarBinaryMax)})
            foreach(bool tight in new[]{true,false})result.Add("bg_adn_"+name+(tight?"_tight":"_relax"),new(kind,tight));
        result.Add("bg_adn_null",new(A.Kind.Money,true,true));return result;
    }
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
    static async Task<D.Review?> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);var column=new ObjectKey(ObjectKind.Column,"dbo","n",i.Table);
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        await using var a=await DataSession.Open(src,true,token);await Marker(a,i.SourceMarker,token);await a.CheckDdlTriggerSafety(token);
        await using var b=await DataSession.Open(dst,true,token);await Marker(b,i.TargetMarker,token);await b.CheckDdlTriggerSafety(token);
        var review=await D.Capture(report,request,column,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,(SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        Need(!D.NativeGatePassed&&(review is null||!review.CanApply),"closed_native_direct_review_required");return review;
    }
    static async Task Attempt(D.Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);D.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                var approval=new D.Approval(r.Digest,true,true,true,r.Physical is not null);
                async Task Refuse(D.Approval value)
                {
                    bool blocked=false;
                    try{_=await D.VerifyBefore(r,value,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);}catch(PlanBlockedException){blocked=true;}
                    Need(blocked,"wrong_or_replayed_consent_not_refused");
                }
                if(rollback){await Refuse(approval with{BackupConfirmed=false});await Refuse(approval with{PhysicalEffectConfirmed=!approval.PhysicalEffectConfirmed});}
                witness=await D.VerifyBefore(r,approval,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                if(rollback)await Refuse(approval);
            }
            await w.CheckDdlTriggerSafety(token);await w.ExecuteApproved(r.Proposal.Sql,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await D.VerifyAfter(r,witness!,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(dst,true,token);Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        await D.VerifyReadback(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,rollback,token);
        await using var sourceRead=await DataSession.Open(src,true,token);Need(await sourceRead.ActualIdentity(token)==sa,"source_identity_changed");await Marker(sourceRead,i.SourceMarker,token);await sourceRead.CheckDdlTriggerSafety(token);
        Need(D.Same(r.Source,await D.Read((SqlConnection)sourceRead.Connection,(SqlTransaction)sourceRead.Transaction,r.Proposal,r.SourceCatalog,r.Proposal.After,false,token)),"independent_source_unchanged");
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||Environment.GetEnvironmentVariable("BLUEGATE_SQL_ADDITIONAL_DIRECT_NATIVE_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||!Cases.TryGetValue(i.Table,out var expected)||expected.Reject!=i.ExpectRejected)return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);Pass("distinct actual fixture identities and marker");
            var r=await Capture(src,dst,i,token);
            if(expected.Reject)
            {
                Need(r is null,"incompatible_null_tightening_reviewed");Pass("incompatible existing NULL rejected before dispatch");
                var ss=await Observe(src,i.SourceMarker,token);var tt=await Observe(dst,i.TargetMarker,token);
                Need(ss.Snapshot.Fingerprint==beforeSource.Snapshot.Fingerprint&&tt.Snapshot.Fingerprint==beforeTarget.Snapshot.Fingerprint&&SqlServerDropExport.SameObservation(ss.Drop,beforeSource.Drop)&&SqlServerDropExport.SameObservation(tt.Drop,beforeTarget.Drop),"negative_state_changed");Pass("independent catalogue identities unchanged");return 0;
            }
            Need(r is not null&&r.Digest.Length==64&&r.Proposal.Before.Kind==expected.Kind&&r.Proposal.Tighten==expected.Tighten&&r.Target.SelectedNulls==0,"exact_native_direct_review_required");
            Pass("exact native additional scalar metadata and original complete historical tuples");
            await Attempt(r!,src,dst,writer,i,true,token);Pass("review consent and replay refused; actual direct ALTER rolled back with exact old native tuples and identity");
            var fresh=await Capture(src,dst,i,token);Need(fresh is not null&&fresh.Digest==r!.Digest,"fresh_review_changed_after_rollback");Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);Pass("actual direct ALTER committed; exact reviewed physical effect and all old tuple bytes/security preserved");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);Need(final.TargetFingerprint==fresh!.Proposal.ExpectedTarget.Fingerprint&&!final.Differences.Any(d=>d.Key==fresh.Proposal.Column),"committed_recompare_differences");Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("additional_direct_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("additional_direct_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("additional_direct_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
