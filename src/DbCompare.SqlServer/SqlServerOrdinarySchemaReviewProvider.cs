using System.Collections.Immutable;
using DbCompare.Core;
using K=DbCompare.SqlServer.SqlServerSchemaCompositionGraph.Kind;

namespace DbCompare.SqlServer;
public sealed partial class SqlServerAdapter : IOrdinarySchemaExecutionProvider
{
    // New variable graph preview admission remains distinct from the
    // historical exact seven-batch writer and generic Export/Apply.
    public bool OrdinarySchemaPreviewQualified=>false;
    public async Task<OrdinarySchemaProviderPreview> PrepareOrdinarySchemaPreviewAsync(Endpoint source,Endpoint target,
        ComparisonReport report,string catalogId,CancellationToken cancellationToken)
    {
        if(!OrdinarySchemaPreviewQualified)throw new PlanBlockedException("ordinary_schema_reader_pending","Native ordinary schema review qualification is pending.");
        return (await ObserveOrdinarySchemaPreviewAsync(source,target,report,catalogId,cancellationToken)).Preview;
    }
    internal sealed record OrdinarySchemaPreviewDraft(OrdinarySchemaCompositionDraftHandle Handle,OrdinarySchemaProviderPreview Preview);
    internal sealed record OrdinarySchemaCompositionDraftHandle(SqlServerOrdinarySchemaComposition.Draft Draft);
    internal async Task<OrdinarySchemaPreviewDraft> ObserveOrdinarySchemaPreviewAsync(Endpoint source,Endpoint target,
        ComparisonReport report,string catalogId,CancellationToken token)
    {
        if(report.Engine!=Engine.SqlServer||source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||
            report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            report.Source.Objects.SingleOrDefault(o=>o.Id==catalogId&&o.Key.Kind==ObjectKind.Schema) is not {} obj)
            throw new PlanBlockedException("ordinary_schema_selection","Select one ordinary schema group.");
        var fresh=await BuildState(source,target,token);
        if(fresh.Report.SourceEndpoint!=report.SourceEndpoint||fresh.Report.TargetEndpoint!=report.TargetEndpoint||
           fresh.Report.SourceFingerprint!=report.SourceFingerprint||fresh.Report.TargetFingerprint!=report.TargetFingerprint||
           SqlServerOrdinarySchemaComposition.Build(report.Source,report.Target,obj.Key) is not {} proposed)
            throw new PlanBlockedException("ordinary_schema_stale","Recompare before preparing the ordinary schema group.");
        var a=await SqlServerOrdinarySchemaComposition.ReadIndependent(CompositionReaderConnection(source),obj.Key,proposed.Owner,true,token);
        var b=await SqlServerOrdinarySchemaComposition.ReadIndependent(CompositionReaderConnection(target),obj.Key,proposed.Owner,proposed.ExistingNamespace,token,proposed.ExistingTables);
        if(a is null||b is null||a.Native.Catalog.Fingerprint!=report.SourceFingerprint||b.Native.Catalog.Fingerprint!=report.TargetFingerprint||
            !SqlServerDropExport.SameObservation(fresh.SourceDrop,a.Native.Physical)||!SqlServerDropExport.SameObservation(fresh.TargetDrop,b.Native.Physical)||
            SqlServerOrdinarySchemaComposition.Bind(obj.Key,a,b) is not {} bound)
            throw new PlanBlockedException("ordinary_schema_observation","The independent native namespace/owner observation is incomplete or changed.");
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[catalogId],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var members=bound.Proposal.Graph.Nodes.Select(n=>new OrdinarySchemaMember(Enum.Parse<OrdinarySchemaKind>(n.Kind.ToString()),n.Key,n.Dependencies));
        var graph=OrdinarySchemaGraph.Build(report,request,obj.Key,members,wholeSchema:true);
        var steps=bound.Proposal.Commands.Select(c=>{
            var ids=ImmutableArray.CreateBuilder<string>();ids.Add(c.Key.Id);
            if(c.Kind==K.Table)ids.AddRange(bound.Proposal.Graph.Nodes.Where(n=>n.Kind==K.Column&&n.Key.Parent==c.Key.Name).Select(n=>n.Key.Id));
            if(c.Kind is K.PrimaryKey or K.UniqueConstraint)ids.AddRange(bound.Proposal.Graph.Nodes.Where(n=>n.Kind==K.BackingIndex&&n.Dependencies.Contains(c.Key.Id)).Select(n=>n.Key.Id));
            return new OrdinarySchemaCommandStep(ids.ToImmutable(),c.Sql);
        }).ToImmutableArray();
        var preview=new OrdinarySchemaProviderPreview(graph,steps,bound.ReviewSha256,
            ["Creates missing ordinary schema members with empty new tables, existing legitimate owner only. Equivalent members are not recreated. No rows, ACLs, roles or accounts are copied.",
             "Review covers the complete selected native schema group and its dependent objects; no generic executable export.",
             "Ordinary independent namespace and maintenance window required. Writer admission remains separate."],CanReviewExecution:OrdinarySchemaExecutionQualified);
        _=OrdinarySchemaReview.Bind(report,catalogId,preview);
        return new(new(bound),preview);
    }

