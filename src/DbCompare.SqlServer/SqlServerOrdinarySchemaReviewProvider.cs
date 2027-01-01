using System.Collections.Immutable;
using DbCompare.Core;
using K=DbCompare.SqlServer.SqlServerSchemaCompositionGraph.Kind;

namespace DbCompare.SqlServer;
public sealed partial class SqlServerAdapter : IOrdinarySchemaReviewProvider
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
            throw new PlanBlockedException("ordinary_schema_selection","Select one source-only ordinary schema group.");
        var fresh=await BuildState(source,target,token);
        if(fresh.Report.SourceEndpoint!=report.SourceEndpoint||fresh.Report.TargetEndpoint!=report.TargetEndpoint||
           fresh.Report.SourceFingerprint!=report.SourceFingerprint||fresh.Report.TargetFingerprint!=report.TargetFingerprint||
           SqlServerOrdinarySchemaComposition.Build(report.Source,report.Target,obj.Key) is not {} proposed)
            throw new PlanBlockedException("ordinary_schema_stale","Recompare before preparing the ordinary schema group.");
        var a=await SqlServerOrdinarySchemaComposition.ReadIndependent(CompositionReaderConnection(source),obj.Key,proposed.Owner,true,token);
        var b=await SqlServerOrdinarySchemaComposition.ReadIndependent(CompositionReaderConnection(target),obj.Key,proposed.Owner,false,token);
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
            ["Creates a new ordinary schema with empty tables, existing legitimate owner only. No rows, ACLs, roles or accounts are copied.",
             "Review covers the complete selected native schema group and its dependent objects; no generic executable export.",
             "Ordinary independent namespace and maintenance window required. Writer admission remains separate."]);
        _=OrdinarySchemaReview.Bind(report,catalogId,preview);
        return new(new(bound),preview);
    }
}
