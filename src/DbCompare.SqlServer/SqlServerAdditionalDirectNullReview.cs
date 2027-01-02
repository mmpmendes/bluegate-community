using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using D=DbCompare.SqlServer.SqlServerAdditionalDirectNullability;

namespace DbCompare.SqlServer;

// Closed normal Web route for the independent additional-scalar direct
// contract. A native qualification of another family or existing finite
// direct nullability does not confer admission. No generic SQL fallback.
internal static class SqlServerAdditionalDirectNullReview
{
    internal const string DraftLabel="Catalog-verified additional native direct nullability (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server additional native direct nullability";
    internal static bool WebQualified(D.Proposal p)=>p.Before.Kind is SqlServerAdditionalScalar.Kind.Real or SqlServerAdditionalScalar.Kind.Float53 or
        SqlServerAdditionalScalar.Kind.Money or SqlServerAdditionalScalar.Kind.SmallMoney or SqlServerAdditionalScalar.Kind.DateTime or SqlServerAdditionalScalar.Kind.SmallDateTime or
        SqlServerAdditionalScalar.Kind.VarCharMax or SqlServerAdditionalScalar.Kind.NVarCharMax or SqlServerAdditionalScalar.Kind.VarBinaryMax;
    // MAX direct effects were independently proved for tighten and relax.
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,ObjectKey Column,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,D.Review review)
    {
        int consumed;internal ExportPlan Plan{get;}=plan;internal D.Review Review{get;}=review;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&report.Source.Objects.Any(o=>o.Key is {Kind:ObjectKind.Column,Parent:not null}&&
        (p.Included.Contains(o.Id)||p.Included.Contains(new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent).Id))&&D.Analyze(report.Source,report.Target,o.Key)is not null);
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||request.AllowDestructive||request.IncludeDependencies||
            selected is not [var id]||!request.ObjectIds.SequenceEqual(selected)||report.Differences.SingleOrDefault(d=>d.Id==id)is not{Action:ChangeAction.Change,ExportSupported:true,SelectionGranularity:DraftLabel} delta||
            !delta.Dependencies.IsEmpty||delta.Risks.Contains(Risk.PossibleDataLoss)||D.Analyze(report.Source,report.Target,delta.Key)is not {} p||
            source is not {Identity:not null,DdlSafe:true}||target is not {Identity:not null,DdlSafe:true}||!SqlServerDropExport.Distinct(source.Identity,target.Identity)||!source.Objects.ContainsKey(p.Table.Id)||!target.Objects.ContainsKey(p.Table.Id))
            throw new PlanBlockedException("additional_direct_selection","Review one exact additional native direct nullability change with independent actual physical observations.");
        string esc(string v)=>"N'"+v.Replace("'","''",StringComparison.Ordinal)+"'";
        var script="-- Application-only exact additional native direct nullability review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+p.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,selected,script,Warnings(p));Drafts.Add(plan,new(plan,report,request,delta.Key,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(D.Proposal p)=>[
        p.Tighten?"Direct NOT NULL: existing NULL values prevent this operation. No values will be filled or modified. Existing ordinary ALTER, SELECT and UPDATE required.":
            "Direct NULL relaxation: historical values unchanged; future NULL permitted. Existing ordinary ALTER and SELECT required.",
        p.PhysicalEffectRequired?D.OverflowWarning+" Exact same scalar type, collation, ordinal and ACL/roles retained. Verified backup and exclusive maintenance required.":
            "Exact same native scalar type, collation, ordinal, all native value bytes, heap/partition/allocation identities and ACL/roles retained. No DEFAULT, data copy, reconstruction or conversion. Verified backup and exclusive maintenance required."
    ];
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||D.Analyze(draft.Report.Source,draft.Report.Target,draft.Column)is not {} proposal||!WebQualified(proposal))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var review=await D.Capture(draft.Report,draft.Request,draft.Column,a,st,b,tt,token);
            if(review is null||proposal.PhysicalEffectRequired!=(review.Physical is not null)||!SqlServerDropExport.SameObservation(draft.Source,review.Source.Graph.Physical)||!SqlServerDropExport.SameObservation(draft.Target,review.Target.Graph.Physical)||
                proposal.Sql!=review.Proposal.Sql||proposal.ExpectedTarget.Fingerprint!=review.Proposal.ExpectedTarget.Fingerprint)return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(x=>x with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(proposal)};
            Qualified.Add(reviewed,new(reviewed,review));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }
    internal static bool BoundAdmitted(Bound bound)=>!bound.Consumed&&Qualified.TryGetValue(bound.Plan,out var registered)&&ReferenceEquals(registered,bound)&&WebQualified(bound.Review.Proposal)&&bound.Review.Proposal.PhysicalEffectRequired==(bound.Review.Physical is not null);
    internal static bool Matches(Bound old,ExportPlan fresh)=>BoundAdmitted(old)&&Qualified.TryGetValue(fresh,out var next)&&BoundAdmitted(next)&&fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&old.Review.Digest==next.Review.Digest;
    internal static SqlServerNativeNullabilityExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var bound)||!BoundAdmitted(bound)||!ReferenceEquals(bound.Plan,p)||p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||p.DependenciesAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var selected]||selected.Action!=ChangeAction.Change||selected.Key.Id!=id||selected.SelectionGranularity!=ApplyLabel||!selected.Dependencies.IsEmpty||selected.Risks.Contains(Risk.PossibleDataLoss)||
            report.Differences.SingleOrDefault(d=>d.Id==id)is not {SelectionGranularity:DraftLabel,Action:ChangeAction.Change} delta||delta.Key!=selected.Key||!delta.Risks.SequenceEqual(selected.Risks)||!delta.Dependencies.SequenceEqual(selected.Dependencies)||
            D.Analyze(report.Source,report.Target,selected.Key)is not {} proposal||!WebQualified(proposal)||proposal.Sql!=bound.Review.Proposal.Sql||proposal.ExpectedTarget.Fingerprint!=bound.Review.Proposal.ExpectedTarget.Fingerprint)return null;
        var native=bound.Review;
        if(!D.Same(native.Source,native.Source)||!D.Same(native.Target,native.Target))return null;
        return SqlServerNativeNullabilityExecution.Additional(bound);
    }
}
