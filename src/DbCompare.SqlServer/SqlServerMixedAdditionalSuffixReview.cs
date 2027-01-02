using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using P=DbCompare.SqlServer.SqlServerMixedAdditionalSuffix;
using N=DbCompare.SqlServer.SqlServerMixedAdditionalSuffixNative;

namespace DbCompare.SqlServer;

// One atomic, complete mixed native suffix. Recognized mixed groups (including
// the unqualified MAX shape) cannot fall back to a singleton or generic ADD.
internal static class SqlServerMixedAdditionalSuffixReview
{
    internal const string DraftLabel="Catalog-verified mixed finite/additional native suffix (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server mixed finite/additional native suffix";
    internal static bool WebQualified=>false;
    internal sealed record Group(ObjectKey Table,ImmutableArray<CatalogObject> Columns,ImmutableArray<CatalogObject> Defaults,P.Proposal? Proposal)
    {
        internal bool Owns(string id)=>id==Table.Id||Columns.Any(x=>x.Id==id)||Defaults.Any(x=>x.Id==id);
    }
    static int Lane(CatalogObject o)
    {
        try
        {
            if(JsonNode.Parse(o.Definition) is not JsonObject c||c["typeSchema"]?.GetValue<string>()!="sys")return 0;
            string? type=c["typeName"]?.GetValue<string>();
            if(type is "real" or "float" or "money" or "smallmoney" or "datetime" or "smalldatetime")return 2;
            if(type is "varchar" or "nvarchar" or "varbinary")
                return c["max_length"]?.GetValue<int>() switch{-1=>2,>0=>1,_=>0};
            return type is "tinyint" or "smallint" or "int" or "bigint" or "bit" or "uniqueidentifier" or
                "char" or "nchar" or "binary" or "decimal" or "numeric" or "date" or "time" or "datetime2" or "datetimeoffset"?1:0;
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or FormatException or ArgumentException){return 0;}
    }
    static bool IsDefault(CatalogObject o,ImmutableArray<CatalogObject> columns)
    {
        try{return o.Key.Kind==ObjectKind.Constraint&&JsonNode.Parse(o.Definition) is JsonObject c&&
            c["type_desc"]?.GetValue<string>()=="DEFAULT_CONSTRAINT"&&columns.Any(x=>x.Key.Name==c["constraintColumn"]?.GetValue<string>());}
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or FormatException or ArgumentException){return false;}
    }
    internal static ImmutableArray<Group> Groups(CatalogSnapshot a,CatalogSnapshot b)
    {
        if(a.Engine!=Engine.SqlServer||b.Engine!=Engine.SqlServer)return [];
        var existing=b.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        var result=ImmutableArray.CreateBuilder<Group>();
        foreach(var table in a.Objects.Where(o=>o.Key.Kind==ObjectKind.Table&&existing.Contains(o.Id)))
        {
            var children=a.Objects.Where(o=>o.Key.Schema==table.Key.Schema&&o.Key.Parent==table.Key.Name&&!existing.Contains(o.Id)).ToImmutableArray();
            var columns=children.Where(o=>o.Key.Kind==ObjectKind.Column).ToImmutableArray();
            if(!columns.Any(o=>Lane(o)==1)||!columns.Any(o=>Lane(o)==2))continue;
            result.Add(new(table.Key,columns,children.Where(o=>IsDefault(o,columns)).ToImmutableArray(),
                P.Project(a,b,table.Key,columns.Select(o=>o.Id).ToImmutableArray())));
        }
        return result.ToImmutable();
    }
    sealed record Draft(ExportPlan Plan,N.Scope Scope);
    internal sealed class Bound(ExportPlan plan,N.Review native)
    {
        int consumed;
        internal ExportPlan Plan{get;}=plan;
        internal N.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();
    internal static bool IsScope(ExportPlan p)=>Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(d=>d.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool Owns(ComparisonReport report,IEnumerable<string> ids)=>
        Groups(report.Source,report.Target).Any(g=>ids.Any(g.Owns));
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>IsScope(p)||p.Engine==Engine.SqlServer&&Owns(report,p.Included);
    static ImmutableArray<string> Warnings(P.Proposal p)=>[
        "One complete native ordered suffix. Nullable added columns retain historical NULL; required columns receive their exact typed DEFAULT. No source rows are copied, no WITH VALUES.",
        p.HistoryRequired?"Confirm reviewed historical row count, required-cell count and each typed literal. Verify backup, space and exclusive maintenance.":"All new historical cells remain NULL; no historical literal fill.",
        "Original heap, partition, allocation identities, prior columns, full row multiplicity, native defaults, permissions and unrelated objects must remain exact. Stable identifiers do not prove absence of physical rewrite."
    ];
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||request.HistoricalDefaultIntent is not null||request.AllowDestructive||
            report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            included.IsDefaultOrEmpty||included.Length!=request.ObjectIds.Length||included.Distinct(StringComparer.Ordinal).Count()!=included.Length||
            !included.ToHashSet(StringComparer.Ordinal).SetEquals(request.ObjectIds))
            throw new PlanBlockedException("mixed_extra_selection","Select exactly one complete mixed native suffix.");
        var changes=report.Differences.Where(x=>included.Contains(x.Id)).ToArray();
        if(changes.Length!=included.Length||changes.Any(x=>x.Action!=ChangeAction.Add||x.Key is not {Kind:ObjectKind.Column,Parent:not null}||
            !x.ExportSupported||x.SelectionGranularity!=DraftLabel||!x.Dependencies.IsEmpty||x.Risks.Contains(Risk.PossibleDataLoss))||
            changes.Select(x=>(x.Key.Schema,x.Key.Parent)).Distinct().Count()!=1)
            throw new PlanBlockedException("mixed_extra_selection","No skipped ordinal, incomplete group, constraint-only, unrelated or alternate historical intent.");
        var table=new ObjectKey(ObjectKind.Table,changes[0].Key.Schema,changes[0].Key.Parent!);
        if(N.Describe(report.Source,report.Target,table,included,source,target) is not {} scope)
            throw new PlanBlockedException("mixed_extra_scope","Complete native mixed suffix or physical evidence unavailable; MAX and unproved combinations remain blocked.");
        string esc(string x)=>"N'"+x.Replace("'","''",StringComparison.Ordinal)+"'";
        var script="-- Application-only exact mixed finite/additional native suffix review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+scope.Proposal.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,Warnings(scope.Proposal));Drafts.Add(plan,new(plan,scope));return plan;
    }
    internal static bool Admitted(N.Review r)=>P.NativeGatePassed&&WebQualified&&N.Accepts(r,N.ExactConsent(r))&&
        P.ExactProposal(r.Scope.Proposal)&&r.Scope.Proposal.Added.All(x=>x.Extra?.IsMax!=true)&&r.Source.Layout.Valid&&r.Target.Layout.Valid;
    internal static bool BoundAdmitted(Bound b)=>!b.Consumed&&Qualified.TryGetValue(b.Plan,out var x)&&ReferenceEquals(b,x)&&Admitted(b.Native);
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(!P.NativeGatePassed||!WebQualified||!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var r=await N.Capture(draft.Scope,a,st,b,tt,token);
            if(r is null||!Admitted(r))return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(d=>d with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),
                Warnings=Warnings(r.Scope.Proposal).Add("The complete target native row and required-cell effect was captured, and will be rechecked under the writer lock.")};
            Qualified.Add(reviewed,new(reviewed,r));return reviewed;
        }
        catch(Exception e) when(e is SqlException or PlanBlockedException or InvalidOperationException){return p;}
    }
    internal static SqlServerMixedAdditionalSuffixExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(!Qualified.TryGetValue(p,out var b)||!BoundAdmitted(b)||!ReferenceEquals(b.Plan,p)||p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||
            p.HistoricalDefaultIntent is not null||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.Included.Length!=p.Requested.Length||!p.Included.ToHashSet(StringComparer.Ordinal).SetEquals(p.Requested))return null;
        var proposal=b.Native.Scope.Proposal;
        if(P.Project(report.Source,report.Target,proposal.Table,p.Included) is not {} fresh||fresh.Digest!=proposal.Digest||
            fresh.Sql!=proposal.Sql||fresh.ExpectedTarget.Fingerprint!=proposal.ExpectedTarget.Fingerprint||
            p.Changes.Length!=proposal.Added.Length||p.Changes.Any(c=>c.Key.Kind!=ObjectKind.Column||c.Action!=ChangeAction.Add||
                c.SelectionGranularity!=ApplyLabel||!c.Dependencies.IsEmpty||c.Risks.Contains(Risk.PossibleDataLoss)||
                report.Differences.SingleOrDefault(d=>d.Id==c.Id) is not {} delta||delta.Key!=c.Key||delta.Action!=c.Action||
                delta.SelectionGranularity!=DraftLabel||!delta.Risks.SequenceEqual(c.Risks)||!delta.Dependencies.SequenceEqual(c.Dependencies)))return null;
        return new(b);
    }
    internal static bool Matches(Bound b,ExportPlan fresh)=>BoundAdmitted(b)&&Qualified.TryGetValue(fresh,out var now)&&BoundAdmitted(now)&&
        fresh.PlanSha256==b.Plan.PlanSha256&&fresh.Script==b.Plan.Script&&b.Native.Digest==now.Native.Digest&&
        b.Native.Historical.EffectSha256==now.Native.Historical.EffectSha256;
}

