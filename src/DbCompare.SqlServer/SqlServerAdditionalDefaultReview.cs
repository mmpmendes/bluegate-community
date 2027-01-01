using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

namespace DbCompare.SqlServer;

// Independent closed native additional native DEFAULT route. The existing qualified
// generic SET, positive nullable/required ADD and positive bigint replacement
// remain available on their original paths. This route owns only the wider
// typed single-column shape, with actual review and no generic fallback.
internal static class SqlServerAdditionalDefaultReview
{
    // Independent Web admissions; the closed native qualifier remains
    // executable only in its guarded disposable driver. Native evidence for
    // one operation does not admit the other or unproven scalar families.
    internal static bool RequiredWebQualified=>false;
    internal static bool NullableWebQualified=>false;
    internal static bool Admitted(SqlServerAdditionalDefaultNative.Proposal p)=>p.Required?RequiredWebQualified:NullableWebQualified;
    internal const string DraftLabel="Catalog-verified additional native literal DEFAULT (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server additional native literal DEFAULT";
    internal sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,SqlServerAdditionalDefaultNative.Proposal Candidate,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,SqlServerAdditionalDefaultNative.Review review)
    {
        int used;
        internal ExportPlan Plan{get;}=plan;internal SqlServerAdditionalDefaultNative.Review Review{get;}=review;
        internal bool Consumed=>Volatile.Read(ref used)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref used,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    internal static Dictionary<string,SqlServerAdditionalDefaultNative.Proposal> Candidates(CatalogSnapshot source,CatalogSnapshot target)
    {
        var result=new Dictionary<string,SqlServerAdditionalDefaultNative.Proposal>(StringComparer.Ordinal);
        if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer)return result;
        foreach(var constraint in source.Objects.Where(x=>x.Key.Kind==ObjectKind.Constraint&&x.Key.Parent is not null&&x.Supported))
        {
            try
            {
                if(target.Objects.Any(x=>x.Key==constraint.Key)||JsonNode.Parse(constraint.Definition) is not JsonObject raw||
                    raw["type_desc"]?.GetValue<string>()!="DEFAULT_CONSTRAINT"||raw["constraintColumn"]?.GetValue<string>() is not {Length:>0} name)continue;
                var key=new ObjectKey(ObjectKind.Column,constraint.Key.Schema,name,constraint.Key.Parent);
                var col=source.Objects.SingleOrDefault(x=>x.Key==key);
                if(col is null||target.Objects.Any(x=>x.Key==key)||JsonNode.Parse(col.Definition)?["is_nullable"] is not JsonValue nv||!nv.TryGetValue<bool>(out var nullable))continue;
                var proposal=SqlServerAdditionalDefaultNative.Describe(source,target,key,constraint.Key,!nullable);
                if(proposal is null)continue;
                result.Add(key.Id,proposal);
            }
            catch(Exception ex) when(ex is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException){}
        }
        return result;
    }
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&
        Candidates(report.Source,report.Target).Values.Any(c=>p.Included.Any(id=>id==c.Column.Id||id==c.Constraint.Id||id==c.Table.Id));

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        var candidates=Candidates(report.Source,report.Target);
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            request.AllowDestructive||included is not [var id]||!request.ObjectIds.SequenceEqual(included)||!candidates.TryGetValue(id,out var candidate)||
            report.Differences.SingleOrDefault(d=>d.Id==id) is not {ExportSupported:true,SelectionGranularity:DraftLabel} d||d.Key!=candidate.Column||
            d.Action!=ChangeAction.Add||!d.Dependencies.IsEmpty||d.Risks.Contains(Risk.PossibleDataLoss)||
            source is not {Identity:not null,DdlSafe:true}||target is not {Identity:not null,DdlSafe:true}||!SqlServerDropExport.Distinct(source.Identity,target.Identity)||
            !source.Objects.ContainsKey(candidate.Table.Id)||!target.Objects.ContainsKey(candidate.Table.Id))
            throw new PlanBlockedException("additional_default_selection","Review one exact named additional native DEFAULT operation separately.");
        string esc(string v)=>"N'"+v.Replace("'","''",StringComparison.Ordinal)+"'";
        var script="-- Application-only exact additional native DEFAULT review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+candidate.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,Warnings(candidate));Drafts.Add(plan,new(plan,report,request,candidate,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(SqlServerAdditionalDefaultNative.Proposal c)=>[
        c.Required?"Required column: exact reviewed historical row count and additional native DEFAULT literal require confirmation.":
        "Nullable column: retain all historical NULL and apply the typed named DEFAULT only to future omitted values.",
        "Backup and exclusive maintenance required; no grant, source data copy or arbitrary SQL expression."
    ];
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||!Admitted(draft.Candidate))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var src=await SqlServerAdditionalDefaultNative.Read(a,st,draft.Candidate,true,false,token);
            var dst=await SqlServerAdditionalDefaultNative.Read(b,tt,draft.Candidate,false,false,token);
            var native=SqlServerAdditionalDefaultNative.Bind(draft.Report,draft.Request,draft.Candidate,src,dst);
            if(native is null||src is null||dst is null||!SqlServerDropExport.SameObservation(draft.Source,src.Bound.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,dst.Bound.Physical))return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(native.Proposal)};
            Qualified.Add(reviewed,new(reviewed,native));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }
    internal static SqlServerAdditionalDefaultExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var bound)||!Admitted(bound.Review.Proposal)||bound.Consumed||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var c]||c.Key.Id!=id||c.SelectionGranularity!=ApplyLabel||
            !c.Dependencies.IsEmpty||c.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(x=>x.Id==id) is not {SelectionGranularity:DraftLabel} d||
            d.Key!=c.Key||d.Action!=c.Action||!d.Dependencies.SequenceEqual(c.Dependencies)||!d.Risks.SequenceEqual(c.Risks)||
            !Candidates(report.Source,report.Target).TryGetValue(id,out var candidate))return null;
        var request=new SelectionRequest(p.SourceFingerprint,p.TargetFingerprint,p.Requested,p.DependenciesAllowed,p.DestructiveAllowed,p.SourceEndpoint,p.TargetEndpoint);
        var replay=SqlServerAdditionalDefaultNative.Bind(report,request,candidate,bound.Review.Source,bound.Review.Target);
        if(replay is null||replay.ReviewSha256!=bound.Review.ReviewSha256||replay.EffectSha256!=bound.Review.EffectSha256)return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>Admitted(old.Review.Proposal)&&!old.Consumed&&
        Qualified.TryGetValue(fresh,out var next)&&!next.Consumed&&fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        old.Review.ReviewSha256==next.Review.ReviewSha256&&old.Review.EffectSha256==next.Review.EffectSha256;
}

