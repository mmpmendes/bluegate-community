using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string NullableAppendGranularity="Independent ordered PostgreSQL nullable append (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,NullableAppendWebExecution> NullableAppendWebPlans=new();
    public static bool NullableAppendWebQualified=>NullableAppendNativeGatePassed;
    public static bool IsNullableAppendWebReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==NullableAppendGranularity);
    private static bool ExistingNullableAddition(ComparisonReport report,Difference d)
    {
        if(d.Action!=ChangeAction.Add||d.Key.Kind!=ObjectKind.Column||d.Key.Parent is null||
            !report.Target.Objects.Any(o=>o.Key==new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent)))return false;
        var c=report.Source.Objects.SingleOrDefault(o=>o.Id==d.Id);
        if(c is null||!c.Supported)return false;
        var def=Parse<ColumnDef>(c.Definition);
        return !def.NotNull&&def.Default is null&&def.Identity==""&&def.Generated==""&&!def.OwnedSequence;
    }
    private static CatalogObject[] OrderedAppendColumns(CatalogSnapshot snap,ObjectKey table)=>snap.Objects
        .Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Schema&&o.Key.Parent==table.Name)
        .OrderBy(o=>Parse<ColumnDef>(o.Definition).Position).ToArray();
    private static bool ExactVisibleAppendPrefix(CatalogObject[] a,CatalogObject[] b)
    {
        if(a.Length<=b.Length||!a.Select(o=>Parse<ColumnDef>(o.Definition).Position).SequenceEqual(Enumerable.Range(1,a.Length))||
            !b.Select(o=>Parse<ColumnDef>(o.Definition).Position).SequenceEqual(Enumerable.Range(1,b.Length)))return false;
        return a.Take(b.Length).Zip(b).All(x=>x.First.Id==x.Second.Id&&x.First.Definition==x.Second.Definition);
    }
    // Static admission for legacy generic Apply: one *complete*, visibly
    // appended tail column per existing table. No IgnoreOrdinal fallback.
    public static bool LegacyNullableAppendOrderAllowed(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql)return true;
        try
        {
            var selected=report.Differences.Where(d=>plan.Included.Contains(d.Id,StringComparer.Ordinal)&&ExistingNullableAddition(report,d)).ToArray();
            foreach(var group in selected.GroupBy(d=>(d.Key.Schema,d.Key.Parent)))
            {
                var table=new ObjectKey(ObjectKind.Table,group.Key.Schema,group.Key.Parent!);
                var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
                if(group.Count()!=1||!ExactVisibleAppendPrefix(a,b)||a.Length!=b.Length+1||a[^1].Id!=group.Single().Id)return false;
            }
            return true;
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){return false;}
    }
    private static bool RequiresNullableAppendTypedReview(ComparisonReport report,SelectionRequest selection)
    {
        var selected=report.Differences.Where(d=>selection.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&ExistingNullableAddition(report,d)).ToArray();
        foreach(var group in selected.GroupBy(d=>(d.Key.Schema,d.Key.Parent)))
        {
            var table=new ObjectKey(ObjectKind.Table,group.Key.Schema,group.Key.Parent!);
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(group.Count()!=1||!ExactVisibleAppendPrefix(a,b)||a.Length!=b.Length+1||a[^1].Id!=group.Single().Id)return true;
        }
        return false;
    }
    // Legacy single-tail high-water witness: catalog alignment alone hides a
    // dropped trailing attnum. Reject before generic export/Apply, not after
    // claiming successful structural equivalence.
    private static async Task VerifyLegacyAppendHighWater(ComparisonReport report,SelectionRequest request,Endpoint source,Endpoint target,CancellationToken ct)
    {
        var tables=report.Differences.Where(d=>request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&ExistingNullableAddition(report,d))
            .Select(d=>new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent!)).Distinct().ToArray();
        if(tables.Length==0)return;
        async Task Check(Endpoint ep,CatalogSnapshot catalog)
        {
            await using var db=new NpgsqlConnection(SecretConnection(ep));await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
            await using(var gate=new NpgsqlCommand("SELECT has_table_privilege('pg_catalog.pg_attribute','SELECT') AND has_table_privilege('pg_catalog.pg_class','SELECT') AND has_table_privilege('pg_catalog.pg_namespace','SELECT')",db,tx){CommandTimeout=10})
                if(await gate.ExecuteScalarAsync(ct) is not true)throw new PlanBlockedException("pg_nullable_append_high_water","Native column ordinal visibility required.");
            foreach(var table in tables)
            {
                var expected=OrderedAppendColumns(catalog,table);
                await using var q=new NpgsqlCommand("""
SELECT a.attnum::int,a.attname,a.attisdropped
FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=c.oid
WHERE n.nspname=@schema AND c.relname=@table AND a.attnum>0 ORDER BY a.attnum
""",db,tx){CommandTimeout=20};
                q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
                await using var r=await q.ExecuteReaderAsync(ct);int i=0;
                while(await r.ReadAsync(ct))
                {
                    if(i>=expected.Length||r.GetBoolean(2)||r.GetInt32(0)!=i+1||r.GetString(1)!=expected[i++].Key.Name)
                        throw new PlanBlockedException("pg_nullable_append_high_water","Dropped, skipped or incompatible native column ordinals require a different reviewed operation.");
                }
                if(i!=expected.Length)throw new PlanBlockedException("pg_nullable_append_high_water","Native column order changed. Recompare.");
            }
            await tx.CommitAsync(ct);
        }
        await Check(source,report.Source);await Check(target,report.Target);
    }
    private static string AppendWebScript(NullableAppendDraft draft)=>"-- PostgreSQL typed ordered nullable append review; use only eligible Apply.\n"+
        string.Join("\n",draft.Commands.Select(q=>"-- "+q))+"\n";
    private static async Task<ExportPlan?> TryNullableAppendWebPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequiresNullableAppendTypedReview(report,selection))return null;
        var included=Planning.CloseSelection(report,selection);
        var selected=report.Differences.Where(d=>included.Contains(d.Id,StringComparer.Ordinal)).ToArray();
        if(selection.AllowDestructive||selection.IncludeDependencies||selected.Length is <1 or >8||
            selected.Any(d=>!ExistingNullableAddition(report,d))||selected.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("pg_nullable_append_selection","Select the complete independent tail of one existing table; no generic fallback.");
        var key=selected[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        var a=await ReadNullableAppendEndpoint(s,table,null,false,ct);var b=await ReadNullableAppendEndpoint(t,table,null,false,ct);
        if(a.Catalog.Fingerprint!=report.SourceFingerprint||b.Catalog.Fingerprint!=report.TargetFingerprint||a.Principal==a.Native.Environment.Owner||b.Principal==b.Native.Environment.Owner)
            throw new PlanBlockedException("pg_nullable_append_metadata","Exact independent metadata readers required. Recompare.");
        // Shape-only empty witness is NOT row evidence: actual owner reads
        // complete destination rows only when credentials are supplied at Apply.
        var placeholder=MakeNullableAppendRows([],b.Native.Columns,0)!;
        var draft=BindNullableAppendDraft(report,selection,a.Native,b.Native,placeholder)
            ??throw new PlanBlockedException("pg_nullable_append_scope","Exact append-tail scope unavailable; no generic fallback.");
        var proof=NullableAppendWebExecution.MetadataDigest(draft,a,b);
        var plan=Planning.CreatePlan(report,selection,included,AppendWebScript(draft),
            ["Complete ordered independent nullable append; existing rows stay intact and new cells are NULL. Source rows are not copied.",
             "The actual owner supplies the complete row witness at Apply; the metadata-only preview does not attest row contents.",
             "Confirm restorable backup and exclusive maintenance; the product does not attest backup contents.",
             "Scoped native nullable append metadata SHA-256: "+proof]);
        plan=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=NullableAppendGranularity}).ToImmutableArray()};
        NullableAppendWebPlans.Add(plan,new(plan,report,draft,a,b,proof));
        return plan;
    }
    public static NullableAppendWebExecution? PrepareNullableAppendWebExecution(ExportPlan plan,ComparisonReport report)=>
        NullableAppendWebQualified&&NullableAppendWebPlans.TryGetValue(plan,out var actual)&&actual.MatchesPlan(plan)&&actual.MatchesReport(report)?actual:null;

    public sealed class NullableAppendWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly NullableAppendDraft draft;
        private readonly NullableAppendRead source,target;private readonly string planHash;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal NullableAppendWebExecution(ExportPlan plan,ComparisonReport report,NullableAppendDraft draft,NullableAppendRead source,NullableAppendRead target,string digest)
        {this.plan=plan;this.report=report;this.draft=draft;this.source=source;this.target=target;EvidenceSha256=digest;planHash=plan.PlanSha256;}
        public string EvidenceSha256{get;}
        public string Sql=>string.Join("\n",draft.Commands);
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public ImmutableArray<CatalogObject> Expected=>draft.ExpectedTarget.Objects.Where(o=>draft.Selected.Contains(o.Id,StringComparer.Ordinal)).ToImmutableArray();
        public ImmutableArray<string> AddedCoverage=>draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        public ImmutableArray<string> RemovedCoverage=>report.Target.CoverageLimits.Except(draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal static string MetadataDigest(NullableAppendDraft d,NullableAppendRead a,NullableAppendRead b)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_nullable_append_web_metadata_v1",d.Table,d.Selected,d.Commands,d.TypedColumns,
            InitialSource=d.InitialSource.Fingerprint,InitialTarget=d.InitialTarget.Fingerprint,Expected=d.ExpectedTarget.Fingerprint,d.Source,d.Target,SourceReader=a.Principal,TargetReader=b.Principal,SourceRaw=a.RawDigest,TargetRaw=b.RawDigest}));
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsNullableAppendWebReview(approved)&&
            approved.Changes.All(c=>c.SelectionGranularity==NullableAppendGranularity&&c.Action==ChangeAction.Add)&&
            approved.Requested.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Selected)&&approved.Included.SequenceEqual(approved.Requested)&&
            approved.AddedDependencies.IsEmpty&&!approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==AppendWebScript(draft);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&
            ModelJson.Hash(ModelJson.Serialize(value.Differences))==ModelJson.Hash(ModelJson.Serialize(report.Differences));
        public bool MatchesFreshPlan(ExportPlan fresh)=>NullableAppendWebQualified&&NullableAppendWebPlans.TryGetValue(fresh,out var other)&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!NullableAppendWebQualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
               !a.Matches(draft.Source.Environment.Database)||!b.Matches(draft.Target.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||Interlocked.Exchange(ref consumed,1)!=0)
                return ("rejected","pg_nullable_append_web_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                var actual=await PrepareNullableAppendExecutionReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                if(MetadataDigest(actual.Draft,actual.Source,actual.Target)!=EvidenceSha256||!SameNullableAppendRead(source,actual.Source)||!SameNullableAppendRead(target,actual.Target))
                    return ("rejected","pg_nullable_append_stale_review");
                var result=await ExecuteNullableAppendNativeAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,false,ct);
                return (result.State,result.Code);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return ("rejected","pg_nullable_append_web_preflight");}
        }
    }
}
