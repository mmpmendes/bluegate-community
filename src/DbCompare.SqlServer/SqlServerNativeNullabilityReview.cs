using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Distinct ordinary Web review for native direct nullability.
// Existing admitted integer and owner-reviewed ACL routes remain untouched; unsupported native
// observations never fall through into another writer. All new gates stay
// closed until their appropriate actual qualification is explicitly admitted.
internal static class SqlServerNativeNullabilityReview
{
    internal const string DraftLabel="Catalog-verified native direct nullability (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server native direct nullability";
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,ObjectKey Column,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,SqlServerNativeDirectNullability.Review native)
    {
        int consumed;
        internal ExportPlan Plan{get;}=plan;internal SqlServerNativeDirectNullability.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    internal static bool Admitted(SqlServerDirectNullabilityContract.Proposal p)=>SqlServerNativeDirectNullability.NativeGatePassed&&
        p.SourceAcl.Profile==SqlServerDirectNullabilityContract.AclProfile.Ordinary&&p.TargetAcl.Profile==SqlServerDirectNullabilityContract.AclProfile.Ordinary&&p.PreservedComponents.All(c=>c.Kind==ObjectKind.Column);
    internal static SqlServerDirectNullabilityContract.Proposal? Candidate(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        if(column.Kind!=ObjectKind.Column||column.Parent is null)return null;
        var p=SqlServerDirectNullabilityContract.Analyze(source,target,column);
        if(p is null||p.SourceAcl.Profile!=SqlServerDirectNullabilityContract.AclProfile.Ordinary||
            p.TargetAcl.Profile!=SqlServerDirectNullabilityContract.AclProfile.Ordinary||p.PreservedComponents.Any(c=>c.Kind!=ObjectKind.Column))return null;
        // Pure recognition only: an existing ordinary legacy integer path
        // retains its original physical guard, labels and application logic.
        // Explicit ACL owner-reviewed, fill and reconstruction stay separate.
        var kind=p.Before.Single(c=>c.Key==column).Type.Kind;
        return (kind is NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt)&&
            SqlServerNullabilityExport.Build(source,target,_=>"-- legacy logical recognition").ContainsKey(column.Id)?null:p;
    }
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&report.Source.Objects.Any(o=>o.Key is {Kind:ObjectKind.Column,Parent:not null}&&
        (p.Included.Contains(o.Id)||p.Included.Contains(new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent).Id))&&
        Candidate(report.Source,report.Target,o.Key) is not null);

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            request.AllowDestructive||selected is not [var id]||!request.ObjectIds.SequenceEqual(selected)||
            report.Differences.SingleOrDefault(d=>d.Id==id) is not {Action:ChangeAction.Change,ExportSupported:true,SelectionGranularity:DraftLabel} delta||
            !delta.Dependencies.IsEmpty||delta.Risks.Contains(Risk.PossibleDataLoss)||
            Candidate(report.Source,report.Target,delta.Key) is not {} p||
            source is not {Identity:not null,DdlSafe:true}||target is not {Identity:not null,DdlSafe:true}||
            !SqlServerDropExport.Distinct(source.Identity,target.Identity)||!source.Objects.ContainsKey(p.Table.Id)||!target.Objects.ContainsKey(p.Table.Id))
            throw new PlanBlockedException("native_direct_nullability_selection","Review exactly one direct native NULL/NOT NULL change with independent actual physical observations.");
        string esc(string v)=>"N'"+v.Replace("'","''",StringComparison.Ordinal)+"'";
        string script="-- Application-only exact direct nullability review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+p.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,selected,script,Warnings(p));Drafts.Add(plan,new(plan,report,request,delta.Key,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(SqlServerDirectNullabilityContract.Proposal p)=>[
        p.RequiresNoHistoricalNulls?"Direct NOT NULL: existing NULL values prevent this operation. No values will be filled or modified; existing ALTER, SELECT and UPDATE permissions required.":
        "Direct NULL relaxation: existing values are preserved; future NULL values become permitted. Existing ALTER and SELECT permissions required.",
        "Exact existing native type, no DEFAULT, no reconstruction or source row copy. Verified backup and exclusive maintenance required."
    ];
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||
            Candidate(draft.Report.Source,draft.Report.Target,draft.Column) is not {} proposal||!Admitted(proposal))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var native=await SqlServerNativeDirectNullability.Capture(draft.Report,draft.Request,draft.Column,a,st,b,tt,token);
            if(native is null||!SqlServerDropExport.SameObservation(draft.Source,native.Source.Acl.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,native.Target.Acl.Physical)||
                native.Contract.Proposal.Sql!=proposal.Sql||native.Contract.Proposal.ExpectedTarget.Fingerprint!=proposal.ExpectedTarget.Fingerprint)return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(x=>x with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(proposal)};
            Qualified.Add(reviewed,new(reviewed,native));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }

    internal static SqlServerNativeNullabilityExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var bound)||bound.Consumed||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var selected]||
            selected.Action!=ChangeAction.Change||selected.Key.Id!=id||selected.SelectionGranularity!=ApplyLabel||!selected.Dependencies.IsEmpty||
            selected.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(d=>d.Id==id) is not {Action:ChangeAction.Change,SelectionGranularity:DraftLabel} d||
            d.Key!=selected.Key||!d.Risks.SequenceEqual(selected.Risks)||!d.Dependencies.SequenceEqual(selected.Dependencies)||
            Candidate(report.Source,report.Target,selected.Key) is not {} proposal||!Admitted(proposal))return null;
        var native=bound.Native;
        if(proposal.Sql!=native.Contract.Proposal.Sql||proposal.ExpectedTarget.Fingerprint!=native.Contract.Proposal.ExpectedTarget.Fingerprint||
            !SqlServerNativeDirectNullability.Same(native.Source,native.Source)||!SqlServerNativeDirectNullability.Same(native.Target,native.Target))return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>!old.Consumed&&Qualified.TryGetValue(fresh,out var next)&&!next.Consumed&&
        Admitted(old.Native.Contract.Proposal)&&fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        SqlServerNativeDirectNullability.Digest(old.Native)==SqlServerNativeDirectNullability.Digest(next.Native);
}

