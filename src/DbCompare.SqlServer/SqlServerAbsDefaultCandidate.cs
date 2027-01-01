using DbCompare.Core;
namespace DbCompare.SqlServer;

internal sealed class SqlServerAbsDefaultCandidate
{
    internal AbsDefaultProposal Proposal{get;}
    internal SqlServerAbsDefaultClosedReview.Review Evidence{get;}
    internal string ReviewSha256{get;}
    internal string SqlSha256=>ModelJson.Hash(Proposal.Sql);
    private SqlServerAbsDefaultCandidate(AbsDefaultProposal p,SqlServerAbsDefaultClosedReview.Review e,SelectionRequest request)
    {
        Proposal=p;Evidence=e;
        ReviewSha256=ModelJson.Hash(ModelJson.Serialize(new {Kind="sqlserver-abs-minus7-default-draft-v1",request.SourceEndpoint,request.TargetEndpoint,
            request.SourceFingerprint,request.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
            Evidence=e.Digest,Expected=p.ExpectedTarget.Fingerprint,SqlSha256}));
    }
    internal static SqlServerAbsDefaultCandidate? Prepare(ComparisonReport report,SelectionRequest request,SqlServerAbsDefaultClosedReview.Review? evidence)
    {
        if(evidence is null||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
            request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
            request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||
            request.ObjectIds.Length!=1||request.IncludeDependencies||request.AllowDestructive)return null;
        var d=report.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);var p=evidence.Proposal;
        if(d is null||d.Key!=p.Constraint||d.Action!=ChangeAction.Add||d.ExportSupported||!d.Dependencies.IsEmpty||
            d.TargetDefinition is not null||d.SourceDefinition!=report.Source.Objects.SingleOrDefault(x=>x.Id==p.Constraint.Id)?.Definition||
            report.SourceFingerprint!=evidence.Source.Catalog.Fingerprint||report.TargetFingerprint!=evidence.Target.Catalog.Fingerprint)return null;
        var checkedReview=SqlServerAbsDefaultClosedReview.Bind(evidence.Source,evidence.Target,p.Constraint);
        return checkedReview is not null&&checkedReview.Digest==evidence.Digest?new(checkedReview.Proposal,checkedReview,request):null;
    }
}
