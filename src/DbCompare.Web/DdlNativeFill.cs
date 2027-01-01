using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using Endpoint=DbCompare.Core.Endpoint;

static class DdlNativeFill
{
    internal static async Task<ExportPlan?> Review(ComparisonReport report,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        if(!report.Differences.Any(d=>d.SelectionGranularity==SqlServerNativeFillReview.DraftLabel&&request.ObjectIds.Contains(d.Id)))return null;
        var p=SqlServerNativeFillReview.Plan(report,request);
        if(report.Differences.SingleOrDefault(d=>d.Id==request.ObjectIds[0]) is not {} delta||
            SqlServerNativeFillReview.Describe(report,delta.Key) is not {Admitted:true})return p;
        try
        {
            await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
            var sa=await a.ActualIdentity(token);var tb=await b.ActualIdentity(token);DatabaseGuard.Check(sa,tb,tb);
            if(a.Identity!=report.SourceEndpoint||b.Identity!=report.TargetEndpoint)return p;
            await a.CheckDdlTriggerSafety(token);await b.CheckDdlTriggerSafety(token);
            return await SqlServerNativeFillReview.Qualify(p,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,
                (SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or SqlException or InvalidOperationException or ArgumentException or IOException or TimeoutException or System.Text.Json.JsonException){return p;}
    }
    internal static async Task<ExportPlan> Rebuild(IDdlAdapter adapter,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        var report=await DdlAddDefaultPreview.Promote(await adapter.CompareAsync(source,target,token),source,target,token);
        report=await DdlFill.Promote(report,source,target,token);
        report=await DdlSqlFill.Promote(report,source,target,token);
        report=SqlServerNativeFillReview.Promote(report);
        report=await DdlExplicitAcl.Promote(report,source,target,token);
        return await Review(report,source,target,request,token)??throw new PlanBlockedException("native_existing_fill_stale","Fresh reviewed existing DEFAULT fill unavailable.");
    }
}
