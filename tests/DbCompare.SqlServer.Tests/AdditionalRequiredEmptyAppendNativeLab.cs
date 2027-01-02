using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class AdditionalRequiredEmptyAppendNativeLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string[] Columns,string SourceMarker,string TargetMarker,bool ExpectRejected=false);
    static readonly Dictionary<string,string[]> Cases=new(StringComparer.Ordinal)
    {
        ["bg_extra_req_one"]=["tail_real"],
        ["bg_extra_req_finite"]=["tail_real","tail_float","tail_money","tail_smallmoney","tail_datetime","tail_smalldatetime"],
        ["bg_extra_req_max"]=["tail_vmax","tail_nvmax","tail_bmax"],
        ["bg_extra_req_nonempty"]=["tail_real"],
        ["bg_extra_req_late"]=["tail_real"]
    };
    static bool Negative(string name)=>name=="bg_extra_req_nonempty"||name=="bg_extra_req_late";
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
    static async Task<SqlServerAdditionalRequiredEmptyAppend.Review?> Capture(Endpoint src,Endpoint dst,Input i,CancellationToken token)
    {
        var a=await Observe(src,i.SourceMarker,token);var b=await Observe(dst,i.TargetMarker,token);
        var t=new ObjectKey(ObjectKind.Table,"dbo",i.Table);
        var ids=i.Columns.Select(n=>new ObjectKey(ObjectKind.Column,"dbo",n,t.Name).Id).ToImmutableArray();
        var scope=SqlServerAdditionalRequiredEmptyAppend.Describe(a.Snapshot,b.Snapshot,t,ids,a.Drop,b.Drop);
        Need(scope is not null&&!scope.Proposal.CanApply&&scope.Proposal.Added.Select(c=>c.Key.Name).SequenceEqual(i.Columns)&&
            scope.Proposal.Added.All(c=>!c.Nullable)&&!scope.CanApply&&
            (i.Table=="bg_extra_req_max"?SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(scope.Proposal)&&
                !SqlServerAdditionalRequiredEmptyAppendReview.MaxLayoutNativeQualified&&!SqlServerAdditionalRequiredEmptyAppendReview.MaxLayoutWebQualified:
                !SqlServerAdditionalRequiredEmptyAppend.NativeGatePassed),"exact_required_empty_scope");
        await using var sr=await DataSession.Open(src,true,token);await Marker(sr,i.SourceMarker,token);await sr.CheckDdlTriggerSafety(token);
        await using var dr=await DataSession.Open(dst,true,token);await Marker(dr,i.TargetMarker,token);await dr.CheckDdlTriggerSafety(token);
        return await SqlServerAdditionalRequiredEmptyAppend.Capture(scope!, (SqlConnection)sr.Connection,(SqlTransaction)sr.Transaction,
            (SqlConnection)dr.Connection,(SqlTransaction)dr.Transaction,token);
    }
    static async Task<long?> Count(Endpoint e,Input i,CancellationToken token)
    {
        await using var read=await DataSession.Open(e,true,token);await Marker(read,i.TargetMarker,token);
        return await SqlServerRequiredEmptyAppend.Count((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,new(ObjectKind.Table,"dbo",i.Table),false,token);
    }
    static async Task InsertLate(Endpoint writer,Input i,CancellationToken token)
    {
        Need(i.Table=="bg_extra_req_late","fixture_late_name");
        await using var w=await DataSession.Open(writer,true,token,write:true);await w.PrepareWrite(token);
        await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
        await w.ExecuteApproved("INSERT INTO dbo.bg_extra_req_late(id,keep) VALUES(17,NULL);",[],token);
        await w.Commit(token);
    }
    static async Task FutureInsert(Endpoint writer,Input i,CancellationToken token)
    {
        Need(i.Table is "bg_extra_req_one" or "bg_extra_req_finite" or "bg_extra_req_max","fixture_future_name");
        string t="dbo."+i.Table;
        await using(var w=await DataSession.Open(writer,true,token,write:true))
        {
            await w.PrepareWrite(token);await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            bool failed=false;
            try{await w.ExecuteApproved("INSERT INTO "+t+"(id,keep) VALUES(17,NULL);",[],token);}
            catch(SqlException e) when(e.Number==515){failed=true;}
            finally{await w.Rollback(CancellationToken.None);}
            Need(failed,"omitted_required_value_not_rejected");
        }
        await using(var w=await DataSession.Open(writer,true,token,write:true))
        {
            await w.PrepareWrite(token);await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            string values=i.Table switch
            {
                "bg_extra_req_one"=>"-1.25E-30",
                "bg_extra_req_finite"=>"-1.25E-30,1.25E-300,-922337203685477.5808,-214748.3648,'17530101','19000101'",
                "bg_extra_req_max"=>"REPLICATE(CONVERT(varchar(max),'A'),9000)+'Z',REPLICATE(CONVERT(nvarchar(max),N'漢'),4500)+N'𝄞 ',CONVERT(varbinary(max),REPLICATE(CONVERT(varchar(max),'X'),9000)+'Y')",
                _=>throw new InvalidOperationException("fixture_future_name")
            };
            string sql="INSERT INTO "+t+"(id,keep,"+string.Join(",",i.Columns)+") VALUES(17,NULL,"+values+");";
            try
            {
                await w.ExecuteApproved(sql,[],token);
                Need(await SqlServerRequiredEmptyAppend.Count((SqlConnection)w.Connection,(SqlTransaction)w.Transaction,new(ObjectKind.Table,"dbo",i.Table),true,token)==1,"explicit_required_insert_not_observed");
                await w.CheckDdlTriggerSafety(token);
            }
            finally{await w.Rollback(CancellationToken.None);}
        }
    }
    static async Task Attempt(SqlServerAdditionalRequiredEmptyAppend.Review r,Endpoint src,Endpoint dst,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerAdditionalRequiredEmptyAppend.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerAdditionalRequiredEmptyAppend.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                await w.CheckDdlTriggerSafety(token);
                var sql=await SqlServerAdditionalRequiredEmptyAppend.BeginDispatch(r,witness,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
                await w.ExecuteApproved(sql,[],token);
            }
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerAdditionalRequiredEmptyAppend.VerifyAfter(r,witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(dst,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerAdditionalRequiredEmptyAppend.VerifyRolledBack(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerAdditionalRequiredEmptyAppend.VerifyCommitted(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_ADDITIONAL_REQUIRED_EMPTY_NATIVE_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||i.Columns is null||
                !Cases.TryGetValue(i.Table,out var allowed)||!i.Columns.SequenceEqual(allowed)||i.ExpectRejected!=Negative(i.Table))return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);
            Pass("distinct actual native fixture identities and marker");
            Need(await Count(dst,i,token)==(i.Table=="bg_extra_req_nonempty"?1:0),"initial_native_row_count");
            var r=await Capture(src,dst,i,token);
            if(i.Table=="bg_extra_req_nonempty")
            {
                Need(r is null,"nonempty_candidate_unexpectedly_qualified");
                Pass("native nonempty target rejected by review");
            }
            else
            {
                Need(r is not null&&SqlServerAdditionalRequiredEmptyAppend.Digest(r).Length==64,"native_exact_empty_review_required");
                Pass("complete native zero target rows and exact required suffix review, public gate closed");
                if(i.Table=="bg_extra_req_late")
                {
                    await InsertLate(writer,i,token);
                    bool blocked=false;
                    try{await Attempt(r!,src,dst,writer,i,true,token);}
                    catch(PlanBlockedException e) when(e.Code=="required_empty_nonempty"){blocked=true;}
                    Need(blocked&&await Count(dst,i,token)==1,"late_row_not_rejected");
                    Pass("late committed row rejected under exclusive writer lock before ALTER");
                }
                else
                {
                    await using(var read=await DataSession.Open(src,true,token))
                    await using(var insufficient=new SqlConnection(dst.GetConnectionString()))
                    {
                        await insufficient.OpenAsync(token);
                        await using var tx=(SqlTransaction)await insufficient.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,token);
                        bool rejected=false;
                        try{await SqlServerAdditionalRequiredEmptyAppend.VerifyBefore(r!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,insufficient,tx,token);}
                        catch(PlanBlockedException e) when(e.Code=="append_nullable_writer"){rejected=true;}
                        Need(rejected,"missing_alter_not_rejected");await tx.RollbackAsync(token);
                    }
                    Pass("insufficient metadata reader refused before dispatch");
                    await Attempt(r!,src,dst,writer,i,true,token);
                    Pass("actual required ADD and complete independent rollback, table still empty");
                    var fresh=await Capture(src,dst,i,token);
                    Need(fresh is not null&&SqlServerAdditionalRequiredEmptyAppend.Digest(fresh)==SqlServerAdditionalRequiredEmptyAppend.Digest(r!),"fresh_review_changed_after_rollback");
                    Pass("fresh exact empty native review after rollback");
                    await Attempt(fresh!,src,dst,writer,i,false,token);
                    Pass("actual required ADD committed; independently empty target and exact native projection");
                    var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
                    Need(final.TargetFingerprint==fresh!.Scope.Proposal.ExpectedTarget.Fingerprint&&
                        !final.Differences.Any(d=>fresh.Scope.Proposal.Added.Any(x=>x.Key.Id==d.Id)),"committed_recompare_differences");
                    Pass("native recompare confirms selected ordinal and NOT NULL");
                    await FutureInsert(writer,i,token);
                    Need(await Count(dst,i,token)==0,"future_probe_changed_target");
                    Pass("future omission fails SQL 515, explicit typed values succeed, rollback leaves zero rows");
                }
            }
            if(i.ExpectRejected)
            {
                var now=await Observe(dst,i.TargetMarker,token);
                Need(now.Snapshot.Fingerprint==beforeTarget.Snapshot.Fingerprint&&SqlServerDropExport.SameObservation(now.Drop,beforeTarget.Drop),"rejected_target_catalog_changed");
                Pass("rejected target physical/catalog unchanged");
            }
            var sourceAgain=await Observe(src,i.SourceMarker,token);
            Need(sourceAgain.Snapshot.Fingerprint==beforeSource.Snapshot.Fingerprint&&SqlServerDropExport.SameObservation(sourceAgain.Drop,beforeSource.Drop),"source_catalog_changed");
            Pass("independent source native catalog unchanged");return 0;
        }
        catch(SqlException e){Console.WriteLine("required_empty_native_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("required_empty_native_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("required_empty_native_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
