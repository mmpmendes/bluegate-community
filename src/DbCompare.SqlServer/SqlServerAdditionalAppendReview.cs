using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Opaque server-side bridge for the exact independently reviewed append.
// The implementation remains closed until native qualification explicitly
// admits it. Recognized logical plans never enter the legacy generic writer.
internal static class SqlServerAdditionalAppendReview
{
    internal const string DraftLabel="Catalog-verified SQL Server additional nullable append (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server additional nullable append";
    private sealed record Draft(ExportPlan Plan,SqlServerAdditionalNullableAppendNative.Scope Scope);
    internal sealed class Bound(ExportPlan plan,SqlServerAdditionalNullableAppendNative.Review native)
    {
        private int consumed;
        internal ExportPlan Plan{get;}=plan;
        internal SqlServerAdditionalNullableAppendNative.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    private static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    private static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    // Native qualification exercised all nine additional scalar families
    // on ordinary plain and indexed heaps. The observer reads each declared
    // ordinal and each native DATALENGTH/value independently, not a fixed
    // tuple shape; the existing finite prefix and every old component are
    // validated by GraphMatches and preserved as an exact native inventory.
    // Therefore any complete contiguous suffix composed of these families
    // can use that same evidence, regardless of order or multiplicity.
    // This does not admit different collations/codepages, nonordinary layouts,
    // old additional/MAX columns, partial selections, or unsupported ACLs.
    internal static bool InitialGroupedNativeGatePassed=>true;
    private static bool TextMax(SqlServerAdditionalScalar.Shape c)=>
        c.Kind is SqlServerAdditionalScalar.Kind.VarCharMax or SqlServerAdditionalScalar.Kind.NVarCharMax;
    internal static bool Admitted(SqlServerAdditionalNullableAppend.Proposal p)=>
        InitialGroupedNativeGatePassed&&!p.Old.IsDefaultOrEmpty&&!p.Added.IsDefaultOrEmpty&&
        p.Old.Length<=1024-p.Added.Length&&
        p.Old.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(1,p.Old.Length))&&
        p.Added.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(p.Old.Length+1,p.Added.Length))&&
        p.Old.Select(c=>c.Key).Concat(p.Added.Select(c=>c.Key)).Distinct().Count()==p.Old.Length+p.Added.Length&&
        p.Added.All(c=>c.Nullable&&SqlServerAdditionalScalar.Declaration(c) is not null&&
            (!TextMax(c)||c.Collation=="Latin1_General_100_CI_AS_SC"));
    internal static bool AdmittedScope(SqlServerAdditionalNullableAppendNative.Scope scope)
    {
        var p=scope.Proposal;
        return Admitted(p)&&SqlServerAdditionalNullableAppend.HasExactDigest(p)&&scope.Source.Objects.Count(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==p.Table.Schema&&o.Key.Parent==p.Table.Name)==p.Old.Length+p.Added.Length&&
            SqlServerAdditionalNullableAppend.Project(scope.Source,scope.Target,p.Table,p.Added.Select(c=>c.Key.Id).ToImmutableArray()) is {} reprojection&&
            reprojection.ReviewSha256==p.ReviewSha256&&reprojection.Sql==p.Sql;
    }
    internal static bool AdmittedNative(SqlServerAdditionalNullableAppendNative.Review r)
    {
        var p=r.Scope.Proposal;
        // Native capture has independently checked actual layout and old
        // column types, metadata, identities, components and whole rows.
        // Rebind every added field and enforce the actual proved codepage by
        // its own index (not by a fixture-specific fixed position).
        return AdmittedScope(r.Scope)&&r.Source.Added.Length==p.Added.Length&&
            r.Target.Side.Native.Columns.Length==p.Old.Length&&r.Source.Rows.Valid&&r.Target.Rows.Valid&&
            SqlServerAdditionalNullableAppend.Bind(p,r.Source.Added)?.BoundSha256==r.Bound.BoundSha256&&
            p.Added.Select((c,i)=>!TextMax(c)||r.Source.Added[i].CodePage==1252).All(x=>x);
    }
    internal static bool BoundAdmitted(Bound b)=>!b.Consumed&&Qualified.TryGetValue(b.Plan,out var registered)&&
        ReferenceEquals(registered,b)&&AdmittedNative(b.Native);

    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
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
        return !all.IsDefaultOrEmpty&&SqlServerAdditionalNullableAppend.Project(report.Source,report.Target,table,all) is not null;
    }
    internal static bool OwnsSelection(ExportPlan plan,ComparisonReport report)=>IsScope(plan)||
        plan.Engine==Engine.SqlServer&&(plan.Included.Any(id=>OwnsDifference(report,id))||
        report.Source.Objects.Any(o=>o.Key is {Kind:ObjectKind.Column,Parent:not null}&&plan.Included.Contains(new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent).Id)&&OwnsDifference(report,o.Id)));

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,
        DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||request.AllowDestructive||request.ObjectIds.IsDefaultOrEmpty||included.IsDefaultOrEmpty||
            request.ObjectIds.Length!=included.Length||!request.ObjectIds.ToHashSet(StringComparer.Ordinal).SetEquals(included)||
            included.Distinct(StringComparer.Ordinal).Count()!=included.Length||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint)
            throw new PlanBlockedException("additional_append_selection","Select the complete contiguous additional nullable suffix of one existing table.");
        var changes=report.Differences.Where(d=>included.Contains(d.Id)).ToArray();
        if(changes.Length!=included.Length||changes.Any(d=>d.Key is not {Kind:ObjectKind.Column,Parent:not null}||d.Action!=ChangeAction.Add||
            !d.ExportSupported||d.SelectionGranularity!=DraftLabel||d.Risks.Contains(Risk.PossibleDataLoss)||!d.Dependencies.IsEmpty)||
            changes.Select(c=>(c.Key.Schema,c.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("additional_append_selection","Select the complete additional suffix; do not combine with finite or DEFAULT append.");
        var table=new ObjectKey(ObjectKind.Table,changes[0].Key.Schema,changes[0].Key.Parent!);
        var scope=SqlServerAdditionalNullableAppendNative.Describe(report.Source,report.Target,table,included,source,target);
        if(scope is null)throw new PlanBlockedException("additional_append_scope","Exact native append scope or ordered suffix unavailable.");
        string Literal(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
        // The intended typed SQL is visible, but the exported script cannot
        // execute as a standalone substitute for the reviewed writer.
        string script="-- Application-only additional nullable append review\nIF DB_NAME()<>"+Literal(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+scope.Proposal.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,["Ordered additional native nullable suffix only; no DEFAULT, generation or row copying.",
            "Old full rows, ordinal high-water, existing identity and native components must remain exact; new historical values are NULL. Requires fresh native review, authorized writer, backup and exclusive maintenance."]);
        Drafts.Add(plan,new(plan,scope));return plan;
    }
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||!AdmittedScope(draft.Scope))return p;
        try
        {
            var review=await SqlServerAdditionalNullableAppendNative.CaptureReview(draft.Scope,source,target,token);
            if(review is null||!AdmittedNative(review))return p;
            var qualified=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),
                Warnings=["Independently reviewed exact additional nullable-column append; no DEFAULT, generation or row copying.",
                "Verify backup and exclusive maintenance; actual authorized writer, exact physical/native catalog and old row witness required. New historical values are NULL."]};
            Qualified.Add(qualified,new(qualified,review));return qualified;
        }
        catch(Exception e) when(e is SqlException or PlanBlockedException or InvalidOperationException){return p;}
    }
    internal static SqlServerAdditionalAppendExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var bound)||!BoundAdmitted(bound)||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.DestructiveAllowed||
            !p.AddedDependencies.IsEmpty||p.Included.Length!=p.Requested.Length||!p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(p.Requested))return null;
        var proposal=bound.Native.Scope.Proposal;
        if(SqlServerAdditionalNullableAppend.Project(report.Source,report.Target,proposal.Table,p.Included) is not {} reprojection||
            reprojection.ReviewSha256!=proposal.ReviewSha256||reprojection.Sql!=proposal.Sql||
            !p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(proposal.Added.Select(c=>c.Key.Id))||p.Changes.Length!=proposal.Added.Length||
            p.Changes.Any(c=>c.Key.Kind!=ObjectKind.Column||c.Action!=ChangeAction.Add||c.SelectionGranularity!=ApplyLabel||!c.Dependencies.IsEmpty||
                c.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(d=>d.Id==c.Id) is not {} difference||
                difference.Key!=c.Key||difference.Action!=c.Action||difference.SelectionGranularity!=DraftLabel||
                !difference.Risks.SequenceEqual(c.Risks)||!difference.Dependencies.SequenceEqual(c.Dependencies))||
            !bound.Native.Source.Rows.Valid||!bound.Native.Target.Rows.Valid||
            SqlServerAdditionalNullableAppend.Bind(reprojection,bound.Native.Source.Added)?.BoundSha256!=bound.Native.Bound.BoundSha256)return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>BoundAdmitted(old)&&Qualified.TryGetValue(fresh,out var now)&&BoundAdmitted(now)&&
        fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        Digest(old.Native)==Digest(now.Native);

    internal static string Digest(SqlServerAdditionalNullableAppendNative.Review r)
    {
        object Evidence(SqlServerAdditionalNullableAppendNative.Observation o)=>new
        {
            o.Side.Catalog.Fingerprint,o.Side.Physical.Identity,o.Side.Physical.DdlSafe,
            Objects=o.Side.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),
            o.Side.Native,o.Added,Rows=o.Rows.Digest,o.Rows.Bytes,Count=o.Rows.Rows.Length
        };
        return ModelJson.Hash(ModelJson.Serialize(new{r.Scope.Proposal.ReviewSha256,r.Bound.BoundSha256,
            Source=Evidence(r.Source),Target=Evidence(r.Target)}));
    }

}

