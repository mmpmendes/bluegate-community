using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using static DbCompare.SqlServer.SqlServerIntegerDefaultContract;

namespace DbCompare.SqlServer;

// Independent closed native integer DEFAULT route. The existing qualified
// generic SET, positive nullable/required ADD and positive bigint replacement
// remain available on their original paths. This route owns only the wider
// typed single-column shape, with actual review and no generic fallback.
internal static class SqlServerIntegerDefaultReview
{
    internal const string DraftLabel="Catalog-verified signed integer DEFAULT (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server signed integer DEFAULT";
    internal sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,SqlServerIntegerDefaultNative.Candidate Candidate,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,SqlServerIntegerDefaultNative.Review review)
    {
        int used;
        internal ExportPlan Plan{get;}=plan;internal SqlServerIntegerDefaultNative.Review Review{get;}=review;
        internal bool Consumed=>Volatile.Read(ref used)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref used,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();
    static string? S(JsonNode? j,string k)=>j?[k]?.GetValue<string>();
    internal static ObjectKey Selected(SqlServerIntegerDefaultNative.Candidate c)=>c.Append?c.Proposal.Column:c.Proposal.Constraint;

    static bool LegacyAdmitted(CatalogSnapshot source,CatalogSnapshot target,SqlServerIntegerDefaultNative.Candidate c)
    {
        var p=c.Proposal;
        if(p.Operation==Operation.AppendNullable)
            return SqlServerAddNullableDefaultApply.NativeGatePassed&&SqlServerAddNullableDefaultProposal.Analyze(source,target,p.Column,p.Constraint) is not null;
        if(p.Operation==Operation.AppendRequired)
            return SqlServerAddRequiredDefaultProposal.AnalyzeReviewed(source,target,p.Column,p.Constraint) is {} old&&
                SqlServerAddRequiredDefaultApply.ExecutionQualifiedFor(old.ValueType);
        if(c.Replacement)
        {
            if(p.Literal.Type!=OrdinaryIntegerType.BigInt||!p.Nullable||c.OldLiteral is not {} previous)return false;
            static bool Canonical(Literal l,string? raw)=>l.Value>=1&&l.Value<=int.MaxValue&&raw=="(("+l.Value.ToString(CultureInfo.InvariantCulture)+"))";
            var a=source.Objects.Single(o=>o.Key==p.Constraint);var b=target.Objects.Single(o=>o.Key==p.Constraint);
            return Canonical(p.Literal,S(JsonNode.Parse(a.Definition),"definition"))&&Canonical(previous,S(JsonNode.Parse(b.Definition),"definition"));
        }
        return SqlServerConstraintExport.Build(source,target).TryGetValue(p.Constraint.Id,out var oldSet)&&oldSet.AutoConstraintTable is not null;
    }
    internal static Dictionary<string,SqlServerIntegerDefaultNative.Candidate> Candidates(CatalogSnapshot source,CatalogSnapshot target)
    {
        var result=new Dictionary<string,SqlServerIntegerDefaultNative.Candidate>(StringComparer.Ordinal);
        if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer)return result;
        var targets=target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        foreach(var constraint in source.Objects.Where(o=>o.Key.Kind==ObjectKind.Constraint&&o.Key.Parent is not null&&o.Supported))
        {
            try
            {
                targets.TryGetValue(constraint.Id,out var previous);
                if(previous?.Definition==constraint.Definition||JsonNode.Parse(constraint.Definition) is not JsonObject def||
                    S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"constraintColumn") is not {Length:>0} name)continue;
                var column=new ObjectKey(ObjectKind.Column,constraint.Key.Schema,name,constraint.Key.Parent);
                var obj=source.Objects.SingleOrDefault(o=>o.Key==column);
                if(obj is null||JsonNode.Parse(obj.Definition) is not JsonObject metadata||metadata["is_nullable"] is not JsonValue nv||!nv.TryGetValue<bool>(out var nullable))continue;
                var op=targets.ContainsKey(column.Id)?Operation.ExistingColumn:nullable?Operation.AppendNullable:Operation.AppendRequired;
                var candidate=SqlServerIntegerDefaultNative.Describe(source,target,column,constraint.Key,op,previous is not null);
                if(candidate is null||LegacyAdmitted(source,target,candidate))continue;
                result.Add(Selected(candidate).Id,candidate);
            }
            catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException){/* unknown scope remains unavailable */}
        }
        return result;
    }
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&
        Candidates(report.Source,report.Target).Values.Any(c=>p.Included.Any(id=>id==c.Proposal.Column.Id||id==c.Proposal.Constraint.Id||id==c.Proposal.Table.Id));

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        var candidates=Candidates(report.Source,report.Target);
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            request.AllowDestructive||included is not [var id]||!request.ObjectIds.SequenceEqual(included)||!candidates.TryGetValue(id,out var candidate)||
            report.Differences.SingleOrDefault(d=>d.Id==id) is not {ExportSupported:true,SelectionGranularity:DraftLabel} d||d.Key!=Selected(candidate)||
            d.Action!=(candidate.Replacement?ChangeAction.Change:ChangeAction.Add)||!d.Dependencies.IsEmpty||d.Risks.Contains(Risk.PossibleDataLoss)||
            source is not {Identity:not null,DdlSafe:true}||target is not {Identity:not null,DdlSafe:true}||!SqlServerDropExport.Distinct(source.Identity,target.Identity)||
            !source.Objects.ContainsKey(candidate.Proposal.Table.Id)||!target.Objects.ContainsKey(candidate.Proposal.Table.Id))
            throw new PlanBlockedException("integer_default_selection","Review one exact named integer DEFAULT operation separately.");
        string esc(string v)=>"N'"+v.Replace("'","''",StringComparison.Ordinal)+"'";
        var script="-- Application-only exact integer DEFAULT review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+candidate.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,Warnings(candidate));Drafts.Add(plan,new(plan,report,request,candidate,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(SqlServerIntegerDefaultNative.Candidate c)=>[
        c.ExistingRowsEffect?"Required column: the existing rows will expose the named typed literal. Exact historical row count/effect review and specific confirmation required.":
        c.Append?"Nullable column: existing rows retain NULL; future omitted values use the typed named DEFAULT. No WITH VALUES or historical fill.":
        c.Replacement?"Future DEFAULT replacement only: the named constraint receives a new physical ID; all historical values are retained.":
        "Future DEFAULT addition only: historical values and NULLs are retained.",
        "Exact named typed integer literal, existing ordinary writer, backup and exclusive maintenance required. No grant or source data copy."
    ];
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!SqlServerIntegerDefaultNative.NativeGatePassed||!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var src=await SqlServerIntegerDefaultNative.Read(a,st,draft.Candidate,true,false,token);
            var dst=await SqlServerIntegerDefaultNative.Read(b,tt,draft.Candidate,false,false,token);
            var native=SqlServerIntegerDefaultNative.Bind(draft.Report,draft.Request,draft.Candidate,src,dst);
            if(native is null||src is null||dst is null||!SqlServerDropExport.SameObservation(draft.Source,src.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,dst.Physical))return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(native.Candidate)};
            Qualified.Add(reviewed,new(reviewed,native));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }
    internal static SqlServerIntegerDefaultExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!SqlServerIntegerDefaultNative.NativeGatePassed||!Qualified.TryGetValue(p,out var bound)||bound.Consumed||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var c]||c.Key.Id!=id||c.SelectionGranularity!=ApplyLabel||
            !c.Dependencies.IsEmpty||c.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(x=>x.Id==id) is not {SelectionGranularity:DraftLabel} d||
            d.Key!=c.Key||d.Action!=c.Action||!d.Dependencies.SequenceEqual(c.Dependencies)||!d.Risks.SequenceEqual(c.Risks)||
            !Candidates(report.Source,report.Target).TryGetValue(id,out var candidate)||ModelJson.Serialize(candidate)!=ModelJson.Serialize(bound.Review.Candidate))return null;
        return new(bound);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>SqlServerIntegerDefaultNative.NativeGatePassed&&!old.Consumed&&
        Qualified.TryGetValue(fresh,out var next)&&!next.Consumed&&fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        old.Review.ReviewSha256==next.Review.ReviewSha256&&old.Review.EffectSha256==next.Review.EffectSha256;
}