    // Actual execution admission is independent of bounded reader admission;
    // no prior public writer/generic gate changes as the scope evolves.
    public bool OrdinarySchemaExecutionQualified=>false;
    public bool CanReviewExecution(ComparisonReport report,OrdinarySchemaReviewedGroup review)=>
        OrdinarySchemaPreviewQualified&&OrdinarySchemaExecutionQualified&&review.CanReviewExecution&&report.Engine==Engine.SqlServer&&review.Engine==report.Engine&&
        review.SourceFingerprint==report.SourceFingerprint&&review.TargetFingerprint==report.TargetFingerprint&&
        report.Source.Objects.Any(o=>o.Id==review.CatalogId&&o.Key.Kind==ObjectKind.Schema);
    private sealed class NativeExecutionHandle : OrdinarySchemaExecutionHandle
    {
        internal SqlServerOrdinarySchemaComposition.RecoveryReview Recovery{get;}
        internal NativeExecutionHandle(OrdinarySchemaProviderPreview preview,SqlServerOrdinarySchemaComposition.RecoveryReview recovery)
            :base(preview,recovery.ReviewSha256,recovery.Draft.Target.Native.Physical.Identity!.Database,recovery.Restored.Native.Physical.Identity!.Database)
        {Recovery=recovery;}
    }
    public Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct)
    {
        if(!OrdinarySchemaExecutionQualified)throw new PlanBlockedException("ordinary_schema_writer_pending","Native ordinary schema writer qualification is pending.");
        return ObserveNativeOrdinarySchemaExecutionReview(source,target,restored,report,readReview,ct);
    }
    internal async Task<OrdinarySchemaExecutionHandle> ObserveNativeOrdinarySchemaExecutionReview(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct)
    {
        if(restored.Engine!=Engine.SqlServer||readReview.Engine!=Engine.SqlServer||
            readReview.SourceFingerprint!=report.SourceFingerprint||readReview.TargetFingerprint!=report.TargetFingerprint)
            throw new PlanBlockedException("ordinary_schema_execution_scope","Current typed schema review and independent restored SQL Server backup required.");
        var fresh=await ObserveOrdinarySchemaPreviewAsync(source,target,report,readReview.CatalogId,ct);
        var exact=OrdinarySchemaReview.Bind(report,readReview.CatalogId,fresh.Preview);
        if(exact.ReviewSha256!=readReview.ReviewSha256)
            throw new PlanBlockedException("ordinary_schema_execution_stale","The native schema preview changed; compare again.");
        var draft=fresh.Handle.Draft;
        var observed=await SqlServerOrdinarySchemaComposition.ReadIndependent(CompositionReaderConnection(restored),
            draft.Proposal.Schema,draft.Proposal.Owner,draft.Proposal.ExistingNamespace,ct,draft.Proposal.ExistingTables);
        if(observed is null||SqlServerOrdinarySchemaComposition.BindRecovery(draft,observed) is not {} recovery)
            throw new PlanBlockedException("ordinary_schema_restore_scope","Independent restored target baseline was not proven.");
        return new NativeExecutionHandle(fresh.Preview,recovery);
    }
    public Task<OrdinarySchemaExecutionResult> ExecuteOrdinarySchemaAsync(OrdinarySchemaExecutionHandle handle,OrdinarySchemaExecutionApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,CancellationToken ct)
    {
        if(!OrdinarySchemaExecutionQualified)return Task.FromResult(new OrdinarySchemaExecutionResult("rejected","ordinary_schema_writer_pending"));
        return ExecuteNativeOrdinarySchemaQualification(handle,approval,source,target,restored,writer,false,ct);
    }
    internal static async Task<OrdinarySchemaExecutionResult> ExecuteNativeOrdinarySchemaQualification(OrdinarySchemaExecutionHandle handle,
        OrdinarySchemaExecutionApproval approval,Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollback,CancellationToken ct)
    {
        if(handle is not NativeExecutionHandle bound||!bound.TryConsume()||approval.ExecutionSha256!=bound.ExecutionSha256||
            !approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.WholeGroupConfirmed||
            new[]{source,target,restored,writer}.Any(e=>e.Engine!=Engine.SqlServer))
            return new("rejected","ordinary_schema_approval_or_consumed");
        var result=await SqlServerOrdinarySchemaComposition.QualifyWithRecovery(bound.Recovery,approval.ExecutionSha256,approval.Reviewed,
            approval.BackupConfirmed,approval.MaintenanceConfirmed,CompositionReaderConnection(source),CompositionReaderConnection(target),
            CompositionReaderConnection(restored),CompositionReaderConnection(writer),rollback,ct);
        return new(result.State,result.Code);
    }
}
