using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string RequiredDefaultProductGranularity="Independent ordered PostgreSQL signed required DEFAULT (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,RequiredDefaultProductWebExecution> RequiredDefaultProductPlans=new();
    public static bool RequiredDefaultProductWebQualified=>false;
    public static bool IsRequiredDefaultProductReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==RequiredDefaultProductGranularity);
    // No placeholder or detached caller-supplied digest constitutes native
    // journal evidence. Capture is internal to the authenticated target
    // reader snapshot; only its digest, never connections, enters the plan.
    internal static bool RequiredDefaultProductTargetJournalBound(RequiredDefaultRead target)=>
        target.Journal is {} journal&&target.Principal!=target.Native.Environment.Owner&&
        journal.Fingerprint==target.Catalog.Fingerprint&&journal.Endpoint==target.Native.Endpoint&&
        journal.Physical==target.Native.Environment.Database&&NativeScalarContract.IsDigest(journal.Digest);
    private static int? SignedDefaultLiteral(string? value)
    {
        if(value is null)return null;
        if(int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int positive)&&positive>=0&&positive.ToString(CultureInfo.InvariantCulture)==value)return positive;
        const string suffix="'::integer";
        if(value.StartsWith("'-",StringComparison.Ordinal)&&value.EndsWith(suffix,StringComparison.Ordinal)&&
            int.TryParse(value.AsSpan(1,value.Length-1-suffix.Length),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int negative)&&negative<0&&
            value=="'"+negative.ToString(CultureInfo.InvariantCulture)+suffix)return negative;
        return null;
    }
    private static ImmutableArray<ObjectKey> RequiredDefaultProductSuffix(ComparisonReport report,ObjectKey table)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||table.Kind!=ObjectKind.Table||table.Parent is not null||!report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return [];
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <1 or >40||a.Length-b.Length is <1 or >8||!ExactVisibleAppendPrefix(a,b)||a.Concat(b).Any(o=>!o.Supported||!OrdinaryDefaultColumn(Parse<ColumnDef>(o.Definition))))return [];
            var suffix=a.Skip(b.Length).ToArray();var defs=suffix.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(defs.Any(c=>!c.NotNull||SignedDefaultLiteral(c.Default) is null))return [];
            // Single positive legacy ADD DEFAULT retains its previously
            // admitted review and writer. New ordered suffix / signed or zero
            // literal is a distinct operation, never a legacy fallback.
            if(suffix.Length==1&&SignedDefaultLiteral(defs[0].Default)>0)return [];
            return suffix.Select(c=>c.Key).ToImmutableArray();
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return [];}
    }
    private static bool RequiredDefaultProductCandidate(ComparisonReport report,Difference d)=>
        d.Action==ChangeAction.Add&&d.Key.Kind==ObjectKind.Column&&d.Key.Parent is not null&&
        RequiredDefaultProductSuffix(report,new(ObjectKind.Table,d.Key.Schema,d.Key.Parent)).Contains(d.Key);
    private static ComparisonReport PromoteRequiredDefaultProductCandidates(ComparisonReport report)
    {
        if(!RequiredDefaultProductWebQualified)return report;
        return report with{Differences=report.Differences.Select(d=>RequiredDefaultProductCandidate(report,d)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=RequiredDefaultProductGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    private static bool RequestsRequiredDefaultProduct(ComparisonReport report,SelectionRequest selection)=>
        report.Differences.Any(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==RequiredDefaultProductGranularity||RequiredDefaultProductCandidate(report,d)));
    public static bool RecognizedRequiredDefaultProductSelection(ExportPlan plan,ComparisonReport report)=>
        plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==RequiredDefaultProductGranularity||RequiredDefaultProductCandidate(report,d)));
    private static string RequiredDefaultProductScript(ImmutableArray<string> commands)=>
        "-- PostgreSQL typed ordered signed required DEFAULT review; use only eligible Apply.\n"+string.Join("\n",commands.Select(sql=>"-- "+sql))+"\n";

    private static async Task<ExportPlan?> TryRequiredDefaultProductPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsRequiredDefaultProduct(report,selection))return null;
        if(!RequiredDefaultProductWebQualified)throw new PlanBlockedException("pg_required_default_product_gate","Exact signed required ADD DEFAULT product scope is not admitted.");
        if(selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >8)
            throw new PlanBlockedException("pg_required_default_product_selection","Select the complete required append suffix without generic dependency closure.");
        var included=Planning.CloseSelection(report,selection);var diffs=report.Differences.Where(d=>included.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        if(diffs.Length!=selection.ObjectIds.Length||diffs.Any(d=>d.SelectionGranularity!=RequiredDefaultProductGranularity||!RequiredDefaultProductCandidate(report,d))||
            diffs.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_required_default_product_selection","Exact required suffix of one table required.");
        var key=diffs[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        if(ClusterEndpoint(s)!=report.SourceEndpoint||ClusterEndpoint(t)!=report.TargetEndpoint||ClusterEndpoint(s)==ClusterEndpoint(t))
            throw new PlanBlockedException("pg_required_default_product_endpoint","Exact independent read endpoints required.");
        var a=await ReadRequiredDefaultEndpoint(s,table,null,false,ct);var b=await ReadRequiredDefaultEndpoint(t,table,null,false,ct,captureJournal:true);
        RequireRequiredDefault(RequiredDefaultProductTargetJournalBound(b)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Environment.Owner&&b.Principal!=b.Native.Environment.Owner,"pg_required_default_product_metadata");
        var ordered=a.Native.Table.Columns.Skip(b.Native.Table.ColumnCount).Select(c=>c.Scalar.Key).ToImmutableArray();
        RequireRequiredDefault(ordered.Select(k=>k.Id).ToHashSet(StringComparer.Ordinal).SetEquals(selection.ObjectIds),"pg_required_default_product_suffix");
        // This is a shape-only placeholder, not an assertion about data
        // contents. Actual owner reads all rows at Apply, under lock.
        var placeholder=new E.RowCapture(b.Native.Table.RelationOid,b.Native.Table.NativeEvidenceSha256,[],true,RequiredHash(new{Scope="shape_only_pending_owner",b.Native.Table.NativeEvidenceSha256}));
        var effect=E.Describe(a.Native.Table,b.Native.Table,ordered,placeholder);
        RequireRequiredDefault(effect is not null,"pg_required_default_product_effect");
        var expected=RequiredDefaultExpected(report,effect!);RequireRequiredDefault(expected is not null,"pg_required_default_product_expected");
        var commands=RequiredDefaultCommands(effect!);
        var proof=RequiredDefaultProductWebExecution.MetadataDigest(effect!,commands,expected!,a,b);
        var plan=Planning.CreatePlan(report,selection,included,RequiredDefaultProductScript(commands),
            ["Each selected required column supplies its reviewed current literal to existing destination rows and future omitted inserts. Old destination rows and prior historical missing values must be preserved.",
             "Source historical values are not copied. The complete destination row witness is obtained from the legitimate writer under lock at Apply.",
             "Confirm a restorable backup, exclusive maintenance and the exact existing-row effect. This normal product review does not attest live backup contents.",
             "Scoped signed required DEFAULT native metadata SHA-256: "+proof]);
        RequiredDefaultProductPlans.Add(plan,new(plan,report,effect!,commands,expected!,a,b,proof));return plan;
    }

    public static RequiredDefaultProductWebExecution? PrepareRequiredDefaultProductWebExecution(ExportPlan plan,ComparisonReport report)=>
        RequiredDefaultProductWebQualified&&RequiredDefaultProductPlans.TryGetValue(plan,out var actual)&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;

    public sealed class RequiredDefaultProductWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly E.Rule effect;private readonly ImmutableArray<string> commands;
        private readonly CatalogSnapshot expected;private readonly RequiredDefaultRead source,target;private readonly string planHash;private int consumed;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;
        internal RequiredDefaultProductWebExecution(ExportPlan plan,ComparisonReport report,E.Rule effect,ImmutableArray<string> commands,CatalogSnapshot expected,RequiredDefaultRead source,RequiredDefaultRead target,string digest)
        {this.plan=plan;this.report=report;this.effect=effect;this.commands=commands;this.expected=expected;this.source=source;this.target=target;EvidenceSha256=digest;planHash=plan.PlanSha256;}
        public string EvidenceSha256{get;}
        public ObjectKey Table=>effect.Target.Key;
        public string Owner=>effect.Target.Owner;
        public string Sql=>string.Join("\n",commands);
        public string ExistingRowsEffect=>"PostgreSQL: serão adicionadas as colunas NOT NULL com os valores DEFAULT revistos em todas as linhas existentes e futuras inserções omissas: "+
            string.Join("; ",effect.AddedColumns.Select(c=>c.Key.Name+" = "+c.ExistingRowsValue.ToString(CultureInfo.InvariantCulture)))+
            ". Os valores e o histórico anteriores do destino permanecem intactos. Não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.";
        public ImmutableArray<CatalogObject> Expected=>expected.Objects.Where(o=>effect.AddedColumns.Any(c=>c.Key==o.Key)).ToImmutableArray();
        public ImmutableArray<string> AddedCoverage=>expected.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(expected.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(E.Rule e,ImmutableArray<string> sql,CatalogSnapshot expected,RequiredDefaultRead a,RequiredDefaultRead b)=>RequiredHash(new{
            Scope="pg_required_default_product_metadata_v1",SourceTable=e.Source,TargetTable=e.Target,e.AddedColumns,Commands=sql,Expected=expected.Fingerprint,
            Source=ReadDigest(a),Target=ReadDigest(b),TargetJournal=b.Journal?.Digest,Policy="operator_restorable_backup_confirmation_not_content_attestation"});
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsRequiredDefaultProductReview(approved)&&RequiredDefaultProductTargetJournalBound(target)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(effect.AddedColumns.Select(c=>c.Key.Id))&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.Changes.All(c=>c.SelectionGranularity==RequiredDefaultProductGranularity&&c.Action==ChangeAction.Add)&&
            approved.AddedDependencies.IsEmpty&&!approved.DestructiveAllowed&&!approved.DependenciesAllowed&&approved.Script==RequiredDefaultProductScript(commands);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&RequiredHash(value.Differences)==RequiredHash(report.Differences);
        public bool MatchesFreshPlan(ExportPlan fresh)=>RequiredDefaultProductWebQualified&&RequiredDefaultProductPlans.TryGetValue(fresh,out var other)&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!RequiredDefaultProductWebQualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
                !a.Matches(source.Native.Environment.Database)||!b.Matches(target.Native.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? historicalEffect,bool historicalConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||historicalEffect!=ExistingRowsEffect||
                !historicalConfirmed||Interlocked.Exchange(ref consumed,1)!=0)return("rejected","pg_required_default_product_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareRequiredDefaultProductReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                if(!RequiredDefaultProductTargetJournalBound(actual.Target)||MetadataDigest(actual.Effect,actual.Commands,actual.ExpectedTarget,actual.Source,actual.Target)!=EvidenceSha256||
                    !SameRequiredRead(source,actual.Source)||!SameRequiredRead(target,actual.Target))return("rejected","pg_required_default_stale_review");
                var result=await ExecuteRequiredDefaultProductAsync(actual,new(actual.Hash,reviewed,backup,maintenance,historicalConfirmed),sourceReader,targetReader,writer,ct);
                return(result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or Npgsql.NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException){return("rejected","pg_required_default_product_preflight");}
        }
    }
}
