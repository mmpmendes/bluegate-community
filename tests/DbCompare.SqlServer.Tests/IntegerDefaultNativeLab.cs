using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using Operation=DbCompare.SqlServer.SqlServerIntegerDefaultContract.Operation;
using static DbCompare.SqlServer.SqlServerIntegerDefaultNative;

internal static class IntegerDefaultNativeLab
{
    private sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    private sealed record Case(Operation Operation,OrdinaryIntegerType Type,long Value,bool Replace=false,bool Reject=false,long? Old=null);
    private static readonly Dictionary<string,Case> Cases=new(StringComparer.Ordinal)
    {
        ["bg_df_req_int_zero"]=new(Operation.AppendRequired,OrdinaryIntegerType.Int,0),
        ["bg_df_req_int_min"]=new(Operation.AppendRequired,OrdinaryIntegerType.Int,int.MinValue),
        ["bg_df_req_big_min"]=new(Operation.AppendRequired,OrdinaryIntegerType.BigInt,long.MinValue),
        ["bg_df_req_big_max"]=new(Operation.AppendRequired,OrdinaryIntegerType.BigInt,long.MaxValue),
        ["bg_df_null_int_neg"]=new(Operation.AppendNullable,OrdinaryIntegerType.Int,-7),
        ["bg_df_null_big_zero"]=new(Operation.AppendNullable,OrdinaryIntegerType.BigInt,0),
        ["bg_df_existing_int_neg"]=new(Operation.ExistingColumn,OrdinaryIntegerType.Int,-7),
        ["bg_df_existing_big_min"]=new(Operation.ExistingColumn,OrdinaryIntegerType.BigInt,long.MinValue),
        ["bg_df_replace_int_zero"]=new(Operation.ExistingColumn,OrdinaryIntegerType.Int,0,true,Old:7),
        ["bg_df_replace_big_neg"]=new(Operation.ExistingColumn,OrdinaryIntegerType.BigInt,-2147483649,true,Old:7),
        ["bg_df_req_collision"]=new(Operation.AppendRequired,OrdinaryIntegerType.Int,0,Reject:true),
        ["bg_df_req_expr"]=new(Operation.AppendRequired,OrdinaryIntegerType.Int,3,Reject:true)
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
    private static async Task<Observation?> ReadSide(Endpoint endpoint,string marker,Candidate c,bool present,CancellationToken token)
    {
        await using var s=await DataSession.Open(endpoint,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await Read((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,c,present,false,token);
    }
    private static async Task<Review?> Capture(Endpoint src,Endpoint dst,Input i,Case expected,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var col=new ObjectKey(ObjectKind.Column,"dbo","n",i.Table);var def=new ObjectKey(ObjectKind.Constraint,"dbo","DF_"+i.Table,i.Table);
        var c=Describe(report.Source,report.Target,col,def,expected.Operation,expected.Replace);
        if(c is null)return null;
        Need(!c.CanApply&&!NativeGatePassed&&c.Proposal.Literal.Type==expected.Type&&c.Proposal.Literal.Value==expected.Value&&
            c.Replacement==expected.Replace&&c.OldLiteral?.Value==expected.Old,"closed_fixture_exact_scope");
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[c.Append?col.Id:def.Id],
            SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var a=await ReadSide(src,i.SourceMarker,c,true,token);var b=await ReadSide(dst,i.TargetMarker,c,false,token);
        return Bind(report,request,c,a,b);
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
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await w.LockTable(new("dbo",i.Table),token);
            Witness witness;
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                if(rollback)
                {
                    bool refused=false;
                    try{_=await VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                        r.Candidate.ExistingRowsEffect?null:"unrequested_effect",!r.Candidate.ExistingRowsEffect,token);}
                    catch(PlanBlockedException e) when(e.Code=="integer_default_consent_or_identity"){refused=true;}
                    Need(refused,"wrong_or_missing_effect_consent_not_refused");
                }
                witness=await VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,
                    r.EffectSha256,r.Candidate.ExistingRowsEffect,token);
            }
            foreach(var command in r.Candidate.Commands)
            {
                await w.CheckDdlTriggerSafety(token);
                await w.ExecuteApproved(command,[],token);
            }
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await VerifyAfter(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);complete=true;
        }
        finally{if(!complete&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        var target=await ReadSide(dst,i.TargetMarker,r.Candidate,!rollback,token);
        var source=await ReadSide(src,i.SourceMarker,r.Candidate,true,token);
        Need(SameBefore(r.Source,source,r.Candidate.Proposal.Table)&&
            (rollback?SameBefore(r.Target,target,r.Candidate.Proposal.Table):After(r,target)),"independent_native_postcondition");
    }
    private static async Task<SqlServerAdapter.ObservedCatalog> Catalog(Endpoint endpoint,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(endpoint,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_INTEGER_DEFAULT_NATIVE_ONLY")!="1")return 2;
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
            Pass("actual native labelled fixture identities, distinct markers");
            var r=await Capture(src,dst,i,expected,token);
            if(expected.Reject)
            {
                Need(r is null,"negative_candidate_unexpectedly_recognised");
                Pass("invalid named DEFAULT expression or namespace collision rejected without dispatch");
                var sf=await Catalog(src,i.SourceMarker,token);var tf=await Catalog(dst,i.TargetMarker,token);
                Need(sa.Snapshot.Fingerprint==sf.Snapshot.Fingerprint&&tb.Snapshot.Fingerprint==tf.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sa.Drop,sf.Drop)&&SqlServerDropExport.SameObservation(tb.Drop,tf.Drop),"negative_state_changed");
                Pass("independent native source and target catalogue unchanged");return 0;
            }
            Need(r is not null&&(r.EffectSha256 is not null)==(expected.Operation==Operation.AppendRequired),"exact_native_review_required");
            Pass("closed exact native typed DEFAULT review and historical effect");
            await Attempt(r!,src,dst,writer,i,true,token);
            Pass("incorrect or missing effect consent refused; actual typed commands rollback and exact independent native state");
            var fresh=await Capture(src,dst,i,expected,token);
            Need(fresh is not null&&fresh.ReviewSha256==r!.ReviewSha256,"fresh_review_changed_after_rollback");
            Pass("fresh independent typed review after rollback");
            await Attempt(fresh!,src,dst,writer,i,false,token);
            Pass("actual typed commands commit with independently verified old rows/default association, ACL and counters");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            var p=fresh!.Candidate.Proposal;
            Need(final.TargetFingerprint==p.ExpectedTarget.Fingerprint&&!final.Differences.Any(d=>d.Id==p.Column.Id||d.Id==p.Constraint.Id||d.Id==p.Table.Id),
                "fresh_committed_comparison_projection");
            Pass("fresh actual comparison exact selected catalogue projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("integer_default_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("integer_default_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("integer_default_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
