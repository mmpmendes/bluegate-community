using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Separate atomic mixed suffix review. Never downgrade a recognized local
// group into independent generic ADD or one-column DEFAULT operations.
internal static class SqlServerMultiDefaultAppendReview
{
    internal const string DraftLabel="Catalog-verified ordered mixed DEFAULT append (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server ordered mixed DEFAULT append";
    internal sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,ObjectKey Table,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,SqlServerMultiDefaultAppend.Review review)
    {
        int consumed;
        internal ExportPlan Plan{get;}=plan;internal SqlServerMultiDefaultAppend.Review Review{get;}=review;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();
    internal static Dictionary<string,SqlServerMultiDefaultAppend.Proposal> Candidates(CatalogSnapshot source,CatalogSnapshot target)
    {
        var output=new Dictionary<string,SqlServerMultiDefaultAppend.Proposal>(StringComparer.Ordinal);
        if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer)return output;
        var existing=target.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var table in source.Objects.Where(o=>o.Key.Kind==ObjectKind.Table&&existing.Contains(o.Id)))
        {
            var selected=source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Key.Schema&&o.Key.Parent==table.Key.Name&&!existing.Contains(o.Id))
                .Select(o=>o.Id).ToImmutableArray();
            if(selected.Length>=2&&SqlServerMultiDefaultAppend.Project(source,target,table.Key,selected) is {} candidate)output.Add(table.Id,candidate);
        }
        return output;
    }
    internal static bool IsScope(ExportPlan plan)=>Drafts.TryGetValue(plan,out _)||Qualified.TryGetValue(plan,out _)||
        plan.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan plan,ComparisonReport report)=>IsScope(plan)||plan.Engine==Engine.SqlServer&&
        Candidates(report.Source,report.Target).Values.Any(p=>plan.Included.Any(id=>p.ExpectedSelected.Any(x=>x.Id==id)));

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            request.AllowDestructive||included.IsDefaultOrEmpty||included.Length!=request.ObjectIds.Length||
            included.Distinct(StringComparer.Ordinal).Count()!=included.Length||!included.ToHashSet(StringComparer.Ordinal).SetEquals(request.ObjectIds)||
            source is not {Identity:not null,DdlSafe:true}||target is not {Identity:not null,DdlSafe:true}||!SqlServerDropExport.Distinct(source.Identity,target.Identity))
            throw new PlanBlockedException("multi_default_selection","Review only the exact contiguous ordinal prefix of one mixed DEFAULT suffix.");
        var changes=report.Differences.Where(c=>included.Contains(c.Id)).ToArray();
        if(changes.Length!=included.Length||changes.Any(d=>d.Key is not{Kind:ObjectKind.Column,Parent:not null}||d.Action!=ChangeAction.Add||!d.ExportSupported||
            d.SelectionGranularity!=DraftLabel||!d.Dependencies.IsEmpty||d.Risks.Contains(Risk.PossibleDataLoss))||
            changes.Select(x=>(x.Key.Schema,x.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("multi_default_selection","Do not combine a mixed DEFAULT group with other objects, skip the first native ordinal, or select named constraints separately.");
        var table=new ObjectKey(ObjectKind.Table,changes[0].Key.Schema,changes[0].Key.Parent!);
        var p=SqlServerMultiDefaultAppend.Project(report.Source,report.Target,table,included);
        if(p is null||!source.Objects.ContainsKey(table.Id)||!target.Objects.ContainsKey(table.Id))
            throw new PlanBlockedException("multi_default_scope","Exact logical suffix or actual physical observations unavailable.");
        string esc(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
        var script="-- Application-only exact ordered mixed DEFAULT append review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+p.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,Warnings(p));
        Drafts.Add(plan,new(plan,report,request,table,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(SqlServerMultiDefaultAppend.Proposal p)=>[
        "Exact ordered atomic append. Nullable named DEFAULT columns retain historical NULL; required columns expose their exact reviewed literal. No WITH VALUES and no copying source rows.",
        p.RequiresHistoricalConfirmation?"Confirm the exact complete historical row and required-cell counts and each typed literal. Physical changes may occur; verify backup, maintenance, time and space.":"All new historical values are NULL; named DEFAULTs only affect future omitted values.",
        "Retain old complete tuples, actual physical identity/allocation/native components and permissions. Any metadata, identity or reviewed-data change requires a new comparison."
    ];
    internal static async Task<ExportPlan> Qualify(ExportPlan plan,string source,string target,CancellationToken token)
    {
        if(!SqlServerMultiDefaultAppend.NativeGatePassed||!Drafts.TryGetValue(plan,out var draft)||!ReferenceEquals(plan,draft.Plan))return plan;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var review=await SqlServerMultiDefaultAppend.Capture(draft.Report,draft.Request,draft.Table,a,st,b,tt,token);
            if(review is null||!SqlServerMultiDefaultAppend.WebQualified(review.Proposal)||!SqlServerDropExport.SameObservation(draft.Source,review.Source.Native.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,review.Target.Native.Physical))return plan;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=plan with{Changes=plan.Changes.Select(d=>d with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(review.Proposal)};
            Qualified.Add(reviewed,new(reviewed,review));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return plan;}
    }
    internal static SqlServerMultiDefaultAppendExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var bound)||!SqlServerMultiDefaultAppend.WebQualified(bound.Review.Proposal)||bound.Consumed||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included.Length!=p.Requested.Length||!p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(p.Requested)||
            p.Changes.Length!=p.Included.Length||p.Changes.Any(c=>c.Action!=ChangeAction.Add||c.Key.Kind!=ObjectKind.Column||c.SelectionGranularity!=ApplyLabel||
                !c.Dependencies.IsEmpty||c.Risks.Contains(Risk.PossibleDataLoss)||
                report.Differences.SingleOrDefault(d=>d.Id==c.Id) is not{SelectionGranularity:DraftLabel,Action:ChangeAction.Add} d||
                d.Key!=c.Key||!d.Dependencies.SequenceEqual(c.Dependencies)||!d.Risks.SequenceEqual(c.Risks)))return null;
        var original=bound.Review.Proposal;
        var projected=SqlServerMultiDefaultAppend.Project(report.Source,report.Target,original.Table,p.Included);
        if(projected is null||projected.Digest!=original.Digest||projected.Sql!=original.Sql||
            projected.ExpectedTarget.Fingerprint!=original.ExpectedTarget.Fingerprint)return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>SqlServerMultiDefaultAppend.WebQualified(old.Review.Proposal)&&!old.Consumed&&
        Qualified.TryGetValue(fresh,out var now)&&!now.Consumed&&fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        old.Review.Digest==now.Review.Digest&&old.Review.Historical.ConfirmationSha256==now.Review.Historical.ConfirmationSha256;
}

internal sealed record SqlServerMultiDefaultEffectItem(string Column,string? FutureDefaultSql,string HistoricalValueSql,bool HistoricalNull);
internal sealed class SqlServerMultiDefaultAppendExecution(SqlServerMultiDefaultAppendReview.Bound bound)
{
    internal ObjectKey Table=>bound.Review.Proposal.Table;
    internal string Sql=>bound.Review.Proposal.Sql;
    internal string EvidenceSha256=>bound.Review.Digest;
    internal string EffectSha256=>bound.Review.Historical.ConfirmationSha256;
    internal int HistoricalRows=>bound.Review.Historical.Before.RowCount;
    internal long RequiredHistoricalCells=>bound.Review.Historical.RequiredHistoricalCells;
    internal bool RequiresHistoricalConfirmation=>bound.Review.Proposal.RequiresHistoricalConfirmation;
    internal ImmutableArray<CatalogObject> Expected=>bound.Review.Proposal.ExpectedSelected;
    internal ImmutableArray<SqlServerMultiDefaultEffectItem> Effects=>bound.Review.Proposal.Added.Select(x=>
        new SqlServerMultiDefaultEffectItem(x.Column.Key.DisplayName,x.Literal?.Sql,x.Column.Nullable?"NULL":x.Literal!.Sql,x.Column.Nullable)).ToImmutableArray();
    internal string? Effect=>RequiresHistoricalConfirmation?
        "Nas "+HistoricalRows.ToString(CultureInfo.InvariantCulture)+" linhas históricas revistas, as novas colunas obrigatórias terão "+
        RequiredHistoricalCells.ToString(CultureInfo.InvariantCulture)+" células com os literais confirmados: "+
        string.Join("; ",Effects.Where(x=>!x.HistoricalNull).Select(x=>x.Column+" = "+x.HistoricalValueSql))+
        ". Todas as novas colunas nullable mantêm NULL nas linhas existentes. As linhas antigas não são copiadas da origem e a revisão vincula os seus valores.":null;
    internal bool MatchesPlan(ExportPlan p)=>SqlServerMultiDefaultAppendReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Review.Source.Native.Physical.Identity==a&&bound.Review.Target.Native.Physical.Identity==b;
    internal bool Accepts(string? effect,bool confirmed)=>effect==Effect&&confirmed==RequiresHistoricalConfirmation;
    internal async Task<SqlServerMultiDefaultAppend.Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        string? effect,bool confirmed,CancellationToken token)
    {
        if(!SqlServerMultiDefaultAppend.WebQualified(bound.Review.Proposal)||!Accepts(effect,confirmed)||!bound.Consume())
            throw new PlanBlockedException("multi_default_consent","Exact unconsumed mixed DEFAULT review and historical effect confirmation required.");
        var r=bound.Review;
        return await SqlServerMultiDefaultAppend.VerifyBefore(r,new(r.Historical.ConfirmationSha256,HistoricalRows,RequiredHistoricalCells,true,confirmed,true,true,r.Digest),
            source,st,writer,wt,token);
    }
    internal Task VerifyAfter(SqlServerMultiDefaultAppend.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        SqlServerMultiDefaultAppend.VerifyAfter(bound.Review,w,source,st,writer,wt,token);
    internal Task VerifyCommitted(SqlServerMultiDefaultAppend.Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)=>
        SqlServerMultiDefaultAppend.VerifyCommitted(bound.Review,w,read,tx,token);
}
