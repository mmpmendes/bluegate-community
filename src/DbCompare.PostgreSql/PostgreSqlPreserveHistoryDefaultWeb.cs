using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string PreserveHistoryDefaultDraftLabel="Catalog-verified PostgreSQL preserve historical NULL (application-only review)";
    private const string PreserveHistoryDefaultApplyLabel="Independently reviewed PostgreSQL preserve historical NULL";
    private static readonly ConditionalWeakTable<ExportPlan,PreserveHistoryDefaultWebExecution> PreserveHistoryDefaultPlans=new();
    public static bool PreserveHistoryDefaultWebQualified=>true;
    public static bool IsPreserveHistoryDefaultWebScope(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&
        (plan.HistoricalDefaultIntent is not null||plan.HistoricalDefaultRows is not null||plan.HistoricalDefaultEffectSha256 is not null||
         plan.Changes.Any(c=>c.SelectionGranularity is PreserveHistoryDefaultDraftLabel or PreserveHistoryDefaultApplyLabel)||PreserveHistoryDefaultPlans.TryGetValue(plan,out _));
    // Initial Web scope is restricted to the native fixture selected types;
    // retain only the native coverage contract's ordinary prefix vocabulary.
    // A logical candidate is not an executable grant or owner observation.
    private static ImmutableArray<string> PreserveHistoryDefaultSuffix(ComparisonReport report,ObjectKey table)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||table.Kind!=ObjectKind.Table||table.Parent is not null||!report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return [];
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <2 or >64||a.Length-b.Length is <1 or >64||a.Length>128||!ExactVisibleAppendPrefix(a,b)||a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return [];
            bool Ordinary(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&(AdditionalAppendTypeCandidate(c.Type)||c.Type is "smallint" or "integer" or "bigint" or "boolean" or "text" or "bytea")&&
                c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&c.Collation is null&&c.CollationSchema is null&&c.Compression==""&&c.Storage==c.TypeStorage&&
                c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&(c.Default is null||BroadDefaultLiteralCandidate(c.Default));
            if(a.Concat(b).Any(o=>!Ordinary(Parse<ColumnDef>(o.Definition))))return [];
            var suffix=a.Skip(b.Length).ToArray();
            if(suffix.Select(o=>Parse<ColumnDef>(o.Definition)).Any(c=>c.NotNull||c.Default is null||c.Type is not("integer" or "real" or "bigint" or "boolean")))return [];
            if(suffix.Any(o=>report.Differences.SingleOrDefault(d=>d.Id==o.Id) is not {Action:ChangeAction.Add,TargetDefinition:null} d||d.Key!=o.Key||d.SourceDefinition!=o.Definition||
                !d.Dependencies.SequenceEqual([table.Id])||d.Risks.Contains(Risk.PossibleDataLoss)))return [];
            return suffix.Select(c=>c.Id).ToImmutableArray();
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return [];}
    }
    public static bool CanChoosePreserveHistoryDefault(ComparisonReport report,string id)=>report.Differences.SingleOrDefault(d=>d.Id==id) is {Key:{Kind:ObjectKind.Column,Parent:not null} key,Action:ChangeAction.Add}&&
        PreserveHistoryDefaultSuffix(report,new(ObjectKind.Table,key.Schema,key.Parent)).Contains(id,StringComparer.Ordinal);
    public static bool CanChoosePreserveHistoryDefaultSelection(ComparisonReport report,ImmutableArray<string> ids)
    {
        if(ids.Length is <1 or >64||ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length||report.Differences.SingleOrDefault(d=>d.Id==ids[0]) is not {Key:{Kind:ObjectKind.Column,Parent:not null} key})return false;
        return PreserveHistoryDefaultSuffix(report,new(ObjectKind.Table,key.Schema,key.Parent)).ToHashSet(StringComparer.Ordinal).SetEquals(ids);
    }
    private static string PreserveHistoryDefaultWebScript(PreserveHistoryDefaultDraft draft)=>"-- PostgreSQL explicit preserve historical NULL; application-only atomic two-phase review.\n"+
        string.Join("\n",draft.Cells.Select(c=>"-- "+c.AddSql).Concat(draft.Cells.Select(c=>"-- "+c.SetSql)))+"\n";
    private static async Task<ExportPlan> PlanPreserveHistoryDefaultWeb(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        Planning.ValidateFingerprints(report,selection);
        if(selection.HistoricalDefaultIntent!=PreserveNewNullableHistoryIntent||selection.AllowDestructive||selection.IncludeDependencies||!CanChoosePreserveHistoryDefaultSelection(report,selection.ObjectIds))
            throw new PlanBlockedException("pg_preserve_history_default_selection","Select an explicit preserve-historical-NULL mode for the complete ordinary nullable DEFAULT suffix; do not include dependencies or destructive changes.");
        selection=selection with{ObjectIds=selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray()};
        var key=report.Differences.Single(d=>d.Id==selection.ObjectIds[0]).Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireAdditionalDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t),"pg_preserve_history_default_web_endpoint");
        var a=await ReadMixedDefaultEndpoint(s,table,null,false,false,ct);
        // Unlike ordinary ADD DEFAULT metadata preview, this explicit effect
        // requires complete target rows from the independent read-only reader
        // before consent. No owner credentials or row values are exposed here.
        var b=await ReadMixedDefaultEndpoint(t,table,null,true,false,ct,captureJournal:true,independentReadRows:true,preserveTargetReader:true);
        RequireAdditionalDefault(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&a.Principal!=a.Native.Scope.Environment.Owner&&
            b.Principal!=b.Native.Scope.Environment.Owner&&b.Read.Locked is not null&&a.Rows is null&&b.Rows is not null,"pg_preserve_history_default_web_metadata");
        var draft=BindPreserveHistoryDefaultDraft(report,selection,PreserveNewNullableHistoryIntent,a.Native,b.Native,b.Rows!);
        RequireAdditionalDefault(draft is not null,"pg_preserve_history_default_web_scope");
        var effect=PreserveHistoryDefaultWebExecution.EffectDigest(draft!,a,b,report,selection);
        var evidence=PreserveHistoryDefaultWebExecution.MetadataDigest(draft!,a,b,effect);
        var plan=Planning.CreatePlan(report,selection,selection.ObjectIds,PreserveHistoryDefaultWebScript(draft!),
            ["Explicitly preserve historical NULL in every newly added nullable column. First ADD without DEFAULT, then SET the reviewed future DEFAULT in one transaction.",
             "Exact old binary destination tuples and historical row count were observed by the read-only reader; the legitimate owner independently re-reads and proves the same rows under ACCESS EXCLUSIVE before any DDL. Any late row rejects.",
             "Verify a restorable backup and exclusive maintenance. The intermediate stage has no DEFAULT or native missing values; the final stage has the current DEFAULT and no native missing values. Future explicit NULL remains permitted. No source rows are copied.",
             "Preserve-history effect SHA-256: "+effect,"Native metadata and exact row evidence SHA-256: "+evidence]);
        plan=plan with{HistoricalDefaultRows=draft!.OldRows.RowCount,HistoricalDefaultEffectSha256=effect,
            Changes=plan.Changes.Select(c=>c with{SelectionGranularity=PreserveHistoryDefaultWebQualified?PreserveHistoryDefaultApplyLabel:PreserveHistoryDefaultDraftLabel,
                Risks=c.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}).ToImmutableArray()};
        // The sealed preview needs only the complete row witness and digest,
        // never the private raw binary tuples. Fresh preview and real owner
        // independently reconstruct them before approval/locked execution.
        PreserveHistoryDefaultPlans.Add(plan,new(plan,report,selection,draft,a,PreserveHistoryDefaultWitnessOnly(b),effect,evidence));return plan;
    }
    internal static MixedDefaultRead PreserveHistoryDefaultWitnessOnly(MixedDefaultRead observed)=>observed.Rows is {} rows?
        observed with{Read=observed.Read with{Rows=rows with{Values=[]}}}:observed;
    public static string? CapturedPreserveHistoryDefaultEffect(ExportPlan plan)=>PreserveHistoryDefaultPlans.TryGetValue(plan,out var actual)&&actual.MatchesPlan(plan)?actual.ExistingRowsEffect:null;
    private static PgAdditionalDefaultWebExecution? PreparePreserveHistoryDefaultWebExecution(ExportPlan plan,ComparisonReport report)=>
        PreserveHistoryDefaultWebQualified&&PreserveHistoryDefaultPlans.TryGetValue(plan,out var actual)&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;
    public sealed class PreserveHistoryDefaultWebExecution:PgAdditionalDefaultWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly SelectionRequest selection;private readonly PreserveHistoryDefaultDraft draft;
        private readonly MixedDefaultRead source,target;private readonly string hash,effect;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal PreserveHistoryDefaultWebExecution(ExportPlan plan,ComparisonReport report,SelectionRequest selection,PreserveHistoryDefaultDraft draft,MixedDefaultRead source,MixedDefaultRead target,string effect,string evidence)
        {this.plan=plan;this.report=report;this.selection=selection;this.draft=draft;this.source=source;this.target=target;this.effect=effect;EvidenceSha256=evidence;hash=plan.PlanSha256;}
        public override bool Qualified=>PreserveHistoryDefaultWebQualified;
        public override string EvidenceSha256{get;}
        public override string Operation=>"preserveHistoricalNull";
        public override string? HistoricalIntent=>PreserveNewNullableHistoryIntent;
        public override int? HistoricalRows=>draft.OldRows.RowCount;
        public override string? HistoricalEffectSha256=>effect;
        public override string Sql=>string.Join("\n",draft.Cells.Select(c=>c.AddSql).Concat(draft.Cells.Select(c=>c.SetSql)));
        public override ObjectKey Table=>draft.Target.Scope.Table;
        public override string Owner=>draft.Target.Scope.Environment.Owner;
        public override string ExistingRowsEffect=>"PostgreSQL: manter NULL exatamente nas "+draft.OldRows.RowCount.ToString(CultureInfo.InvariantCulture)+" linhas históricas revistas, em todas as "+draft.Cells.Length.ToString(CultureInfo.InvariantCulture)+
            " novas colunas nullable. Adicionar sem DEFAULT e só depois definir os DEFAULT para omissões futuras: "+string.Join("; ",draft.Cells.Select(c=>c.Key.Name+" = "+c.LiteralSql))+
            ". Não se copiam valores da origem nem se alteram colunas anteriores. O proprietário irá confirmar novamente as mesmas linhas sob bloqueio exclusivo; qualquer linha tardia impede a execução. Confirma este efeito e um backup restaurável.";
        public override ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>selection.ObjectIds.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public override ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public override ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string EffectDigest(PreserveHistoryDefaultDraft d,MixedDefaultRead a,MixedDefaultRead b,ComparisonReport r,SelectionRequest request)=>ModelJson.Hash(ModelJson.Serialize(new{
            Scope="pg_preserve_history_default_web_effect_v1",d.Intent,d.Cells,Selection=request,InitialSource=r.SourceFingerprint,InitialTarget=r.TargetFingerprint,
            Intermediate=d.Intermediate.Fingerprint,Expected=d.ExpectedTarget.Fingerprint,OldRows=d.OldRows,PreservedRows=d.ExpectedRows,OwnerMustReprove=b.Rows?.Digest,
            SourceIdentity=a.Native.Scope.Environment.Database,TargetIdentity=b.Native.Scope.Environment.Database}));
        internal static string MetadataDigest(PreserveHistoryDefaultDraft d,MixedDefaultRead a,MixedDefaultRead b,string effect)=>ModelJson.Hash(ModelJson.Serialize(new{
            Scope="pg_preserve_history_default_web_metadata_v1",d.Intent,d.Digest,Effect=effect,d.Source,d.Target,SourceReader=a.Principal,TargetReader=b.Principal,
            SourceRevisions=a.Revisions,TargetRevisions=b.Revisions,TargetJournal=b.Read.Locked?.Digest,Policy="explicit_owner_reproof_restorable_backup_consent_not_content_attestation"}));
        public override bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==hash&&approved.HistoricalDefaultIntent==HistoricalIntent&&approved.HistoricalDefaultRows==HistoricalRows&&
            approved.HistoricalDefaultEffectSha256==effect&&approved.Requested.SequenceEqual(selection.ObjectIds)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.Changes.Length==draft.Cells.Length&&approved.Changes.All(c=>c.SelectionGranularity==(Qualified?PreserveHistoryDefaultApplyLabel:PreserveHistoryDefaultDraftLabel)&&c.Action==ChangeAction.Add)&&
            approved.AddedDependencies.IsEmpty&&!approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==PreserveHistoryDefaultWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&ModelJson.Hash(ModelJson.Serialize(report.Differences))==ModelJson.Hash(ModelJson.Serialize(value.Differences));
        public override bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&PreserveHistoryDefaultPlans.TryGetValue(fresh,out var other)&&other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&
            other.HistoricalEffectSha256==HistoricalEffectSha256&&other.HistoricalRows==HistoricalRows&&fresh.PlanSha256==hash;
        public override bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||!a.Matches(draft.Source.Scope.Environment.Database)||!b.Matches(draft.Target.Scope.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public override async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? approvedEffect,bool historicalConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||approvedEffect!=ExistingRowsEffect||!historicalConfirmed||Interlocked.Exchange(ref consumed,1)!=0)
                return("rejected","pg_preserve_history_default_web_approval");
            try
            {
                var actual=await PreparePreserveHistoryDefaultReviewAsync(sourceReader,targetReader,writer,report,selection,PreserveNewNullableHistoryIntent,ct,preserveTargetReader:true);
                // Preserve reader identities and exact actual owner witness;
                // actual target read has no rows, so use bound owner rows to
                // reconstruct precisely the reviewed effect metadata.
                var actualTarget=actual.Target with{Read=actual.Target.Read with{Rows=actual.Owner.Rows}};
                var actualEffect=EffectDigest(actual.Draft,actual.Source,actualTarget,report,selection);
                if(actualEffect!=effect||MetadataDigest(actual.Draft,actual.Source,actualTarget,actualEffect)!=EvidenceSha256||
                    !SameMixedRead(source,actual.Source)||!SameMixedRead(target,actualTarget)||actual.Owner.Rows?.Digest!=target.Rows?.Digest)
                    return("rejected","pg_preserve_history_default_web_stale_rows_or_metadata");
                var result=await ExecutePreserveHistoryDefaultNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance,historicalConfirmed),PreserveNewNullableHistoryIntent,sourceReader,targetReader,writer,false,ct);
                return(result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception e) when(e is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return("rejected","pg_preserve_history_default_web_preflight");}
        }
    }
}
