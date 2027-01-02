using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Distinct ordinary Web review for the independent typed native writer.
// Existing admitted finite string routes remain untouched; unsupported native
// observations never fall through into another writer. All new gates stay
// closed until their appropriate actual qualification is explicitly admitted.
internal static class SqlServerNativeWideningReview
{
    internal const string DraftLabel="Catalog-verified native widening (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server native widening";
    internal static bool PrecisionNativeGatePassed=>true;
    // The writer already recognizes the strict integer range containment,
    // but these additional pairs require independent native and Web receipts.
    internal static bool ExtraIntegerNativeGatePassed=>false;
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,ObjectKey Column,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,SqlServerNativeWideningWriter.Review native)
    {
        int consumed;
        internal ExportPlan Plan{get;}=plan;internal SqlServerNativeWideningWriter.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    internal static bool FirstScope(SqlServerClosedWideningContract.Proposal p)=>p.Before.RowFormat==SqlServerClosedWideningContract.RowFormat.ExactBytes||
        (p.Before.Column.Type.Kind,p.After.Column.Type.Kind) is (NativeScalarKind.SmallInt,NativeScalarKind.Int) or (NativeScalarKind.Int,NativeScalarKind.BigInt);
    internal static bool ExtraIntegerScope(SqlServerClosedWideningContract.Proposal p)=>
        (p.Before.Column.Type.Kind,p.After.Column.Type.Kind) is
            (NativeScalarKind.TinyInt,NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt) or
            (NativeScalarKind.SmallInt,NativeScalarKind.BigInt);
    internal static bool Admitted(SqlServerClosedWideningContract.Proposal p)=>SqlServerNativeWideningWriter.Scope(p)&&
        (FirstScope(p)?SqlServerNativeWideningWriter.NativeGatePassed:
            ExtraIntegerScope(p)?ExtraIntegerNativeGatePassed:
            p.Before.RowFormat is SqlServerClosedWideningContract.RowFormat.SqlDecimal or SqlServerClosedWideningContract.RowFormat.NativeTime or
                SqlServerClosedWideningContract.RowFormat.NativeLocalDateTime or SqlServerClosedWideningContract.RowFormat.NativeOffsetDateTime
            &&PrecisionNativeGatePassed);
    internal static SqlServerClosedWideningContract.Proposal? Candidate(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        var p=SqlServerClosedWideningContract.Analyze(source,target,column);
        if(p is null||!SqlServerNativeWideningWriter.Scope(p))return null;
        var a=source.Objects.SingleOrDefault(o=>o.Key==column);var b=target.Objects.SingleOrDefault(o=>o.Key==column);
        // Do not remove the already qualified older finite varchar/nvarchar
        // operation or change its existing review, native gates or SQL.
        return a is null||b is null||SqlServerFiniteWideningApply.Candidate(source,target,a,b,p.Table)?null:p;
    }
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&p.Included.Any(id=>
        report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key is {} k&&Candidate(report.Source,report.Target,k) is not null);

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
            throw new PlanBlockedException("native_widen_selection","Review exactly one typed widening with independent actual physical observations.");
        string esc(string v)=>"N'"+v.Replace("'","''",StringComparison.Ordinal)+"'";
        string script="-- Application-only exact native widening review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+p.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,selected,script,Warnings(p));Drafts.Add(plan,new(plan,report,request,delta.Key,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(SqlServerClosedWideningContract.Proposal p)=>p.Rewrite==SqlServerClosedWideningContract.RewriteClass.MayRewrite?
        ["Exact native type widening; physical heap rewrite may occur. Requires explicit physical rewrite confirmation, existing ALTER, SELECT and UPDATE, verified backup and exclusive maintenance.",
         "Preserve complete historical typed values and native metadata/identity; do not infer no physical rewrite from unchanged allocation identifiers."]:
        ["Exact native finite length widening; existing ALTER and SELECT, verified backup and exclusive maintenance required.",
         "Preserve complete native bytes and metadata/identity; unchanged allocation identifiers do not prove no physical rewrite."];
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
            var native=await SqlServerNativeWideningWriter.Capture(draft.Report,draft.Request,draft.Column,a,st,b,tt,token);
            if(native is null||!SqlServerDropExport.SameObservation(draft.Source,native.Source.Bound.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,native.Target.Bound.Physical)||
                native.Contract.Proposal.Sql!=proposal.Sql||native.Contract.Proposal.ExpectedTarget.Fingerprint!=proposal.ExpectedTarget.Fingerprint)return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(x=>x with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(proposal)};
            Qualified.Add(reviewed,new(reviewed,native));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }

    internal static SqlServerNativeWideningExecution? Prepare(ExportPlan p,ComparisonReport report)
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
            !SqlServerNativeWideningWriter.Same(native.Source,native.Source)||!SqlServerNativeWideningWriter.Same(native.Target,native.Target))return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>!old.Consumed&&Qualified.TryGetValue(fresh,out var next)&&!next.Consumed&&
        Admitted(old.Native.Contract.Proposal)&&fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        SqlServerNativeWideningWriter.Digest(old.Native)==SqlServerNativeWideningWriter.Digest(next.Native);
}

internal sealed class SqlServerNativeWideningExecution(SqlServerNativeWideningReview.Bound bound)
{
    internal ObjectKey Table=>bound.Native.Contract.Proposal.Table;
    internal string Sql=>bound.Native.Contract.Proposal.Sql;
    internal ImmutableArray<CatalogObject> Expected=>bound.Native.Contract.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>SqlServerNativeWideningWriter.Digest(bound.Native);
    internal bool RewriteRequired=>bound.Native.Contract.Proposal.Rewrite==SqlServerClosedWideningContract.RewriteClass.MayRewrite;
    internal bool MatchesPlan(ExportPlan p)=>SqlServerNativeWideningReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Native.Source.Bound.Identity==a&&bound.Native.Target.Bound.Identity==b;
    internal async Task<SqlServerNativeWideningWriter.Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        bool rewriteConfirmed,CancellationToken token)
    {
        if(!SqlServerNativeWideningReview.Admitted(bound.Native.Contract.Proposal)||rewriteConfirmed!=RewriteRequired||!bound.Consume())
            throw new PlanBlockedException("native_widen_consent","Exact unconsumed native review and physical rewrite confirmation required.");
        return await SqlServerNativeWideningWriter.VerifyBefore(bound.Native,source,st,writer,wt,rewriteConfirmed,token);
    }
    internal Task VerifyAfter(SqlServerNativeWideningWriter.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        SqlServerNativeWideningWriter.VerifyAfter(bound.Native,w,source,st,writer,wt,token);
    internal Task VerifyCommitted(SqlServerNativeWideningWriter.Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)=>
        SqlServerNativeWideningWriter.VerifyCommitted(bound.Native,w,read,tx,token);
}
