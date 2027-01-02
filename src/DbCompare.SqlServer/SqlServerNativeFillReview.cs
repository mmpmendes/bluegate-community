using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Separate, explicitly data-changing operation. Existing legacy one-column
// integer fill and all direct/ACL/reconstruction routes stay untouched.
internal static class SqlServerNativeFillReview
{
    internal const string DraftLabel="Catalog-verified native existing DEFAULT fill (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server native existing DEFAULT fill";
    internal sealed record Candidate(SqlServerNativeExistingDefaultFill.Proposal? Signed,SqlServerTypedNullFill.Proposal? Typed,SqlServerAdditionalExistingDefaultFill.Proposal? Additional=null)
    {
        internal SqlServerDirectNullabilityContract.Proposal? Direct=>Signed?.Direct??Typed?.Direct;
        internal ObjectKey Column=>Direct?.Column??Additional!.Before.Column;
        internal ObjectKey Table=>Direct?.Table??Additional!.Before.Table;
        internal CatalogSnapshot ExpectedTarget=>Direct?.ExpectedTarget??Additional!.ExpectedTarget;
        internal ImmutableArray<CatalogObject> ExpectedSelected=>Direct?.ExpectedSelected??Additional!.ExpectedSelected;
        internal string Update=>Signed?.Update??Typed?.Update??Additional!.Update;
        internal string Tighten=>Direct?.Sql??Additional!.Tighten;
        internal string Literal=>Signed?.Literal.Value.ToString(CultureInfo.InvariantCulture)??Typed?.Literal.Sql??Additional!.Before.Literal.Sql;
        internal bool PhysicalEffectRequired=>Additional?.Before.Literal.Shape.IsMax==true;
        internal bool Admitted=>Signed is not null?SqlServerNativeExistingDefaultFill.NativeGatePassed:Typed is not null?SqlServerTypedNullFill.WebQualified(Typed):
            Additional is not null&&SqlServerAdditionalExistingDefaultFill.WebQualified(Additional);
    }
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,Candidate Candidate);
    internal sealed class Bound(ExportPlan plan,Candidate candidate,SqlServerNativeExistingDefaultFill.Review? signed,SqlServerTypedNullFill.Review? typed,SqlServerAdditionalExistingDefaultFill.Review? additional=null)
    {
        internal ExportPlan Plan{get;}=plan;internal Candidate Candidate{get;}=candidate;
        internal SqlServerNativeExistingDefaultFill.Review? Signed{get;}=signed;internal SqlServerTypedNullFill.Review? Typed{get;}=typed;
        internal SqlServerAdditionalExistingDefaultFill.Review? Additional{get;}=additional;
        internal SqlServerNativeDirectNullability.Review? Native=>Signed?.Native??Typed?.Native;
        internal ObservedSqlDatabase? SourceIdentity=>Native?.Source.Acl.Physical.Identity??Additional?.Source.Native.Bound.Physical.Identity;
        internal ObservedSqlDatabase? TargetIdentity=>Native?.Target.Acl.Physical.Identity??Additional?.Target.Native.Bound.Physical.Identity;
        internal string Digest=>Signed?.Digest??Typed?.Digest??Additional!.Digest;
        internal string EffectSha256=>Signed is not null?ModelJson.Hash(ModelJson.Serialize(Signed.Effect)):Typed?.Effect.EffectSha256??ModelJson.Hash(ModelJson.Serialize(Additional!.Effect));
        internal int NullCount=>Signed?.Effect.NullCount??Typed?.Effect.NullCount??Additional!.Effect.NullCount;
        internal int Rows=>Signed?.Effect.Rows??Typed?.Effect.Rows??Additional!.Effect.Rows;
        int used;internal bool Consumed=>Volatile.Read(ref used)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref used,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    internal static Candidate? Describe(ComparisonReport report,ObjectKey column)
    {
        if(report.Engine!=Engine.SqlServer||column.Kind!=ObjectKind.Column||column.Parent is null||
            report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            report.Differences.SingleOrDefault(d=>d.Key==column) is not {Action:ChangeAction.Change} delta)return null;
        // Legacy recognizer remains authoritative for its existing supported
        // shape, regardless of a caller replacing its presentation label.
        // This normalization is for logical routing only, never eligibility.
        var raw=report.Source.Objects.SingleOrDefault(o=>o.Key==column);
        if(raw is null)return null;
        var legacy=report with{Differences=report.Differences.Select(d=>d.Key==column?d with{ExportSupported=false,SelectionGranularity=null,SourceDefinition=raw.Definition}:d).ToImmutableArray()};
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
        if(SqlServerNullFillPreview.Observe(legacy,request) is not null||SqlServerNullFillExecution.Marked(delta.SelectionGranularity))return null;
        var signed=SqlServerNativeExistingDefaultFill.Analyze(report.Source,report.Target,column);
        var typed=signed is null?SqlServerTypedNullFill.Analyze(report.Source,report.Target,column):null;
        var p=signed?.Direct??typed?.Direct;
        if(p is null)return SqlServerAdditionalExistingDefaultFill.Analyze(report.Source,report.Target,column)is {} add?new(null,null,add):null;
        if(p.SourceAcl.Profile!=SqlServerDirectNullabilityContract.AclProfile.Ordinary||
            p.TargetAcl.Profile!=SqlServerDirectNullabilityContract.AclProfile.Ordinary||
            p.PreservedComponents.Any(c=>c.Kind!=ObjectKind.Column&&c!=(signed?.Constraint??typed!.Constraint)))return null;
        // Only ordinary heap, named unchanged selected DEFAULT, no other
        // key/check/index/default; no implicit fallback into filling.
        return new(signed,typed);
    }
    internal static ComparisonReport Promote(ComparisonReport report)
    {
        if(report.Engine!=Engine.SqlServer)return report;
        var found=report.Differences.Where(d=>!d.ExportSupported&&d.SelectionGranularity is null&&d.Key.Kind==ObjectKind.Column&&d.Action==ChangeAction.Change)
            .Select(d=>Describe(report,d.Key)).OfType<Candidate>().ToDictionary(c=>c.Column.Id,StringComparer.Ordinal);
        return found.Count==0?report:report with{Differences=report.Differences.Select(d=>found.ContainsKey(d.Id)?d with
            {ExportSupported=true,UnsupportedReason=null,Dependencies=[],Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=DraftLabel}:d).ToImmutableArray()};
    }
    // Compare-only overlap resolution: a compatible selected DEFAULT can
    // be used by both shape recognizers. A complete read-only native fill
    // observation proving at least one NULL can present a separate explicit
    // fill draft. It never authorizes Apply or falls back during execution.
    internal static async Task<ComparisonReport> PromoteObservedNulls(ComparisonReport report,ObjectKey column,SqlConnection source,SqlTransaction st,
        SqlConnection target,SqlTransaction tt,CancellationToken token)
    {
        if(report.Differences.SingleOrDefault(d=>d.Key==column) is not {SelectionGranularity:SqlServerNativeNullabilityReview.DraftLabel} delta||
            Describe(report,column) is not {} c)return report;
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
        var signed=c.Signed is not null?await SqlServerNativeExistingDefaultFill.Capture(report,request,column,source,st,target,tt,token):null;
        var typed=c.Typed is not null?await SqlServerTypedNullFill.Capture(report,request,column,source,st,target,tt,token):null;
        var additional=c.Additional is not null?await SqlServerAdditionalExistingDefaultFill.Capture(report,request,column,source,st,target,tt,token):null;
        var count=signed?.Effect.NullCount??typed?.Effect.NullCount??additional?.Effect.NullCount;
        if(count is not >0)return report;
        var raw=report.Source.Objects.Single(o=>o.Key==column).Definition;
        return report with{Differences=report.Differences.Replace(delta,delta with{SourceDefinition=raw,ExportSupported=true,UnsupportedReason=null,
            Dependencies=[],Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=DraftLabel})};
    }
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&
        // An actual direct-labelled plan for the direct-labelled comparison
        // has its own opaque gate. Never consume it as a historical fill.
        // A forged generic label still cannot bypass either route.
        report.Differences.Any(d=>d.Key is {Kind:ObjectKind.Column,Parent:not null}&&
            !(d.SelectionGranularity==SqlServerNativeNullabilityReview.DraftLabel&&SqlServerNativeNullabilityReview.IsScope(p))&&
            (p.Included.Contains(d.Id)||p.Included.Contains(new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent).Id))&&Describe(report,d.Key) is not null);
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request)
    {
        Planning.ValidateFingerprints(report,request);
        if(request.AllowDestructive||request.IncludeDependencies||request.ObjectIds is not [var id]||
            report.Differences.SingleOrDefault(d=>d.Id==id) is not {Action:ChangeAction.Change,ExportSupported:true,SelectionGranularity:DraftLabel} delta||
            Describe(report,delta.Key) is not {} c||!delta.Dependencies.IsEmpty||delta.Risks.Contains(Risk.PossibleDataLoss)||
            Planning.CloseSelection(report,request) is not [var selected]||selected!=id)
            throw new PlanBlockedException("native_existing_fill_selection","Review exactly one named existing DEFAULT fill operation separately.");
        var script="-- Bluegate SQL Server native existing DEFAULT fill review only\n-- "+c.Update+"\n-- "+c.Tighten+"\n";
        ImmutableArray<string> warnings=["This is a data-changing operation, not direct tightening. Existing NULL values only will receive the reviewed native DEFAULT; all other values remain intact.",
            "Application-only typed review; exact affected count and value effect confirmation, separate ALTER/SELECT/UPDATE writer, backup and exclusive maintenance required."];
        if(c.PhysicalEffectRequired)warnings=warnings.Add(SqlServerAdditionalExistingDefaultFill.OverflowWarning);
        var plan=Planning.CreatePlan(report,request,[id],script,warnings);
        Drafts.Add(plan,new(plan,report,request,c));return plan;
    }

    internal static async Task<ExportPlan> Qualify(ExportPlan p,SqlConnection source,SqlTransaction st,SqlConnection target,SqlTransaction tt,CancellationToken token)
    {
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||!draft.Candidate.Admitted)return p;
        var c=draft.Candidate;
        var signed=c.Signed is not null?await SqlServerNativeExistingDefaultFill.Capture(draft.Report,draft.Request,c.Column,source,st,target,tt,token):null;
        var typed=c.Typed is not null?await SqlServerTypedNullFill.Capture(draft.Report,draft.Request,c.Column,source,st,target,tt,token):null;
        var additional=c.Additional is not null?await SqlServerAdditionalExistingDefaultFill.Capture(draft.Report,draft.Request,c.Column,source,st,target,tt,token):null;
        if((signed is not null?1:0)+(typed is not null?1:0)+(additional is not null?1:0)!=1)return p;
        var native=signed?.Native??typed?.Native;
        if(c.PhysicalEffectRequired!=(additional?.Effect.Physical is not null)||(native?.Contract.Proposal.Sql??additional!.Proposal.Tighten)!=c.Tighten||
            (native?.Contract.Proposal.ExpectedTarget.Fingerprint??additional!.Proposal.ExpectedTarget.Fingerprint)!=c.ExpectedTarget.Fingerprint||
            (signed?.Proposal.Update??typed?.Proposal.Update??additional!.Proposal.Update)!=c.Update)return p;
        var count=signed?.Effect.NullCount??typed?.Effect.NullCount??additional!.Effect.NullCount;
        var digest=signed?.Digest??typed?.Digest??additional!.Digest;
        var effect=signed is not null?ModelJson.Hash(ModelJson.Serialize(signed.Effect)):typed?.Effect.EffectSha256??ModelJson.Hash(ModelJson.Serialize(additional!.Effect));
        var review=p with{Changes=p.Changes.Select(x=>x with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),
            Warnings=p.Warnings.Add("Exact affected NULL rows: "+count.ToString(CultureInfo.InvariantCulture)+". Effect SHA-256: "+effect+". Review SHA-256: "+digest+".")};
        var bound=new Bound(review,c,signed,typed,additional);
        Qualified.Add(review,bound);return review;
    }
    internal static SqlServerNativeFillExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var b)||b.Consumed||!b.Candidate.Admitted||!ReferenceEquals(b.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||p.DependenciesAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var selected]||
            selected.Action!=ChangeAction.Change||selected.Key.Id!=id||selected.SelectionGranularity!=ApplyLabel||!selected.Dependencies.IsEmpty||
            selected.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(d=>d.Id==id) is not {SelectionGranularity:DraftLabel,Action:ChangeAction.Change} delta||
            delta.Key!=selected.Key||!delta.Risks.SequenceEqual(selected.Risks)||Describe(report,selected.Key) is not {} current||
            current.PhysicalEffectRequired!=b.Candidate.PhysicalEffectRequired||current.Update!=b.Candidate.Update||current.Tighten!=b.Candidate.Tighten||current.Literal!=b.Candidate.Literal||
            current.ExpectedTarget.Fingerprint!=b.Candidate.ExpectedTarget.Fingerprint)return null;
        return new(b);
    }
    internal static bool Matches(Bound old,ExportPlan fresh)=>old.Candidate.Admitted&&!old.Consumed&&Qualified.TryGetValue(fresh,out var next)&&!next.Consumed&&
        fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&old.Digest==next.Digest&&old.EffectSha256==next.EffectSha256&&old.NullCount==next.NullCount;
}

