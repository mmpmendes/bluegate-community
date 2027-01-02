using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Opaque server-side bridge for the exact independently reviewed append.
// The implementation remains closed until native qualification explicitly
// admits it. Recognized logical plans never enter the legacy generic writer.
internal static class SqlServerAppendNullableReview
{
    internal const string ApplyLabel="Independently reviewed SQL Server ordered nullable append";
    private sealed record Draft(ExportPlan Plan,SqlServerAppendNullableColumns.Scope Scope);
    internal sealed class Bound(ExportPlan plan,SqlServerAppendNullableColumns.Review native)
    {
        private int consumed;
        internal ExportPlan Plan{get;}=plan;
        internal SqlServerAppendNullableColumns.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    private static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    private static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is SqlServerAppendNullableColumns.DraftLabel or ApplyLabel);
    internal static bool OwnsDifference(ComparisonReport report,string id)
    {
        // Reconstruct ownership from the actual report, not a caller's plan
        // label. This also blocks a fabricated legacy-labelled plan that
        // selects one of the new-route column IDs.
        var selected=report.Source.Objects.SingleOrDefault(o=>o.Id==id);
        if(selected?.Key is not {Kind:ObjectKind.Column,Parent:not null} key||report.Target.Objects.Any(o=>o.Id==id))return false;
        var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
        var targetIds=report.Target.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        var all=report.Source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Schema&&o.Key.Parent==table.Name&&!targetIds.Contains(o.Id))
            .Select(o=>o.Id).ToImmutableArray();
        return SqlServerAppendNullableColumns.Project(report.Source,report.Target,table,all) is not null;
    }
    internal static bool OwnsSelection(ExportPlan plan,ComparisonReport report)=>IsScope(plan)||
        plan.Engine==Engine.SqlServer&&plan.Included.Any(id=>OwnsDifference(report,id));

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,
        DropObservation? source,DropObservation? target)
    {
        if(report.Engine!=Engine.SqlServer||request.AllowDestructive||request.ObjectIds.IsDefaultOrEmpty||included.IsDefaultOrEmpty||
            request.ObjectIds.Length!=included.Length||!request.ObjectIds.ToHashSet(StringComparer.Ordinal).SetEquals(included)||
            included.Distinct(StringComparer.Ordinal).Count()!=included.Length||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint)
            throw new PlanBlockedException("append_nullable_selection","Select only a contiguous nullable suffix of one existing table.");
        var changes=report.Differences.Where(d=>included.Contains(d.Id)).ToArray();
        if(changes.Length!=included.Length||changes.Any(d=>d.Key is not {Kind:ObjectKind.Column,Parent:not null}||d.Action!=ChangeAction.Add||
            !d.ExportSupported||d.SelectionGranularity!=SqlServerAppendNullableColumns.DraftLabel||d.Risks.Contains(Risk.PossibleDataLoss)||!d.Dependencies.IsEmpty)||
            changes.Select(c=>(c.Key.Schema,c.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("append_nullable_selection","Do not combine ordered append with other changes or skip preceding suffix columns.");
        var table=new ObjectKey(ObjectKind.Table,changes[0].Key.Schema,changes[0].Key.Parent!);
        var scope=SqlServerAppendNullableColumns.Describe(report.Source,report.Target,table,included,source,target);
        if(scope is null)throw new PlanBlockedException("append_nullable_scope","Exact native append scope or ordered suffix unavailable.");
        string Literal(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
        // The intended typed SQL is visible, but the exported script cannot
        // execute as a standalone substitute for the reviewed writer.
        string script="-- Application-only ordered nullable append review\nIF DB_NAME()<>"+Literal(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+scope.Proposal.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,["Ordered finite native nullable suffix only; no DEFAULT, generation or row copying.",
            "Old full rows, ordinal high-water, existing identity and native components must remain exact; new historical values are NULL. Requires fresh native review, authorized writer, backup and exclusive maintenance."]);
        Drafts.Add(plan,new(plan,scope));return plan;
    }
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!SqlServerAppendNullableColumns.NativeGatePassed||!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan))return p;
        try
        {
            var review=await SqlServerAppendNullableColumns.CaptureReview(draft.Scope,source,target,token);
            if(review is null)return p;
            var qualified=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),
                Warnings=["Independently reviewed exact ordered nullable-column append; no DEFAULT, generation or row copying.",
                "Verify backup and exclusive maintenance; actual authorized writer, exact physical/native catalog and old row witness required. New historical values are NULL."]};
            Qualified.Add(qualified,new(qualified,review));return qualified;
        }
        catch(Exception e) when(e is SqlException or PlanBlockedException or InvalidOperationException){return p;}
    }
    internal static SqlServerAppendNullableExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!SqlServerAppendNullableColumns.NativeGatePassed||!Qualified.TryGetValue(p,out var bound)||bound.Consumed||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.DestructiveAllowed||
            !p.AddedDependencies.IsEmpty||p.Included.Length!=p.Requested.Length||!p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(p.Requested))return null;
        var proposal=bound.Native.Scope.Proposal;
        if(SqlServerAppendNullableColumns.Project(report.Source,report.Target,proposal.Table,p.Included) is not {} reprojection||
            reprojection.ReviewSha256!=proposal.ReviewSha256||reprojection.Sql!=proposal.Sql||
            !p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(proposal.Added.Select(c=>c.Key.Id))||p.Changes.Length!=proposal.Added.Length||
            p.Changes.Any(c=>c.Key.Kind!=ObjectKind.Column||c.Action!=ChangeAction.Add||c.SelectionGranularity!=ApplyLabel||!c.Dependencies.IsEmpty||
                c.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(d=>d.Id==c.Id) is not {} difference||
                difference.Key!=c.Key||difference.Action!=c.Action||difference.SelectionGranularity!=SqlServerAppendNullableColumns.DraftLabel||
                !difference.Risks.SequenceEqual(c.Risks)||!difference.Dependencies.SequenceEqual(c.Dependencies))||
            !SqlServerAppendNullableColumns.SameReview(bound.Native,bound.Native.Source,bound.Native.Before))return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>SqlServerAppendNullableColumns.NativeGatePassed&&!old.Consumed&&Qualified.TryGetValue(fresh,out var now)&&!now.Consumed&&
        fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        SqlServerAppendNullableColumns.Digest(old.Native)==SqlServerAppendNullableColumns.Digest(now.Native);

    // Legacy generic ADD is still available outside the new exact scope,
    // but it must not claim equality after skipping an earlier source column.
    // The actual SQL postcondition also compares native ordinal (no IgnoreOrdinal).
    internal static bool LegacyOrdinalProjection(ComparisonReport report,ExportPlan plan)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer)return false;
        var newTables=plan.Changes.Where(c=>c.Key.Kind==ObjectKind.Table).Select(c=>(c.Key.Schema,c.Key.Name)).ToHashSet();
        foreach(var group in plan.Changes.Where(c=>c.Key.Kind==ObjectKind.Column&&c.Key.Parent is not null&&!newTables.Contains((c.Key.Schema,c.Key.Parent)))
            .GroupBy(c=>(c.Key.Schema,c.Key.Parent)))
        {
            try
            {
                int Ordinal(CatalogObject c)=>JsonNode.Parse(c.Definition)!["ordinal"]!.GetValue<int>();
                var old=report.Target.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==group.Key.Schema&&o.Key.Parent==group.Key.Parent).Select(Ordinal).ToArray();
                if(old.Length==0||old.Any(n=>n<=0)||old.Distinct().Count()!=old.Length)return false;
                var added=group.Select(c=>report.Source.Objects.Single(o=>o.Key==c.Key)).Select(Ordinal).Order().ToArray();
                if(added.Length==0||old.Max()>1024-added.Length||!added.SequenceEqual(Enumerable.Range(old.Max()+1,added.Length)))return false;
            }
            catch(Exception e) when(e is InvalidOperationException or System.Text.Json.JsonException or ArgumentException or FormatException){return false;}
        }
        return true;
    }
}

internal sealed class SqlServerAppendNullableExecution(SqlServerAppendNullableReview.Bound bound)
{
    internal string Sql=>bound.Native.Scope.Proposal.Sql;
    internal ObjectKey Table=>bound.Native.Scope.Proposal.Table;
    internal ImmutableArray<CatalogObject> Expected=>bound.Native.Scope.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>SqlServerAppendNullableColumns.Digest(bound.Native);
    internal bool MatchesFreshPlan(ExportPlan fresh)=>SqlServerAppendNullableReview.Matches(bound,fresh);
    internal Task<SqlServerAppendNullableColumns.Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!bound.Consume())throw new PlanBlockedException("append_nullable_consumed","The exact native append review has already been consumed.");
        return SqlServerAppendNullableColumns.VerifyBefore(bound.Native,source,sourceTx,writer,writerTx,token);
    }
    internal Task VerifyAfter(SqlServerAppendNullableColumns.Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        SqlServerAppendNullableColumns.VerifyAfter(bound.Native,witness,source,sourceTx,writer,writerTx,token);
    internal Task VerifyCommitted(SqlServerAppendNullableColumns.Witness witness,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>
        SqlServerAppendNullableColumns.VerifyCommitted(bound.Native,witness,reader,tx,token);
}