internal sealed class SqlServerAdditionalDefaultExecution(SqlServerAdditionalDefaultReview.Bound bound)
{
    internal ObjectKey Table=>bound.Review.Proposal.Table;
    internal string Sql=>bound.Review.Proposal.Sql;
    internal ImmutableArray<CatalogObject> Expected=>bound.Review.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>bound.Review.ReviewSha256;
    internal string? EffectSha256=>bound.Review.EffectSha256;
    internal int? HistoricalRows=>bound.Review.Proposal.Required?bound.Review.Target.RowsWitness.Count:null;
    internal string Literal=>bound.Review.Proposal.Literal.Sql;
    internal string Type=>A.Declaration(bound.Review.Proposal.Literal.Shape)!;
    internal string Operation=>bound.Review.Proposal.Required?"AppendRequired":"AppendNullable";
    internal string? Effect=>HistoricalRows is int count?
        "Todas as "+count.ToString(CultureInfo.InvariantCulture)+" linhas históricas revistas passam a apresentar o literal "+Literal+
        " na nova coluna "+bound.Review.Proposal.Column.DisplayName+". Os valores são vinculados à revisão.":null;
    internal bool MatchesPlan(ExportPlan p)=>SqlServerAdditionalDefaultReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Review.Source.Bound.Physical.Identity==a&&bound.Review.Target.Bound.Physical.Identity==b;
    internal bool Accepts(string? effect,bool confirmed)=>effect==Effect&&SqlServerAdditionalDefaultNative.Consent(bound.Review,EffectSha256,confirmed);
    internal sealed class Witness(SqlServerAdditionalDefaultNative.Witness native)
    {
        internal SqlServerAdditionalDefaultNative.Witness Native{get;}=native;
        internal SqlServerAdditionalDefaultNative.Observation? After{get;set;}
    }
    internal async Task<Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,string? effect,bool confirmed,CancellationToken token)
    {
        if(!SqlServerAdditionalDefaultReview.Admitted(bound.Review.Proposal)||!Accepts(effect,confirmed)||!bound.Consume())
            throw new PlanBlockedException("additional_default_consent","Exact unconsumed additional native DEFAULT review required.");
        return new(await SqlServerAdditionalDefaultNative.VerifyBefore(bound.Review,source,st,writer,wt,EffectSha256,confirmed,token));
    }
    internal async Task VerifyAfter(Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        if(w.After is not null)throw new PlanBlockedException("additional_default_witness","Native witness already used.");
        w.After=await SqlServerAdditionalDefaultNative.VerifyAfter(bound.Review,w.Native,source,st,writer,wt,token);
    }
    internal async Task VerifyCommitted(Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)
    {
        var after=await SqlServerAdditionalDefaultNative.Read(read,tx,bound.Review.Proposal,true,false,token);
        if(w.After is not {} expected||!SqlServerAdditionalDefaultNative.Same(expected,after,Table)||!SqlServerAdditionalDefaultNative.After(bound.Review,after))
            throw new PlanBlockedException("additional_default_committed","Native additional native DEFAULT not independently verified after commit.");
    }
}
