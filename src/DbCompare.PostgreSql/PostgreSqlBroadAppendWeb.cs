using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string BroadAppendGranularity="Independent ordered PostgreSQL broad nullable append (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,BroadAppendWebExecution> BroadAppendWebPlans=new();
    public static bool BroadAppendWebQualified=>false;
    public static bool IsBroadAppendWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==BroadAppendGranularity);
    // Existing one-column generic append retains the previously qualified
    // route. Ordered noninteger suffix goes only through this native proof.
    internal static ImmutableArray<ObjectKey> BroadAppendWebSuffix(ComparisonReport report,ObjectKey table)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||table.Kind!=ObjectKind.Table||table.Parent is not null||
                !report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return [];
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <1 or >64||a.Length-b.Length is <2 or >64||!ExactVisibleAppendPrefix(a,b))return [];
            var defs=a.Concat(b).Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id]))||
                defs.Any(c=>c.TypeSchema!="pg_catalog"||!NullProductBroadType(c.Type)||c.Default is not null||c.Identity!=""||c.Generated!=""||c.OwnedSequence||
                    c.Collation is not null||c.CollationSchema is not null||c.Compression!=""||c.Storage!=c.TypeStorage||c.Options is not null||
                    c.StatisticsTarget!=-1||!c.IsLocal||c.InheritanceCount!=0))return [];
            var suffix=a.Skip(b.Length).ToArray();var tail=suffix.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(tail.Any(c=>c.NotNull)||tail.All(c=>c.Type is "smallint" or "integer" or "bigint"))return [];
            return suffix.Select(c=>c.Key).ToImmutableArray();
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return [];}
    }
    private static bool BroadAppendCandidate(ComparisonReport report,Difference d)=>d.Action==ChangeAction.Add&&d.Key.Kind==ObjectKind.Column&&d.Key.Parent is not null&&
        BroadAppendWebSuffix(report,new(ObjectKind.Table,d.Key.Schema,d.Key.Parent)).Contains(d.Key);
    private static bool RequestsBroadAppendWeb(ComparisonReport report,SelectionRequest request)=>report.Differences.Any(d=>
        request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==BroadAppendGranularity||BroadAppendCandidate(report,d)));
    public static bool RecognizedBroadAppendSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>
        plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==BroadAppendGranularity||BroadAppendCandidate(report,d)));
    private static string BroadAppendWebScript(BroadAppendDraft draft)=>"-- PostgreSQL typed broad ordered nullable append review; use only eligible Apply.\n"+
        string.Join("\n",draft.Commands.Select(q=>"-- "+q))+"\n";
    private static async Task<ExportPlan?> TryBroadAppendWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsBroadAppendWeb(report,selection))return null;
        if(!BroadAppendWebQualified)throw new PlanBlockedException("pg_broad_nullable_append_gate","Broad native nullable append is not admitted.");
        var included=Planning.CloseSelection(report,selection);
        var selected=report.Differences.Where(d=>included.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        if(selection.AllowDestructive||selection.IncludeDependencies||selected.Length is <2 or >64||
            selected.Any(d=>!BroadAppendCandidate(report,d))||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_broad_nullable_append_selection","Select the complete independent tail of one existing table; no generic fallback.");
        var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        if(ClusterEndpoint(s)!=report.SourceEndpoint||ClusterEndpoint(t)!=report.TargetEndpoint||ClusterEndpoint(s)==ClusterEndpoint(t))
            throw new PlanBlockedException("pg_broad_nullable_append_endpoint","Exact independent metadata readers required.");
        var a=await ReadBroadAppendEndpoint(s,table,null,false,false,false,ct);var initial=await ReadBroadAppendEndpoint(t,table,null,false,false,false,ct);
        var transition=initial.Native.Toast is null&&a.Native.Toast is not null;
        var b=transition?await ReadBroadAppendEndpoint(t,table,null,false,true,false,ct):initial;
        RequireBroadAppend(SameBroadAppendScope(initial.Native,b.Native)&&initial.Catalog.Fingerprint==b.Catalog.Fingerprint,"pg_broad_nullable_append_stale_target");
        if(a.Catalog.Fingerprint!=report.SourceFingerprint||b.Catalog.Fingerprint!=report.TargetFingerprint||a.Principal==a.Native.Environment.Owner||b.Principal==b.Native.Environment.Owner)
            throw new PlanBlockedException("pg_broad_nullable_append_metadata","Exact independent metadata readers required. Recompare.");
        // Shape-only empty witness is NOT row evidence: actual owner reads
        // complete destination rows only when credentials are supplied at Apply.
        var placeholder=NativeScalarWitness.Capture(BroadAppendColumns(b.Native,b.Native.Columns.Length),Array.Empty<ImmutableArray<NativeScalarValue>>(),
            mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
        var draft=BindBroadAppendDraft(report,selection,a.Native,b.Native,placeholder)
            ??throw new PlanBlockedException("pg_broad_nullable_append_scope","Exact append-tail scope unavailable; no generic fallback.");
        var proof=BroadAppendWebExecution.MetadataDigest(draft,a,b);
        var plan=Planning.CreatePlan(report,selection,included,BroadAppendWebScript(draft),
            ["Complete ordered independent nullable append; existing rows stay intact and new cells are NULL. Source rows are not copied.",
             "The actual owner supplies the complete row witness at Apply; the metadata-only preview does not attest row contents.",
             "Confirm restorable backup and exclusive maintenance; the product does not attest backup contents.",
             "Scoped native nullable append metadata SHA-256: "+proof]);
        plan=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=BroadAppendGranularity}).ToImmutableArray()};
        BroadAppendWebPlans.Add(plan,new(plan,report,draft,a,b,proof));
        return plan;
    }
    public static BroadAppendWebExecution? PrepareBroadAppendWebExecution(ExportPlan plan,ComparisonReport report)=>
        BroadAppendWebQualified&&BroadAppendWebPlans.TryGetValue(plan,out var actual)&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;

    public sealed class BroadAppendWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly BroadAppendDraft draft;
        private readonly BroadAppendRead source,target;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal BroadAppendWebExecution(ExportPlan plan,ComparisonReport report,BroadAppendDraft draft,BroadAppendRead source,BroadAppendRead target,string digest)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;EvidenceSha256=digest;planHash=plan.PlanSha256;}
        public string EvidenceSha256{get;}
        public string Sql=>string.Join("\n",draft.Commands);
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>draft.Selected.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(BroadAppendDraft d,BroadAppendRead a,BroadAppendRead b)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_broad_nullable_append_web_metadata_v1",d.Table,d.Selected,d.Commands,d.TypedColumns,
            InitialSource=d.InitialSource.Fingerprint,InitialTarget=d.InitialTarget.Fingerprint,Expected=d.ExpectedTarget.Fingerprint,d.Source,d.Target,d.CreatesToast,SourceReader=a.Principal,TargetReader=b.Principal,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest}));
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsBroadAppendWebReview(approved)&&
            approved.Changes.All(c=>c.SelectionGranularity==BroadAppendGranularity&&c.Action==ChangeAction.Add)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Selected)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.AddedDependencies.IsEmpty&&!approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==BroadAppendWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(value.Differences))==ModelJson.Hash(ModelJson.Serialize(report.Differences));
        public bool MatchesFreshPlan(ExportPlan fresh)=>BroadAppendWebQualified&&BroadAppendWebPlans.TryGetValue(fresh,out var other)&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!BroadAppendWebQualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
               !a.Matches(draft.Source.Environment.Database)||!b.Matches(draft.Target.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||Interlocked.Exchange(ref consumed,1)!=0)
                return ("rejected","pg_broad_nullable_append_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareBroadAppendExecutionReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                if(MetadataDigest(actual.Draft,actual.Source,actual.Target)!=EvidenceSha256||!SameBroadAppendRead(source,actual.Source)||!SameBroadAppendRead(target,actual.Target))
                    return ("rejected","pg_broad_nullable_append_stale_review");
                var result=await ExecuteBroadAppendNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,false,ct);
                return (result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return ("rejected","pg_broad_nullable_append_web_preflight");}
        }
    }
}
