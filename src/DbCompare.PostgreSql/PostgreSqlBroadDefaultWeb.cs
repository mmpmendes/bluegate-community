using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Npgsql;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string BroadDefaultWebGranularity="Independent PostgreSQL broad literal DEFAULT (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,BroadDefaultWebExecution> BroadDefaultWebPlans=new();
    public static bool BroadRequiredDefaultWebQualified=>true;
    public static bool BroadNullableDefaultWebQualified=>true;
    public static bool BroadFutureDefaultWebQualified=>true;
    private static bool BroadDefaultQualified(E.Operation op,ComparisonReport report,ObjectKey key)=>op switch
    {
        E.Operation.AddRequiredDefault=>BroadRequiredDefaultWebQualified,
        E.Operation.AddNullableDefault=>BroadNullableDefaultWebQualified,
        E.Operation.SetFutureDefault=>BroadFutureDefaultWebQualified&&QualifiedFutureDefaultShape(report,key),_=>false
    };
    private static string BroadDefaultOperation(E.Operation op)=>op switch
    {
        E.Operation.AddRequiredDefault=>"addRequiredDefault",E.Operation.AddNullableDefault=>"addNullableDefault",
        E.Operation.SetFutureDefault=>"setFutureDefault",_=>throw new ArgumentException("Unsupported DEFAULT operation.")
    };
    // Pure discovery prefilter. Never replay this text. A native singleton
    // CONST (type/send identity and binary literal) is independently required
    // by BroadDefaultDraft, so quoted coercions/functions still fail closed.
    private static bool BroadDefaultLiteralCandidate(string? value)=>value is {Length:>0 and <=65536}&&
        (value is "true" or "false"||value.StartsWith("'",StringComparison.Ordinal)||value.StartsWith("E'",StringComparison.Ordinal)||
         Regex.IsMatch(value,@"\A[+-]?[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking));
    private static bool OrdinaryBroadDefaultDefinition(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&NullProductBroadType(c.Type)&&
        c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&c.Collation is null&&c.CollationSchema is null&&c.Compression==""&&
        c.Storage==c.TypeStorage&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&
        (c.Default is null||BroadDefaultLiteralCandidate(c.Default));
    internal static E.Operation? BroadDefaultWebCandidate(ComparisonReport report,Difference d)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||d.SelectionGranularity is not(null or BroadDefaultWebGranularity)||d.Key.Kind!=ObjectKind.Column||
                d.Key.Parent is null||d.Action is not(ChangeAction.Add or ChangeAction.Change))return null;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent);
            if(!report.Target.Objects.Any(o=>o.Key==table&&o.Supported))return null;
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(b.Length is <1 or >64||a.Length>128||a.Concat(b).Any(o=>!o.Supported||!o.Dependencies.SequenceEqual([table.Id]))||
                a.Concat(b).Any(o=>!OrdinaryBroadDefaultDefinition(Parse<ColumnDef>(o.Definition))))return null;
            var actual=a.SingleOrDefault(c=>c.Id==d.Id);if(actual is null||actual.Definition!=d.SourceDefinition)return null;
            var desired=Parse<ColumnDef>(actual.Definition);
            if(desired.Type=="integer"||desired.Default is null)return null;
            if(d.Action==ChangeAction.Add)
            {
                if(d.TargetDefinition is not null||a.Length-b.Length is <1 or >64||!ExactVisibleAppendPrefix(a,b)||!a.Skip(b.Length).Any(o=>o.Id==d.Id))return null;
                // Exact complete suffix, one historical effect kind. Existing
                // signed int4 and mixed typed effects use separate reviews.
                var tail=a.Skip(b.Length).Select(o=>Parse<ColumnDef>(o.Definition)).ToArray();
                if(tail.Any(c=>c.Default is null||c.Type=="integer"||c.NotNull!=desired.NotNull))return null;
                return desired.NotNull?E.Operation.AddRequiredDefault:E.Operation.AddNullableDefault;
            }
            // Existing date-function and signed-int routes are unchanged;
            // this requires literal-only desired DEFAULT and ordinary >=2 heap.
            if(b.Length<2||a.Length!=b.Length||!a.Zip(b).All(x=>x.First.Id==x.Second.Id&&(x.First.Id==d.Id||x.First.Definition==x.Second.Definition))||
                !a.Select(o=>Parse<ColumnDef>(o.Definition).Position).SequenceEqual(Enumerable.Range(1,a.Length))||
                !b.Select(o=>Parse<ColumnDef>(o.Definition).Position).SequenceEqual(Enumerable.Range(1,b.Length)))return null;
            var old=b.SingleOrDefault(o=>o.Id==d.Id);if(old is null||old.Definition!=d.TargetDefinition)return null;
            var current=Parse<ColumnDef>(old.Definition);
            return desired.Default!=current.Default&&(desired with{Default=current.Default})==current?E.Operation.SetFutureDefault:null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    // Recognition remains wider than admission: absent prior DEFAULT or
    // a different native scalar stays on this typed route but fails closed.
    // First observed future-only cohort is existing text literal old→new.
    internal static bool QualifiedFutureDefaultShape(ComparisonReport report,ObjectKey key)
    {
        try
        {
            var a=report.Source.Objects.SingleOrDefault(o=>o.Key==key);var b=report.Target.Objects.SingleOrDefault(o=>o.Key==key);
            if(a is null||b is null)return false;
            var desired=Parse<ColumnDef>(a.Definition);var old=Parse<ColumnDef>(b.Definition);
            return desired.Type=="text"&&old.Type=="text"&&BroadDefaultLiteralCandidate(desired.Default)&&BroadDefaultLiteralCandidate(old.Default)&&
                desired.Default!=old.Default&&(desired with{Default=old.Default})==old;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    private static bool QualifiedFutureDefaultNative(BroadDefaultDraft draft)=>draft.Future is {} rule&&rule.FutureDefault.Type.Kind==NativeScalarKind.Text&&
        rule.Target.Columns.Single(c=>c.Scalar.Key==rule.Column) is {CurrentDefault:not null,TupleRevision:{Valid:true},DefaultRevision:{Valid:true}} prior&&
        prior.CurrentDefault.Value.Type.Kind==NativeScalarKind.Text&&
        rule.Source.Columns.Single(c=>c.Scalar.Key==rule.Column) is {TupleRevision:{Valid:true},DefaultRevision:{Valid:true}};
    private static ComparisonReport PromoteBroadDefaultWebCandidates(ComparisonReport report)
    {
        if(!BroadRequiredDefaultWebQualified&&!BroadNullableDefaultWebQualified&&!BroadFutureDefaultWebQualified)return report;
        return report with{Differences=report.Differences.Select(d=>BroadDefaultWebCandidate(report,d) is {} op&&BroadDefaultQualified(op,report,d.Key)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=BroadDefaultWebGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    public static bool IsBroadDefaultWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==BroadDefaultWebGranularity);
    private static bool RequestsBroadDefaultWeb(ComparisonReport report,SelectionRequest request)=>report.Differences.Any(d=>
        request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==BroadDefaultWebGranularity||BroadDefaultWebCandidate(report,d) is not null));
    public static bool RecognizedBroadDefaultWebSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>
        plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==BroadDefaultWebGranularity||BroadDefaultWebCandidate(report,d) is not null));
    private static string BroadDefaultWebScript(BroadDefaultDraft d)=>"-- PostgreSQL typed broad literal DEFAULT review; use only eligible Apply.\n"+
        string.Join("\n",d.Commands.Select(sql=>"-- "+sql))+"\n";
    // Selection is a set of exact IDs in the public plan contract.
    // Planning.CreatePlan sorts IDs; preview may arrive in physical or
    // reverse order. Bind that same canonical order before hashing metadata.
    // SQL order remains native ordinal order, never hashed-ID order.
    internal static SelectionRequest CanonicalBroadDefaultWebSelection(SelectionRequest selection)
    {
        if(selection.ObjectIds.IsDefaultOrEmpty||selection.ObjectIds.Length>64||
            selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length)
            throw new PlanBlockedException("pg_broad_default_web_selection","Select the exact independent DEFAULT operation.");
        return selection with{ObjectIds=selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray()};
    }
    private static async Task<ExportPlan?> TryBroadDefaultWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsBroadDefaultWeb(report,selection))return null;
        if(selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >64)
            throw new PlanBlockedException("pg_broad_default_web_selection","Select the exact independent DEFAULT operation.");
        selection=CanonicalBroadDefaultWebSelection(selection);
        var selected=report.Differences.Where(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        var kinds=selected.Select(d=>BroadDefaultWebCandidate(report,d)).Distinct().ToArray();
        if(kinds is not [var kind]||kind is not {} op||selected.Any(d=>!BroadDefaultQualified(op,report,d.Key))||selected.Length!=selection.ObjectIds.Length||
            selected.Any(d=>d.SelectionGranularity!=BroadDefaultWebGranularity)||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1||
            op==E.Operation.SetFutureDefault&&selected.Length!=1)
            throw new PlanBlockedException("pg_broad_default_web_gate","Exact typed broad DEFAULT operation is not admitted.");
        var included=Planning.CloseSelection(report,selection);var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireBroadDefault(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t),"pg_broad_default_web_endpoint");
        int? futureOrdinal=op==E.Operation.SetFutureDefault?Parse<ColumnDef>(selected.Single().TargetDefinition!).Position:null;
        // The separate bounded coercion scope is limited to complete selected
        // ADD suffix keys; future-only SET and existing prefix are excluded.
        using var bounded=BeginBoundedCharacterWebReview(report,selection.ObjectIds,false);
        var a=await ReadBroadDefaultEndpoint(s,table,null,false,false,false,futureOrdinal,ct);
        var initial=await ReadBroadDefaultEndpoint(t,table,null,false,false,false,futureOrdinal,ct);
        var transition=op!=E.Operation.SetFutureDefault&&initial.Native.Scope.Toast is null&&a.Native.Scope.Toast is not null;
        var b=await ReadBroadDefaultEndpoint(t,table,null,false,transition,false,futureOrdinal,ct,captureJournal:true);
        RequireBroadDefault(initial.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameBroadAppendScope(initial.Native.Scope,b.Native.Scope)&&
            a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Scope.Environment.Owner&&b.Principal!=b.Native.Scope.Environment.Owner&&b.Locked is not null,"pg_broad_default_web_metadata");
        // Shape-only placeholder. The actual owner independently reads every
        // row later, and the locked native executor binds that real witness.
        // Append consent is required for all rows even when initially empty.
        var placeholder=new E.Rows(b.Native.Effect.RelationOid,b.Native.Effect.MetadataSha256,[],true,
            ModelJson.Hash(ModelJson.Serialize(new{Scope="broad_default_shape_only_pending_owner",b.Native.Effect.MetadataSha256})));
        var draft=BindBroadDefaultDraft(report,selection,op,a.Native,b.Native,placeholder);
        RequireBroadDefault(draft is not null&&draft.CreatesToast==transition&&BoundedCharacterAddEvidenceAllowed(draft)&&(op!=E.Operation.SetFutureDefault||QualifiedFutureDefaultNative(draft)),"pg_broad_default_web_scope");
        var proof=BroadDefaultWebExecution.MetadataDigest(draft!,a,b,op);
        var plan=Planning.CreatePlan(report,selection,included,BroadDefaultWebScript(draft!),
            [op==E.Operation.SetFutureDefault?"SET DEFAULT applies only to future omitted values; all existing destination rows and the previous historical missing values must remain unchanged.":
                "ADD DEFAULT supplies the reviewed current literals to every existing destination row and future omitted values, preserving all pre-existing columns and historical missing values.",
             "The complete destination tuples are read by the legitimate owner at Apply and checked under the native lock. This metadata preview does not attest row counts or contents.",
             "Confirm a restorable backup and exclusive maintenance. No source rows are copied; backup contents are not attested by this product review.",
             "Scoped typed broad DEFAULT metadata SHA-256: "+proof]);
        BroadDefaultWebPlans.Add(plan,new(plan,report,draft!,a,b,op,proof));return plan;
    }
    private static bool BoundedCharacterAddEvidenceAllowed(BroadDefaultDraft draft)=>BoundedCharacterWebEvidenceAllowed(draft.Report,draft.Selection.ObjectIds,false,
        draft.Source.Defaults.Concat(draft.Target.Defaults).Select(x=>(x.Key,x.Current)));
    public static BroadDefaultWebExecution? PrepareBroadDefaultWebExecution(ExportPlan plan,ComparisonReport report)=>
        BroadDefaultWebPlans.TryGetValue(plan,out var value)&&value.Qualified&&value.MatchesPlan(plan)&&value.MatchesReport(report)?value:null;
    public sealed class BroadDefaultWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly BroadDefaultDraft draft;
        private readonly BroadDefaultRead source,target;private readonly E.Operation operation;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal BroadDefaultWebExecution(ExportPlan plan,ComparisonReport report,BroadDefaultDraft draft,BroadDefaultRead source,BroadDefaultRead target,E.Operation operation,string proof)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;this.operation=operation;EvidenceSha256=proof;planHash=plan.PlanSha256;}
        internal bool Qualified=>draft.Selection.ObjectIds.All(id=>report.Differences.SingleOrDefault(d=>d.Id==id) is {} difference&&
            BroadDefaultQualified(operation,report,difference.Key))&&BoundedCharacterAddEvidenceAllowed(draft)&&(operation!=E.Operation.SetFutureDefault||QualifiedFutureDefaultNative(draft));
        public string EvidenceSha256{get;}
        public string Operation=>BroadDefaultOperation(operation);
        public bool HistoricalEffect=>operation!=E.Operation.SetFutureDefault;
        public string Sql=>string.Join("\n",draft.Commands);
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public string? ExistingRowsEffect=>draft.Append is {} a?
            "PostgreSQL: serão adicionadas as colunas "+(operation==E.Operation.AddRequiredDefault?"NOT NULL":"NULL")+
            " com os DEFAULT revistos em todas as linhas existentes e futuras inserções omissas: "+
            string.Join("; ",a.AddedColumns.Select(c=>c.Key.Name+" = "+c.Value.Sql))+
            ". Os valores e o histórico anteriores do destino permanecem intactos. Não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.":null;
        public ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>draft.Selection.ObjectIds.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(BroadDefaultDraft d,BroadDefaultRead a,BroadDefaultRead b,E.Operation op)=>ModelJson.Hash(ModelJson.Serialize(new{
            Scope="pg_broad_default_web_metadata_v1",Operation=op,d.Table,d.Commands,Selection=CanonicalBroadDefaultWebSelection(d.Selection),Added=d.Append?.AddedColumns,Future=d.Future?.FutureDefault,
            History=d.Future?.TargetHistory,InitialSource=d.Report.SourceFingerprint,InitialTarget=d.Report.TargetFingerprint,Expected=d.ExpectedTarget.Fingerprint,
            d.Source,d.Target,d.CreatesToast,SourceReader=a.Principal,TargetReader=b.Principal,TargetJournal=b.Locked?.Digest,
            Policy="operator_restorable_backup_confirmation_not_content_attestation"}));
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsBroadDefaultWebReview(approved)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Selection.ObjectIds)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.Changes.All(c=>c.SelectionGranularity==BroadDefaultWebGranularity&&c.Action==(HistoricalEffect?ChangeAction.Add:ChangeAction.Change))&&
            approved.AddedDependencies.IsEmpty&&!approved.DestructiveAllowed&&!approved.DependenciesAllowed&&approved.Script==BroadDefaultWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(value.Differences))==ModelJson.Hash(ModelJson.Serialize(report.Differences));
        public bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&BroadDefaultWebPlans.TryGetValue(fresh,out var other)&&other.Qualified&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
                !a.Matches(draft.Source.Scope.Environment.Database)||!b.Matches(draft.Target.Scope.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? effect,bool historicalConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||effect!=ExistingRowsEffect||
                historicalConfirmed!=HistoricalEffect||Interlocked.Exchange(ref consumed,1)!=0)return("rejected","pg_broad_default_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                using var bounded=BeginBoundedCharacterWebReview(report,request.ObjectIds,false);
                var actual=await PrepareBroadDefaultExecutionReviewAsync(sourceReader,targetReader,writer,report,request,operation,ct);
                if(!BoundedCharacterAddEvidenceAllowed(actual.Draft))return("rejected","pg_bounded_character_add_web_gate");
                if(operation==E.Operation.SetFutureDefault&&!QualifiedFutureDefaultNative(actual.Draft))return("rejected","pg_broad_default_web_gate");
                if(MetadataDigest(actual.Draft,actual.Source,actual.Target,operation)!=EvidenceSha256)return("rejected","pg_broad_default_web_stale_metadata");
                if(!SameBroadDefaultRead(source,actual.Source))return("rejected","pg_broad_default_web_stale_source");
                if(!SameBroadDefaultRead(target,actual.Target))return("rejected","pg_broad_default_web_stale_target");
                var result=await ExecuteBroadDefaultNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance,historicalConfirmed),sourceReader,targetReader,writer,false,ct);
                return(result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return("rejected","pg_broad_default_web_preflight");}
        }
    }
}
