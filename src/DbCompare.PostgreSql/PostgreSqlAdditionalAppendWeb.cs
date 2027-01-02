using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string AdditionalAppendGranularity="Independent ordered PostgreSQL additional nullable append (typed review)";
    private const string AdditionalEmptyRequiredAppendGranularity="Independent ordered PostgreSQL additional empty required append (typed review)";
    public static bool AdditionalEmptyRequiredAppendWebQualified=>false;
    private static string AdditionalAppendLabel(bool required)=>required?AdditionalEmptyRequiredAppendGranularity:AdditionalAppendGranularity;
    private static bool AdditionalAppendGate(bool required)=>required?AdditionalEmptyRequiredAppendWebQualified:AdditionalAppendWebQualified;
    private static readonly ConditionalWeakTable<ExportPlan,AdditionalAppendWebExecution> AdditionalAppendWebPlans=new();
    // Admission covers the independently qualified extra scalar declarations
    // with the existing native ordinary-heap/complete-tail guards. Do not
    // require the example fixture's names, count or placement of families.
    // Keep wider recognition ahead of generic exports so unproved typmods
    // and shapes still fail closed.
    public static bool AdditionalAppendWebQualified=>true;
    internal static bool QualifiedAdditionalAppendExtraType(string type)=>type is
        "real" or "double precision" or "time with time zone" or "time(3) with time zone" or
        "interval" or "interval day to second(3)" or "interval year to month";
    private static bool QualifiedAdditionalAppendType(string type)=>QualifiedAdditionalAppendExtraType(type)||NullProductBroadType(type);
    internal static bool QualifiedAdditionalAppendPattern(IEnumerable<(string Type,bool Nullable)> prefix,IEnumerable<(string Type,bool Nullable)> full,bool emptyRequired=false)
    {
        var before=prefix.ToArray();var after=full.ToArray();
        if(before.Length is <1 or >64||after.Length-before.Length<(emptyRequired?1:2)||after.Length-before.Length>64||
           !after.Take(before.Length).SequenceEqual(before)||
           before.Any(c=>!QualifiedAdditionalAppendType(c.Type))||after.Any(c=>!QualifiedAdditionalAppendType(c.Type)))return false;
        var tail=after.Skip(before.Length).ToArray();
        return tail.All(c=>c.Nullable!=emptyRequired)&&tail.Any(c=>QualifiedAdditionalAppendExtraType(c.Type));
    }
    internal static bool QualifiedAdditionalAppendWebShape(ComparisonReport report,ObjectKey table,bool emptyRequired=false)
    {
        try
        {
            if(AdditionalAppendWebSuffix(report,table,emptyRequired).IsEmpty)return false;
            var before=OrderedAppendColumns(report.Target,table).Select(c=>Parse<ColumnDef>(c.Definition));
            var after=OrderedAppendColumns(report.Source,table).Select(c=>Parse<ColumnDef>(c.Definition));
            return QualifiedAdditionalAppendPattern(before.Select(c=>(c.Type,!c.NotNull)),after.Select(c=>(c.Type,!c.NotNull)),emptyRequired);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    internal static bool QualifiedAdditionalToastTransition(bool targetToast,bool sourceToast,bool createsToast)=>
        !targetToast&&sourceToast==createsToast;
    private static bool QualifiedAdditionalAppendNativeShape(AdditionalAppendDraft draft)
    {
        var before=draft.Target.Columns;var after=draft.Source.Columns;
        // BindAdditionalAppendDraft already checks each descriptor against
        // the actual OID/typmod/send and entire native scope. Independently
        // restrict the observed extra descriptors to the qualified family
        // declarations; common columns retain their earlier native contract.
        bool Types(ImmutableArray<AdditionalAppendColumn> columns)=>columns.All(c=>
            c.Extra is not null?QualifiedAdditionalAppendExtraType(c.Canonical):
            c.Common is not null&&NullProductBroadType(c.Canonical));
        return Types(before)&&Types(after)&&
            QualifiedAdditionalAppendPattern(before.Select(c=>(c.Canonical,c.Nullable)),after.Select(c=>(c.Canonical,c.Nullable)),draft.EmptyRequired)&&
            QualifiedAdditionalToastTransition(draft.Target.Toast is not null,draft.Source.Toast is not null,draft.CreatesToast);
    }
    public static bool IsAdditionalAppendWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity is AdditionalAppendGranularity or AdditionalEmptyRequiredAppendGranularity);
    // Existing one-column generic append retains the previously qualified
    // route. The admitted broad native family remains separate; this scope
    // requires at least one actual additional scalar in the appended suffix.
    // Logical candidate recognition only. Actual native OID/typmod/send
    // identity must be observed by the independently closed native descriptor.
    internal static bool AdditionalAppendTypeCandidate(string type)
    {
        if(type is "real" or "double precision" or "time with time zone" or "interval")return true;
        if(type.StartsWith("time(",StringComparison.Ordinal)&&type.EndsWith(") with time zone",StringComparison.Ordinal)&&
            type.Length=="time(".Length+1+") with time zone".Length&&type[5] is >= '0' and <= '6')return true;
        if(!type.StartsWith("interval",StringComparison.Ordinal))return false;
        var suffix=type["interval".Length..];var precision=false;
        if(suffix.Length>=3&&suffix[^3]=='('&&suffix[^2] is >= '0' and <= '6'&&suffix[^1]==')')
        {precision=true;suffix=suffix[..^3];}
        if(precision)return suffix is "" or " second" or " day to second" or " hour to second" or " minute to second";
        return suffix is " year" or " month" or " day" or " hour" or " minute" or " second" or " year to month" or
            " day to hour" or " day to minute" or " day to second" or " hour to minute" or " hour to second" or " minute to second";
    }
    internal static ImmutableArray<ObjectKey> AdditionalAppendWebSuffix(ComparisonReport report,ObjectKey table,bool emptyRequired=false)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||table.Kind!=ObjectKind.Table||table.Parent is not null||
                !report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return [];
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <1 or >64||a.Length-b.Length<(emptyRequired?1:2)||a.Length-b.Length>64||!ExactVisibleAppendPrefix(a,b))return [];
            var defs=a.Concat(b).Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id]))||
                defs.Any(c=>c.TypeSchema!="pg_catalog"||!(NullProductBroadType(c.Type)||AdditionalAppendTypeCandidate(c.Type))||c.Default is not null||c.Identity!=""||c.Generated!=""||c.OwnedSequence||
                    c.Collation is not null||c.CollationSchema is not null||c.Compression!=""||c.Storage!=c.TypeStorage||c.Options is not null||
                    c.StatisticsTarget!=-1||!c.IsLocal||c.InheritanceCount!=0))return [];
            var suffix=a.Skip(b.Length).ToArray();var tail=suffix.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(tail.Any(c=>c.NotNull!=emptyRequired)||tail.All(c=>!AdditionalAppendTypeCandidate(c.Type)))return [];
            return suffix.Select(c=>c.Key).ToImmutableArray();
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return [];}
    }
    private static bool AdditionalAppendCandidate(ComparisonReport report,Difference d,bool emptyRequired=false)=>d.Action==ChangeAction.Add&&d.Key.Kind==ObjectKind.Column&&d.Key.Parent is not null&&
        AdditionalAppendWebSuffix(report,new(ObjectKind.Table,d.Key.Schema,d.Key.Parent),emptyRequired).Contains(d.Key);
    private static ComparisonReport PromoteAdditionalEmptyRequiredAppendCandidates(ComparisonReport report)=>report with{Differences=report.Differences.Select(d=>
        AdditionalAppendCandidate(report,d,true)?AdditionalEmptyRequiredAppendWebQualified&&QualifiedAdditionalAppendWebShape(report,new(ObjectKind.Table,d.Key.Schema,d.Key.Parent!),true)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=AdditionalEmptyRequiredAppendGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:
            d with{ExportSupported=false,UnsupportedReason="Additional native empty required append is not admitted.",SelectionGranularity=null,Risks=d.Risks.Append(Risk.Unsupported).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    private static bool RequestsAdditionalAppendWeb(ComparisonReport report,SelectionRequest request)=>report.Differences.Any(d=>
        request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity is AdditionalAppendGranularity or AdditionalEmptyRequiredAppendGranularity||AdditionalAppendCandidate(report,d)||AdditionalAppendCandidate(report,d,true)));
    public static bool RecognizedAdditionalAppendSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>
        plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity is AdditionalAppendGranularity or AdditionalEmptyRequiredAppendGranularity||AdditionalAppendCandidate(report,d)||AdditionalAppendCandidate(report,d,true)));
    private static string AdditionalAppendWebScript(AdditionalAppendDraft draft)=>"-- PostgreSQL typed additional ordered "+(draft.EmptyRequired?"empty required":"nullable")+" append review; use only eligible Apply.\n"+
        string.Join("\n",draft.Commands.Select(q=>"-- "+q))+"\n";
    private static async Task<ExportPlan?> TryAdditionalAppendWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsAdditionalAppendWeb(report,selection))return null;
        bool emptyRequired=report.Differences.Any(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(AdditionalAppendCandidate(report,d,true)||d.SelectionGranularity==AdditionalEmptyRequiredAppendGranularity));
        if(!AdditionalAppendGate(emptyRequired))throw new PlanBlockedException(emptyRequired?"pg_additional_empty_required_append_gate":"pg_additional_nullable_append_gate","Additional native append is not admitted.");
        if(emptyRequired)selection=CanonicalEmptyRequiredAppendSelection(selection);
        var included=Planning.CloseSelection(report,selection);
        var selected=report.Differences.Where(d=>included.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        if(selection.AllowDestructive||selection.IncludeDependencies||selected.Length<(emptyRequired?1:2)||selected.Length>64||
            selected.Any(d=>!AdditionalAppendCandidate(report,d,emptyRequired)||emptyRequired&&d.SelectionGranularity!=AdditionalEmptyRequiredAppendGranularity)||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_additional_nullable_append_selection","Select the complete independent tail of one existing table; no generic fallback.");
        var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        if(!QualifiedAdditionalAppendWebShape(report,table,emptyRequired))
            throw new PlanBlockedException("pg_additional_nullable_append_unqualified_shape","Only the independently native-qualified ordered additional scalar shape is admitted; other typmods and compositions remain closed.");
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        if(ClusterEndpoint(s)!=report.SourceEndpoint||ClusterEndpoint(t)!=report.TargetEndpoint||ClusterEndpoint(s)==ClusterEndpoint(t))
            throw new PlanBlockedException("pg_additional_nullable_append_endpoint","Exact independent metadata readers required.");
        var a=await ReadAdditionalAppendEndpoint(s,table,null,false,false,false,ct);var initial=await ReadAdditionalAppendEndpoint(t,table,null,false,false,false,ct);
        var transition=initial.Native.Toast is null&&a.Native.Toast is not null;
        var b=transition?await ReadAdditionalAppendEndpoint(t,table,null,false,true,false,ct):initial;
        RequireAdditionalAppend(SameAdditionalAppendScope(initial.Native,b.Native)&&initial.Catalog.Fingerprint==b.Catalog.Fingerprint,"pg_additional_nullable_append_stale_target");
        if(a.Catalog.Fingerprint!=report.SourceFingerprint||b.Catalog.Fingerprint!=report.TargetFingerprint||a.Principal==a.Native.Environment.Owner||b.Principal==b.Native.Environment.Owner)
            throw new PlanBlockedException("pg_additional_nullable_append_metadata","Exact independent metadata readers required. Recompare.");
        // Shape-only empty witness is NOT row evidence: actual owner reads
        // complete destination rows only when credentials are supplied at Apply.
        var placeholder=S.Capture(AdditionalAppendProjection(a.Native),Array.Empty<ImmutableArray<NativeScalarValue>>());
        var draft=BindAdditionalAppendDraft(report,selection,a.Native,b.Native,placeholder,emptyRequired)
            ??throw new PlanBlockedException("pg_additional_nullable_append_scope","Exact append-tail scope unavailable; no generic fallback.");
        if(!QualifiedAdditionalAppendNativeShape(draft))
            throw new PlanBlockedException("pg_additional_nullable_append_unqualified_shape","Exact native additional append qualification shape or TOAST transition unavailable.");
        var proof=AdditionalAppendWebExecution.MetadataDigest(draft,a,b);
        var plan=Planning.CreatePlan(report,selection,included,AdditionalAppendWebScript(draft),
            [emptyRequired?"Complete ordered required additional native scalar suffix without DEFAULT. Target must be empty; source rows are not copied and no historical value is filled.":"Complete ordered additional native scalar nullable append; IEEE bits, native time offsets, interval month/day/microsecond values and duplicate tuples remain intact; new cells are NULL. Source rows are not copied.",
             emptyRequired?"Metadata-only review: zero rows are NOT verified. The actual owner proves the target empty at Apply and again under ACCESS EXCLUSIVE; any existing or late row rejects.":"The actual owner supplies the complete row witness at Apply; the metadata-only preview does not attest row contents.",
             "Confirm restorable backup and exclusive maintenance; the product does not attest backup contents.",
             "Scoped additional native "+(emptyRequired?"empty required":"nullable")+" append metadata SHA-256: "+proof]);
        plan=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=AdditionalAppendLabel(emptyRequired)}).ToImmutableArray()};
        AdditionalAppendWebPlans.Add(plan,new(plan,report,draft,a,b,proof));
        return plan;
    }
    public static AdditionalAppendWebExecution? PrepareAdditionalAppendWebExecution(ExportPlan plan,ComparisonReport report)=>
        AdditionalAppendWebPlans.TryGetValue(plan,out var actual)&&actual.Qualified&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;

    public sealed class AdditionalAppendWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly AdditionalAppendDraft draft;
        private readonly AdditionalAppendRead source,target;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal AdditionalAppendWebExecution(ExportPlan plan,ComparisonReport report,AdditionalAppendDraft draft,AdditionalAppendRead source,AdditionalAppendRead target,string digest)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;EvidenceSha256=digest;planHash=plan.PlanSha256;}
        public bool Qualified=>AdditionalAppendGate(draft.EmptyRequired);
        public bool EmptyRequired=>draft.EmptyRequired;
        public string EvidenceSha256{get;}
        public string Sql=>string.Join("\n",draft.Commands);
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>draft.Selected.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(AdditionalAppendDraft d,AdditionalAppendRead a,AdditionalAppendRead b)=>ModelJson.Hash(ModelJson.Serialize(new{Scope=d.EmptyRequired?"pg_additional_empty_required_append_web_metadata_v1":"pg_additional_nullable_append_web_metadata_v1",d.Table,d.Selected,d.Commands,d.TypedColumns,
            InitialSource=d.InitialSource.Fingerprint,InitialTarget=d.InitialTarget.Fingerprint,Expected=d.ExpectedTarget.Fingerprint,d.Source,d.Target,d.CreatesToast,SourceReader=a.Principal,TargetReader=b.Principal,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest}));
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsAdditionalAppendWebReview(approved)&&
            Qualified&&QualifiedAdditionalAppendWebShape(report,draft.Table,draft.EmptyRequired)&&QualifiedAdditionalAppendNativeShape(draft)&&
            approved.Changes.All(c=>c.SelectionGranularity==AdditionalAppendLabel(draft.EmptyRequired)&&c.Action==ChangeAction.Add)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Selected)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.AddedDependencies.IsEmpty&&!approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==AdditionalAppendWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(value.Differences))==ModelJson.Hash(ModelJson.Serialize(report.Differences));
        public bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&AdditionalAppendWebPlans.TryGetValue(fresh,out var other)&&other.EmptyRequired==EmptyRequired&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
               !a.Matches(draft.Source.Environment.Database)||!b.Matches(draft.Target.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||Interlocked.Exchange(ref consumed,1)!=0)
                return ("rejected","pg_additional_nullable_append_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareAdditionalAppendExecutionReviewAsync(sourceReader,targetReader,writer,report,request,ct,draft.EmptyRequired);
                if(!QualifiedAdditionalAppendNativeShape(actual.Draft)||MetadataDigest(actual.Draft,actual.Source,actual.Target)!=EvidenceSha256||
                    !SameAdditionalAppendRead(source,actual.Source)||!SameAdditionalAppendRead(target,actual.Target))
                    return ("rejected","pg_additional_nullable_append_stale_review");
                var result=await ExecuteAdditionalAppendNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,false,ct);
                return (result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(PlanBlockedException ex) when(draft.EmptyRequired&&ex.Code=="pg_additional_nullable_append_row_witness")
            {return ("rejected","pg_additional_empty_required_append_owner_witness");}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return ("rejected","pg_additional_nullable_append_web_preflight");}
        }
    }
}
