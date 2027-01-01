using System.Text.Json;
using DbCompare.Core;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

internal static class OrdinarySchemaCompositionNativeLab
{
    sealed record LabInput(string Source,string Target,string Writer,string Schema,string Owner,bool Commit,string? Restored=null,bool ExistingNamespace=false,bool RequireAdmitted=false);
    static void Need(bool value,string label){if(!value)throw new InvalidOperationException(label);Console.WriteLine("PASS "+label);}
    static SqlConnectionStringBuilder Local(string value,string login,bool restored=false)
    {
        var b=new SqlConnectionStringBuilder(value);var parts=b.DataSource.Split(',');
        if(parts.Length!=2||parts[0] is not("127.0.0.1" or "tcp:127.0.0.1")||
            !int.TryParse(parts[1],out int port)||port is <1024 or >65535||b.InitialCatalog!="dbcmp"||
            b.UserID!=login||b.IntegratedSecurity||string.IsNullOrWhiteSpace(b.Password))
            throw new InvalidOperationException("fixture_connection_rejected");
        return b;
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_ORDINARY_SCHEMA_NATIVE_ONLY")!="1")return 2;
        try
        {
            var input=JsonSerializer.Deserialize<LabInput>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(input is null||input.Schema is not ("bg_compose_n1" or "bg_compose_n2" or "bg_compose_n3" or "bg_compose_c2" or "bg_compose_c4" or "bg_compose_e2" or "bg_compose_e4")||
                input.Owner is not("dbo" or "dbcmp_writer"))return 2;
            var a=Local(input.Source,"dbcmp_reader");var b=Local(input.Target,"dbcmp_reader");
            var w=Local(input.Writer,input.Owner=="dbo"?"dbcmp_dbo_writer":"dbcmp_writer");
            Need(a.DataSource!=b.DataSource&&b.DataSource==w.DataSource,"distinct isolated fixture endpoints");
            var src=new Endpoint(Engine.SqlServer,a.ConnectionString,true);var dst=new Endpoint(Engine.SqlServer,b.ConnectionString,true);
            var key=new ObjectKey(ObjectKind.Schema,input.Schema,input.Schema);var adapter=new SqlServerAdapter();
            var report=await adapter.CompareAsync(src,dst,CancellationToken.None);
            var review=await adapter.ObserveOrdinarySchemaPreviewAsync(src,dst,report,key.Id,CancellationToken.None);
            var d=review.Handle.Draft;Need(!d.CanApply&&adapter.OrdinarySchemaPreviewQualified==input.RequireAdmitted&&
                adapter.OrdinarySchemaExecutionQualified==input.RequireAdmitted&&
                review.Preview.Commands.Length==d.Proposal.Commands.Length,"native graph and exact closed independent review");
            Need(d.Proposal.ExistingNamespace==input.ExistingNamespace,"exact existing namespace selection");
            var backup=input.Restored is null?null:Local(input.Restored,"dbcmp_reader",true);
            if(backup is not null&&(backup.DataSource==a.DataSource||backup.DataSource==b.DataSource))
                throw new InvalidOperationException("independent_restored_endpoint_required");
            var restored=backup is null?null:new Endpoint(Engine.SqlServer,backup.ConnectionString,true);
            async Task<OrdinarySchemaExecutionHandle> ActualHandle(SqlServerOrdinarySchemaComposition.Draft draft)
            {
                var fresh=await adapter.CompareAsync(src,dst,CancellationToken.None);
                var freshRead=await adapter.ObserveOrdinarySchemaPreviewAsync(src,dst,fresh,key.Id,CancellationToken.None);
                if(freshRead.Handle.Draft.ReviewSha256!=draft.ReviewSha256)throw new InvalidOperationException("stale_fixture_review");
                var read=OrdinarySchemaReview.Bind(fresh,key.Id,freshRead.Preview);
                return await adapter.ObserveNativeOrdinarySchemaExecutionReview(src,dst,restored!,fresh,read,CancellationToken.None);
            }
            async Task<SqlServerOrdinarySchemaComposition.Receipt> Execute(SqlServerOrdinarySchemaComposition.Draft draft,string writer,bool rollback)
            {
                if(backup is null)return await SqlServerOrdinarySchemaComposition.Qualify(draft,a.ConnectionString,b.ConnectionString,writer,rollback,CancellationToken.None);
                var actual=await ActualHandle(draft);
                var approvals=new OrdinarySchemaExecutionApproval(actual.ExecutionSha256,true,true,true,true);
                var result=await SqlServerAdapter.ExecuteNativeOrdinarySchemaQualification(actual,approvals,src,dst,restored!,
                    new Endpoint(Engine.SqlServer,writer,true),rollback,CancellationToken.None);
                // The public-like provider reports only terminal state/code.
                // Independent native oracle verifies the complete graph; do
                // not invent internal batch-count observations here.
                return new(result.State,result.Code,-1);
            }
            if(input.ExistingNamespace&&backup is null)return 2;
            if(backup is not null)
            {
                var recovered=await ActualHandle(d);Need(recovered.ExecutionSha256.Length==64&&
                    recovered.ProviderPreview.Commands.Length==d.Proposal.Commands.Length,"physically independent restored baseline bound to review");
                var writerEndpoint=new Endpoint(Engine.SqlServer,w.ConnectionString,true);
                var rejected=await SqlServerAdapter.ExecuteNativeOrdinarySchemaQualification(recovered,
                    new(recovered.ExecutionSha256,true,false,true,true),src,dst,restored!,writerEndpoint,true,CancellationToken.None);
                var replay=await SqlServerAdapter.ExecuteNativeOrdinarySchemaQualification(recovered,
                    new(recovered.ExecutionSha256,true,true,true,true),src,dst,restored!,writerEndpoint,true,CancellationToken.None);
                Need(rejected.State=="rejected"&&replay.State=="rejected"&&
                    replay.Code=="ordinary_schema_approval_or_consumed","missing backup consent consumes review without dispatch");
            }
            var wrong=await Execute(d,b.ConnectionString,true);
            Need(wrong.State=="rejected"&&(backup is not null||wrong.Acknowledged==0),"read-only account rejected before dispatch");
            var result=await Execute(d,w.ConnectionString,true);
            Console.WriteLine("Native ordinary SQL schema rollback terminal: "+result.State+" "+result.Code);
            Need(result.State=="rolled_back"&&result.Code=="ordinary_schema_rollback_verified"&&(backup is not null||result.Acknowledged==d.Proposal.Commands.Length),
                "all typed commands rollback and independent catalogs unchanged");
            if(input.Commit)
            {
                var report2=await adapter.CompareAsync(src,dst,CancellationToken.None);
                var review2=await adapter.ObserveOrdinarySchemaPreviewAsync(src,dst,report2,key.Id,CancellationToken.None);
                Need(review2.Handle.Draft.ReviewSha256==d.ReviewSha256,"fresh review after rollback");
                var commit=await Execute(review2.Handle.Draft,w.ConnectionString,false);
                Console.WriteLine("Native ordinary SQL schema commit terminal: "+commit.State+" "+commit.Code);
                Need(commit.State=="committed"&&commit.Code=="ordinary_schema_commit_verified"&&(backup is not null||commit.Acknowledged==d.Proposal.Commands.Length),
                    "typed commit with fresh independent exact postcondition");
                var final=await adapter.CompareAsync(src,dst,CancellationToken.None);
                Need(!final.Differences.Any(x=>d.Proposal.Graph.Closure.Contains(x.Id)),"all selected logical objects recompare equal");
            }
            return 0;
        }
        catch(SqlException e){Console.WriteLine("ordinary_schema_lab_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("ordinary_schema_lab_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("ordinary_schema_lab_failed:"+e.GetType().Name);return 2;}
    }
}