internal sealed class SqlServerMixedAdditionalSuffixExecution(SqlServerMixedAdditionalSuffixReview.Bound bound)
{
    internal ObjectKey Table=>bound.Native.Scope.Proposal.Table;
    internal string Sql=>bound.Native.Scope.Proposal.Sql;
    internal string EvidenceSha256=>bound.Native.Digest;
    internal string EffectSha256=>bound.Native.Historical.EffectSha256;
    internal int HistoricalRows=>bound.Native.Historical.Before.Count;
    internal long RequiredHistoricalCells=>bound.Native.Historical.RequiredCells;
    internal bool RequiresHistoricalConfirmation=>bound.Native.Scope.Proposal.HistoryRequired;
    internal ImmutableArray<CatalogObject> Expected=>bound.Native.Scope.Proposal.ExpectedSelected;
    // The effect item is a display/consent DTO only, not a shared writer.
    internal ImmutableArray<SqlServerMultiDefaultEffectItem> Effects=>bound.Native.Scope.Proposal.Added.Select(x=>
    {
        string? literal=x.FiniteLiteral?.Sql??x.ExtraLiteral?.Sql;
        return new SqlServerMultiDefaultEffectItem(x.Key.DisplayName,literal,x.Nullable?"NULL":literal!,x.Nullable);
    }).ToImmutableArray();
    internal string? Effect=>RequiresHistoricalConfirmation?
        "Nas "+HistoricalRows.ToString(CultureInfo.InvariantCulture)+" linhas históricas revistas, as novas colunas obrigatórias terão "+
        RequiredHistoricalCells.ToString(CultureInfo.InvariantCulture)+" células com os literais confirmados: "+
        string.Join("; ",Effects.Where(x=>!x.HistoricalNull).Select(x=>x.Column+" = "+x.HistoricalValueSql))+
        ". As novas colunas nullable mantêm NULL histórico. Nenhuma linha da origem será copiada.":null;
    internal bool MatchesPlan(ExportPlan p)=>SqlServerMixedAdditionalSuffixReview.Matches(bound,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound.Native.Source.Graph.Physical.Identity==a&&bound.Native.Target.Graph.Physical.Identity==b;
    internal bool Accepts(string? effect,bool confirmed)=>effect==Effect&&confirmed==RequiresHistoricalConfirmation;
    internal Task<N.Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        string? effect,bool confirmed,CancellationToken token)
    {
        if(!SqlServerMixedAdditionalSuffixReview.BoundAdmitted(bound)||!Accepts(effect,confirmed)||!bound.Consume())
            throw new PlanBlockedException("mixed_extra_consent","Exact unconsumed native mixed suffix and effect required.");
        return N.VerifyBefore(bound.Native,N.ExactConsent(bound.Native),source,st,writer,wt,token);
    }
    internal Task<string> BeginDispatch(N.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        N.BeginDispatch(bound.Native,w,source,st,writer,wt,token);
    internal Task VerifyAfter(N.Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        N.VerifyAfter(bound.Native,w,source,st,writer,wt,token);
    internal Task VerifyCommitted(N.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>
        N.VerifyCommitted(bound.Native,w,reader,tx,token);
    internal Task VerifyRollback(N.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>
        N.VerifyRolledBack(bound.Native,w,reader,tx,token);
}
