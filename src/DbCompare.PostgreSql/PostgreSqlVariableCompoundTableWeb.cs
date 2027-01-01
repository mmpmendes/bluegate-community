using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Dedicated variable compound scope; reuse existing normal typed compound
    // execution contract without inheriting any of its qualified fixed gates.
    private const string VariableCompoundManualGranularity="Independent variable PostgreSQL compound identity table (typed review)";
    // Keep the actual raw structural comparison separate from its promoted
    // UI Difference. The scoped review hashes raw Difference metadata; using
    // the presentation as a native revalidation input would change the hash.
    internal sealed record VariableManualCapture(ComparisonReport RawReport,VariableTableClosedDraft Draft,VariableTableRead Source,VariableTableRead Target);
    private static readonly ConditionalWeakTable<ComparisonReport,VariableManualCapture> VariableManualReviews=new();
    private static readonly ConditionalWeakTable<ExportPlan,VariableCompoundWebVerification> VariableWebPlans=new();

    public static bool IsVariableCompoundManualReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.SelectionGranularity==VariableCompoundManualGranularity);
    private static async Task<VariableManualCapture?> CaptureVariableManualReview(ComparisonReport report,Endpoint source,Endpoint target,ObjectKey table,CancellationToken ct)
    {
        if(!VariableCompoundTableReaderQualified)return null;
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);
            if(ClusterEndpoint(s)!=report.SourceEndpoint||ClusterEndpoint(t)!=report.TargetEndpoint||ClusterEndpoint(s)==ClusterEndpoint(t))return null;
            var a=await ReadVariableTable(s,table,null,true,false,ct);
            var b=await ReadVariableTable(t,table,a.Scope,false,false,ct);
            var d=BindVariableTableClosedDraft(report,a,b);
            return d is not null&&a.Reader!=d.Identity.Owner&&b.Reader!=d.Identity.Owner?new(report,d,a,b):null;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){return null;}
    }
    private static async Task<ComparisonReport> PromoteVariableCompoundManualReview(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!VariableCompoundTableReaderQualified||ManualCompoundReviews.TryGetValue(report,out _)||IdentityReviews.TryGetValue(report,out _)||
            SingleTableSchemaReviews.TryGetValue(report,out _)||ExistingDefaultDraftReviews.TryGetValue(report,out _)||RemoveDefaultDraftReviews.TryGetValue(report,out _)||
            RemoveDefaultProtections.TryGetValue(report,out _))return report;
        try
        {
            var tables=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Table&&d.Action==ChangeAction.Add&&!d.ExportSupported).Select(d=>d.Key)
                .Where(k=>report.Source.Objects.Count(c=>c.Key.Kind==ObjectKind.Column&&c.Key.Schema==k.Schema&&c.Key.Parent==k.Name&&Parse<ColumnDef>(c.Definition).Identity is "a" or "d")==1&&
                    report.Source.Objects.Count(c=>c.Key.Kind==ObjectKind.Column&&c.Key.Schema==k.Schema&&c.Key.Parent==k.Name) is >=3 and <=5)
                .Take(2).ToArray();
            if(tables.Length!=1)return report;
            var capture=await CaptureVariableManualReview(report,source,target,tables[0],ct);if(capture is null)return report;
            var d=capture.Draft;var key=d.Source.Table;
            var expected=VariablePresentationDifference(report.Differences.Single(x=>x.Key==key),d);
            var promoted=report with{Differences=report.Differences.Select(x=>x.Key==key?expected:x).ToImmutableArray()};
            VariableManualReviews.Add(promoted,capture);return promoted;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){return report;}
    }
    private static Difference VariablePresentationDifference(Difference original,VariableTableClosedDraft draft)
    {
        var key=draft.Source.Table;
        var components=draft.Review.Components.Where(c=>c.State==OrdinarySchemaState.Absent&&c.Key!=key&&c.Key.Kind!=ObjectKind.Permission)
            .Select(c=>new NativeComponent(c.Key.Kind.ToString(),c.Key.DisplayName,"Add",false,1)).ToImmutableArray();
        return original with{ExportSupported=true,UnsupportedReason=null,
            SourceDefinition=string.Join("\n",draft.Commands.Statements.Select(q=>"-- "+q)),Dependencies=[],Risks=[Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unknown],
            SelectionGranularity=VariableCompoundManualGranularity,Components=components};
    }
    internal static bool MatchesVariablePresentation(ComparisonReport raw,ComparisonReport presentation,Difference expected)
    {
        if(raw.Engine!=Engine.PostgreSql||presentation.Engine!=raw.Engine||raw.SourceFingerprint!=presentation.SourceFingerprint||
            raw.TargetFingerprint!=presentation.TargetFingerprint||raw.SourceEndpoint!=presentation.SourceEndpoint||raw.TargetEndpoint!=presentation.TargetEndpoint||
            raw.Differences.IsDefault||presentation.Differences.IsDefault||raw.Differences.Length!=presentation.Differences.Length||
            raw.Differences.Count(d=>d.Id==expected.Id&&d.Key==expected.Key&&d.Action==ChangeAction.Add)==0||
            raw.Differences.Count(d=>d.Id==expected.Id)!=1||expected.Action!=ChangeAction.Add||expected.Key.Kind!=ObjectKind.Table)return false;
        // Only the exact provider-produced presentation row may differ from
        // the retained raw report. Compare structurally, not by mutable or
        // detached caller proof, including every other Difference.
        var expectedRows=raw.Differences.Select(d=>d.Id==expected.Id?expected:d).ToImmutableArray();
        return ModelJson.Hash(ModelJson.Serialize(expectedRows))==ModelJson.Hash(ModelJson.Serialize(presentation.Differences));
    }
    private static bool MatchesVariablePresentation(VariableManualCapture capture,ComparisonReport presentation)
    {
        var raw=capture.RawReport;
        var table=raw.Differences.SingleOrDefault(x=>x.Key==capture.Draft.Source.Table);
        return table is not null&&MatchesVariablePresentation(raw,presentation,VariablePresentationDifference(table,capture.Draft));
    }
    private static string VariableScript(VariableTableClosedDraft d)
        =>"-- PostgreSQL variable compound identity commented export; use typed Apply only if the review is eligible.\n"+string.Join("\n",d.Commands.Statements.Select(q=>"-- "+q))+"\n";
    private static ExportPlan? PlanVariableCompoundManualReview(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included)
    {
        if(!report.Differences.Any(d=>included.Contains(d.Id)&&d.SelectionGranularity==VariableCompoundManualGranularity))return null;
        if(!VariableCompoundTableReaderQualified||!VariableManualReviews.TryGetValue(report,out var capture)||request.AllowDestructive||request.IncludeDependencies||
            included.Length!=1||request.ObjectIds.Length!=1||included[0]!=capture.Draft.Source.Table.Id||request.ObjectIds[0]!=included[0])
            throw new PlanBlockedException("pg_variable_compound_review","Review one exact independent new table without generic dependency closure.");
        var d=capture.Draft;
        var plan=Planning.CreatePlan(report,request,included,VariableScript(d),
            ["Exact complete variable ordinal table, owned identity sequence, literal DEFAULT, named CHECK, PK, UNIQUE and standalone index; all typed commands atomic in one transaction.",
             "The source rows and live sequence allocator are not copied. New target table is empty and allocator initially uncalled.",
             "Confirm a restorable target backup and exclusive maintenance. The normal product review does not attest the backup's contents.",
             "Scoped native catalog review SHA-256: "+d.Digest]);
        if(MatchesVariablePlan(plan,d))VariableWebPlans.TryAdd(plan,new(plan,capture));
        return plan;
    }
    private static bool MatchesVariablePlan(ExportPlan plan,VariableTableClosedDraft d)
        =>VariableCompoundTableReaderQualified&&plan.Engine==Engine.PostgreSql&&plan.SourceFingerprint==d.Review.SourceFingerprint&&plan.TargetFingerprint==d.Review.TargetFingerprint&&
            plan.SourceEndpoint==d.Review.Source&&plan.TargetEndpoint==d.Review.Target&&!plan.DestructiveAllowed&&!plan.DependenciesAllowed&&
            plan.Requested.SequenceEqual([d.Source.Table.Id])&&plan.Included.SequenceEqual(plan.Requested)&&plan.AddedDependencies.IsEmpty&&
            plan.Changes.Length==1&&plan.Changes[0].Id==d.Source.Table.Id&&plan.Changes[0].Key==d.Source.Table&&plan.Changes[0].Action==ChangeAction.Add&&
            plan.Changes[0].SelectionGranularity==VariableCompoundManualGranularity&&plan.Changes[0].Dependencies.IsEmpty&&
            plan.Warnings.Contains("Scoped native catalog review SHA-256: "+d.Digest,StringComparer.Ordinal)&&plan.Script==VariableScript(d);
    private static async Task RevalidateVariableCompoundManualReview(ComparisonReport report,ExportPlan plan,Endpoint source,Endpoint target,CancellationToken ct)
    {
        if(!IsVariableCompoundManualReview(plan))return;
        if(!VariableManualReviews.TryGetValue(report,out var old)||!MatchesVariablePlan(plan,old.Draft)||!MatchesVariablePresentation(old,report)||
            (await CaptureVariableManualReview(old.RawReport,source,target,old.Draft.Source.Table,ct)) is not {} fresh||fresh.Draft.Digest!=old.Draft.Digest)
            throw new PlanBlockedException("pg_variable_compound_stale","Recompare the exact native variable table review.");
    }
    private static VariableCompoundWebVerification? GetVariableWebVerification(ExportPlan plan)
        =>VariableWebPlans.TryGetValue(plan,out var proof)&&proof.Matches(plan)?proof:null;
    private static CompoundWriterExecution? PrepareVariableCompoundWriterApply(ExportPlan plan,ComparisonReport report)
        =>GetVariableWebVerification(plan)?.PrepareExecution(report);
    private static async Task<string?> CaptureVariableWebBinding(ExportPlan plan,ComparisonReport report,Endpoint source,Endpoint target,
        DateProtectionIdentity sourcePhysical,DateProtectionIdentity targetPhysical,CancellationToken ct)
        =>GetVariableWebVerification(plan) is {} proof&&proof.MatchesReport(report)?await proof.Capture(source,target,sourcePhysical,targetPhysical,ct):null;

    internal sealed class VariableCompoundWebVerification
    {
        private readonly ExportPlan plan;private readonly VariableManualCapture capture;private readonly string planHash;
        private VariableTableClosedDraft Draft=>capture.Draft;
        private sealed record Evidence(DateProtectionIdentity Source,DateProtectionIdentity Target,string SourceRaw,string TargetRaw,string SourceReader,string TargetReader,string Digest);
        private Evidence? evidence;private bool started,verified;private NpgsqlTransaction? pending;private (int Pid,string Xid)? transaction;private VariableNativeScope? created;
        internal VariableCompoundWebVerification(ExportPlan plan,VariableManualCapture capture){this.plan=plan;this.capture=capture;planHash=plan.PlanSha256;}
        internal bool Qualified=>VariableCompoundTableReaderQualified&&VariableCompoundTableWriterQualified;
        internal string Digest=>ModelJson.Hash(ModelJson.Serialize(new{Plan=planHash,Review=Draft.Digest}));
        internal string TypedSql=>string.Join("\n",Draft.Commands.Statements);
        internal string Owner=>Draft.Identity.Owner;
        internal ObjectKey Table=>Draft.Source.Table;
        internal string? WebEvidenceSha256=>evidence?.Digest;
        internal bool Matches(ExportPlan p)=>ReferenceEquals(p,plan)&&p.PlanSha256==planHash&&MatchesVariablePlan(p,Draft);
        internal bool MatchesFreshPlan(ExportPlan fresh)=>Qualified&&GetVariableWebVerification(fresh) is {} v&&v.Qualified&&v.Digest==Digest;
        internal bool MatchesReport(ComparisonReport r)=>r.Engine==Engine.PostgreSql&&r.SourceFingerprint==Draft.Review.SourceFingerprint&&r.TargetFingerprint==Draft.Review.TargetFingerprint&&
            r.SourceEndpoint==Draft.Review.Source&&r.TargetEndpoint==Draft.Review.Target&&MatchesVariablePresentation(capture,r);
        internal bool MatchesWebBinding(DateProtectionIdentity s,DateProtectionIdentity t,string? digest)=>Qualified&&!started&&evidence is {} e&&digest==e.Digest&&s==e.Source&&t==e.Target&&s!=t;
        private static void Require(bool value)=>RequireVariable(value,"pg_variable_compound_writer_protection");

        internal CompoundWriterExecution? PrepareExecution(ComparisonReport report)
        {
            if(!Qualified||!Matches(plan)||!MatchesReport(report)||!ReferenceEquals(GetVariableWebVerification(plan),this))return null;
            var before=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var after=Draft.ExpectedTarget.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(before.Keys.Any(id=>!after.ContainsKey(id)))return null;
            bool Equal(CatalogObject a,CatalogObject b)=>a.Definition==b.Definition&&a.Supported==b.Supported&&a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
            var changed=after.Values.Where(o=>!before.TryGetValue(o.Id,out var old)||!Equal(old,o)).OrderBy(o=>o.Id,StringComparer.Ordinal).ToImmutableArray();
            var added=Draft.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
            var removed=report.Target.CoverageLimits.Except(Draft.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
            var schema=new ObjectKey(ObjectKind.Schema,Table.Schema,Table.Schema);
            var allowed=Draft.Review.Components.Where(c=>c.State==OrdinarySchemaState.Absent).Select(c=>c.Key.Id).Concat([TypeNamespaceKey.Id,RelationNamespaceKey.Id,IndexProofKey.Id]).ToHashSet(StringComparer.Ordinal);
            if(!changed.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals(allowed)||removed.Length>1||removed.Any(x=>x!=EmptySchemaEvidence(schema.Id))||added.IsEmpty)return null;
            return new(this,changed,added,removed);
        }
        private async Task<bool> OriginalReaders(Endpoint source,Endpoint target,CancellationToken ct)
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);
            if(ClusterEndpoint(s)!=plan.SourceEndpoint||ClusterEndpoint(t)!=plan.TargetEndpoint)return false;
            var a=await ReadVariableTable(s,Table,null,true,false,ct);var b=await ReadVariableTable(t,Table,Draft.Source,false,false,ct);
            return SameVariableRead(capture.Source,a)&&SameVariableRead(capture.Target,b);
        }
        internal async Task<string?> Capture(Endpoint source,Endpoint target,DateProtectionIdentity s,DateProtectionIdentity t,CancellationToken ct)
        {
            if(!Qualified||!Matches(plan)||s==t||!s.Matches(Draft.Source.Environment.Database)||!t.Matches(Draft.Target.Identity.Environment.Database))return null;
            try
            {
                if(!await OriginalReaders(source,target,ct))return null;
                var value=ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_variable_compound_web_v1",Plan=planHash,Review=Draft.Digest,Source=s,Target=t,
                    capture.Source.RawDigest,TargetRaw=capture.Target.RawDigest,SourceReader=capture.Source.Reader,TargetReader=capture.Target.Reader,Owner}));
                var e=new Evidence(s,t,capture.Source.RawDigest,capture.Target.RawDigest,capture.Source.Reader,capture.Target.Reader,value);
                if(evidence is not null&&evidence!=e)return null;evidence=e;return e.Digest;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is PlanBlockedException or NpgsqlException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
        }
        internal async Task VerifyWebWriter(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken ct)
        {
            Require(Qualified&&Matches(plan)&&evidence is not null&&ReferenceEquals(writer,tx.Connection)&&tx.IsolationLevel==IsolationLevel.Serializable&&
                new EndpointIdentity(writer.Host+":"+writer.Port,writer.Database)==plan.TargetEndpoint&&
                (after?ReferenceEquals(pending,tx)&&started&&!verified:!started));
            started=true;pending=null;
            Require(await OriginalReaders(source,target,ct)&&await ParameterizedCompoundWriterPrincipal(writer,tx,Draft.Target.Identity.Environment,Table.Schema,ct)==Owner);
            if(!after)
            {
                var absent=await ObserveVariableTableAbsence(writer,tx,Draft.Source,ct);
                Require(absent is not null&&absent.Identity==Draft.Target.Identity&&absent.ReservedNames.SequenceEqual(Draft.Target.ReservedNames)&&
                    (await CatalogInTransaction(writer,tx,ct)).Fingerprint==Draft.Review.TargetFingerprint&&await VariableTableRawDigest(writer,tx,null,ct)==capture.Target.RawDigest);
                // The original selected typed report is already bound to the
                // weak plan; revalidate its SQL from the exact retained
                // structural/native draft, not a caller-supplied script.
                var typed=OrdinaryTableCommands.Prepare(Draft.Source.Spec,Draft.Review,Draft.Binding,Draft.Identity);
                Require(typed is not null&&typed.Digest==Draft.Commands.Digest&&typed.Statements.SequenceEqual(Draft.Commands.Statements));
                transaction=await MissingKeyTransaction(writer,tx,ct);pending=tx;return;
            }
            var actual=await ObserveVariableCompoundTable(writer,tx,Table,ct);
            Require(actual is not null&&actual.Environment==Draft.Target.Identity.Environment&&VariableSemanticHash(actual)==VariableSemanticHash(Draft.Source)&&
                (await CatalogInTransaction(writer,tx,ct)).Fingerprint==Draft.ExpectedTarget.Fingerprint&&await VariableTableRawDigest(writer,tx,actual,ct)==capture.Target.RawDigest&&
                await VariableInitialAllocator(writer,tx,actual,ct)&&await MissingKeyTransaction(writer,tx,ct)==transaction&&await OriginalReaders(source,target,ct));
            created=actual;verified=true;
        }
        internal async Task VerifyWebCommitted(Endpoint source,Endpoint target,Endpoint? writer,CancellationToken ct)
        {
            Require(Qualified&&Matches(plan)&&verified&&evidence is not null&&created is not null&&writer is not null);
            verified=false;
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer!);
            Require(ClusterEndpoint(s)==plan.SourceEndpoint&&ClusterEndpoint(t)==plan.TargetEndpoint&&ClusterEndpoint(w)==plan.TargetEndpoint&&w.Username==Owner);
            var a=await ReadVariableTable(s,Table,null,true,false,ct);var b=await ReadVariableTable(t,Table,null,true,true,ct);
            Require(SameVariableRead(capture.Source,a)&&b.Reader==capture.Target.Reader&&b.Catalog.Fingerprint==Draft.ExpectedTarget.Fingerprint&&b.RawDigest==capture.Target.RawDigest&&
                SameVariableScope(created,b.Scope)&&b.Binding is not null&&b.IdentityWitness is not null&&b.Scope is not null&&
                OrdinaryTableCommands.Projection(b.Scope.Spec,b.Binding,b.IdentityWitness)==Draft.Commands.ProjectionSha256);
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
            var actual=await ObserveVariableCompoundTable(db,tx,Table,ct);
            Require(await RelatedSchemaPrincipal(db,tx,false,ct)==Owner&&SameVariableScope(created,actual)&&await VariableInitialAllocator(db,tx,actual!,ct));
            await tx.CommitAsync(ct);
        }
    }
}
