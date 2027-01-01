using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string FillProductGranularity="Independent PostgreSQL existing DEFAULT NULL fill (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,FillProductWebExecution> FillProductPlans=new();
    public static bool NativeFillProductWebQualified=>false;
    public static bool BroadFillProductWebQualified=>false;
    private static bool FillProductQualified(bool broad)=>broad?BroadFillProductWebQualified:NativeFillProductWebQualified;
    internal static bool? FillProductCandidate(ComparisonReport report,Difference d)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||d.SelectionGranularity is not(null or FillProductGranularity)||!ChangesNullability(d)||
                d.Key.Parent is null||ExpectedDirectNull(report,d.Key) is null)return null;
            var desired=Parse<ColumnDef>(d.SourceDefinition!);var current=Parse<ColumnDef>(d.TargetDefinition!);
            if(!desired.NotNull||current.NotNull||desired.Default is null||desired.Default!=current.Default)return null;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent);
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(a.Length is <1 or >128||a.Length!=b.Length||!a.Zip(b).All(p=>p.First.Id==p.Second.Id&&
                (p.First.Id==d.Id||p.First.Definition==p.Second.Definition)&&p.First.Supported&&p.Second.Supported&&
                p.First.Dependencies.SequenceEqual([table.Id])&&p.Second.Dependencies.SequenceEqual([table.Id])))return null;
            var cols=a.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(!cols.Select(c=>c.Position).SequenceEqual(Enumerable.Range(1,cols.Length))||cols.Any(c=>c.TypeSchema!="pg_catalog"||
                !NullProductBroadType(c.Type)||c.Identity!=""||c.Generated!=""||c.OwnedSequence||c.Collation is not null||c.CollationSchema is not null||
                c.Compression!=""||c.Storage!=c.TypeStorage||c.Options is not null||c.StatisticsTarget!=-1||!c.IsLocal||c.InheritanceCount!=0))return null;
            // All single-column int4 retains the legacy exact literal-fill
            // path and its previous qualification/refusals.
            if(desired.Type=="integer")return cols.Length>=2&&cols.All(c=>c.Type=="integer")&&SignedDefaultLiteral(desired.Default) is not null?false:null;
            // Broad native effect explicitly excludes selected int4. Native
            // singleton CONST decoder determines actual eligibility.
            return true;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static ComparisonReport PromoteFillProductCandidates(ComparisonReport report)
    {
        if(!NativeFillProductWebQualified&&!BroadFillProductWebQualified)return report;
        return report with{Differences=report.Differences.Select(d=>FillProductCandidate(report,d) is {} broad&&FillProductQualified(broad)?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=FillProductGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    public static bool IsFillProductReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==FillProductGranularity);
    private static bool RequestsFillProduct(ComparisonReport report,SelectionRequest request)=>report.Differences.Any(d=>
        request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==FillProductGranularity||FillProductCandidate(report,d) is not null));
    public static bool RecognizedFillProductSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&report.Differences.Any(d=>
        plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==FillProductGranularity||FillProductCandidate(report,d) is not null));
    private static string FillProductScript(ImmutableArray<string> commands)=>"-- PostgreSQL typed existing DEFAULT NULL fill review; use only eligible Apply.\n"+string.Join("\n",commands.Select(sql=>"-- "+sql))+"\n";
    private static ImmutableArray<string> FillProductCommands(ObjectKey table,ObjectKey key)=>
        ["UPDATE ONLY "+Name(table)+" SET "+Q(key.Name)+" = DEFAULT WHERE "+Q(key.Name)+" IS NULL;",
         "ALTER TABLE ONLY "+Name(table)+" ALTER COLUMN "+Q(key.Name)+" SET NOT NULL;"];
    // Metadata and row observations share a single repeatable-read target
    // reader transaction. Owner authority is not inferred from read access;
    // it must be independently proved at Apply.
    private static async Task<FillNativeRead> ReadFillProductTarget(NpgsqlConnectionStringBuilder b,ObjectKey key,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireNativeFill(principal==b.Username,"pg_native_fill_product_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadFillNativeScope(db,tx,key,catalog,ct);
        RequireNativeFill(scope is not null&&scope.Endpoint==ClusterEndpoint(b)&&principal!=scope.Environment.Owner,"pg_native_fill_product_scope");
        var rows=await ReadFillNativeRows(db,tx,scope!,ct);RequireNativeFill(rows is not null,"pg_native_fill_product_rows");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,null,rows);
    }
    private static async Task<BroadFillRead> ReadBroadFillProductTarget(NpgsqlConnectionStringBuilder b,ObjectKey key,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireBroadFill(principal==b.Username,"pg_broad_fill_product_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=await ReadBroadFillScope(db,tx,key,catalog,ct);
        RequireBroadFill(scope is not null&&scope.Physical.Endpoint==ClusterEndpoint(b)&&principal!=scope.Physical.Environment.Owner,"pg_broad_fill_product_scope");
        var rows=await ReadBroadFillRows(db,tx,scope!,ct);RequireBroadFill(rows is not null,"pg_broad_fill_product_rows");
        await tx.CommitAsync(ct);return new(catalog,scope!,principal!,null,rows);
    }
    private static string FillProductMetadata(FillNativeRead source,FillNativeRead target,CatalogSnapshot expected,ImmutableArray<string> commands,NativeScalarRowWitness rows,long count,string literal)=>
        FillHash(new{Scope="pg_native_fill_product_metadata_v1",Source=FillReadDigest(source),Target=FillReadDigest(target with{Rows=null}),Expected=expected.Fingerprint,commands,rows,count,literal,
            Policy="operator_restorable_backup_confirmation_not_content_attestation"});
    private static string BroadFillProductMetadata(BroadFillRead source,BroadFillRead target,CatalogSnapshot expected,ImmutableArray<string> commands,NativeScalarRowWitness rows,long count,string literal)=>
        BroadFillHash(new{Scope="pg_broad_fill_product_metadata_v1",Source=BroadFillReadDigest(source),Target=BroadFillReadDigest(target with{Rows=null}),Expected=expected.Fingerprint,commands,rows,count,literal,
            Policy="operator_restorable_backup_confirmation_not_content_attestation"});
    private static async Task<ExportPlan?> TryFillProductPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsFillProduct(report,selection))return null;
        if(selection.ObjectIds.Length!=1||selection.AllowDestructive||selection.IncludeDependencies)
            throw new PlanBlockedException("pg_fill_product_selection","Select one independent existing DEFAULT NULL fill.");
        var d=report.Differences.SingleOrDefault(d=>d.Id==selection.ObjectIds[0]);
        if(d is null||FillProductCandidate(report,d) is not {} broad||!FillProductQualified(broad)||d.SelectionGranularity!=FillProductGranularity)
            throw new PlanBlockedException("pg_fill_product_gate","Exact typed existing DEFAULT NULL fill family is not admitted.");
        var included=Planning.CloseSelection(report,selection);var key=d.Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireNativeFill(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t),"pg_fill_product_endpoint");
        var expected=ExpectedDirectNull(report,key)??throw new PlanBlockedException("pg_fill_product_expected","Exact selected definition required.");
        var commands=FillProductCommands(table,key);FillNativeRead? a=null,b=null;BroadFillRead? c=null,e=null;
        string proof,literal;long count;NativeScalarRowWitness rows;
        if(broad)
        {
            c=await ReadBroadFillEndpoint(s,key,false,ct);e=await ReadBroadFillProductTarget(t,key,ct);
            var sc=c.Scope.Effect.Table.Columns.Single(x=>x.Scalar.Key==key);var dc=e.Scope.Effect.Table.Columns.Single(x=>x.Scalar.Key==key);
            RequireBroadFill(c.Catalog.Fingerprint==report.SourceFingerprint&&e.Catalog.Fingerprint==report.TargetFingerprint&&
                c.Principal!=c.Scope.Physical.Environment.Owner&&c.Scope.Effect.Table.NonColumnLogicalSha256==e.Scope.Effect.Table.NonColumnLogicalSha256&&
                c.Scope.Physical.Environment.Owner==e.Scope.Physical.Environment.Owner&&DistinctIdentityDatabases(c.Scope.Physical.Environment.Database,e.Scope.Physical.Environment.Database)&&
                !sc.Scalar.Nullable&&dc.Scalar.Nullable&&sc.CurrentDefault is not null&&dc.CurrentDefault is not null&&
                sc.CurrentDefault.Value==dc.CurrentDefault.Value,"pg_broad_fill_product_metadata");
            literal=dc.CurrentDefault!.Value.Sql;rows=BroadFillRows(e);
            count=e.Rows!.Values.LongCount(r=>r[dc.Scalar.Ordinal-1].Kind==NativeScalarValueKind.Null);
            RequireBroadFill(count>0,"pg_broad_fill_product_no_nulls");
            proof=BroadFillProductMetadata(c,e,expected,commands,rows,count,literal);
        }
        else
        {
            a=await ReadFillNativeEndpoint(s,key,false,ct);b=await ReadFillProductTarget(t,key,ct);
            var sc=a.Scope.Table.Columns.Single(x=>x.Scalar.Key==key);var dc=b.Scope.Table.Columns.Single(x=>x.Scalar.Key==key);
            RequireNativeFill(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
                a.Principal!=a.Scope.Environment.Owner&&a.Scope.Table.LogicalNonColumnShapeSha256==b.Scope.Table.LogicalNonColumnShapeSha256&&
                a.Scope.Environment.Owner==b.Scope.Environment.Owner&&DistinctIdentityDatabases(a.Scope.Environment.Database,b.Scope.Environment.Database)&&
                !sc.Scalar.Nullable&&dc.Scalar.Nullable&&sc.CurrentDefault is not null&&dc.CurrentDefault is not null&&
                sc.CurrentDefault.Literal==dc.CurrentDefault.Literal,"pg_native_fill_product_metadata");
            literal=dc.CurrentDefault!.Literal.ToString(CultureInfo.InvariantCulture);rows=FillRows(b);
            count=b.Rows!.Values.LongCount(r=>r[dc.Scalar.Ordinal-1].Kind==NativeScalarValueKind.Null);
            RequireNativeFill(count>0,"pg_native_fill_product_no_nulls");
            proof=FillProductMetadata(a,b,expected,commands,rows,count,literal);
        }
        var plan=Planning.CreatePlan(report,selection,included,FillProductScript(commands),
            [ "Only reviewed NULL cells receive the existing current DEFAULT; existing non-NULL values and historical missing values remain unchanged.",
              "Exact affected destination row count: "+count.ToString(CultureInfo.InvariantCulture)+". All destination tuples and current DEFAULT are bound to the revision and independently rechecked with actual owner authority and under the native lock.",
              "Confirm the exact data effect, a restorable backup and exclusive maintenance. No source rows are copied; backup contents are not attested by this product review.",
              "Scoped native NULL fill metadata/row witness SHA-256: "+proof]);
        // Do not retain raw tuples in the opaque product preview. The full
        // witness hash binds them; actual owner observations re-create it.
        FillProductPlans.Add(plan,new(plan,report,key,table,expected,commands,broad,proof,literal,count,rows,a,b is null?null:b with{Rows=null},c,e is null?null:e with{Rows=null}));return plan;
    }
    public static FillProductWebExecution? PrepareFillProductWebExecution(ExportPlan plan,ComparisonReport report)=>
        FillProductPlans.TryGetValue(plan,out var value)&&value.Qualified&&value.MatchesPlan(plan)&&value.MatchesReport(report)?value:null;
    public sealed class FillProductWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly ObjectKey key;private readonly CatalogSnapshot expected;
        private readonly ImmutableArray<string> commands;private readonly bool broad;private readonly string planHash,literal;
        private readonly NativeScalarRowWitness rows;
        private readonly FillNativeRead? source,target;private readonly BroadFillRead? broadSource,broadTarget;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal FillProductWebExecution(ExportPlan plan,ComparisonReport report,ObjectKey key,ObjectKey table,CatalogSnapshot expected,ImmutableArray<string> commands,
            bool broad,string proof,string literal,long count,NativeScalarRowWitness rows,FillNativeRead? source,FillNativeRead? target,BroadFillRead? broadSource,BroadFillRead? broadTarget)
        {this.plan=plan;this.report=report;this.key=key;Table=table;this.expected=expected;this.commands=commands;this.broad=broad;EvidenceSha256=proof;
            this.literal=literal;Affected=count;this.rows=rows;this.source=source;this.target=target;this.broadSource=broadSource;this.broadTarget=broadTarget;planHash=plan.PlanSha256;}
        internal bool Qualified=>FillProductQualified(broad);
        public string EvidenceSha256{get;}
        public string Sql=>string.Join("\n",commands);
        public ObjectKey Table{get;}
        public long Affected{get;}
        public string ExistingRowsEffect=>"PostgreSQL: substituir apenas NULL na coluna "+key.DisplayName+" pelo DEFAULT atual revisto "+literal+" em "+
            Affected.ToString(CultureInfo.InvariantCulture)+" linhas do destino; impor NOT NULL na mesma transação. Preservar valores não-NULL e valores históricos. Confirmar explicitamente esta alteração de dados.";
        public string Owner=>broad?broadTarget!.Scope.Physical.Environment.Owner:target!.Scope.Environment.Owner;
        public CatalogObject Expected=>expected.Objects.Single(o=>o.Key==key);
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsFillProductReview(approved)&&
            approved.Changes.Length==1&&approved.Changes[0].SelectionGranularity==FillProductGranularity&&approved.Changes[0].Key==key&&approved.Changes[0].Action==ChangeAction.Change&&
            approved.Requested.SequenceEqual([key.Id])&&approved.Included.SequenceEqual(approved.Requested)&&approved.AddedDependencies.IsEmpty&&
            !approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==FillProductScript(commands);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&FillHash(value.Differences)==FillHash(report.Differences);
        public bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&FillProductPlans.TryGetValue(fresh,out var other)&&other.Qualified&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
                !a.Matches(broad?broadSource!.Scope.Physical.Environment.Database:source!.Scope.Environment.Database)||
                !b.Matches(broad?broadTarget!.Scope.Physical.Environment.Database:target!.Scope.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,string? effect,bool dataConfirmed,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||!dataConfirmed||effect!=ExistingRowsEffect||
                Interlocked.Exchange(ref consumed,1)!=0)return("rejected","pg_fill_product_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                if(broad)
                {
                    var actual=await PrepareBroadFillProductReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                    if(actual.Effect.Before!=rows||actual.Effect.NullCount!=Affected||actual.Effect.ExistingDefault.Value.Sql!=literal||
                        BroadFillProductMetadata(actual.Source,actual.Target,actual.Expected,actual.Commands,actual.Effect.Before,actual.Effect.NullCount,literal)!=EvidenceSha256||
                        !SameBroadFillRead(broadSource!,actual.Source)||!SameBroadFillRead(broadTarget!,actual.Target))return("rejected","pg_broad_fill_product_stale_review");
                    var result=await ExecuteBroadFillProductAsync(actual,new(actual.Hash,reviewed,backup,maintenance,dataConfirmed),sourceReader,targetReader,writer,ct);return(result.State,result.Code);
                }
                else
                {
                    var actual=await PrepareNativeFillProductReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                    if(actual.Effect.Before!=rows||actual.Effect.NullCount!=Affected||actual.Effect.Literal.ToString(CultureInfo.InvariantCulture)!=literal||
                        FillProductMetadata(actual.Source,actual.Target,actual.Expected,actual.Commands,actual.Effect.Before,actual.Effect.NullCount,literal)!=EvidenceSha256||
                        !SameFillRead(source!,actual.Source)||!SameFillRead(target!,actual.Target))return("rejected","pg_native_fill_product_stale_review");
                    var result=await ExecuteNativeFillProductAsync(actual,new(actual.Hash,reviewed,backup,maintenance,dataConfirmed),sourceReader,targetReader,writer,ct);return(result.State,result.Code);
                }
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return("rejected","pg_fill_product_preflight");}
        }
    }
}