internal sealed class SqlServerIntegerDefaultExecution(SqlServerIntegerDefaultReview.Bound bound)
{
    internal ObjectKey Table=>bound.Review.Candidate.Proposal.Table;
    internal ObjectKey TargetKey=>SqlServerIntegerDefaultReview.Selected(bound.Review.Candidate);
    internal string Sql=>bound.Review.Candidate.Sql;
    internal ImmutableArray<string> Commands=>bound.Review.Candidate.Commands;
    internal ImmutableArray<CatalogObject> Expected=>bound.Review.Candidate.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>bound.Review.ReviewSha256;
    internal string? EffectSha256=>bound.Review.EffectSha256;
    internal int? HistoricalRows=>bound.Review.Candidate.ExistingRowsEffect?bound.Review.Target.Rows.Length:null;
    // Keep bigint signed extrema as exact text across Web JSON/JavaScript.
    internal string Literal=>bound.Review.Candidate.Proposal.Literal.Value.ToString(CultureInfo.InvariantCulture);
    internal string Operation=>bound.Review.Candidate.Replacement?"ExistingReplace":bound.Review.Candidate.Append?
        bound.Review.Candidate.ExistingRowsEffect?"AppendRequired":"AppendNullable":"ExistingAdd";
    internal string? Effect=>HistoricalRows is int count?
        "Todas as "+count.ToString(CultureInfo.InvariantCulture)+" linhas históricas revistas do destino passarão a apresentar o literal "+Literal+
        " na nova coluna "+bound.Review.Candidate.Proposal.Column.DisplayName+
        ". O número e os valores das linhas são vinculados à revisão. O DEFAULT aplica-se também às inserções futuras que omitam a coluna.":null;
    internal bool MatchesPlan(ExportPlan plan)=>SqlServerIntegerDefaultReview.Matches(bound,plan);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Review.Source.Physical.Identity==a&&bound.Review.Target.Physical.Identity==b;
    internal bool Accepts(string? effect,bool confirmed)=>effect==Effect&&SqlServerIntegerDefaultNative.Consent(bound.Review,EffectSha256,confirmed);
    internal sealed class Witness(SqlServerIntegerDefaultNative.Witness native)
    {
        internal SqlServerIntegerDefaultNative.Witness Native{get;}=native;
        internal SqlServerIntegerDefaultNative.Observation? After{get;set;}
    }
    internal async Task<Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,string? effect,bool confirmed,CancellationToken token)
    {
        if(!SqlServerIntegerDefaultNative.NativeGatePassed||!Accepts(effect,confirmed)||!bound.Consume())
            throw new PlanBlockedException("integer_default_consent","Exact unconsumed native DEFAULT review and historical effect confirmation required.");
        return new(await SqlServerIntegerDefaultNative.VerifyBefore(bound.Review,source,st,writer,wt,EffectSha256,confirmed,token));
    }
    internal async Task CheckBoundary(Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        if(!ReferenceEquals(w.Native.Review,bound.Review)||w.Native.Connection!=writer||w.Native.Transaction!=wt||st.Connection!=source)
            throw new PlanBlockedException("integer_default_witness","Exact native DEFAULT boundary required.");
        await SqlServerIntegerDefaultNative.CheckWriter(bound.Review,writer,wt,token);
        var current=await SqlServerIntegerDefaultNative.Read(source,st,bound.Review.Candidate,true,false,token);
        if(!SqlServerIntegerDefaultNative.SameBefore(bound.Review.Source,current,Table))
            throw new PlanBlockedException("integer_default_source","Source native DEFAULT changed before command.");
    }
    internal async Task VerifyAfter(Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        if(w.After is not null)throw new PlanBlockedException("integer_default_witness","Native DEFAULT witness already used.");
        await SqlServerIntegerDefaultNative.VerifyAfter(bound.Review,w.Native,source,st,writer,wt,token);
        var post=await SqlServerIntegerDefaultNative.Read(writer,wt,bound.Review.Candidate,true,true,token);
        if(!SqlServerIntegerDefaultNative.After(bound.Review,post))throw new PlanBlockedException("integer_default_postcondition","Native DEFAULT postcondition changed.");
        w.After=post;
    }
    internal async Task VerifyCommitted(Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)
    {
        var after=await SqlServerIntegerDefaultNative.Read(read,tx,bound.Review.Candidate,true,false,token);
        if(w.After is not {} expected||!SqlServerIntegerDefaultNative.SameBefore(expected,after,Table)||!SqlServerIntegerDefaultNative.After(bound.Review,after))
            throw new PlanBlockedException("integer_default_committed","Native DEFAULT and historical values not independently verified after commit.");
    }
}
