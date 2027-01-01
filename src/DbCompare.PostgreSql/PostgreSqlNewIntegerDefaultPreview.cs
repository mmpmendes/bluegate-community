using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    const string NewDefaultPreviewPrefix="Independent typed PG17 ADD DEFAULT preview; reviewed scoped history SHA-256 ";
    const int MaxNewDefaultPreviewCandidates=16;
    static bool IsLowerHex(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static bool IsNewIntegerDefaultPreview(Difference d)=>d.ExportSupported&&d.Action==ChangeAction.Add&&d.Key.Kind==ObjectKind.Column&&
        d.SelectionGranularity is { } marker&&marker.StartsWith(NewDefaultPreviewPrefix,StringComparison.Ordinal)&&IsLowerHex(marker[NewDefaultPreviewPrefix.Length..]);
    public static ImmutableArray<ObjectKey> NewIntegerDefaultPreviewCandidates(ComparisonReport report)
    {
        if(report.Engine!=Engine.PostgreSql)return [];
        var candidates=report.Differences.Where(x=>!x.ExportSupported&&x.Key.Kind==ObjectKind.Column&&x.Action==ChangeAction.Add&&x.Key.Parent is not null&&x.SourceDefinition is not null).Take(MaxNewDefaultPreviewCandidates+1).ToArray();
        // Bound extra read-only catalog probes; never certify an omitted subset.
        if(candidates.Length>MaxNewDefaultPreviewCandidates)return [];
        return candidates.Where(x=>TryNewIntegerDefaultCatalog(report,x.Key) is not null).Select(x=>x.Key).ToImmutableArray();
    }
    public static string? NewIntegerDefaultPreviewMarker(string sourceFingerprint,string targetFingerprint,ObjectKey column,PostgreSqlAddDefaultHistoryProof proof,string physicalIdentityHash)
    {
        if(!IsLowerHex(sourceFingerprint)||!IsLowerHex(targetFingerprint)||!IsLowerHex(physicalIdentityHash)||column.Kind!=ObjectKind.Column||column.Parent is null)return null;
        return NewDefaultPreviewPrefix+ModelJson.Hash(ModelJson.Serialize(new{sourceFingerprint,targetFingerprint,column,proof,physicalIdentityHash}));
    }
    public static bool IsNewIntegerDefaultPreviewMarker(string? marker)=>marker is not null&&marker.StartsWith(NewDefaultPreviewPrefix,StringComparison.Ordinal)&&IsLowerHex(marker[NewDefaultPreviewPrefix.Length..]);
    // Runtime supplies independent read-only histories in the catalog snapshot
    // and a hash of the independently verified physical database pair. Pure
    // candidate cannot accept a connection string or confer writer eligibility.
    public static ComparisonReport WithNewIntegerDefaultPreview(ComparisonReport report,ObjectKey column,PostgreSqlAddDefaultHistoryProof proof,string physicalIdentityHash)
    {
        var candidate=TryNewIntegerDefaultCatalog(report,column);
        if(candidate is null||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            PrepareAddDefaultHistoryProof(proof.Source,proof.Target,column.Name,candidate.Literal,candidate.RequiredOwner) is null)return report;
        bool Matches(CatalogSnapshot snapshot,PostgreSqlAddDefaultHistory history)
        {
            var cols=snapshot.Objects.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Schema==column.Schema&&x.Key.Parent==column.Parent)
                .Select(x=>(x.Key.Name,Definition:Parse<ColumnDef>(x.Definition))).OrderBy(x=>x.Definition.Position).ToArray();
            return cols.Length==history.Columns.Length&&cols.Select((x,i)=>x.Name==history.Columns[i].Name&&x.Definition.Position==history.Columns[i].Position&&
                x.Definition.NotNull==history.Columns[i].NotNull&&x.Definition.Default==history.Columns[i].Default).All(x=>x);
        }
        try{if(!Matches(report.Source,proof.Source)||!Matches(report.Target,proof.Target))return report;}
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return report;}
        var marker=NewIntegerDefaultPreviewMarker(report.SourceFingerprint,report.TargetFingerprint,column,proof,physicalIdentityHash);
        if(marker is null)return report;
        return report with{Differences=report.Differences.Select(d=>d.Id==column.Id?d with{ExportSupported=true,UnsupportedReason=null,Risks=d.Risks.Where(r=>r!=Risk.Unsupported).ToImmutableArray(),SelectionGranularity=marker}:d).ToImmutableArray()};
    }
    public static ExportPlan PlanNewIntegerDefaultPreview(ComparisonReport report,SelectionRequest selection)
    {
        if(selection.ObjectIds.Length!=1||selection.AllowDestructive)throw new PlanBlockedException("pg_add_default_separate_plan","Review a single independent ADD DEFAULT column; do not combine with other changes");
        var included=Planning.CloseSelection(report,selection);
        if(included.Length!=1||included[0]!=selection.ObjectIds[0])throw new PlanBlockedException("pg_add_default_separate_plan","ADD DEFAULT requires no selected dependency changes");
        var diff=report.Differences.Single(x=>x.Id==included[0]);
        var candidate=IsNewIntegerDefaultPreview(diff)?TryNewIntegerDefaultCatalog(report,diff.Key):null;
        if(candidate is null)throw new PlanBlockedException("pg_add_default_proof","Selected ADD DEFAULT lacks exact reviewed metadata/history");
        var literal=candidate.Literal.ToString(CultureInfo.InvariantCulture);
        return Planning.CreatePlan(report,selection,included,DdlExportHeader+candidate.Sql+"\nCOMMIT;\n",
            ["Review the exact SQL; no changes have been applied.","ADD COLUMN NOT NULL DEFAULT "+literal+" supplies the reviewed literal to every existing destination row and future omitted/DEFAULT inserts. Source historical missing values are not copied. Existing destination columns and history must be preserved.","Automatic ADD DEFAULT application requires the separately qualified typed review; other cases remain export-only. Exclusive maintenance window, verified backup, destination identity and distinct owner are required."]);
    }
}
