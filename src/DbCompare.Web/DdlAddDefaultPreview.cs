using DbCompare.Core;
using DbCompare.Data;
using DbCompare.PostgreSql;
using Npgsql;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using Endpoint=DbCompare.Core.Endpoint;

// Read-only candidate entry point for the ADD DEFAULT preview. Independent
// fixed admission remains OFF, even though the scoped observer was proven.
// A separately reviewed product preview gate must precede any writer change.
sealed record AddDefaultRelationEvidence(RelationIdentity Relation,long NamespaceOid,long FileNode);
sealed record AddDefaultRelationProof(AddDefaultRelationEvidence Source,AddDefaultRelationEvidence Target);
static class DdlAddDefaultPreview
{
    private static readonly bool PreviewValidated=true;
    internal static string PhysicalIdentityHash(PhysicalDatabase source,PhysicalDatabase target,AddDefaultRelationProof relations)=>ModelJson.Hash(ModelJson.Serialize(new{source,target,relations}));
    internal static async Task<AddDefaultRelationEvidence?> ObserveRelation(DataSession session,TableRef table,CancellationToken token)
    {
        if(session.Engine!=Engine.PostgreSql)return null;
        var identity=await session.ObserveRelation(table,token);if(identity is null)return null;
        await using var q=new NpgsqlCommand("SELECT c.oid::text,c.relnamespace::bigint,c.relfilenode::bigint FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'",(NpgsqlConnection)session.Connection,(NpgsqlTransaction)session.Transaction){CommandTimeout=5};
        q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Table);
        await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token)||r.GetString(0)!=identity.ObjectId||r.GetInt64(1)<=0||r.GetInt64(2)<=0)return null;
        var result=new AddDefaultRelationEvidence(identity,r.GetInt64(1),r.GetInt64(2));return await r.ReadAsync(token)?null:result;
    }
    internal static bool SameTableFile(AddDefaultRelationEvidence? before,AddDefaultRelationEvidence? after)=>before is not null&&after is not null&&before.Relation.Engine==Engine.PostgreSql&&after.Relation.Engine==Engine.PostgreSql&&
        before.Relation.ObjectId==after.Relation.ObjectId&&before.NamespaceOid==after.NamespaceOid&&before.FileNode==after.FileNode;

    static Task<CatalogSnapshot> Catalog(DataSession s,CancellationToken token)=>PostgreSqlAdapter.CatalogInTransaction((NpgsqlConnection)s.Connection,(NpgsqlTransaction)s.Transaction,token);
    static Task<PostgreSqlAddDefaultHistory?> Observe(DataSession s,ObjectKey table,CancellationToken token)=>PostgreSqlAdapter.ObserveAddDefaultHistory((NpgsqlConnection)s.Connection,(NpgsqlTransaction)s.Transaction,table,token);

    internal static async Task<string> NullFill(ComparisonReport report, SelectionRequest selection,
        Endpoint source, Endpoint target, CancellationToken token)
    {
        const string unavailable = "Estimativa indisponível. Não foi possível confirmar a identidade, o catálogo ou o acesso de leitura.";
        try
        {
            if (report.Engine == Engine.SqlServer) return await SqlNullFill(report, selection, source, target, token);
            var key = PostgreSqlAdapter.NullFillColumn(report, selection);
            if (key is null) return "Estimativa indisponível. Não foi possível confirmar a seleção, a mudança de int4 para NOT NULL ou o mesmo DEFAULT literal nas duas bases.";
            await using var a = await DataSession.Open(source, true, token);
            await using var b = await DataSession.Open(target, true, token);
            var sa = await a.ActualIdentity(token);
            var tb = await b.ActualIdentity(token);
            DatabaseGuard.Check(sa, tb, tb);
            if (a.Identity != report.SourceEndpoint || b.Identity != report.TargetEndpoint) return unavailable;
            Planning.VerifyUnchanged(report, await Catalog(a, token), await Catalog(b, token));
            var table = new TableRef(key.Schema, key.Parent!);
            var left = await ObserveRelation(a, table, token);
            var right = await ObserveRelation(b, table, token);
            if (left is null || right is null) return unavailable;
            var summary = await PostgreSqlAdapter.ReadNullFillPreview(report, selection,
                (NpgsqlConnection)b.Connection, (NpgsqlTransaction)b.Transaction, token);
            return SameTableFile(left, await ObserveRelation(a, table, token)) &&
                SameTableFile(right, await ObserveRelation(b, table, token)) ? summary : unavailable;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is PlanBlockedException or NpgsqlException or SqlException or InvalidOperationException or
            ArgumentException or System.Text.Json.JsonException or IOException or TimeoutException)
        { return unavailable; }
    }

    static async Task<string> SqlNullFill(ComparisonReport report, SelectionRequest selection,
        Endpoint source, Endpoint target, CancellationToken token)
    {
        const string unavailable = "Estimativa indisponível. Não foi possível confirmar a identidade, o catálogo ou o acesso de leitura.";
        if (SqlServerNullFillPreview.Observe(report, selection) is not { } candidate) return unavailable;
        await using var a = await DataSession.Open(source, true, token);
        await using var b = await DataSession.Open(target, true, token);
        var sa = await a.ActualIdentity(token); var tb = await b.ActualIdentity(token);
        DatabaseGuard.Check(sa, tb, tb);
        if (a.Identity != report.SourceEndpoint || b.Identity != report.TargetEndpoint) return unavailable;
        Planning.VerifyUnchanged(report,
            await SqlServerAdapter.CatalogInTransaction((SqlConnection)a.Connection, (SqlTransaction)a.Transaction, token),
            await SqlServerAdapter.CatalogInTransaction((SqlConnection)b.Connection, (SqlTransaction)b.Transaction, token));
        var table = new TableRef(candidate.Column.Schema, candidate.Column.Parent!);
        var left = await a.ObserveRelation(table, token); var right = await b.ObserveRelation(table, token);
        if (left is null || right is null) return unavailable;
        var summary = await SqlServerNullFillPreview.Read(report,selection,(SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        return left == await a.ObserveRelation(table,token) && right == await b.ObserveRelation(table,token) &&
            sa == await a.ActualIdentity(token) && tb == await b.ActualIdentity(token) ? summary : unavailable;
    }

    public static async Task<ComparisonReport> Promote(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(!PreviewValidated||report.Engine!=Engine.PostgreSql)return report;
        var candidates=PostgreSqlAdapter.NewIntegerDefaultPreviewCandidates(report);
        if(candidates.IsEmpty)return report;
        try
        {
            await using var a=await DataSession.Open(source,true,token);await using var b=await DataSession.Open(target,true,token);
            var sa=await a.ActualIdentity(token);var tb=await b.ActualIdentity(token);DatabaseGuard.Check(sa,tb,tb);
            if(a.Identity!=report.SourceEndpoint||b.Identity!=report.TargetEndpoint)return report;
            // Catalog fingerprints and scoped native histories must come from
            // the same reader transactions; no extra marker on global catalog.
            Planning.VerifyUnchanged(report,await Catalog(a,token),await Catalog(b,token));
            var promoted=report;
            foreach(var column in candidates)
            {
                var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent!);
                var left=await Observe(a,table,token);var right=await Observe(b,table,token);
                var tr=new TableRef(table.Schema,table.Name);var ar=await ObserveRelation(a,tr,token);var br=await ObserveRelation(b,tr,token);
                if(left is not null&&right is not null&&ar is not null&&br is not null&&ar.Relation.ObjectId==left.TableOid.ToString(System.Globalization.CultureInfo.InvariantCulture)&&br.Relation.ObjectId==right.TableOid.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    promoted=PostgreSqlAdapter.WithNewIntegerDefaultPreview(promoted,column,new(left,right),PhysicalIdentityHash(sa,tb,new(ar,br)));
            }
            return promoted;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or System.IO.IOException)
        {
            // No proof means no new selectable differences; unrelated DDL keeps
            // its existing comparison when this optional read-only proof fails.
            return report;
        }
    }
    static async Task<ComparisonReport> Reobserve(IDdlAdapter adapter,Endpoint source,Endpoint target,SelectionRequest request,string marker,CancellationToken token)
    {
        if(!PreviewValidated||!PostgreSqlAdapter.IsNewIntegerDefaultPreviewMarker(marker)||request.ObjectIds.Length!=1)
            throw new PlanBlockedException("pg_add_default_preview_blocked","ADD DEFAULT read-only preview is not admitted");
        var fresh=await Promote(await adapter.CompareAsync(source,target,token),source,target,token);
        Planning.ValidateFingerprints(fresh,request);
        var actual=fresh.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);
        if(actual is null||!PostgreSqlAdapter.IsNewIntegerDefaultPreview(actual)||actual.SelectionGranularity!=marker)
            throw new PlanBlockedException("stale_default_history","Scoped ADD DEFAULT metadata or physical identity changed; recompare before review");
        return fresh;
    }
    // A review is never reconstructed from the visible counts. Selection must
    // already be admitted independently before any destination values are read.
    internal static async Task<PostgreSqlAdapter.NullFillReview> ReviewFill(ComparisonReport report,
        Endpoint source, Endpoint target, SelectionRequest request, CancellationToken token)
    {
        var key = PostgreSqlAdapter.NullFillReview.Candidate(report, request);
        if (key is null || Planning.CloseSelection(report, request) is not [var id] || id != key.Id)
            throw new PlanBlockedException("pg_fill_scope", "A single eligible column is required");
        await using var a = await DataSession.Open(source, true, token);
        await using var b = await DataSession.Open(target, true, token);
        var sa = await a.ActualIdentity(token);
        var tb = await b.ActualIdentity(token);
        DatabaseGuard.Check(sa, tb, tb);
        if (a.Identity != report.SourceEndpoint || b.Identity != report.TargetEndpoint)
            throw new PlanBlockedException("endpoint_changed", "Review endpoints changed");
        var left = await Catalog(a, token);
        var right = await Catalog(b, token);
        Planning.VerifyUnchanged(report, left, right);
        var fresh = report with { Source = left, Target = right };
        var table = new TableRef(key.Schema, key.Parent!);
        var ar = await ObserveRelation(a, table, token);
        var br = await ObserveRelation(b, table, token);
        if (ar is null || br is null) throw new PlanBlockedException("pg_fill_identity", "Missing relation identity");
        var review = await PostgreSqlAdapter.NullFillReview.Capture(fresh, request,
            PhysicalIdentityHash(sa, tb, new(ar, br)), (NpgsqlTransaction)a.Transaction, (NpgsqlTransaction)b.Transaction, token);
        if (review is null || ar != await ObserveRelation(a, table, token) || br != await ObserveRelation(b, table, token))
            throw new PlanBlockedException("pg_fill_evidence", "Complete destination review unavailable");
        return review;
    }

    public static async Task<ExportPlan?> Prepare(ComparisonReport original,IDdlAdapter adapter,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        var additions=original.Differences.Where(x=>request.ObjectIds.Contains(x.Id,StringComparer.Ordinal)&&PostgreSqlAdapter.IsNewIntegerDefaultPreview(x)).ToArray();
        if(additions.Length==0)return null;
        if(additions.Length!=1||request.ObjectIds.Length!=1)throw new PlanBlockedException("pg_add_default_separate_plan","Review a single independent ADD DEFAULT column");
        Planning.ValidateFingerprints(original,request);
        var fresh=await Reobserve(adapter,source,target,request,additions[0].SelectionGranularity!,token);
        var plan=PostgreSqlAdapter.PlanNewIntegerDefaultPreview(fresh,request);
        // Reobserve again before delivering SQL; the scoped digest must still
        // equal that presented at comparison, not just a logical fingerprint.
        var after=await Reobserve(adapter,source,target,request,additions[0].SelectionGranularity!,token);
        if(PostgreSqlAdapter.PlanNewIntegerDefaultPreview(after,request).PlanSha256!=plan.PlanSha256)
            throw new PlanBlockedException("stale_default_history","ADD DEFAULT plan changed before preview");
        // Additional read-only evidence belongs to this exact normal plan, not
        // a newly captured writer or an assertion of mutation eligibility.
        try
        {
            await using var a=await DataSession.Open(source,true,token);
            await using var b=await DataSession.Open(target,true,token);
            var sa=await a.ActualIdentity(token);var tb=await b.ActualIdentity(token);DatabaseGuard.Check(sa,tb,tb);
            var key=plan.Changes[0].Key;var table=new TableRef(key.Schema,key.Parent!);
            var ar=await ObserveRelation(a,table,token);var br=await ObserveRelation(b,table,token);
            if(ar is not null&&br is not null)
                await PostgreSqlAdapter.CaptureAddDefaultReviewProtection(plan,fresh,DdlApply.DatePhysical(sa),DdlApply.DatePhysical(tb),
                    PhysicalIdentityHash(sa,tb,new(ar,br)),(NpgsqlConnection)a.Connection,(NpgsqlTransaction)a.Transaction,
                    (NpgsqlConnection)b.Connection,(NpgsqlTransaction)b.Transaction,token);
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or System.IO.IOException){/* Remains manual. */}
        return plan;
    }
    // Future writer revalidates the same typed plan BEFORE taking locks. The
    // existing post-lock observation and writer gate remain untouched.
    public static async Task<ExportPlan> RebuildApproved(ExportPlan approved,IDdlAdapter adapter,Endpoint source,Endpoint target,SelectionRequest request,CancellationToken token)
    {
        if(approved.Changes.Length!=1||!PostgreSqlAdapter.IsNewIntegerDefaultPreviewMarker(approved.Changes[0].SelectionGranularity))
            throw new PlanBlockedException("pg_add_default_proof","Reviewed ADD DEFAULT marker unavailable");
        var fresh=await Reobserve(adapter,source,target,request,approved.Changes[0].SelectionGranularity!,token);
        return PostgreSqlAdapter.PlanNewIntegerDefaultPreview(fresh,request);
    }
}
