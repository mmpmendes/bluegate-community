using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    private const string AdditionalDefaultWebGranularity="Independent PostgreSQL additional literal DEFAULT (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,AdditionalDefaultWebExecution> AdditionalDefaultWebPlans=new();
    public static bool AdditionalRequiredDefaultWebQualified=>true;
    public static bool AdditionalNullableDefaultWebQualified=>true;
    private static bool AdditionalDefaultWebQualified(bool required)=>required?AdditionalRequiredDefaultWebQualified:AdditionalNullableDefaultWebQualified;
    private static bool AdditionalDefaultLiteralType(string type)=>type is "real" or "double precision" or "time with time zone" or "interval";
    private static bool IsExtraDefaultAddition(Difference d)
    {
        try
        {
            return d.Key.Kind==ObjectKind.Column&&d.Key.Parent is not null&&d.Action==ChangeAction.Add&&d.SourceDefinition is not null&&
                Parse<ColumnDef>(d.SourceDefinition) is {} c&&c.Default is not null&&AdditionalAppendTypeCandidate(c.Type);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return false;}
    }
    // Recognition is broader than admission. An additional native DEFAULT
    // cannot escape to a generic exporter even if its exact suffix is
    // impossible, mixed with unsupported expressions, or gate remains closed.
    private static bool AdditionalDefaultRecognized(ComparisonReport report,Difference d)
    {
        if(report.Engine!=Engine.PostgreSql||d.Key.Kind!=ObjectKind.Column||d.Key.Parent is null||d.Action!=ChangeAction.Add)return false;
        return d.SelectionGranularity==AdditionalDefaultWebGranularity||MixedAdditionalDefaultRecognized(report,d)||IsExtraDefaultAddition(d)||
            report.Differences.Any(x=>x.Key.Schema==d.Key.Schema&&x.Key.Parent==d.Key.Parent&&IsExtraDefaultAddition(x));
    }
    internal static bool? AdditionalDefaultWebCandidate(ComparisonReport report,Difference d)
    {
        try
        {
            if(!AdditionalDefaultRecognized(report,d)||d.SelectionGranularity is not(null or AdditionalDefaultWebGranularity))return null;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent!);
            if(!report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return null;
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <2 or >64||a.Length-b.Length is <1 or >64||a.Length>128||!ExactVisibleAppendPrefix(a,b)||
                a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return null;
            bool Ordinary(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&(NullProductBroadType(c.Type)||AdditionalAppendTypeCandidate(c.Type))&&
                c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&c.Collation is null&&c.CollationSchema is null&&c.Compression==""&&
                c.Storage==c.TypeStorage&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&
                (c.Default is null||BroadDefaultLiteralCandidate(c.Default));
            if(a.Concat(b).Any(o=>!Ordinary(Parse<ColumnDef>(o.Definition))))return null;
            var tail=a.Skip(b.Length).ToArray();var obj=tail.SingleOrDefault(o=>o.Id==d.Id);
            if(obj is null||obj.Definition!=d.SourceDefinition||d.TargetDefinition is not null)return null;
            var selected=Parse<ColumnDef>(obj.Definition);
            // Complete fixed-width additional suffix, all same historical
            // effect kind. Native pinned singleton CONST and exact float or
            // temporal binary literal still required before a review exists.
            return tail.Select(o=>Parse<ColumnDef>(o.Definition)).All(c=>AdditionalDefaultLiteralType(c.Type)&&c.Default is not null&&c.NotNull==selected.NotNull)?
                selected.NotNull:null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static ComparisonReport PromoteAdditionalDefaultWebCandidates(ComparisonReport report)
    {
        return report with{Differences=report.Differences.Select(d=>MixedAdditionalDefaultRecognized(report,d)?PromoteMixedDefaultDifference(report,d):AdditionalDefaultWebCandidate(report,d) is {} required&&AdditionalDefaultWebQualified(required)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=AdditionalDefaultWebGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    public static bool IsPgAdditionalDefaultWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&(IsPreserveHistoryDefaultWebScope(plan)||plan.Changes.Any(c=>c.SelectionGranularity is AdditionalDefaultWebGranularity or MixedAdditionalDefaultWebGranularity));
    private static bool RequestsAdditionalDefaultWeb(ComparisonReport report,SelectionRequest request)=>report.Differences.Any(d=>
        request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&AdditionalDefaultRecognized(report,d));
    public static bool RecognizedPgAdditionalDefaultWebSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>
        plan.Included.Contains(d.Id,StringComparer.Ordinal)&&AdditionalDefaultRecognized(report,d));
    private static string AdditionalDefaultWebScript(AdditionalDefaultDraft draft)=>"-- PostgreSQL typed additional literal DEFAULT review; use only eligible Apply.\n"+
        string.Join("\n",draft.Commands.Select(sql=>"-- "+sql))+"\n";
    private static async Task<ExportPlan?> TryAdditionalDefaultWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsAdditionalDefaultWeb(report,selection))return null;
        if(report.Differences.Any(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&MixedAdditionalDefaultRecognized(report,d)))
            return await TryMixedAdditionalDefaultWebPlan(report,selection,source,target,ct);
        if(selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >64||
            selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length)
            throw new PlanBlockedException("pg_additional_default_web_selection","Select the complete independent additional DEFAULT suffix.");
        selection=selection with{ObjectIds=selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray()};
        var selected=report.Differences.Where(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        var kinds=selected.Select(d=>AdditionalDefaultWebCandidate(report,d)).Distinct().ToArray();
        if(kinds is not [var kind]||kind is not {} required||!AdditionalDefaultWebQualified(required)||selected.Length!=selection.ObjectIds.Length||
            selected.Any(d=>d.SelectionGranularity!=AdditionalDefaultWebGranularity)||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_additional_default_web_gate","Exact typed additional DEFAULT operation is not admitted.");
        var included=Planning.CloseSelection(report,selection);var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireAdditionalDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t),"pg_additional_default_web_endpoint");
        var a=await ReadAdditionalDefaultEndpoint(s,table,null,false,false,ct);
        var b=await ReadAdditionalDefaultEndpoint(t,table,null,false,false,ct,captureJournal:true);
        RequireAdditionalDefault(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Scope.Environment.Owner&&b.Principal!=b.Native.Scope.Environment.Owner&&b.Locked is not null,"pg_additional_default_web_metadata");
        // Shape-only witness, not historical row count attestation. Apply
        // independently observes every actual row through legitimate owner.
        var witness=S.Capture(AdditionalAppendProjection(b.Native.Scope),Array.Empty<ImmutableArray<NativeScalarValue>>());
        var placeholder=new AdditionalDefaultRows(witness,[],ModelJson.Hash(ModelJson.Serialize(new{b.Native.Digest,witness})));
        var draft=BindAdditionalDefaultDraft(report,selection,a.Native,b.Native,placeholder,required);
        RequireAdditionalDefault(draft is not null,"pg_additional_default_web_scope");
        var proof=AdditionalDefaultWebExecution.MetadataDigest(draft!,a,b);
        var plan=Planning.CreatePlan(report,selection,included,AdditionalDefaultWebScript(draft!),
            ["ADD DEFAULT supplies the reviewed current literals to every existing destination row and future omitted value. Existing destination columns and historical missing values remain intact.",
             "The complete destination tuples are read by the actual owner at Apply and rechecked under the native lock. Preview does not attest row counts or contents.",
             "Confirm a restorable backup and exclusive maintenance. No source data is copied; backup contents are not attested by this review.",
             "Scoped typed additional DEFAULT metadata SHA-256: "+proof]);
        AdditionalDefaultWebPlans.Add(plan,new(plan,report,draft!,a,b,proof));return plan;
    }
    public static PgAdditionalDefaultWebExecution? PreparePgAdditionalDefaultWebExecution(ExportPlan plan,ComparisonReport report)
    {
        if(IsPreserveHistoryDefaultWebScope(plan))return PreparePreserveHistoryDefaultWebExecution(plan,report);
        if(MixedAdditionalDefaultWebPlans.TryGetValue(plan,out var mixed))return mixed.Qualified&&mixed.MatchesPlan(plan)&&mixed.MatchesReport(report)?mixed:null;
        return AdditionalDefaultWebPlans.TryGetValue(plan,out var value)&&value.Qualified&&value.MatchesPlan(plan)&&value.MatchesReport(report)?value:null;
    }
    public abstract class PgAdditionalDefaultWebExecution
    {
        internal PgAdditionalDefaultWebExecution(){}
        public abstract bool Qualified{get;}
        public abstract string EvidenceSha256{get;}
        public abstract string Operation{get;}
        public abstract string Sql{get;}
        public abstract ObjectKey Table{get;}
        public abstract string Owner{get;}
        public abstract string ExistingRowsEffect{get;}
        public virtual bool? RequiresEmpty=>null;
        public virtual bool? OwnerRowsPending=>null;
        public virtual string? HistoricalIntent=>null;
        public virtual int? HistoricalRows=>null;
        public virtual string? HistoricalEffectSha256=>null;
        public abstract ImmutableArray<CatalogObject> Expected{get;}
        public abstract ImmutableArray<string> AddedCoverage{get;}
        public abstract ImmutableArray<string> RemovedCoverage{get;}
        public abstract bool MatchesPlan(ExportPlan approved);
        public abstract bool MatchesFreshPlan(ExportPlan fresh);
        public abstract bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest);
        public abstract Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? effect,bool historicalConfirmed,CancellationToken ct);
    }
    public sealed class AdditionalDefaultWebExecution:PgAdditionalDefaultWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly AdditionalDefaultDraft draft;
        private readonly AdditionalDefaultRead source,target;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal AdditionalDefaultWebExecution(ExportPlan plan,ComparisonReport report,AdditionalDefaultDraft draft,AdditionalDefaultRead source,AdditionalDefaultRead target,string evidence)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;EvidenceSha256=evidence;planHash=plan.PlanSha256;}
        public override bool Qualified=>AdditionalDefaultWebQualified(draft.Required);
        public override string EvidenceSha256{get;}
        public override string Operation=>draft.Required?"addRequiredDefault":"addNullableDefault";
        public override string Sql=>string.Join("\n",draft.Commands);
        public override ObjectKey Table=>draft.Table;
        public override string Owner=>draft.Owner;
        public override string ExistingRowsEffect=>"PostgreSQL: serão adicionadas as colunas "+(draft.Required?"NOT NULL":"NULL")+
            " com os DEFAULT revistos em todas as linhas existentes e futuras inserções omissas: "+
            string.Join("; ",draft.Source.Columns.Skip(draft.Target.Columns.Length).Select(c=>c.Column.Key.Name+" = "+c.Sql))+
            ". Os valores e o histórico anteriores do destino permanecem intactos. Não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.";
        public override ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>draft.Selection.ObjectIds.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public override ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public override ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(AdditionalDefaultDraft d,AdditionalDefaultRead a,AdditionalDefaultRead b)=>ModelJson.Hash(ModelJson.Serialize(new{
            Scope="pg_additional_default_web_metadata_v1",d.Required,d.Table,d.Commands,Selection=d.Selection with{ObjectIds=d.Selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray()},
            InitialSource=d.Report.SourceFingerprint,InitialTarget=d.Report.TargetFingerprint,Expected=d.ExpectedTarget.Fingerprint,d.Source,d.Target,
            SourceReader=a.Principal,TargetReader=b.Principal,TargetJournal=b.Locked?.Digest,Policy="operator_restorable_backup_confirmation_not_content_attestation"}));
        public override bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsPgAdditionalDefaultWebReview(approved)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Selection.ObjectIds)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.Changes.All(c=>c.SelectionGranularity==AdditionalDefaultWebGranularity&&c.Action==ChangeAction.Add)&&
            approved.AddedDependencies.IsEmpty&&!approved.DestructiveAllowed&&!approved.DependenciesAllowed&&approved.Script==AdditionalDefaultWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(report.Differences))==ModelJson.Hash(ModelJson.Serialize(value.Differences));
        public override bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&AdditionalDefaultWebPlans.TryGetValue(fresh,out var other)&&other.Qualified&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public override bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
                !a.Matches(draft.Source.Scope.Environment.Database)||!b.Matches(draft.Target.Scope.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public override async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? effect,bool historicalConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||effect!=ExistingRowsEffect||!historicalConfirmed||
                Interlocked.Exchange(ref consumed,1)!=0)return("rejected","pg_additional_default_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareAdditionalDefaultReviewAsync(sourceReader,targetReader,writer,report,request,draft.Required,ct);
                if(MetadataDigest(actual.Draft,actual.Source,actual.Target)!=EvidenceSha256)return("rejected","pg_additional_default_web_stale_metadata");
                if(!SameAdditionalDefaultRead(source,actual.Source))return("rejected","pg_additional_default_web_stale_source");
                if(!SameAdditionalDefaultRead(target,actual.Target))return("rejected","pg_additional_default_web_stale_target");
                var result=await ExecuteAdditionalDefaultNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance,historicalConfirmed),sourceReader,targetReader,writer,false,ct);
                return(result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return("rejected","pg_additional_default_web_preflight");}
        }
    }
}