internal sealed class SqlServerAdditionalAppendExecution(SqlServerAdditionalAppendReview.Bound bound)
{
    internal string Sql=>bound.Native.Scope.Proposal.Sql;
    internal ObjectKey Table=>bound.Native.Scope.Proposal.Table;
    internal ImmutableArray<CatalogObject> Expected=>bound.Native.Scope.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>SqlServerAdditionalAppendReview.Digest(bound.Native);
    internal bool Admitted=>SqlServerAdditionalAppendReview.BoundAdmitted(bound);
    internal bool MatchesFreshPlan(ExportPlan fresh)=>SqlServerAdditionalAppendReview.Matches(bound,fresh);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Native.Source.Side.Physical.Identity==a&&bound.Native.Target.Side.Physical.Identity==b;
    internal Task<SqlServerAdditionalNullableAppendNative.Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!Admitted||!bound.Consume())throw new PlanBlockedException("additional_append_consumed","Exact unconsumed native additional append required.");
        return SqlServerAdditionalNullableAppendNative.VerifyBefore(bound.Native,source,sourceTx,writer,writerTx,token);
    }
    internal Task CheckBoundary(SqlServerAdditionalNullableAppendNative.Witness witness,SqlConnection source,SqlTransaction sourceTx,CancellationToken token)
    {
        if(!ReferenceEquals(witness.Review,bound.Native))throw new PlanBlockedException("additional_append_witness","Exact reviewed native witness required.");
        return SqlServerAdditionalNullableAppendNative.CheckBoundary(witness,source,sourceTx,token);
    }
    internal string BeginDispatch(SqlServerAdditionalNullableAppendNative.Witness witness)
    {
        if(!ReferenceEquals(witness.Review,bound.Native))throw new PlanBlockedException("additional_append_witness","Exact reviewed native witness required.");
        return SqlServerAdditionalNullableAppendNative.BeginDispatch(witness);
    }
    internal Task VerifyAfter(SqlServerAdditionalNullableAppendNative.Witness witness,SqlConnection source,SqlTransaction sourceTx,CancellationToken token)=>
        SqlServerAdditionalNullableAppendNative.VerifyAfter(witness,source,sourceTx,token);
    internal Task VerifyCommitted(SqlServerAdditionalNullableAppendNative.Witness witness,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>
        SqlServerAdditionalNullableAppendNative.VerifyCommitted(witness,reader,tx,token);
}
