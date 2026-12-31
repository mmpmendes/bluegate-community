using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using Endpoint=DbCompare.Core.Endpoint;
using Fill=DbCompare.SqlServer.SqlServerNullFillExecution;

static class DdlSqlFill
{
    internal static async Task<ComparisonReport> Promote(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(report.Engine!=Engine.SqlServer)return report;
        var candidates=report.Differences.Where(d=>!d.ExportSupported&&d.Key.Kind==ObjectKind.Column&&d.Action==ChangeAction.Change&&d.SelectionGranularity is null).Take(2).ToArray();
        if(candidates is not [var delta])return report;
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[delta.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
        if(SqlServerNullFillPreview.Observe(report,request) is null)return report;
        try
        {
            await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
            var sa=await a.ActualIdentity(token);var tb=await b.ActualIdentity(token);DatabaseGuard.Check(sa,tb,tb);
            if(a.Identity!=report.SourceEndpoint||b.Identity!=report.TargetEndpoint)return report;
            return await Fill.Qualify(report,request,(SqlTransaction)a.Transaction,(SqlTransaction)b.Transaction,token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or SqlException or InvalidOperationException or ArgumentException or IOException or TimeoutException or System.Text.Json.JsonException){return report;}
    }
    internal static async Task<Fill?> Review(ComparisonReport report,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        if(!report.Differences.Any(d=>Fill.Marked(d.SelectionGranularity)&&request.ObjectIds.Contains(d.Id)))return null;
        await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
        var sa=await a.ActualIdentity(token);var tb=await b.ActualIdentity(token);DatabaseGuard.Check(sa,tb,tb);
        if(a.Identity!=report.SourceEndpoint||b.Identity!=report.TargetEndpoint)throw new PlanBlockedException("sql_fill_endpoints","Reviewed endpoints changed.");
        return await Fill.Capture(report,request,(SqlTransaction)a.Transaction,(SqlTransaction)b.Transaction,token)??
            throw new PlanBlockedException("sql_fill_review","Complete ordinary native DEFAULT and nonempty NULL row evidence unavailable.");
    }
    internal static async Task<ExportPlan> Rebuild(IDdlAdapter adapter,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        var report=await Promote(await adapter.CompareAsync(source,target,token),source,target,token);
        return (await Review(report,source,target,request,token))?.Plan()??throw new PlanBlockedException("sql_fill_stale","Fresh fill evidence unavailable.");
    }
    internal static DdlExecutionSpec Spec(Fill fill)=>new(fill.Commands,[new TableRef(fill.Table.Schema,fill.Table.Name)],
        fill.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
        RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,NullabilityChange:true,SqlServerNullabilityTightening:true,SqlFill:fill);
    internal static async Task Boundary(Fill fill,Endpoint source,DataSession writer,PhysicalDatabase sa,PhysicalDatabase tb,int? updated,CancellationToken token)
    {
        await using var a=await DataSession.Open(source,true,token);
        if(await a.ActualIdentity(token)!=sa||await writer.ActualIdentity(token)!=tb)throw new PlanBlockedException("sql_fill_identity","Reviewed endpoints changed.");
        await fill.VerifyBoundary((SqlTransaction)a.Transaction,(SqlTransaction)writer.Transaction,updated,token);
    }
}
