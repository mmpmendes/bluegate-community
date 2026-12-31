using DbCompare.Core;
namespace DbCompare.SqlServer;

internal static class SqlServerAbsDefaultApplicationEvidence
{
    private static bool Physical(SqlServerDateDefaultEvidence.Bound b,ObjectKey table,int id,int schema)=>
        b.Physical.Identity is not null&&b.Physical.DdlSafe&&id>0&&schema>0&&SqlServerWideningStatistics.Empty(b.Statistics,table)&&b.Statistics.ObjectId==id&&
        b.Physical.Objects.TryGetValue(table.Id,out var row)&&row.ObjectId==id&&row.SchemaId==schema&&row.Type=="U"&&!string.IsNullOrWhiteSpace(row.Modified);
    private static bool ValidPresent(SqlServerDateDefaultEvidence.Bound b,AbsDefaultProposal p)=>b.Present is { } e&&b.Absent is null&&
        e.Constraint==p.Constraint&&e.Column==p.Column&&e.ColumnId==1&&e.ConstraintId>0&&e.Owner=="dbo"&&e.Definition==p.Definition&&
        !string.IsNullOrWhiteSpace(e.TableCreated)&&!string.IsNullOrWhiteSpace(e.ConstraintCreated)&&e.MetadataVisible&&e.DependenciesAbsent&&e.UnpreservedMetadataAbsent&&
        Physical(b,p.Table,e.TableId,e.SchemaId);
    private static bool ValidAbsent(SqlServerDateDefaultEvidence.Bound b,AbsDefaultProposal p)=>b.Absent is { } e&&b.Present is null&&
        e.Constraint==p.Constraint&&e.Column==p.Column&&e.ColumnId==1&&!string.IsNullOrWhiteSpace(e.TableCreated)&&Physical(b,p.Table,e.TableId,e.SchemaId);
    internal static bool MatchesBefore(SqlServerAbsDefaultClosedReview.Review review,SqlServerDateDefaultEvidence.Bound? source,SqlServerDateDefaultEvidence.Bound? target)=>SqlServerDateDefaultEvidence.Same(review.Source,source,review.Proposal.Table)&&SqlServerDateDefaultEvidence.Same(review.Target,target,review.Proposal.Table);
    internal static bool MatchesAfter(SqlServerAbsDefaultClosedReview.Review review,SqlServerDateDefaultEvidence.Bound? source,SqlServerDateDefaultEvidence.Bound? target)
    {
        var p=review.Proposal;var prior=review.Target;
        if(!SqlServerDateDefaultEvidence.Same(review.Source,source,p.Table)||target is null||target.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||!ValidPresent(target,p)||
            target.Present is not { } now||prior.Absent is not { } before||now.TableId!=before.TableId||now.SchemaId!=before.SchemaId||
            now.TableCreated!=before.TableCreated||now.ColumnId!=before.ColumnId||
            prior.Physical.Identity!=target.Physical.Identity||prior.Physical.Objects.Count!=target.Physical.Objects.Count||
            !SqlServerWideningStatistics.SameEmptyTable(prior.Statistics,target.Statistics,p.Table))return false;
        return prior.Physical.Objects.All(x=>target.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
}