internal sealed class SqlServerNativeFillExecution(SqlServerNativeFillReview.Bound bound)
{
    internal ObjectKey Table=>bound.Candidate.Table;
    internal ObjectKey Column=>bound.Candidate.Column;
    internal string Update=>bound.Candidate.Update;
    internal string Tighten=>bound.Candidate.Tighten;
    internal string Sql=>Update+"\n"+Tighten;
    internal ImmutableArray<CatalogObject> Expected=>bound.Candidate.ExpectedSelected;
    internal string EvidenceSha256=>bound.Digest;
    internal string EffectSha256=>bound.EffectSha256;
    internal int NullCount=>bound.NullCount;
    internal int Rows=>bound.Rows;
    internal bool PhysicalEffectRequired=>bound.Additional?.Effect.Physical is not null;
    internal string Effect=>"Preencher exatamente "+NullCount.ToString(CultureInfo.InvariantCulture)+" de "+Rows.ToString(CultureInfo.InvariantCulture)+
        " linhas existentes do destino em "+Column.DisplayName+" com o DEFAULT nativo revisto "+bound.Candidate.Literal+
        "; manter os restantes valores. Depois, aplicar NOT NULL."+
        " O motor pode criar ou invalidar estatísticas automáticas exclusivamente da coluna selecionada; uma estatística automática criada pelo otimizador pode persistir mesmo após rollback. Estatísticas de utilizador, índices e outras colunas mantêm-se intactos."+
        (PhysicalEffectRequired?" Efeito físico adicional: o ALTER cria exatamente uma unidade de alocação ROW_OVERFLOW no mesmo heap, partição e filegroup; as unidades IN_ROW e LOB originais e todos os bytes históricos não NULL mantêm-se. Exige confirmação física explícita e capacidade de manutenção.":"")+
        " Efeito SHA-256: "+EffectSha256+".";
    internal bool Accepts(string? effect,bool confirmed)=>confirmed&&effect==Effect&&NullCount>0&&Rows>=NullCount&&bound.Candidate.Admitted;
    internal bool MatchesPlan(ExportPlan p)=>SqlServerNativeFillReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.SourceIdentity==a&&bound.TargetIdentity==b;
    internal sealed record Witness(SqlServerNativeExistingDefaultFill.Witness? Signed,SqlServerTypedNullFill.Witness? Typed,SqlServerAdditionalExistingDefaultFill.Witness? Additional=null);
    internal async Task<Witness> VerifyBefore(SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        string? effect,bool confirmed,CancellationToken ct,bool physicalEffectConfirmed=false)
    {
        if(!Accepts(effect,confirmed)||physicalEffectConfirmed!=PhysicalEffectRequired||!bound.Consume())throw new PlanBlockedException("native_existing_fill_consent","Exact unconsumed historical fill approval required.");
        if(bound.Signed is {} s)return new(await SqlServerNativeExistingDefaultFill.VerifyBefore(s,new(s.Digest,s.Effect.NullCount,true,true,true,true),src,st,writer,wt,ct),null);
        if(bound.Typed is {} t)return new(null,await SqlServerTypedNullFill.VerifyBefore(t,new(t.Digest,t.Effect.EffectSha256,t.Effect.NullCount,true,true,true,true),src,st,writer,wt,ct));
        var a=bound.Additional!;return new(null,null,await SqlServerAdditionalExistingDefaultFill.VerifyBefore(a,new(a.Digest,a.Effect.NullCount,true,true,true,true,physicalEffectConfirmed),src,st,writer,wt,ct));
    }
    internal Task VerifyUpdated(Witness w,int count,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)=>
        bound.Signed is {} s&&w.Signed is {} sw?SqlServerNativeExistingDefaultFill.VerifyUpdated(s,sw,count,src,st,writer,wt,ct):
        bound.Typed is {} t&&w.Typed is {} tw?SqlServerTypedNullFill.VerifyUpdated(t,tw,count,src,st,writer,wt,ct):
        bound.Additional is {} a&&w.Additional is {} aw?SqlServerAdditionalExistingDefaultFill.VerifyUpdated(a,aw,count,src,st,writer,wt,ct):throw new PlanBlockedException("native_existing_fill_witness","Exact native witness required.");
    internal Task VerifyAfter(Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)=>
        bound.Signed is {} s&&w.Signed is {} sw?SqlServerNativeExistingDefaultFill.VerifyAfter(s,sw,src,st,writer,wt,ct):
        bound.Typed is {} t&&w.Typed is {} tw?SqlServerTypedNullFill.VerifyAfter(t,tw,src,st,writer,wt,ct):
        bound.Additional is {} a&&w.Additional is {} aw?SqlServerAdditionalExistingDefaultFill.VerifyAfter(a,aw,src,st,writer,wt,ct):throw new PlanBlockedException("native_existing_fill_witness","Exact native witness required.");
    internal Task VerifyCommitted(Witness w,SqlConnection read,SqlTransaction tx,CancellationToken ct)=>
        bound.Signed is {} s&&w.Signed is {} sw?SqlServerNativeExistingDefaultFill.VerifyCommitted(s,sw,read,tx,ct):
        bound.Typed is {} t&&w.Typed is {} tw?SqlServerTypedNullFill.VerifyCommitted(t,tw,read,tx,ct):
        bound.Additional is {} a&&w.Additional is {} aw?SqlServerAdditionalExistingDefaultFill.VerifyCommitted(a,aw,read,tx,ct):throw new PlanBlockedException("native_existing_fill_witness","Exact native witness required.");
}