internal sealed class SqlServerNativeNullabilityExecution(SqlServerNativeNullabilityReview.Bound bound)
{
    internal ObjectKey Table=>bound.Native.Contract.Proposal.Table;
    internal ObjectKey Column=>bound.Native.Contract.Proposal.Column;
    internal string Sql=>bound.Native.Contract.Proposal.Sql;
    internal ImmutableArray<CatalogObject> Expected=>bound.Native.Contract.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>SqlServerNativeDirectNullability.Digest(bound.Native);
    internal bool Tightening=>bound.Native.Contract.Proposal.RequiresNoHistoricalNulls;
    internal bool MatchesPlan(ExportPlan p)=>SqlServerNativeNullabilityReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Native.Source.Acl.Physical.Identity==a&&bound.Native.Target.Acl.Physical.Identity==b;
    internal async Task<SqlServerNativeDirectNullability.Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        if(!SqlServerNativeNullabilityReview.Admitted(bound.Native.Contract.Proposal)||!bound.Consume())
            throw new PlanBlockedException("native_direct_nullability_review","Exact unconsumed direct nullability review required.");
        return await SqlServerNativeDirectNullability.VerifyBefore(bound.Native,source,st,writer,wt,token);
    }
    internal async Task CheckBoundary(SqlServerNativeDirectNullability.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var r=bound.Native;var p=r.Contract.Proposal;
        if(!ReferenceEquals(w.Review,r)||w.Writer!=writer||w.Transaction!=wt||st.Connection!=source||w.Verified is not null)
            throw new PlanBlockedException("native_direct_nullability_witness","Exact locked native direct nullability witness required.");
        var a=await SqlServerNativeDirectNullability.Read(source,st,p,r.SourceCatalog,p.After,token);
        var b=await SqlServerNativeDirectNullability.Read(writer,wt,p,r.TargetCatalog,p.Before,token);
        var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,p,false,true,token);
        if(!SqlServerNativeDirectNullability.Same(r.Source,a)||b is null||b.PhysicalInventory!=r.Target.PhysicalInventory||
            !SqlServerDirectNullabilityContract.WriterMatches(r.Contract,b.Acl)||!SqlServerNativeDirectNullability.SameRows(p.Before,w.Rows,rows))
            throw new PlanBlockedException("native_direct_nullability_boundary","Exact source, native target, permissions or historical values changed before direct ALTER.");
    }
    internal Task VerifyAfter(SqlServerNativeDirectNullability.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        SqlServerNativeDirectNullability.VerifyAfter(bound.Native,w,source,st,writer,wt,token);
    internal Task VerifyCommitted(SqlServerNativeDirectNullability.Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)=>
        SqlServerNativeDirectNullability.VerifyCommitted(bound.Native,w,read,tx,token);
}
