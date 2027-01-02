using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlBroadDirectNullability;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private const string DirectNullProductGranularity="Independent PostgreSQL direct nullability (typed review)";
    private static readonly ConditionalWeakTable<ExportPlan,DirectNullProductWebExecution> DirectNullProductPlans=new();
    public static bool DirectNullProductWebQualified=>true;
    public static bool BroadDirectNullProductWebQualified=>true;
    // Independently qualify exact binary-send and actual tuple revisions for
    // these remaining selected declaration shapes before enabling this gate.
    public static bool DirectNullExtensionWebQualified=>false;
    internal static bool DirectNullExtensionFamily(string type)=>type is "smallint" or "character varying" or
        "time without time zone" or "timestamp without time zone" or "timestamp with time zone"||
        type.StartsWith("character(",StringComparison.Ordinal)&&type.EndsWith(')')&&
        int.TryParse(type.AsSpan(10,type.Length-11),out int length)&&length is >=1 and <=10485760;
    internal static bool BroadDirectNullAdmittedFamily(string type)=>type is "uuid" or "bytea" or "date" or "numeric"||
        ScalarWidenNumericDeclaration(type) is not null||ScalarWidenTemporalDeclaration(type) is not null||ScalarWidenVarcharLength(type,out _)||
        DirectNullExtensionWebQualified&&DirectNullExtensionFamily(type);
    // The first typed basic observer proves only these native declaration
    // shapes. Other recognized families must use the broad native observer,
    // never be promoted by the basic route's gate.
    private static bool DirectNullObservedBasicType(string type)=>type is "smallint" or "integer" or "bigint" or "boolean" or "text";
    internal static bool BasicDirectNullAdmittedFamily(string type)=>type is "integer" or "bigint" or "boolean" or "text";
    private static bool NullProductQualified(bool broad,ComparisonReport report,ObjectKey selected)
    {
        var obj=report.Source.Objects.SingleOrDefault(o=>o.Key==selected);
        if(obj is null)return false;
        var type=Parse<ColumnDef>(obj.Definition).Type;
        return broad?BroadDirectNullProductWebQualified&&BroadDirectNullAdmittedFamily(type):DirectNullProductWebQualified&&BasicDirectNullAdmittedFamily(type);
    }
    private static bool NullProductBasicType(string type)=>
        type is "smallint" or "integer" or "bigint" or "boolean" or "uuid" or "text" or "character varying"||
        ScalarWidenVarcharLength(type,out _)||type.StartsWith("character(",StringComparison.Ordinal)&&type.EndsWith(')')&&
        int.TryParse(type.AsSpan(10,type.Length-11),out int length)&&length is >=1 and <=10485760;
    private static bool NullProductBroadType(string type)=>NullProductBasicType(type)||type is "bytea" or "date" or "numeric" or
        "time without time zone" or "timestamp without time zone" or "timestamp with time zone"||
        ScalarWidenNumericDeclaration(type) is not null||ScalarWidenTemporalDeclaration(type) is not null;
    // Recognition is deliberately a logical prefilter, not native evidence.
    // Preserve existing single int4 path, dedicated fill/reconstruction, and
    // never use a typed direct candidate's generic exporter as an escape hatch.
    internal static bool? DirectNullProductCandidate(ComparisonReport report,Difference d)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||d.SelectionGranularity is not (null or DirectNullProductGranularity)||
                !ChangesNullability(d)||d.Key.Parent is null||ExpectedDirectNull(report,d.Key) is null||TryVerifiedNullability(report,d.Key) is not null)return null;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent);
            var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(a.Length is <1 or >128||a.Length!=b.Length||!a.Zip(b).All(p=>p.First.Id==p.Second.Id&&
                (p.First.Id==d.Id||p.First.Definition==p.Second.Definition)&&p.First.Supported&&p.Second.Supported&&
                p.First.Dependencies.SequenceEqual([table.Id])&&p.Second.Dependencies.SequenceEqual([table.Id])))return null;
            var cols=a.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            if(!cols.Select(c=>c.Position).SequenceEqual(Enumerable.Range(1,cols.Length))||cols.Any(c=>c.TypeSchema!="pg_catalog"||
                !NullProductBroadType(c.Type)||c.Identity!=""||c.Generated!=""||c.Default is not null||c.OwnedSequence||
                c.Collation is not null||c.CollationSchema is not null||c.Compression!=""||c.Storage!=c.TypeStorage||c.Options is not null||
                c.StatisticsTarget!=-1||!c.IsLocal||c.InheritanceCount!=0))return null;
            // All-int4 without explicit column ACL remains in the legacy
            // read-only export/verified Apply contract, including its old
            // missing-evidence explanation. Explicit native ACL scope is new.
            if(cols.All(c=>c.Type=="integer")&&!report.Source.Objects.Any(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name&&o.Key.Kind==ObjectKind.Permission)&&
                !report.Target.Objects.Any(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name&&o.Key.Kind==ObjectKind.Permission))return null;
            var broad=DirectNullExtensionFamily(Parse<ColumnDef>(d.SourceDefinition!).Type)||cols.Any(c=>!DirectNullObservedBasicType(c.Type));
            return !broad&&cols.Length>32?null:broad;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static ComparisonReport PromoteDirectNullProductCandidates(ComparisonReport report)
    {
        if(!DirectNullProductWebQualified&&!BroadDirectNullProductWebQualified&&!AdditionalDirectNullProductWebQualified)return report;
        return report with{Differences=report.Differences.Select(d=>AdditionalNullProductRecognized(report,d,false)&&!AdditionalNullProductQualified(report,d.Key,false)?
            d with{ExportSupported=false,UnsupportedReason="Additional native nullability operation is not admitted.",SelectionGranularity=null,Risks=d.Risks.Append(Risk.Unsupported).Distinct().ToImmutableArray()}:( DirectNullProductCandidate(report,d) is {} broad&&NullProductQualified(broad,report,d.Key)||AdditionalNullProductQualified(report,d.Key,false))?
            d with{ExportSupported=true,UnsupportedReason=null,SelectionGranularity=DirectNullProductGranularity,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).Append(Risk.Unknown).Distinct().ToImmutableArray()}:d).ToImmutableArray()};
    }
    public static bool IsDirectNullProductReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==DirectNullProductGranularity);
    private static bool RequestsDirectNullProduct(ComparisonReport report,SelectionRequest request)=>
        report.Differences.Any(d=>request.ObjectIds.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==DirectNullProductGranularity||DirectNullProductCandidate(report,d) is not null||AdditionalNullProductRecognized(report,d,false)));
    public static bool RecognizedDirectNullProductSelection(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&
        report.Differences.Any(d=>plan.Included.Contains(d.Id,StringComparer.Ordinal)&&(d.SelectionGranularity==DirectNullProductGranularity||DirectNullProductCandidate(report,d) is not null||AdditionalNullProductRecognized(report,d,false)));
    private static string DirectNullProductScript(string sql)=>"-- PostgreSQL typed direct nullability review; use only eligible Apply.\n-- "+sql+"\n";
    private static string ProductDirectSql(ObjectKey table,ObjectKey column,bool tightens)=>"ALTER TABLE ONLY "+Name(table)+" ALTER COLUMN "+Q(column.Name)+(tightens?" SET NOT NULL;":" DROP NOT NULL;");
    private static string DirectNullMetadata(DirectNullRead source,DirectNullRead target,CatalogSnapshot expected,string sql)=>NullHash(new{
        Scope="pg_direct_null_product_metadata_v1",Source=NullReadDigest(source),Target=NullReadDigest(target),Expected=expected.Fingerprint,Sql=sql,
        Policy="operator_restorable_backup_confirmation_not_content_attestation"});
    private static string BroadDirectNullMetadata(BroadDirectNullRead source,BroadDirectNullRead target,CatalogSnapshot expected,string sql)=>BroadNullHash(new{
        Scope="pg_broad_direct_null_product_metadata_v1",Source=BroadDirectReadDigest(source),Target=BroadDirectReadDigest(target),Expected=expected.Fingerprint,Sql=sql,
        Policy="operator_restorable_backup_confirmation_not_content_attestation"});
    private static string AdditionalDirectNullMetadata(AdditionalDirectNullRead source,AdditionalDirectNullRead target,CatalogSnapshot expected,string sql)=>AdditionalDirectHash(new{
        Scope="pg_additional_direct_null_product_metadata_v1",Source=AdditionalDirectReadDigest(source),Target=AdditionalDirectReadDigest(target),Expected=expected.Fingerprint,Sql=sql,
        Policy="operator_restorable_backup_confirmation_not_content_attestation"});
    private static async Task<ExportPlan?> TryDirectNullProductPlan(ComparisonReport report,SelectionRequest selection,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!RequestsDirectNullProduct(report,selection))return null;
        if(selection.ObjectIds.Length!=1||selection.AllowDestructive||selection.IncludeDependencies)
            throw new PlanBlockedException("pg_direct_null_product_selection","Select one direct nullability change.");
        var d=report.Differences.SingleOrDefault(d=>d.Id==selection.ObjectIds[0]);
        bool additional=d is not null&&AdditionalNullProductQualified(report,d.Key,false);
        bool? route=d is null?null:DirectNullProductCandidate(report,d);bool broad=route==true;
        if(d is null||(!additional&&(route is null||!NullProductQualified(broad,report,d.Key)))||d.SelectionGranularity!=DirectNullProductGranularity)
            throw new PlanBlockedException("pg_direct_null_product_gate","Exact native direct nullability family is not admitted.");
        var included=Planning.CloseSelection(report,selection);var key=d.Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
        var s=ClusterConnection(source);var t=ClusterConnection(target);
        RequireNativeNull(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(s)!=ClusterEndpoint(t),"pg_direct_null_product_endpoint");
        var expected=ExpectedDirectNull(report,key)??throw new PlanBlockedException("pg_direct_null_product_expected","Exact selected definition required.");
        var tighten=Parse<ColumnDef>(d.SourceDefinition!).NotNull;
        var sql=ProductDirectSql(table,key,tighten);
        DirectNullRead? a=null,b=null;BroadDirectNullRead? c=null,e=null;AdditionalDirectNullRead? x=null,y=null;string proof;
        if(additional)
        {
            x=await ReadAdditionalDirectEndpoint(s,key,false,ct);y=await ReadAdditionalDirectEndpoint(t,key,false,ct);
            RequireAdditionalDirect(x.Catalog.Fingerprint==report.SourceFingerprint&&y.Catalog.Fingerprint==report.TargetFingerprint&&
                x.Principal!=x.Scope.Native.Environment.Owner&&y.Principal!=y.Scope.Native.Environment.Owner&&E.SameLogical(x.Scope,y.Scope)&&
                DistinctIdentityDatabases(x.Scope.Native.Environment.Database,y.Scope.Native.Environment.Database)&&
                x.Scope.Native.Columns.Single(v=>v.Key==key).Nullable!=y.Scope.Native.Columns.Single(v=>v.Key==key).Nullable&&
                AdditionalDirectNullAdmittedFamily(x.Scope.Native.Columns.Single(v=>v.Key==key).Canonical)&&AdditionalDirectNullAdmittedFamily(y.Scope.Native.Columns.Single(v=>v.Key==key).Canonical),"pg_additional_direct_product_metadata");
            proof=AdditionalDirectNullMetadata(x,y,expected,sql);
        }
        else if(broad)
        {
            c=await ReadBroadDirectEndpoint(s,key,false,ct);e=await ReadBroadDirectEndpoint(t,key,false,ct);
            RequireBroadDirect(c.Catalog.Fingerprint==report.SourceFingerprint&&e.Catalog.Fingerprint==report.TargetFingerprint&&
                c.Principal!=c.Scope.Native.Environment.Owner&&e.Principal!=e.Scope.Native.Environment.Owner&&
                c.Scope.LogicalShape==e.Scope.LogicalShape&&c.Scope.Native.Environment.Owner==e.Scope.Native.Environment.Owner&&
                DistinctIdentityDatabases(c.Scope.Native.Environment.Database,e.Scope.Native.Environment.Database)&&
                c.Scope.Native.Columns.Single(x=>x.Key==key).Nullable!=e.Scope.Native.Columns.Single(x=>x.Key==key).Nullable,"pg_broad_direct_product_metadata");
            proof=BroadDirectNullMetadata(c,e,expected,sql);
        }
        else
        {
            a=await ReadDirectNullEndpoint(s,key,false,ct);b=await ReadDirectNullEndpoint(t,key,false,ct);
            RequireNativeNull(a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
                a.Principal!=a.Scope.Environment.Owner&&b.Principal!=b.Scope.Environment.Owner&&a.Scope.LogicalShape==b.Scope.LogicalShape&&
                a.Scope.Environment.Owner==b.Scope.Environment.Owner&&DistinctIdentityDatabases(a.Scope.Environment.Database,b.Scope.Environment.Database)&&
                a.Scope.Columns.Single(x=>x.Scalar.Key==key).Scalar.Nullable!=b.Scope.Columns.Single(x=>x.Scalar.Key==key).Scalar.Nullable&&
                a.Scope.Columns.Single(x=>x.Scalar.Key==key).TupleRevision is {Valid:true}&&b.Scope.Columns.Single(x=>x.Scalar.Key==key).TupleRevision is {Valid:true}&&
                BasicDirectNullAdmittedFamily(a.Scope.Columns.Single(x=>x.Scalar.Key==key).Native.FormatType)&&
                BasicDirectNullAdmittedFamily(b.Scope.Columns.Single(x=>x.Scalar.Key==key).Native.FormatType),"pg_direct_null_product_metadata");
            proof=DirectNullMetadata(a,b,expected,sql);
        }
        var plan=Planning.CreatePlan(report,selection,included,DirectNullProductScript(sql),
            [tighten?"Direct SET NOT NULL is allowed only when all existing destination values are non-NULL. The actual owner's complete locked row witness must prove this; no fill or replacement is authorized.":"Direct DROP NOT NULL preserves every existing destination row.",
             "The actual owner must prove native metadata, physical identity, permissions, and unchanged values before and after. No source rows are copied.",
             "Confirm a restorable backup and exclusive maintenance; this normal product review does not attest live backup contents.",
             "Scoped native direct nullability metadata SHA-256: "+proof]);
        DirectNullProductPlans.Add(plan,new(plan,report,key,table,expected,sql,broad,proof,tighten,a,b,c,e,x,y));return plan;
    }
    public static DirectNullProductWebExecution? PrepareDirectNullProductWebExecution(ExportPlan plan,ComparisonReport report)=>
        DirectNullProductPlans.TryGetValue(plan,out var value)&&value.Qualified&&value.MatchesPlan(plan)&&value.MatchesReport(report)?value:null;
    public sealed class DirectNullProductWebExecution
    {
        private readonly ExportPlan plan;private readonly ComparisonReport report;private readonly ObjectKey key;
        private readonly CatalogSnapshot expected;private readonly bool broad;private readonly string planHash;
        private readonly DirectNullRead? source,target;private readonly BroadDirectNullRead? broadSource,broadTarget;
        private readonly AdditionalDirectNullRead? additionalSource,additionalTarget;
        private bool Additional=>additionalSource is not null&&additionalTarget is not null;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;private int consumed;
        internal DirectNullProductWebExecution(ExportPlan plan,ComparisonReport report,ObjectKey key,ObjectKey table,CatalogSnapshot expected,string sql,bool broad,string proof,bool tightens,DirectNullRead? source,DirectNullRead? target,BroadDirectNullRead? broadSource,BroadDirectNullRead? broadTarget,AdditionalDirectNullRead? additionalSource,AdditionalDirectNullRead? additionalTarget)
        {this.plan=plan;this.report=report;this.key=key;Table=table;this.expected=expected;Sql=sql;this.broad=broad;EvidenceSha256=proof;Tightens=tightens;this.source=source;this.target=target;this.broadSource=broadSource;this.broadTarget=broadTarget;this.additionalSource=additionalSource;this.additionalTarget=additionalTarget;planHash=plan.PlanSha256;}
        internal bool Qualified=>Additional?AdditionalNullProductQualified(report,key,false):NullProductQualified(broad,report,key);
        public string EvidenceSha256{get;}
        public string Sql{get;}
        public ObjectKey Table{get;}
        public bool Tightens{get;}
        public string Owner=>Additional?additionalTarget!.Scope.Native.Environment.Owner:broad?broadTarget!.Scope.Native.Environment.Owner:target!.Scope.Environment.Owner;
        public CatalogObject Expected=>expected.Objects.Single(o=>o.Key==key);
        public bool MatchesPlan(ExportPlan approved)=>ReferenceEquals(approved,plan)&&approved.PlanSha256==planHash&&IsDirectNullProductReview(approved)&&
            approved.Changes.Length==1&&approved.Changes[0].SelectionGranularity==DirectNullProductGranularity&&approved.Changes[0].Key==key&&approved.Changes[0].Action==ChangeAction.Change&&
            approved.Requested.SequenceEqual([key.Id])&&approved.Included.SequenceEqual(approved.Requested)&&approved.AddedDependencies.IsEmpty&&
            !approved.DependenciesAllowed&&!approved.DestructiveAllowed&&approved.Script==DirectNullProductScript(Sql);
        internal bool MatchesReport(ComparisonReport value)=>value.Engine==report.Engine&&value.SourceEndpoint==report.SourceEndpoint&&value.TargetEndpoint==report.TargetEndpoint&&
            value.SourceFingerprint==report.SourceFingerprint&&value.TargetFingerprint==report.TargetFingerprint&&NullHash(value.Differences)==NullHash(report.Differences);
        public bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&DirectNullProductPlans.TryGetValue(fresh,out var other)&&other.Qualified&&
            other.MatchesPlan(fresh)&&other.EvidenceSha256==EvidenceSha256&&fresh.PlanSha256==planHash;
        public bool Bind(ExportPlan approved,DateProtectionIdentity a,DateProtectionIdentity b,string? digest)
        {
            if(!Qualified||Volatile.Read(ref consumed)!=0||!MatchesPlan(approved)||digest!=EvidenceSha256||a==b||
                !a.Matches(Additional?additionalSource!.Scope.Native.Environment.Database:broad?broadSource!.Scope.Native.Environment.Database:source!.Scope.Environment.Database)||
                !b.Matches(Additional?additionalTarget!.Scope.Native.Environment.Database:broad?broadTarget!.Scope.Native.Environment.Database:target!.Scope.Environment.Database))return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==a&&targetPhysical==b;
            sourcePhysical=a;targetPhysical=b;return true;
        }
        public async Task<(string State,string Code)> ExecuteApproved(ExportPlan approved,ExportPlan fresh,Endpoint sourceReader,Endpoint targetReader,Endpoint writer,
            DateProtectionIdentity a,DateProtectionIdentity b,string digest,bool reviewed,bool backup,bool maintenance,CancellationToken ct)
        {
            if(!Bind(approved,a,b,digest)||!MatchesFreshPlan(fresh)||!reviewed||!backup||!maintenance||
                Interlocked.Exchange(ref consumed,1)!=0)return("rejected","pg_direct_null_product_approval");
            try
            {
                var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
                if(Additional)
                {
                    var actual=await PrepareAdditionalDirectProductReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                    if(AdditionalDirectNullMetadata(actual.Source,actual.Target,actual.Expected,actual.Sql)!=EvidenceSha256||
                        !SameAdditionalDirectRead(additionalSource!,actual.Source)||!SameAdditionalDirectRead(additionalTarget!,actual.Target))return("rejected","pg_additional_direct_stale_review");
                    var result=await ExecuteAdditionalDirectProductAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,ct);return(result.State,result.Code);
                }
                else if(broad)
                {
                    var actual=await PrepareBroadDirectProductReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                    if(BroadDirectNullMetadata(actual.Source,actual.Target,actual.Expected,actual.Sql)!=EvidenceSha256||
                        !SameBroadDirectRead(broadSource!,actual.Source)||!SameBroadDirectRead(broadTarget!,actual.Target))return("rejected","pg_broad_direct_stale_review");
                    var result=await ExecuteBroadDirectProductAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,ct);return(result.State,result.Code);
                }
                else
                {
                    var actual=await PrepareDirectNullProductReviewAsync(sourceReader,targetReader,writer,report,request,ct);
                    if(DirectNullMetadata(actual.Source,actual.Target,actual.Expected,actual.Sql)!=EvidenceSha256||
                        !SameNullRead(source!,actual.Source)||!SameNullRead(target!,actual.Target))return("rejected","pg_direct_null_stale_review");
                    var result=await ExecuteDirectNullProductAsync(actual,new(actual.Hash,reviewed,backup,maintenance),sourceReader,targetReader,writer,ct);return(result.State,result.Code);
                }
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or Npgsql.NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {return("rejected","pg_direct_null_product_preflight");}
        }
    }
}
