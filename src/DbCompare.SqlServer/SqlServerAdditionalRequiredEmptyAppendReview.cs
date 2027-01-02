using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using N=DbCompare.SqlServer.SqlServerAdditionalRequiredEmptyAppend;
using A=DbCompare.SqlServer.SqlServerAdditionalNullableAppend;
namespace DbCompare.SqlServer;

// Typed Web route. Catalog ownership is independent of the admission gate;
// unsupported/live-nonempty required suffixes cannot fall back to generic DDL.
internal static class SqlServerAdditionalRequiredEmptyAppendReview
{
    internal const string DraftLabel="Catalog-verified SQL Server additional native required append on empty table (application-only review)";
    // Finite append has independent native and Web evidence. MAX retains
    // separate gates for the observed narrow native layout and Web qualification.
    internal static bool WebQualified=>true;
    internal static bool MaxLayoutNativeQualified=>false;
    internal static bool MaxLayoutWebQualified=>false;
    internal const string ApplyLabel="Independently reviewed SQL Server additional native required append on empty table";
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,N.Scope Scope);
    internal sealed class Bound(ExportPlan plan,N.Review native)
    {
        private int consumed;
        internal ExportPlan Plan{get;}=plan;
        internal N.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    private static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    private static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsDifference(ComparisonReport report,string id)
    {
        var selected=report.Source.Objects.SingleOrDefault(o=>o.Id==id);
        if(selected?.Key is not {Kind:ObjectKind.Column,Parent:not null} key||report.Target.Objects.Any(o=>o.Id==id))return false;
        var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
        var targetIds=report.Target.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        var all=report.Source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Schema&&o.Key.Parent==table.Name&&!targetIds.Contains(o.Id))
            .Select(o=>o.Id).ToImmutableArray();
        return !all.IsDefaultOrEmpty&&A.ProjectRequiredEmpty(report.Source,report.Target,table,all) is not null;
    }
    internal static bool OwnsSelection(ExportPlan plan,ComparisonReport report)=>IsScope(plan)||
        plan.Engine==Engine.SqlServer&&(plan.Included.Any(id=>OwnsDifference(report,id))||
        report.Source.Objects.Any(o=>o.Key is {Kind:ObjectKind.Column,Parent:not null}&&plan.Included.Contains(new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent).Id)&&OwnsDifference(report,o.Id)));
    static ImmutableArray<string> Warnings(A.Proposal p)=>[
        "Direct NOT NULL suffix without DEFAULT: target must be genuinely empty at review and again under the exact serializable writer lock. No historical row will be filled, copied or deleted.",
        "Select the complete contiguous suffix. Every prior native column, physical identity, key/index/allocator and unaffected object must remain exact. Existing ALTER and SELECT permissions, verified backup and exclusive maintenance required.",
        p.Added.Any(c=>c.IsMax)?
        (N.ObservedMaxEffectScope(p)?
        "The exact triple MAX reference observed one new LOB and one new ROW_OVERFLOW allocation in the original heap/partition/filegroup, all old identities retained. Typed native and normal Web qualification are separate; any different effect fails closed.":
        "This MAX suffix is outside the independently observed triple shape and remains closed; no allocation effect is inferred.") :
        "Additional finite scalar suffix requires exact retention of the old native allocation inventory. No claim of absence of a physical rewrite."];
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||request.AllowDestructive||request.ObjectIds.IsDefaultOrEmpty||included.IsDefaultOrEmpty||
            request.ObjectIds.Length!=included.Length||!request.ObjectIds.ToHashSet(StringComparer.Ordinal).SetEquals(included)||
            included.Distinct(StringComparer.Ordinal).Count()!=included.Length||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint)
            throw new PlanBlockedException("additional_required_empty_selection","Select the complete required suffix of one existing table.");
        var changes=report.Differences.Where(d=>included.Contains(d.Id)).ToArray();
        if(changes.Length!=included.Length||changes.Any(d=>d.Key is not {Kind:ObjectKind.Column,Parent:not null}||d.Action!=ChangeAction.Add||
            !d.ExportSupported||d.SelectionGranularity!=DraftLabel||d.Risks.Contains(Risk.PossibleDataLoss)||!d.Dependencies.IsEmpty)||
            changes.Select(c=>(c.Key.Schema,c.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("additional_required_empty_selection","Select only the complete required suffix; no DEFAULT or other operation.");
        var table=new ObjectKey(ObjectKind.Table,changes[0].Key.Schema,changes[0].Key.Parent!);
        var scope=N.Describe(report.Source,report.Target,table,included,source,target);
        if(scope is null)throw new PlanBlockedException("additional_required_empty_scope","Exact ordinary required suffix or physical evidence unavailable.");
        string Literal(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
        string script="-- Application-only additional native required empty append review\nIF DB_NAME()<>"+Literal(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+scope.Proposal.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,Warnings(scope.Proposal));
        Drafts.Add(plan,new(plan,report,request,scope));return plan;
    }
    // The native proof must be registered, complete, exact and unconsumed.
    internal static bool Admitted(N.Review native)=>N.NativeGatePassed&&WebQualified&&N.Empty(native.Target.EmptyRows)&&
        !native.Scope.Proposal.Added.IsDefaultOrEmpty&&native.Scope.Proposal.Added.All(c=>!c.Nullable)&&
        (!native.Scope.Proposal.Added.Any(c=>c.IsMax)||(MaxLayoutNativeQualified&&MaxLayoutWebQualified&&N.ExactMaxNativeLayout(native.Scope.Proposal,native.Source.Layout,native.Source.Added)))&&
        native.Source.Graph.Catalog.Fingerprint==native.Scope.Source.Fingerprint&&native.Target.Graph.Catalog.Fingerprint==native.Scope.Target.Fingerprint&&
        SqlServerDropExport.SameObservation(native.Scope.SourcePhysical,native.Source.Graph.Physical)&&
        SqlServerDropExport.SameObservation(native.Scope.TargetPhysical,native.Target.Graph.Physical)&&
        native.Source.Layout.Valid&&native.Target.Layout.Valid&&native.Target.Layout.Units.Length==1&&native.Target.Layout.Units[0].Type==1&&
        N.Describe(native.Scope.Source,native.Scope.Target,native.Scope.Proposal.Table,native.Scope.Proposal.Added.Select(c=>c.Key.Id).ToImmutableArray(),
            native.Scope.SourcePhysical,native.Scope.TargetPhysical)?.Proposal.ReviewSha256==native.Scope.Proposal.ReviewSha256&&
        A.BindRequiredEmpty(native.Scope.Proposal,native.Source.Added)?.BoundSha256==native.Bound.BoundSha256;
    internal static bool BoundAdmitted(Bound b)=>!b.Consumed&&Qualified.TryGetValue(b.Plan,out var registered)&&ReferenceEquals(registered,b)&&Admitted(b.Native);
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!N.NativeGatePassed||!WebQualified||!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||
            draft.Scope.Proposal.Added.Any(c=>c.IsMax)&&!(MaxLayoutNativeQualified&&MaxLayoutWebQualified&&N.ObservedMaxEffectScope(draft.Scope.Proposal)))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var native=await N.Capture(draft.Scope,a,st,b,tt,token);
            if(native is null||!Admitted(native))return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),
                Warnings=Warnings(native.Scope.Proposal).Add("The actual complete native target count was zero at review. This observation does not replace the locked execution recheck.")};
            Qualified.Add(reviewed,new(reviewed,native));return reviewed;
        }
        catch(Exception e) when(e is SqlException or PlanBlockedException or InvalidOperationException){return p;}
    }
    internal static SqlServerAdditionalRequiredEmptyAppendExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var bound)||!BoundAdmitted(bound)||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.Included.Length!=p.Requested.Length||!p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(p.Requested))return null;
        var proposal=bound.Native.Scope.Proposal;
        if(A.ProjectRequiredEmpty(report.Source,report.Target,proposal.Table,p.Included) is not {} fresh||
            fresh.ReviewSha256!=proposal.ReviewSha256||fresh.Sql!=proposal.Sql||
            !p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(proposal.Added.Select(c=>c.Key.Id))||
            p.Changes.Length!=proposal.Added.Length||p.Changes.Any(c=>c.Key.Kind!=ObjectKind.Column||c.Action!=ChangeAction.Add||
                c.SelectionGranularity!=ApplyLabel||!c.Dependencies.IsEmpty||c.Risks.Contains(Risk.PossibleDataLoss)||
                report.Differences.SingleOrDefault(d=>d.Id==c.Id) is not {} delta||delta.Key!=c.Key||delta.Action!=c.Action||
                delta.SelectionGranularity!=DraftLabel||!delta.Risks.SequenceEqual(c.Risks)||!delta.Dependencies.SequenceEqual(c.Dependencies)))return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>BoundAdmitted(old)&&Qualified.TryGetValue(fresh,out var now)&&BoundAdmitted(now)&&
        fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&N.Digest(old.Native)==N.Digest(now.Native);
}
internal sealed class SqlServerAdditionalRequiredEmptyAppendExecution(SqlServerAdditionalRequiredEmptyAppendReview.Bound bound)
{
    internal string Sql=>bound.Native.Scope.Proposal.Sql;
    internal ObjectKey Table=>bound.Native.Scope.Proposal.Table;
    internal ImmutableArray<CatalogObject> Expected=>bound.Native.Scope.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>N.Digest(bound.Native);
    internal string PhysicalEffect=>bound.Native.Scope.Proposal.Added.Any(c=>c.IsMax)?"sql16_empty_required_add_lob_and_row_overflow_units_v2":"sql16_empty_required_preserve_allocation_units_v1";
    internal long HistoricalRows=>bound.Native.Target.EmptyRows??throw new InvalidOperationException("Exact empty target unavailable.");
    internal bool Admitted=>SqlServerAdditionalRequiredEmptyAppendReview.BoundAdmitted(bound);
    internal bool MatchesFreshPlan(ExportPlan p)=>SqlServerAdditionalRequiredEmptyAppendReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Native.Source.Graph.Physical.Identity==a&&bound.Native.Target.Graph.Physical.Identity==b;
    internal Task<N.Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        if(!Admitted||!bound.Consume())throw new PlanBlockedException("additional_required_empty_review","Exact unconsumed native empty table review required.");
        return N.VerifyBefore(bound.Native,source,st,writer,wt,token);
    }
    internal Task<string> BeginDispatch(N.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        N.BeginDispatch(bound.Native,w,source,st,writer,wt,token);
    internal Task VerifyAfter(N.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        N.VerifyAfter(bound.Native,w,source,st,writer,wt,token);
    internal Task VerifyCommitted(N.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>N.VerifyCommitted(bound.Native,w,reader,tx,token);
    internal Task VerifyRollbackAfterFailure(N.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>N.VerifyRollbackAfterFailure(bound.Native,w,reader,tx,token);
}
