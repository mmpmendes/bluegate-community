using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using N=DbCompare.SqlServer.SqlServerTypedDefaultNative;
using W=DbCompare.SqlServer.SqlServerNullableWithValuesClosed;

namespace DbCompare.SqlServer;

// Explicit pre-preview operator intent, never inferred from ordinary source
// DEFAULT catalogue. Closed read-only evidence is allowed; native and normal
// Web execution remain independently gated until actual qualification.
internal static class SqlServerNullableWithValuesReview
{
    internal const string DraftLabel="Catalog-verified SQL Server nullable DEFAULT WITH VALUES (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server nullable DEFAULT WITH VALUES";
    internal static bool WebQualified=>false;
    internal const string Intent=HistoricalDefaultIntents.FillNewNullableRowsWithDefault;
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,N.Proposal Candidate,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,W.Review native)
    {
        private int consumed;
        internal ExportPlan Plan{get;}=plan;
        internal W.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    private static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    private static readonly ConditionalWeakTable<ExportPlan,Bound> Captured=new();
    private static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();
    internal static bool IsScope(ExportPlan p)=>p.Engine==Engine.SqlServer&&(p.HistoricalDefaultIntent is not null||p.HistoricalDefaultRows is not null||p.HistoricalDefaultEffectSha256 is not null)||
        Drafts.TryGetValue(p,out _)||Captured.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    // Native candidate supports finite typed witnesses more broadly; this
    // initial Web preparation deliberately matches only the dedicated native
    // manifest shapes, never turns on unproved finite families on admission.
    internal static bool InitialProfile(N.Proposal p)=>W.Scope(p)&&p.Effect.Column.Type is var t&&
        (t.Kind is NativeScalarKind.Int or NativeScalarKind.BigInt or NativeScalarKind.Bit or NativeScalarKind.Date||
         t.Kind==NativeScalarKind.NVarChar&&t.Length==8&&t.Collation?.Name=="Latin1_General_100_CI_AS_SC"||
         t.Kind==NativeScalarKind.VarBinary&&t.Length==8||
         t.Kind==NativeScalarKind.Decimal&&t.Precision==18&&t.Scale==4);
    internal static N.Proposal? Candidate(ComparisonReport report,string id)
    {
        if(report.Engine!=Engine.SqlServer||report.Differences.SingleOrDefault(d=>d.Id==id) is not
            {Action:ChangeAction.Add,Key:{Kind:ObjectKind.Column,Parent:not null} key,TargetDefinition:null,ExportSupported:true} delta||
            !delta.Dependencies.IsEmpty||delta.Risks.Contains(Risk.PossibleDataLoss))return null;
        var source=report.Source.Objects.SingleOrDefault(o=>o.Key==key);
        if(source is not {Supported:true}||report.Target.Objects.Any(o=>o.Key==key))return null;
        var proposals=report.Source.Objects.Where(o=>o.Key.Kind==ObjectKind.Constraint&&o.Key.Schema==key.Schema&&o.Key.Parent==key.Parent&&o.Supported)
            .Select(o=>N.DescribeWithValues(report.Source,report.Target,key,o.Key)).OfType<N.Proposal>().Where(InitialProfile).Take(2).ToArray();
        return proposals is [var p]?p:null;
    }
    internal static bool CanChoose(ComparisonReport report,string id)=>Candidate(report,id) is not null;
    private static ImmutableArray<string> Warnings()=>[
        "Explicit WITH VALUES: the new nullable column receives the exact approved non-NULL literal in every historical destination row; without this explicit selection the ordinary nullable DEFAULT preserves historical NULL.",
        "No previous column or source value is copied or changed. Future omitted/DEFAULT inserts receive the literal; explicit NULL remains permitted.",
        "Exact historical count/tuple digest and allocation inventory, existing ALTER/SELECT/UPDATE, verified backup and exclusive maintenance required. No no-rewrite inference."];
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(request.HistoricalDefaultIntent!=Intent||request.IncludeDependencies||request.AllowDestructive||request.ObjectIds is not [var id]||
            report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            Candidate(report,id) is not {} p||source is not {DdlSafe:true,Identity:not null}||target is not {DdlSafe:true,Identity:not null}||
            !SqlServerDropExport.Distinct(source.Identity,target.Identity)||!source.Objects.ContainsKey(p.Effect.Table.Id)||!target.Objects.ContainsKey(p.Effect.Table.Id))
            throw new PlanBlockedException("nullable_with_values_selection","Choose explicit historical fill for one exact new nullable DEFAULT column only; no dependencies or destructive selection.");
        string esc(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
        var script="-- Application-only explicit nullable DEFAULT WITH VALUES review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+p.Effect.Commands.Single()+"\n";
        var plan=Planning.CreatePlan(report,request,[id],script,Warnings());
        plan=plan with{Changes=plan.Changes.Select(x=>x with{SelectionGranularity=DraftLabel}).ToImmutableArray()};
        Drafts.Add(plan,new(plan,report,request,p,source,target));return plan;
    }
    internal static string Effect(W.Review r)=>
        "Preencher exatamente as "+r.HistoricalRows.ToString(CultureInfo.InvariantCulture)+" linhas históricas revistas do destino com o literal "+
        r.Native.Proposal.Effect.Literal.Sql+" na nova coluna nullable "+r.Native.Proposal.Effect.Column.Key.DisplayName+
        ". Os valores anteriores são preservados; NULL explícito futuro continua permitido.";
    internal static string? CapturedEffect(ExportPlan p)=>Captured.TryGetValue(p,out var b)?Effect(b.Native):null;
    internal static bool GateReady=>W.NativeGatePassed&&WebQualified;
    internal static bool BoundAdmitted(Bound b)=>GateReady&&!b.Consumed&&Qualified.TryGetValue(b.Plan,out var q)&&ReferenceEquals(b,q)&&
        b.Plan.HistoricalDefaultIntent==Intent&&b.Plan.HistoricalDefaultRows==b.Native.HistoricalRows&&
        b.Plan.HistoricalDefaultEffectSha256==b.Native.HistoricalFillConfirmationSha256&&
        InitialProfile(b.Native.Native.Proposal)&&
        (b.Native.Native.Proposal.Effect.Column.Type.Kind!=NativeScalarKind.NVarChar||b.Native.Source.Native.Columns[1].CodePage==1252)&&
        W.Consent(b.Native,b.Native.HistoricalFillConfirmationSha256,true);
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken ct)
    {
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(ct);await b.OpenAsync(ct);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var src=await W.Read(a,st,draft.Candidate,true,false,ct);var dst=await W.Read(b,tt,draft.Candidate,false,false,ct);
            if(src is null||dst is null||!SqlServerDropExport.SameObservation(draft.Source,src.Native.Bound.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,dst.Native.Bound.Physical)||
                W.Bind(draft.Report,draft.Request,draft.Candidate,src,dst) is not {} native)return p;
            await st.CommitAsync(ct);await tt.CommitAsync(ct);
            var reviewed=p with{Changes=p.Changes.Select(x=>x with{SelectionGranularity=GateReady?ApplyLabel:DraftLabel}).ToImmutableArray(),
                HistoricalDefaultRows=native.HistoricalRows,HistoricalDefaultEffectSha256=native.HistoricalFillConfirmationSha256,
                Warnings=p.Warnings.Add(Effect(native)).Add(GateReady?"Exact observation requires locked execution recheck.":"Actual read-only evidence; native and normal Web execution admission remain closed.")};
            var bound=new Bound(reviewed,native);Captured.Add(reviewed,bound);
            if(GateReady)Qualified.Add(reviewed,bound);
            return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }
    internal static SqlServerNullableWithValuesExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var b)||!BoundAdmitted(b)||!ReferenceEquals(p,b.Plan)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.DestructiveAllowed||p.DependenciesAllowed||!p.AddedDependencies.IsEmpty||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var c]||c.Key.Id!=id||c.SelectionGranularity!=ApplyLabel||
            c.Action!=ChangeAction.Add||!c.Dependencies.IsEmpty||c.Risks.Contains(Risk.PossibleDataLoss)||
            report.Differences.SingleOrDefault(d=>d.Id==id) is not {} delta||delta.Key!=c.Key||!delta.Risks.SequenceEqual(c.Risks)||
            Candidate(report,id) is not {} fresh||fresh.Effect.EffectIdentitySha256!=b.Native.Native.Proposal.Effect.EffectIdentitySha256||
            fresh.ExpectedTarget.Fingerprint!=b.Native.Native.Proposal.ExpectedTarget.Fingerprint)return null;
        return new(b);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>BoundAdmitted(old)&&Qualified.TryGetValue(fresh,out var now)&&BoundAdmitted(now)&&
        fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&old.Native.HistoricalFillConfirmationSha256==now.Native.HistoricalFillConfirmationSha256;
}
internal sealed class SqlServerNullableWithValuesExecution(SqlServerNullableWithValuesReview.Bound b)
{
    internal string Sql=>b.Native.Native.Proposal.Effect.Commands.Single();
    internal ObjectKey Table=>b.Native.Native.Proposal.Effect.Table;
    internal ImmutableArray<CatalogObject> Expected=>b.Native.Native.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>b.Native.Native.ReviewSha256;
    internal string EffectSha256=>b.Native.HistoricalFillConfirmationSha256;
    internal int HistoricalRows=>b.Native.HistoricalRows;
    internal string Effect=>SqlServerNullableWithValuesReview.Effect(b.Native);
    internal bool Admitted=>SqlServerNullableWithValuesReview.BoundAdmitted(b);
    internal bool MatchesFreshPlan(ExportPlan p)=>SqlServerNullableWithValuesReview.Matches(b,p);
    internal bool MatchesPhysical(ObservedSqlDatabase source,ObservedSqlDatabase target)=>
        b.Native.Source.Native.Bound.Physical.Identity==source&&b.Native.Target.Native.Bound.Physical.Identity==target;
    internal bool Accepts(string? effect,bool confirmed)=>effect==Effect&&W.Consent(b.Native,EffectSha256,confirmed);
    internal Task<W.Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,string? effect,bool confirmed,CancellationToken ct)
    {
        if(!Admitted||!Accepts(effect,confirmed)||!b.Consume())throw new PlanBlockedException("nullable_with_values_consent","Exact unconsumed explicit historical fill review required.");
        return W.VerifyBefore(b.Native,source,st,writer,wt,EffectSha256,confirmed,ct);
    }
    internal Task<string> BeginDispatch(W.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)=>
        W.BeginDispatch(b.Native,w,source,st,writer,wt,ct);
    internal Task VerifyAfter(W.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)=>
        W.VerifyAfter(b.Native,w,source,st,writer,wt,ct);
    internal Task VerifyCommitted(W.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)=>W.VerifiedCommit(b.Native,w,reader,tx,ct);
    internal Task VerifyRollback(W.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)=>W.VerifiedRollback(b.Native,w,reader,tx,ct);
}
