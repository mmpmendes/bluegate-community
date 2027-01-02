using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string ScalarWidenGranularity="Independent PostgreSQL native scalar widening (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,ScalarWidenWebExecution> ScalarWidenWebPlans=new();
    // Separate admissions: qualifying integer/VARCHAR never opens numeric
    // or temporal precision. Same-scale numeric is a distinct native
    // physical recorte independently observed without a heap-file change.
    public static bool ScalarWidenNumericTemporalWebQualified=>true;
    internal static bool ScalarWidenNumericSameScaleWebQualified=>true;
    // Both integer widening families have independent native rewrite evidence;
    // direct int2 -> int8 remains a distinct family, not inferred from adjacent trials.
    public static bool ScalarWidenIntegerToBigIntWebQualified=>true;
    internal static bool ScalarWidenSmallIntToBigIntWebQualified=>true;
    public static bool ScalarWidenWebQualified=>ScalarWidenNativeGatePassed||ScalarWidenNumericTemporalWebQualified||ScalarWidenNumericSameScaleWebQualified||ScalarWidenIntegerToBigIntWebQualified||ScalarWidenSmallIntToBigIntWebQualified;
    internal enum ScalarWidenWebFamily { IntegerOrVarchar,IntegerToBigInt,SmallIntToBigInt,NumericScale,NumericSameScale,TemporalPrecision }
    internal static bool ScalarWidenFamilyQualified(ScalarWidenWebFamily family)=>family switch
    {
        ScalarWidenWebFamily.IntegerOrVarchar=>ScalarWidenNativeGatePassed,
        ScalarWidenWebFamily.IntegerToBigInt=>ScalarWidenIntegerToBigIntWebQualified,
        ScalarWidenWebFamily.SmallIntToBigInt=>ScalarWidenSmallIntToBigIntWebQualified,
        ScalarWidenWebFamily.NumericScale or ScalarWidenWebFamily.TemporalPrecision=>ScalarWidenNumericTemporalWebQualified,
        ScalarWidenWebFamily.NumericSameScale=>ScalarWidenNumericSameScaleWebQualified,_=>false
    };
    public static bool IsScalarWidenWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==ScalarWidenGranularity);

    private static bool ScalarWidenVarcharLength(string type,out int length)
    {
        const string prefix="character varying(";length=0;
        return type.StartsWith(prefix,StringComparison.Ordinal)&&type.EndsWith(')')&&
            int.TryParse(type.AsSpan(prefix.Length,type.Length-prefix.Length-1),NumberStyles.None,CultureInfo.InvariantCulture,out length)&&
            length is >=1 and <=10485760&&type==prefix+length.ToString(CultureInfo.InvariantCulture)+")";
    }
    private static int IntegerRank(string type)=>type switch{"smallint"=>1,"integer"=>2,"bigint"=>3,_=>0};
    private static NativeScalarSpec? ScalarWidenNumericDeclaration(string text)
    {
        const string prefix="numeric(";
        if(!text.StartsWith(prefix,StringComparison.Ordinal)||!text.EndsWith(')'))return null;
        var parts=text[prefix.Length..^1].Split(',');
        if(parts.Length!=2||!int.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out var p)||
            !int.TryParse(parts[1],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var scale)||
            p is <1 or >1000||scale is <-1000 or >1000||
            text!=prefix+p.ToString(CultureInfo.InvariantCulture)+","+scale.ToString(CultureInfo.InvariantCulture)+")")return null;
        return new(Engine.PostgreSql,NativeScalarKind.Numeric,Precision:p,Scale:scale);
    }
    private static NativeScalarSpec? ScalarWidenTemporalDeclaration(string text)
    {
        foreach(var (prefix,suffix,kind) in new[]{
            ("time(",") without time zone",NativeScalarKind.Time),
            ("timestamp(",") without time zone",NativeScalarKind.Timestamp),
            ("timestamp(",") with time zone",NativeScalarKind.TimestampTz)})
        {
            if(!text.StartsWith(prefix,StringComparison.Ordinal)||!text.EndsWith(suffix,StringComparison.Ordinal))continue;
            if(text.Length!=prefix.Length+1+suffix.Length||text[prefix.Length] is <'0' or >'6')return null;
            return new(Engine.PostgreSql,kind,Scale:text[prefix.Length]-'0');
        }
        return null;
    }
    internal static ScalarWidenWebFamily? ScalarWidenWebTypes(string oldType,string newType)
    {
        if(oldType=="integer"&&newType=="bigint")return ScalarWidenWebFamily.IntegerToBigInt;
        if(oldType=="smallint"&&newType=="bigint")return ScalarWidenWebFamily.SmallIntToBigInt;
        if(IntegerRank(oldType)>0&&IntegerRank(newType)>IntegerRank(oldType)||
            ScalarWidenVarcharLength(oldType,out var oldLength)&&ScalarWidenVarcharLength(newType,out var newLength)&&newLength>oldLength)return ScalarWidenWebFamily.IntegerOrVarchar;
        if(ScalarWidenNumericDeclaration(oldType) is {} a&&ScalarWidenNumericDeclaration(newType) is {} b&&NativeScalarContract.IsWidening(a,b))
            return a.Scale==b.Scale?ScalarWidenWebFamily.NumericSameScale:ScalarWidenWebFamily.NumericScale;
        if(ScalarWidenTemporalDeclaration(oldType) is {} from&&ScalarWidenTemporalDeclaration(newType) is {} to&&NativeScalarContract.IsWidening(from,to))
            return ScalarWidenWebFamily.TemporalPrecision;
        return null;
    }
    private static ScalarWidenWebFamily? ScalarWidenNativeFamily(W.Rule rule)=>rule.NewType.Kind switch
    {
        W.Kind.Int or W.Kind.VarChar=>ScalarWidenWebFamily.IntegerOrVarchar,
        W.Kind.BigInt when rule.OldType.Kind==W.Kind.Int=>ScalarWidenWebFamily.IntegerToBigInt,
        W.Kind.BigInt when rule.OldType.Kind==W.Kind.SmallInt=>ScalarWidenWebFamily.SmallIntToBigInt,
        W.Kind.Numeric=>rule.OldType.Scale==rule.NewType.Scale?ScalarWidenWebFamily.NumericSameScale:ScalarWidenWebFamily.NumericScale,
        W.Kind.Time or W.Kind.Timestamp or W.Kind.TimestampTz=>ScalarWidenWebFamily.TemporalPrecision,_=>null
    };
    internal static bool ScalarWidenCandidateQualified(ComparisonReport report,Difference d)=>
        ScalarWidenLogicalCandidate(report,d)&&ScalarWidenWebTypes(Parse<ColumnDef>(d.TargetDefinition!).Type,Parse<ColumnDef>(d.SourceDefinition!).Type) is {} family&&ScalarWidenFamilyQualified(family);

    // Pure recognition determines the dedicated preview route *only*. Never
    // grants Apply without actual typed native observations and weak binding.
    internal static bool ScalarWidenLogicalCandidate(ComparisonReport report,Difference d)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||d.Action!=ChangeAction.Change||d.Key.Kind!=ObjectKind.Column||d.Key.Parent is null||
                d.SelectionGranularity is not (null or ScalarWidenGranularity))return false;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent);
            var a=report.Source.Objects.SingleOrDefault(o=>o.Id==d.Id);var b=report.Target.Objects.SingleOrDefault(o=>o.Id==d.Id);
            if(a is not {Supported:true}||b is not {Supported:true}||a.Key!=d.Key||b.Key!=d.Key||d.SourceDefinition!=a.Definition||d.TargetDefinition!=b.Definition||
               !a.Dependencies.SequenceEqual([table.Id])||!b.Dependencies.SequenceEqual([table.Id]))return false;
            var x=Parse<ColumnDef>(a.Definition);var y=Parse<ColumnDef>(b.Definition);
            if(x with{Type=y.Type}!=y||x.TypeSchema!="pg_catalog"||x.Identity!=""||x.Generated!=""||x.Default is not null||x.OwnedSequence||
               x.Collation is not null||x.CollationSchema is not null||x.Compression!=""||x.Storage!=x.TypeStorage||x.Options is not null||x.StatisticsTarget!=-1||!x.IsLocal||x.InheritanceCount!=0)return false;
            if(ScalarWidenWebTypes(y.Type,x.Type) is null)return false;
            var colsA=OrderedAppendColumns(report.Source,table);var colsB=OrderedAppendColumns(report.Target,table);
            // The independently qualified legacy single-column VARCHAR
            // scope retains its original planner, gates, review and writer.
            return colsA.Length is >=2 and <=32&&colsA.Length==colsB.Length&&
                colsA.Zip(colsB).All(pair=>pair.First.Id==pair.Second.Id&&(pair.First.Id==d.Id||pair.First.Definition==pair.Second.Definition))&&
                colsA.Select(c=>Parse<ColumnDef>(c.Definition).Position).SequenceEqual(Enumerable.Range(1,colsA.Length))&&
                colsB.Select(c=>Parse<ColumnDef>(c.Definition).Position).SequenceEqual(Enumerable.Range(1,colsB.Length));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }

    // Runs in comparison construction before any other specialized weak
    // comparison captures; does not detach their opaque proof objects.
    private static ComparisonReport PromoteScalarWidenCandidates(ComparisonReport report)
    {
        if(!ScalarWidenWebQualified)return report;
        return report with{Differences=report.Differences.Select(d=>ScalarWidenCandidateQualified(report,d)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=ScalarWidenGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    public static bool RecognizedScalarWidenSelection(ExportPlan plan,ComparisonReport report)=>
        plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>plan.Included.Contains(d.Id,StringComparer.Ordinal)&&
            (d.SelectionGranularity==ScalarWidenGranularity||ScalarWidenLogicalCandidate(report,d)));
    private static bool RequestsScalarWiden(ComparisonReport report,SelectionRequest selection)=>
        report.Differences.Any(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==ScalarWidenGranularity||ScalarWidenLogicalCandidate(report,d)));
    private static string ScalarWidenWebScript(ScalarWidenDraft draft)=>
        "-- PostgreSQL typed native scalar widening review; use only eligible Apply.\n-- "+draft.Sql+"\n";

    private static async Task<ExportPlan?> TryScalarWidenWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsScalarWiden(report,selection))return null;
        if(selection.ObjectIds.Length==1&&report.Differences.SingleOrDefault(d=>d.Id==selection.ObjectIds[0]) is {} selected&&
            !ScalarWidenCandidateQualified(report,selected))throw new PlanBlockedException("pg_scalar_widen_gate","This native widening family is not admitted.");
        if(!ScalarWidenWebQualified)throw new PlanBlockedException("pg_scalar_widen_gate","Exact native scalar widening is not admitted.");
        if(selection.ObjectIds.Length!=1||selection.AllowDestructive||selection.IncludeDependencies)
            throw new PlanBlockedException("pg_scalar_widen_selection","Select one independently reviewed widening without dependency closure.");
        var included=Planning.CloseSelection(report,selection);var difference=report.Differences.SingleOrDefault(d=>included.Contains(d.Id,StringComparer.Ordinal));
        if(difference is null||difference.SelectionGranularity!=ScalarWidenGranularity||!ScalarWidenLogicalCandidate(report,difference))
            throw new PlanBlockedException("pg_scalar_widen_selection","Exact typed widening candidate required.");
        var column=difference.Key;var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        if(ClusterEndpoint(s)!=report.SourceEndpoint||ClusterEndpoint(t)!=report.TargetEndpoint||ClusterEndpoint(s)==ClusterEndpoint(t))
            throw new PlanBlockedException("pg_scalar_widen_endpoint","Exact independent read endpoints required.");
        var a=await ReadScalarWidenEndpoint(s,table,column,false,false,ct);var initial=await ReadScalarWidenEndpoint(t,table,column,false,false,ct);
        var rule=W.Describe(a.Native.Columns.Single(c=>c.Column==column),initial.Native.Columns.Single(c=>c.Column==column));
        if(rule is null||ScalarWidenNativeFamily(rule) is not {} family||!ScalarWidenFamilyQualified(family))
            throw new PlanBlockedException("pg_scalar_widen_rule","Exact admitted native scalar widening rule unavailable.");
        // Use the same physical expectation as the locked native executor.
        // NUMERIC with changed scale has a rewrite expectation; do not use
        // the metadata-only VARCHAR/temporal branch for it.
        var rewrite=ScalarWidenRequiresRewrite(rule);
        var b=rewrite?await ReadScalarWidenEndpoint(t,table,column,true,false,ct):initial;
        if(a.Catalog.Fingerprint!=report.SourceFingerprint||b.Catalog.Fingerprint!=report.TargetFingerprint||
            !SameScalarWidenScope(initial.Native,b.Native)||initial.Catalog.Fingerprint!=b.Catalog.Fingerprint||
            a.Principal==a.Native.Environment.Owner||b.Principal==b.Native.Environment.Owner)
            throw new PlanBlockedException("pg_scalar_widen_metadata","Exact independent native metadata readers required. Recompare.");
        // Shape-only placeholder: the real row witness is acquired from
        // the legitimate owner at dispatch, then rechecked under the lock.
        var placeholder=NativeScalarWitness.Capture(ScalarWidenColumns(b.Native),Array.Empty<ImmutableArray<NativeScalarValue>>());
        var draft=BindScalarWidenDraft(report,selection,a.Native,b.Native,placeholder)
            ??throw new PlanBlockedException("pg_scalar_widen_scope","Exact independent native widening scope unavailable.");
        var proof=ScalarWidenWebExecution.MetadataDigest(draft,a,b);
        var plan=Planning.CreatePlan(report,selection,included,ScalarWidenWebScript(draft),
            [draft.ExpectedRewrite?(draft.Rule.Physical==W.PhysicalExpectation.IntegerRewriteRequired?
               "Native integer widening requires rewriting the destination heap, retaining relation identity and all values. Verify free space, WAL capacity and exclusive maintenance.":
               "Native numeric scale widening requires the reviewed physical heap rewrite on this PostgreSQL recorte, retaining relation identity and exact values. Verify free space, WAL capacity and exclusive maintenance."):
               "Native widening requires unchanged heap file, exact values and nullability (no physical rewrite in this qualified recorte).",
             "The complete existing destination row witness is acquired under the actual legitimate owner's credentials at Apply; metadata preview does not attest row values.",
             "Confirm restorable backup and exclusive maintenance. No source rows are copied; backup content is not attested by this product review.",
             "Scoped native scalar widening metadata SHA-256: "+proof]);
        ScalarWidenWebPlans.Add(plan,new(plan,report,draft,a,b,proof));
        return plan;
    }

    public static ScalarWidenWebExecution? PrepareScalarWidenWebExecution(ExportPlan plan,ComparisonReport report)=>
        ScalarWidenWebQualified&&ScalarWidenWebPlans.TryGetValue(plan,out var actual)&&actual.Qualified&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;

    public sealed class ScalarWidenWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly ScalarWidenDraft draft;
        private readonly ScalarWidenRead source,target;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal ScalarWidenWebExecution(ExportPlan plan,ComparisonReport report,ScalarWidenDraft draft,ScalarWidenRead source,ScalarWidenRead target,string digest)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;EvidenceSha256=digest;planHash=plan.PlanSha256;}
        public string EvidenceSha256{get;}
        public string Sql=>draft.Sql;
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public CatalogObject Expected=>draft.ExpectedTarget.Objects.Single(o=>o.Id==draft.Column.Id);
        public bool ExpectedRewrite=>draft.ExpectedRewrite;
        internal bool Qualified=>ScalarWidenNativeFamily(draft.Rule) is {} family&&ScalarWidenFamilyQualified(family);
        public string? RewriteEffect=>ExpectedRewrite?
            "PostgreSQL: o alargamento de "+draft.Rule.OldType.CanonicalType+" para "+draft.Rule.NewType.CanonicalType+
            " exige reescrita física nativa da tabela "+draft.Table.DisplayName+". Os valores e a identidade da relação devem ser preservados. "+
            "Confirma capacidade de disco/WAL, duração do bloqueio exclusivo e backup/restauro. Não há cópia dos dados da origem.":null;
        internal static string MetadataDigest(ScalarWidenDraft d,ScalarWidenRead a,ScalarWidenRead b)=>ModelJson.Hash(ModelJson.Serialize(new{
            Scope="pg_scalar_widen_web_metadata_v1",d.Table,d.Column,d.Sql,d.Rule,d.ExpectedRewrite,InitialSource=d.InitialSource.Fingerprint,InitialTarget=d.InitialTarget.Fingerprint,
            Expected=d.ExpectedTarget.Fingerprint,d.Source,d.Target,SourceReader=a.Principal,TargetReader=b.Principal,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest}));
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsScalarWidenWebReview(approved)&&
            approved.Changes.Length==1&&approved.Changes[0].SelectionGranularity==ScalarWidenGranularity&&approved.Changes[0].Key==draft.Column&&approved.Changes[0].Action==ChangeAction.Change&&
            approved.Requested.SequenceEqual([draft.Column.Id])&&approved.Included.SequenceEqual(approved.Requested)&&approved.AddedDependencies.IsEmpty&&
            !approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==ScalarWidenWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(value.Differences))==ModelJson.Hash(ModelJson.Serialize(report.Differences));
        public bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&ScalarWidenWebPlans.TryGetValue(fresh,out var other)&&other.Qualified&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
                !a.Matches(draft.Source.Environment.Database)||!b.Matches(draft.Target.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? effect,bool rewriteConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||effect!=RewriteEffect||
                ExpectedRewrite&&!rewriteConfirmed||Interlocked.Exchange(ref consumed,1)!=0)return ("rejected","pg_scalar_widen_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareScalarWidenExecutionReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                if(MetadataDigest(actual.Draft,actual.Source,actual.Target)!=EvidenceSha256||!SameScalarWidenRead(source,actual.Source)||!SameScalarWidenRead(target,actual.Target))
                    return ("rejected","pg_scalar_widen_stale_review");
                var result=await ExecuteScalarWidenNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance,rewriteConfirmed),sourceReader,targetReader,writer,false,ct);
                return(result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or Npgsql.NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return ("rejected","pg_scalar_widen_web_preflight");}
        }
    }
}
