using DbCompare.Core;
using DbCompare.Data;
using DbCompare.PostgreSql;
using Npgsql;
using Endpoint=DbCompare.Core.Endpoint;
using Fill=DbCompare.PostgreSql.PostgreSqlAdapter.NullFillReview;

static class DdlFill
{
    internal static async Task<ComparisonReport> Promote(ComparisonReport report, Endpoint source,
        Endpoint target, CancellationToken token)
    {
        if (report.Engine != Engine.PostgreSql) return report;
        var promoted=report;
        foreach(var request in Fill.CandidateRequests(report))
        {
            token.ThrowIfCancellationRequested();
            // Each candidate retains its own exact selected key, same
            // fingerprints and fresh independent reader transactions. A
            // refusal on one cannot erase other validated observations.
            var key=Fill.Candidate(promoted,request);
            if(key is null)continue;
            try
            {
                await using var a = await DataSession.Open(source,true,token);
                await using var b = await DataSession.Open(target,true,token);
                var sa = await a.ActualIdentity(token);
                var tb = await b.ActualIdentity(token);
                DatabaseGuard.Check(sa,tb,tb);
                if (a.Identity != report.SourceEndpoint || b.Identity != report.TargetEndpoint) continue;
                var table = new TableRef(key.Schema,key.Parent!);
                var ar = await DdlAddDefaultPreview.ObserveRelation(a,table,token);
                var br = await DdlAddDefaultPreview.ObserveRelation(b,table,token);
                if (ar is null || br is null) continue;
                promoted=await Fill.Qualify(promoted,request,DdlAddDefaultPreview.PhysicalIdentityHash(sa,tb,new(ar,br)),
                    (NpgsqlTransaction)a.Transaction,(NpgsqlTransaction)b.Transaction,token);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is PlanBlockedException or NpgsqlException or InvalidOperationException or
                ArgumentException or IOException or TimeoutException or System.Text.Json.JsonException) { /* Candidate stays blocked. */ }
        }
        return promoted;
    }

    internal static async Task<Fill?> Review(ComparisonReport report, Endpoint source, Endpoint target,
        SelectionRequest request, CancellationToken token)
    {
        if (!report.Differences.Any(d => Fill.Marked(d.SelectionGranularity) && request.ObjectIds.Contains(d.Id))) return null;
        return await DdlAddDefaultPreview.ReviewFill(report,source,target,request,token);
    }

    internal static async Task<ExportPlan> Rebuild(IDdlAdapter adapter, Endpoint source, Endpoint target,
        SelectionRequest request, CancellationToken token)
    {
        var report = await Promote(await adapter.CompareAsync(source,target,token),source,target,token);
        var fill = await Review(report,source,target,request,token);
        return fill?.Plan() ?? throw new PlanBlockedException("pg_fill_stale","Fresh fill evidence unavailable.");
    }

    internal static DdlExecutionSpec Spec(Fill fill) => new(fill.Commands,
        [new TableRef(fill.Key.Schema,fill.Key.Parent!)], [new ExpectedDefinition(fill.Key.Id,fill.Expected)],
        RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:fill.Owner,
        RequireCoverageUnchanged:true,NullabilityChange:true,Fill:fill);

    internal static async Task Boundary(Fill fill, Endpoint source, Endpoint target, DataSession writer,
        PhysicalDatabase sa, PhysicalDatabase tb, int? updated, CancellationToken token)
    {
        await using var a = await DataSession.Open(source,true,token);
        await using var b = await DataSession.Open(target,true,token);
        var table = new TableRef(fill.Key.Schema,fill.Key.Parent!);
        var ar = await DdlAddDefaultPreview.ObserveRelation(a,table,token);
        var br = await DdlAddDefaultPreview.ObserveRelation(b,table,token);
        if (ar is null || br is null || await a.ActualIdentity(token) != sa || await b.ActualIdentity(token) != tb ||
            await writer.ActualIdentity(token) != tb ||
            !DdlAddDefaultPreview.SameTableFile(br,await DdlAddDefaultPreview.ObserveRelation(writer,table,token)))
            throw new PlanBlockedException("pg_fill_identity","Reviewed relations changed.");
        await fill.VerifyBoundary((NpgsqlTransaction)a.Transaction,(NpgsqlTransaction)b.Transaction,
            (NpgsqlTransaction)writer.Transaction,DdlAddDefaultPreview.PhysicalIdentityHash(sa,tb,new(ar,br)),updated,token);
    }
}
