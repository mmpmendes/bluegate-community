using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using Endpoint=DbCompare.Core.Endpoint;
using Direct=DbCompare.SqlServer.SqlServerExplicitAclNullability;

static class DdlExplicitAcl
{
    internal static async Task<ComparisonReport> Promote(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(report.Engine!=Engine.SqlServer)return report;
        var deltas=report.Differences.Where(d=>!d.ExportSupported&&d.Key.Kind==ObjectKind.Column&&d.Action==ChangeAction.Change&&d.SelectionGranularity is null).Take(2).ToArray();
        if(deltas is not [var delta])return report;
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[delta.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
        if(Direct.Describe(report,request) is null)return report;
        try
        {
            await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
            DatabaseGuard.Check(await a.ActualIdentity(token),await b.ActualIdentity(token),await b.ActualIdentity(token));
            if(a.Identity!=report.SourceEndpoint||b.Identity!=report.TargetEndpoint)return report;
            return await Direct.Qualify(report,request,(SqlTransaction)a.Transaction,(SqlTransaction)b.Transaction,token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or SqlException or InvalidOperationException or ArgumentException or IOException or TimeoutException or System.Text.Json.JsonException){return report;}
    }
    internal static async Task<Direct?> Review(ComparisonReport report,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        if(!report.Differences.Any(d=>Direct.Marked(d.SelectionGranularity)&&request.ObjectIds.Contains(d.Id)))return null;
        await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
        var sa=await a.ActualIdentity(token);var tb=await b.ActualIdentity(token);DatabaseGuard.Check(sa,tb,tb);
        if(a.Identity!=report.SourceEndpoint||b.Identity!=report.TargetEndpoint)throw new PlanBlockedException("explicit_acl_identity","Reviewed endpoints changed.");
        return await Direct.Capture(report,request,(SqlTransaction)a.Transaction,(SqlTransaction)b.Transaction,token)??throw new PlanBlockedException("explicit_acl_review","Complete independent owner reference or compatible data unavailable.");
    }
    internal static async Task<ExportPlan> Rebuild(IDdlAdapter adapter,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        var report=await Promote(await adapter.CompareAsync(source,target,token),source,target,token);
        return (await Review(report,source,target,request,token))?.Plan()??throw new PlanBlockedException("explicit_acl_stale","Fresh explicit ACL review unavailable.");
    }
    internal static DdlExecutionSpec Spec(Direct value)=>new(value.Sql,[new TableRef(value.Table.Schema,value.Table.Name)],
        value.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
        RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,NullabilityChange:true,SqlServerNullabilityTightening:value.Tightening,ExplicitAcl:value);
    internal static async Task Boundary(Direct value,Endpoint source,Endpoint target,DataSession writer,PhysicalDatabase sa,PhysicalDatabase tb,bool post,CancellationToken token)
    {
        await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
        if(await a.ActualIdentity(token)!=sa||await b.ActualIdentity(token)!=tb||await writer.ActualIdentity(token)!=tb)
            throw new PlanBlockedException("explicit_acl_identity","Reviewed endpoints changed.");
        await value.VerifyBoundary((SqlTransaction)a.Transaction,(SqlTransaction)b.Transaction,(SqlTransaction)writer.Transaction,post,token);
    }
    internal static async Task Committed(Direct value,Endpoint target,PhysicalDatabase tb,CancellationToken token)
    {
        await using var b=await DataSession.Open(target,true,token);
        if(await b.ActualIdentity(token)!=tb)throw new PlanBlockedException("explicit_acl_identity","Reviewed destination changed.");
        await value.VerifyCommitted((SqlTransaction)b.Transaction,token);
    }
}
