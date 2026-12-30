using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Internal typed candidate. This is intentionally NOT itself an ExportPlan,
// approval capability or executor. Only the authoritative product review can
// bind it to a selectable report. Native fixture proof does not replace the
// operator's exclusive maintenance window or runtime revalidation.
internal sealed class SqlServerExistingDefaultReplacementCandidate
{
    private readonly ExistingDefaultProposal proposal;
    private readonly ExistingDefaultReviewEvidence reviewed;

    private SqlServerExistingDefaultReplacementCandidate(ExistingDefaultProposal proposal,ExistingDefaultReviewEvidence reviewed,SelectionRequest request)
    {
        this.proposal=proposal;this.reviewed=reviewed;
        ReviewSha256=ModelJson.Hash(ModelJson.Serialize(new {
            Kind="sqlserver-existing-default-replacement-draft-v1",request.SourceEndpoint,request.TargetEndpoint,
            request.SourceFingerprint,request.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
            Evidence=reviewed.Fingerprint,SourcePhysical=PhysicalHash(reviewed.SourcePhysical),TargetPhysical=PhysicalHash(reviewed.TargetPhysical),
            ExpectedTarget=proposal.ExpectedTarget.Fingerprint,SqlSha256
        }));
    }

    internal ObjectKey Table=>proposal.Table;
    internal ObjectKey Constraint=>proposal.Constraint;
    internal ImmutableArray<CatalogObject> ExpectedSelected=>proposal.ExpectedSelected;
    internal CatalogSnapshot ExpectedTarget=>proposal.ExpectedTarget;
    internal string ReviewedSql=>proposal.ProposedSql;
    internal ImmutableArray<string> ReviewedCommands=>[proposal.DropSql,proposal.AddSql];
    internal string SqlSha256=>ModelJson.Hash(ReviewedSql);
    internal string ReviewSha256{get;}

    private static string PhysicalHash(DropObservation observation)=>ModelJson.Hash(ModelJson.Serialize(new {
        observation.Identity,observation.DdlSafe,Objects=observation.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value)
    }));

    // Keep the draft narrower than catalog-only analysis. The engine fixture
    // observed bigint NULL and canonical double-parenthesized positive small
    // integer literals. Other literal ranges/forms and shapes remain excluded;
    // this syntactic range is not a declaration of real-engine coverage.
    private static bool CanonicalPositive(string text,long value)=>value>=1&&value<=int.MaxValue&&
        text=="(("+value.ToString(CultureInfo.InvariantCulture)+"))";

    internal static SqlServerExistingDefaultReplacementCandidate? Prepare(ComparisonReport report,SelectionRequest request,ExistingDefaultReviewEvidence? evidence)
    {
        try
        {
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
                request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
                request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||
                request.ObjectIds.Length!=1||request.IncludeDependencies||request.AllowDestructive||evidence is null)return null;
            var id=request.ObjectIds[0];
            var difference=report.Differences.SingleOrDefault(x=>x.Id==id);
            var source=report.Source.Objects.SingleOrDefault(x=>x.Id==id);
            var target=report.Target.Objects.SingleOrDefault(x=>x.Id==id);
            // Currently the only valid input is the blocked review-only row.
            // An accidentally selectable route must never be treated as proof.
            if(difference is null||source is null||target is null||difference.Key!=source.Key||difference.Key!=target.Key||
                difference.Action!=ChangeAction.Change||difference.Key.Kind!=ObjectKind.Constraint||difference.ExportSupported||
                !difference.Dependencies.IsEmpty||difference.SourceDefinition!=source.Definition||difference.TargetDefinition!=target.Definition||
                difference.UnsupportedReason!=SqlServerExistingDefaultReview.Blocked+". Review fingerprint: "+evidence.Fingerprint)return null;
            var proposed=SqlServerExistingDefaultReview.Analyze(report.Source,report.Target,source,evidence);
            if(proposed is null||!CanonicalPositive(proposed.OldDefinition,proposed.OldValue)||!CanonicalPositive(proposed.NewDefinition,proposed.NewValue))return null;
            if(new[]{proposed.Table.Schema,proposed.Table.Name,proposed.Column.Name,proposed.Constraint.Name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl)))return null;
            var column=report.Source.Objects.SingleOrDefault(x=>x.Id==proposed.Column.Id);
            if(column is null||JsonNode.Parse(column.Definition) is not JsonObject c||c["typeSchema"]?.GetValue<string>()!="sys"||
                c["typeName"]?.GetValue<string>()!="bigint"||c["is_nullable"] is not JsonValue nullable||
                !nullable.TryGetValue<bool>(out var value)||!value)return null;
            return new(proposed,evidence,request);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }

    // These are comparison predicates only, not approval or a lock proof.
    // A future executor must regenerate the server-side review, hold the
    // exclusive maintenance window, validate the distinct effective writer and
    // permissions, and make fresh transactional observations before using any SQL.
    internal bool MatchesReview(string reviewSha256,string sqlSha256)=>reviewSha256==ReviewSha256&&sqlSha256==SqlSha256;

    internal bool MatchesBefore(CatalogSnapshot source,CatalogSnapshot target,ExistingDefaultReviewEvidence? fresh)=>
        fresh is not null&&source.Fingerprint==reviewed.SourceFingerprint&&target.Fingerprint==reviewed.TargetFingerprint&&
        SqlServerExistingDefaultEvidence.Matches(fresh,source,target,Constraint,proposal.Column,proposal.NewDefinition,proposal.OldDefinition)&&
        fresh.Source==reviewed.Source&&fresh.Target==reviewed.Target&&
        SqlServerDropExport.SameObservation(reviewed.SourcePhysical,fresh.SourcePhysical)&&
        SqlServerDropExport.SameObservation(reviewed.TargetPhysical,fresh.TargetPhysical);

    internal bool MatchesAfter(CatalogSnapshot source,CatalogSnapshot target,ExistingDefaultReviewEvidence? fresh)
    {
        if(fresh is null||source.Fingerprint!=reviewed.SourceFingerprint||target.Fingerprint!=ExpectedTarget.Fingerprint||
            !SqlServerExistingDefaultEvidence.Matches(fresh,source,target,Constraint,proposal.Column,proposal.NewDefinition,proposal.NewDefinition)||
            fresh.Source!=reviewed.Source||!SqlServerDropExport.SameObservation(reviewed.SourcePhysical,fresh.SourcePhysical))return false;
        // DROP/ADD creates a new physical constraint. Observe, never predict,
        // its ID; this candidate requires a distinct ID as in the actual native
        // fixture (no broader claim about SQL Server's ID reuse guarantees).
        var before=reviewed.Target;var after=fresh.Target;
        if(after.ConstraintId==before.ConstraintId||
            after!=before with{ConstraintId=after.ConstraintId,ConstraintCreated=after.ConstraintCreated,Definition=proposal.NewDefinition})return false;
        // The entire unselected physical observation remains identical. The
        // selected table's modify_date may legitimately change, but its identity,
        // schema and every other observed physical field remain identical.
        var a=reviewed.TargetPhysical;var b=fresh.TargetPhysical;
        if(a.Identity!=b.Identity||!a.DdlSafe||!b.DdlSafe||a.Objects.Count!=b.Objects.Count)return false;
        return a.Objects.All(x=>b.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==Table.Id?actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
}
