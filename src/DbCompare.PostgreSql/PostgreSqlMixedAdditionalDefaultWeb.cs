using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string MixedAdditionalDefaultWebGranularity="Independent PostgreSQL mixed literal DEFAULT suffix (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,MixedAdditionalDefaultWebExecution> MixedAdditionalDefaultWebPlans=new();
    public static bool MixedAdditionalDefaultWebQualified=>false;
    // Recognize a whole potentially mixed group even if no *extra* column
    // carries the default itself. No partial generic/older route escape.
    internal static bool MixedAdditionalDefaultRecognized(ComparisonReport report,Difference d)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||d.Action!=ChangeAction.Add||d.Key.Kind!=ObjectKind.Column||d.Key.Parent is null)return false;
            if(d.SelectionGranularity==MixedAdditionalDefaultWebGranularity)return true;
            var group=report.Differences.Where(x=>x.Action==ChangeAction.Add&&x.Key.Kind==ObjectKind.Column&&x.Key.Schema==d.Key.Schema&&x.Key.Parent==d.Key.Parent&&x.SourceDefinition is not null)
                .Select(x=>Parse<ColumnDef>(x.SourceDefinition!)).ToArray();
            return group.Length>=2&&group.Any(c=>AdditionalAppendTypeCandidate(c.Type))&&group.Any(c=>c.Default is not null)&&
                group.Select(c=>(Extra:AdditionalAppendTypeCandidate(c.Type),c.NotNull,HasDefault:c.Default is not null)).Distinct().Count()>1;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    internal static bool MixedAdditionalDefaultWebCandidate(ComparisonReport report,Difference d)
    {
        try
        {
            if(!MixedAdditionalDefaultRecognized(report,d)||d.SelectionGranularity is not(null or MixedAdditionalDefaultWebGranularity))return false;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent!);
            if(!report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return false;
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <2 or >64||a.Length-b.Length is <2 or >64||a.Length>128||!ExactVisibleAppendPrefix(a,b)||a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return false;
            // Match the exact initial native coverage vocabulary. Actual
            // native physical TOAST parity and all type/default descriptors
            // are bound again below; no UUID/date special contexts here.
            bool Ordinary(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&(AdditionalAppendTypeCandidate(c.Type)||c.Type is "smallint" or "integer" or "bigint" or "boolean" or "text" or "bytea")&&
                c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&c.Collation is null&&c.CollationSchema is null&&c.Compression==""&&
                c.Storage==c.TypeStorage&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&(c.Default is null||BroadDefaultLiteralCandidate(c.Default));
            if(a.Concat(b).Any(o=>!Ordinary(Parse<ColumnDef>(o.Definition))))return false;
            var tail=a.Skip(b.Length).ToArray();var obj=tail.SingleOrDefault(o=>o.Id==d.Id);
            if(obj is null||obj.Definition!=d.SourceDefinition||d.TargetDefinition is not null)return false;
            var cols=tail.Select(o=>Parse<ColumnDef>(o.Definition)).ToArray();
            return cols.Any(c=>AdditionalAppendTypeCandidate(c.Type))&&cols.Any(c=>c.Default is not null)&&
                cols.Select(c=>(Extra:AdditionalAppendTypeCandidate(c.Type),c.NotNull,HasDefault:c.Default is not null)).Distinct().Count()>1;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    private static Difference PromoteMixedDefaultDifference(ComparisonReport report,Difference d)=>
        MixedAdditionalDefaultWebQualified&&MixedAdditionalDefaultWebCandidate(report,d)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=MixedAdditionalDefaultWebGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:
            d with{ExportSupported=false,UnsupportedReason="Mixed native DEFAULT suffix is not admitted.",SelectionGranularity=null,Risks=d.Risks.Append(Risk.Unsupported).Distinct().ToImmutableArray()};
    private static string MixedDefaultWebScript(MixedAdditionalDefaultDraft draft)=>"-- PostgreSQL typed mixed ordered DEFAULT suffix review; use only eligible Apply.\n"+
        string.Join("\n",draft.Cells.Select(c=>"-- "+c.Command))+"\n";
    private static async Task<ExportPlan?> TryMixedAdditionalDefaultWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!MixedAdditionalDefaultWebQualified)throw new PlanBlockedException("pg_mixed_default_web_gate","Mixed native DEFAULT suffix is not admitted.");
        if(selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <2 or >64||selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length)
            throw new PlanBlockedException("pg_mixed_default_web_selection","Select the complete ordered independent mixed suffix.");
        selection=selection with{ObjectIds=selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray()};
        var selected=report.Differences.Where(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        if(selected.Length!=selection.ObjectIds.Length||selected.Any(d=>d.SelectionGranularity!=MixedAdditionalDefaultWebGranularity||!MixedAdditionalDefaultWebCandidate(report,d))||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_mixed_default_web_selection","Exact mixed native group required; no generic fallback.");
        var included=Planning.CloseSelection(report,selection);var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireAdditionalDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t),"pg_mixed_default_web_endpoint");
        var a=await ReadMixedDefaultEndpoint(s,table,null,false,false,ct);
        var b=await ReadMixedDefaultEndpoint(t,table,null,false,false,ct,captureJournal:true);
        RequireAdditionalDefault(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&a.Principal!=a.Native.Scope.Environment.Owner&&
            b.Principal!=b.Native.Scope.Environment.Owner&&b.Read.Locked is not null&&a.Rows is null&&b.Rows is null,"pg_mixed_default_web_metadata");
        // Metadata-only shape placeholder. It is never dispatched or claimed
        // as an actual zero-row/old-row witness. At Apply the actual owner
        // supplies full binary rows and the native writer repeats under lock.
        var witness=S.Capture(AdditionalAppendProjection(b.Native.Scope),Array.Empty<ImmutableArray<NativeScalarValue>>());
        var placeholder=new AdditionalDefaultRows(witness,[],ModelJson.Hash(ModelJson.Serialize(new{b.Native.Digest,witness})));
        var draft=BindMixedAdditionalDefaultDraft(report,selection,a.Native,b.Native,placeholder);
        RequireAdditionalDefault(draft is not null,"pg_mixed_default_web_scope");
        var expected=ProjectMixedAdditionalDefaultCoverage(report,draft!);
        RequireAdditionalDefault(expected is not null,"pg_mixed_default_web_coverage");
        var digest=MixedAdditionalDefaultWebExecution.MetadataDigest(draft!,expected!,a,b,report,selection);
        var plan=Planning.CreatePlan(report,selection,included,MixedDefaultWebScript(draft!),
            [draft!.NeedsEmpty?"A required member has no DEFAULT. The complete target must be empty; any actual or late row rejects before DDL.":"Complete ordered mixed suffix: each DEFAULT supplies its reviewed current literal to historical rows, nullable members without DEFAULT receive NULL. Existing columns and historical missing values remain intact.",
             "Metadata-only preview does NOT attest row count, emptiness or contents. The actual owner reads the complete target tuples at Apply and the writer rechecks under ACCESS EXCLUSIVE.",
             "Confirm the exact historical effect, restorable backup and exclusive maintenance; no source rows are copied.",
             "Scoped mixed native DEFAULT metadata SHA-256: "+digest]);
        MixedAdditionalDefaultWebPlans.Add(plan,new(plan,report,selection,draft,expected!,a,b,digest));return plan;
    }
    public sealed class MixedAdditionalDefaultWebExecution:PgAdditionalDefaultWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly SelectionRequest selection;private readonly MixedAdditionalDefaultDraft metadataDraft;
        private readonly CatalogSnapshot expected;private readonly MixedDefaultRead source,target;private readonly string hash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal MixedAdditionalDefaultWebExecution(ExportPlan plan,ComparisonReport report,SelectionRequest selection,MixedAdditionalDefaultDraft draft,
            CatalogSnapshot expected,MixedDefaultRead source,MixedDefaultRead target,string digest)
        {this.plan=plan;this.report=report;this.selection=selection;metadataDraft=draft;this.expected=expected;this.source=source;this.target=target;EvidenceSha256=digest;hash=plan.PlanSha256;}
        public override bool Qualified=>MixedAdditionalDefaultWebQualified;
        public override string EvidenceSha256{get;}
        public override string Operation=>"addMixedDefault";
        public override bool? RequiresEmpty=>metadataDraft.NeedsEmpty;
        public override bool? OwnerRowsPending=>true;
        public override string Sql=>string.Join("\n",metadataDraft.Cells.Select(c=>c.Command));
        public override ObjectKey Table=>metadataDraft.Target.Scope.Table;
        public override string Owner=>metadataDraft.Target.Scope.Environment.Owner;
        public override string ExistingRowsEffect=>"PostgreSQL: sufixo misto ordenado. "+(metadataDraft.NeedsEmpty?"O destino tem de estar vazio por incluir NOT NULL sem DEFAULT. A contagem ainda não foi verificada; qualquer linha existente ou tardia impede a operação. ":
            "Cada DEFAULT revisto será aplicado a todas as linhas existentes; colunas NULL sem DEFAULT terão NULL. ")+
            string.Join("; ",metadataDraft.Cells.Select(c=>c.Key.Name+" "+(c.Nullable?"NULL":"NOT NULL")+(c.HasDefault?" DEFAULT "+c.LiteralSql:" sem DEFAULT")))+
            ". Mantêm-se os valores e histórico anteriores do destino; não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.";
        public override ImmutableArray<CatalogObject> Expected=>expected.Objects.Where(o=>selection.ObjectIds.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public override ImmutableArray<string> AddedCoverage=>expected.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public override ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(expected.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(MixedAdditionalDefaultDraft d,CatalogSnapshot expected,MixedDefaultRead a,MixedDefaultRead b,ComparisonReport r,SelectionRequest selection)=>
            ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_mixed_default_web_metadata_v1",d.Cells,d.NeedsEmpty,Selection=selection,
                InitialSource=r.SourceFingerprint,InitialTarget=r.TargetFingerprint,Expected=expected.Fingerprint,d.Source,d.Target,
                SourceReader=a.Principal,TargetReader=b.Principal,SourceRevisions=a.Revisions,TargetRevisions=b.Revisions,TargetJournal=b.Read.Locked?.Digest,
                Policy="owner_rows_pending_at_review_restorable_backup_consent_not_content_attestation"}));
        public override bool MatchesPlan(ExportPlan approved)=>Qualified&&ReferenceEquals(approved,plan)&&approved.PlanSha256==hash&&IsPgAdditionalDefaultWebReview(approved)&&
            approved.Requested.SequenceEqual(selection.ObjectIds)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.Changes.All(c=>c.SelectionGranularity==MixedAdditionalDefaultWebGranularity&&c.Action==ChangeAction.Add)&&approved.Changes.Length==metadataDraft.Cells.Length&&
            approved.AddedDependencies.IsEmpty&&!approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==MixedDefaultWebScript(metadataDraft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&ModelJson.Hash(ModelJson.Serialize(report.Differences))==ModelJson.Hash(ModelJson.Serialize(value.Differences));
        public override bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&MixedAdditionalDefaultWebPlans.TryGetValue(fresh,out var other)&&other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==hash;
        public override bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||!a.Matches(metadataDraft.Source.Scope.Environment.Database)||!b.Matches(metadataDraft.Target.Scope.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public override async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? effect,bool historicalConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||effect!=ExistingRowsEffect||!historicalConfirmed||Interlocked.Exchange(ref consumed,1)!=0)
                return("rejected","pg_mixed_default_web_approval");
            try
            {
                var actual=await PrepareMixedAdditionalDefaultReviewAsync(sourceReader,targetReader,writer,report,selection,ct);
                if(MetadataDigest(actual.Draft,actual.Expected,actual.Source,actual.Target,report,selection)!=EvidenceSha256)return("rejected","pg_mixed_default_web_stale_metadata");
                if(!SameMixedRead(source,actual.Source)||!SameMixedRead(target,actual.Target))return("rejected","pg_mixed_default_web_stale_reader");
                var result=await ExecuteMixedAdditionalDefaultNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance,historicalConfirmed),sourceReader,targetReader,writer,false,ct);
                return(result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(PlanBlockedException ex) when(ex.Code=="pg_mixed_default_scope"&&metadataDraft.NeedsEmpty)
            {return("rejected","pg_mixed_default_web_owner_scope");}
            catch(Exception e) when(e is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return("rejected","pg_mixed_default_web_preflight");}
        }
    }
}
