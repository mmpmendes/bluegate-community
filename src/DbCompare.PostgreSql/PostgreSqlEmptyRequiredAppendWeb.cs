using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string EmptyRequiredAppendGranularity="Independent PostgreSQL empty-table NOT NULL append (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,EmptyRequiredAppendWebExecution> EmptyRequiredAppendWebPlans=new();
    public static bool EmptyRequiredAppendWebQualified=>false;
    public static bool IsEmptyRequiredAppendWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==EmptyRequiredAppendGranularity);
    // Required suffix with no DEFAULT is distinct from every nullable ADD
    // or historical DEFAULT path. No generic fallback or partial suffix.
    internal static ImmutableArray<ObjectKey> EmptyRequiredAppendWebSuffix(ComparisonReport report,ObjectKey table)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||table.Kind!=ObjectKind.Table||table.Parent is not null||
                !report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return [];
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <1 or >64||a.Length-b.Length is <1 or >64||!ExactVisibleAppendPrefix(a,b))return [];
            var defs=a.Concat(b).Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id]))||
                defs.Any(c=>c.TypeSchema!="pg_catalog"||!NullProductBroadType(c.Type)||c.Default is not null||c.Identity!=""||c.Generated!=""||c.OwnedSequence||
                    c.Collation is not null||c.CollationSchema is not null||c.Compression!=""||c.Storage!=c.TypeStorage||c.Options is not null||
                    c.StatisticsTarget!=-1||!c.IsLocal||c.InheritanceCount!=0))return [];
            var suffix=a.Skip(b.Length).ToArray();var tail=suffix.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(tail.Any(c=>!c.NotNull))return [];
            return suffix.Select(c=>c.Key).ToImmutableArray();
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return [];}
    }
    private static bool EmptyRequiredAppendCandidate(ComparisonReport report,Difference d)=>d.Action==ChangeAction.Add&&d.Key.Kind==ObjectKind.Column&&d.Key.Parent is not null&&
        EmptyRequiredAppendWebSuffix(report,new(ObjectKind.Table,d.Key.Schema,d.Key.Parent)).Contains(d.Key);
    private static ComparisonReport PromoteEmptyRequiredAppendWebCandidates(ComparisonReport report)
    {
        if(!EmptyRequiredAppendWebQualified)return report;
        return report with{Differences=report.Differences.Select(d=>EmptyRequiredAppendCandidate(report,d)&&!d.ExportSupported?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=EmptyRequiredAppendGranularity,
                Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    internal static SelectionRequest CanonicalEmptyRequiredAppendSelection(SelectionRequest selection)
    {
        if(selection.ObjectIds.IsDefaultOrEmpty||selection.ObjectIds.Length>64||selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length)
            throw new PlanBlockedException("pg_empty_required_append_selection","Select the exact ordered independent required suffix.");
        return selection with{ObjectIds=selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray()};
    }
    private static bool RequestsEmptyRequiredAppendWeb(ComparisonReport report,SelectionRequest request)=>report.Differences.Any(d=>
        request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==EmptyRequiredAppendGranularity||EmptyRequiredAppendCandidate(report,d)));
    public static bool RecognizedEmptyRequiredAppendSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>
        plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==EmptyRequiredAppendGranularity||EmptyRequiredAppendCandidate(report,d)));
    private static string EmptyRequiredAppendWebScript(EmptyRequiredAppendDraft draft)=>"-- PostgreSQL typed ordered empty-table required append review; use only eligible Apply.\n"+
        string.Join("\n",draft.Commands.Select(q=>"-- "+q))+"\n";
    private static async Task<ExportPlan?> TryEmptyRequiredAppendWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsEmptyRequiredAppendWeb(report,selection))return null;
        if(!EmptyRequiredAppendWebQualified)throw new PlanBlockedException("pg_empty_required_append_gate","Empty native required append is not admitted.");
        selection=CanonicalEmptyRequiredAppendSelection(selection);
        var included=Planning.CloseSelection(report,selection);
        var selected=report.Differences.Where(d=>included.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        if(selection.AllowDestructive||selection.IncludeDependencies||selected.Length is <1 or >64||
            selected.Any(d=>!EmptyRequiredAppendCandidate(report,d)||d.SelectionGranularity!=EmptyRequiredAppendGranularity)||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_empty_required_append_selection","Select the complete independent tail of one existing table; no generic fallback.");
        var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        if(ClusterEndpoint(s)!=report.SourceEndpoint||ClusterEndpoint(t)!=report.TargetEndpoint||ClusterEndpoint(s)==ClusterEndpoint(t))
            throw new PlanBlockedException("pg_empty_required_append_endpoint","Exact independent metadata readers required.");
        var a=await ReadBroadAppendEndpoint(s,table,null,false,false,false,ct);var initial=await ReadBroadAppendEndpoint(t,table,null,false,false,false,ct);
        var transition=initial.Native.Toast is null&&a.Native.Toast is not null;
        var b=transition?await ReadBroadAppendEndpoint(t,table,null,false,true,false,ct):initial;
        RequireEmptyRequiredAppend(SameBroadAppendScope(initial.Native,b.Native)&&initial.Catalog.Fingerprint==b.Catalog.Fingerprint,"pg_empty_required_append_stale_target");
        if(a.Catalog.Fingerprint!=report.SourceFingerprint||b.Catalog.Fingerprint!=report.TargetFingerprint||a.Principal==a.Native.Environment.Owner||b.Principal==b.Native.Environment.Owner)
            throw new PlanBlockedException("pg_empty_required_append_metadata","Exact independent metadata readers required. Recompare.");
        // Metadata-only projection deliberately contains NO row witness.
        // The legitimate owner supplies exact zero rows at Apply, then the
        // native executor proves zero again under ACCESS EXCLUSIVE.
        var draft=BindEmptyRequiredAppendMetadataDraft(report,selection,a.Native,b.Native)
            ??throw new PlanBlockedException("pg_empty_required_append_scope","Exact empty-table required suffix scope unavailable; no generic fallback.");
        if(draft.OwnerRowsObserved||draft.OriginalRows is not null)
            throw new PlanBlockedException("pg_empty_required_append_metadata","Metadata cannot attest owner rows.");
        var proof=EmptyRequiredAppendWebExecution.MetadataDigest(draft,a,b);
        var plan=Planning.CreatePlan(report,selection,included,EmptyRequiredAppendWebScript(draft),
            ["Complete ordered independent NOT NULL columns without DEFAULT; the target must be empty. No source rows are copied and no historical values are filled.",
             "Metadata-only review: zero rows are NOT yet verified. The actual owner proves the target empty at Apply and again under the native ACCESS EXCLUSIVE lock; any existing or late row rejects.",
             "Confirm restorable backup and exclusive maintenance; the product does not attest backup contents.",
             "Scoped native empty required append metadata SHA-256: "+proof]);
        plan=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=EmptyRequiredAppendGranularity}).ToImmutableArray()};
        EmptyRequiredAppendWebPlans.Add(plan,new(plan,report,draft,a,b,proof));
        return plan;
    }
    public static EmptyRequiredAppendWebExecution? PrepareEmptyRequiredAppendWebExecution(ExportPlan plan,ComparisonReport report)=>
        EmptyRequiredAppendWebQualified&&EmptyRequiredAppendWebPlans.TryGetValue(plan,out var actual)&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;

    public sealed class EmptyRequiredAppendWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly EmptyRequiredAppendDraft draft;
        private readonly BroadAppendRead source,target;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal EmptyRequiredAppendWebExecution(ExportPlan plan,ComparisonReport report,EmptyRequiredAppendDraft draft,BroadAppendRead source,BroadAppendRead target,string digest)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;EvidenceSha256=digest;planHash=plan.PlanSha256;}
        public string EvidenceSha256{get;}
        public bool OwnerRowsPending=>!draft.OwnerRowsObserved&&draft.OriginalRows is null;
        public string Sql=>string.Join("\n",draft.Commands);
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>draft.Selected.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(EmptyRequiredAppendDraft d,BroadAppendRead a,BroadAppendRead b)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_empty_required_append_web_metadata_v1",d.Table,d.Selected,d.Commands,d.TypedColumns,
            InitialSource=d.InitialSource.Fingerprint,InitialTarget=d.InitialTarget.Fingerprint,Expected=d.ExpectedTarget.Fingerprint,d.Source,d.Target,d.CreatesToast,SourceReader=a.Principal,TargetReader=b.Principal,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest}));
        public bool MatchesPlan(ExportPlan approved)=>OwnerRowsPending&&ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsEmptyRequiredAppendWebReview(approved)&&
            approved.Changes.All(c=>c.SelectionGranularity==EmptyRequiredAppendGranularity&&c.Action==ChangeAction.Add)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Selected)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.AddedDependencies.IsEmpty&&!approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==EmptyRequiredAppendWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(value.Differences))==ModelJson.Hash(ModelJson.Serialize(report.Differences));
        public bool MatchesFreshPlan(ExportPlan fresh)=>EmptyRequiredAppendWebQualified&&EmptyRequiredAppendWebPlans.TryGetValue(fresh,out var other)&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!EmptyRequiredAppendWebQualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
               !a.Matches(draft.Source.Environment.Database)||!b.Matches(draft.Target.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||Interlocked.Exchange(ref consumed,1)!=0)
                return ("rejected","pg_empty_required_append_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareEmptyRequiredAppendExecutionReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                if(!actual.Draft.OwnerRowsObserved||actual.Owner.Rows is not {RowCount:0,ByteCount:0}||MetadataDigest(actual.Draft,actual.Source,actual.Target)!=EvidenceSha256||!SameBroadAppendRead(source,actual.Source)||!SameBroadAppendRead(target,actual.Target))
                    return ("rejected","pg_empty_required_append_stale_review");
                var result=await ExecuteEmptyRequiredAppendNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,false,ct);
                return (result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(PlanBlockedException ex) when(ex.Code=="pg_empty_required_append_nonempty"){return ("rejected",ex.Code);}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return ("rejected","pg_empty_required_append_web_preflight");}
        }
    }
}
