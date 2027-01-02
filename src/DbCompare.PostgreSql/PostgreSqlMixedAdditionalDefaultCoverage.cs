using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed native trial: only known primitive coverage contexts, no new
    // TOAST identity, date/UUID special identity/index markers or constraints.
    // Every predicted integer marker is independently observed both before
    // and after; never accept an actual catalog merely because its objects match.
    internal static CatalogSnapshot? ProjectMixedAdditionalDefaultCoverage(ComparisonReport report,MixedAdditionalDefaultDraft draft)=>
        ProjectOrderedDefaultCoverage(report,draft.Source,draft.Target,draft.ExpectedObjects);
    private static CatalogSnapshot? ProjectOrderedDefaultCoverage(ComparisonReport report,AdditionalDefaultTable source,AdditionalDefaultTable target,IEnumerable<CatalogObject> expectedObjects)
    {
        try
        {
            var a=source.Scope;var b=target.Scope;
            if(report.Engine!=Engine.PostgreSql||a.Table!=b.Table||(a.Toast is null)!=(b.Toast is null)||b.Columns.Length<2||
                !a.Columns.All(c=>c.Extra is not null||c.Common?.Type.Kind is NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt or NativeScalarKind.Boolean or NativeScalarKind.Text or NativeScalarKind.Bytea))return null;
            var globals=new[]{CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence};
            if(globals.Any(m=>report.Source.CoverageLimits.Count(x=>x==m)!=1||report.Target.CoverageLimits.Count(x=>x==m)!=1))return null;
            var contexts=new[]{CheckTableEvidence(b.Table),ViewBaseEvidence(b.Table),UniqueTableEvidence(b.Table)};
            if(contexts.Any(m=>report.Source.CoverageLimits.Count(x=>x==m)!=report.Target.CoverageLimits.Count(x=>x==m)||report.Target.CoverageLimits.Count(x=>x==m)>1))return null;
            bool Observed(CatalogSnapshot snap,AdditionalDefaultTable table)
            {
                foreach(var c in table.Columns)
                {
                    var key=c.Column.Key;var integer=c.Column.Common is {} common&&NativeScalarContract.IsInteger(common.Type.Kind);
                    if(snap.CoverageLimits.Count(m=>m==IndependentDefaultColumnEvidence(key))!=(integer&&table.Scope.Toast is null?1:0))return false;
                    var expected=c.Column.Common?.Type.Kind==NativeScalarKind.Int?DefaultEvidence(key,c.Current?.DeparsedExpression):null;
                    var actual=snap.CoverageLimits.Where(m=>m.StartsWith(DefaultProofPrefix,StringComparison.Ordinal)&&Parse<DefaultProof>(m[DefaultProofPrefix.Length..]).Id==key.Id).ToArray();
                    if(expected is null?actual.Length!=0:actual.Length!=1||actual[0]!=expected)return false;
                }
                return true;
            }
            if(!Observed(report.Source,source)||!Observed(report.Target,target))return null;
            var additions=new List<string>();
            foreach(var c in source.Columns.Skip(target.Columns.Length))
            {
                var key=c.Column.Key;
                if(c.Column.Common is {} common&&NativeScalarContract.IsInteger(common.Type.Kind)&&a.Toast is null)additions.Add(IndependentDefaultColumnEvidence(key));
                if(c.Column.Common?.Type.Kind==NativeScalarKind.Int&&DefaultEvidence(key,c.Current?.DeparsedExpression) is {} proof)additions.Add(proof);
            }
            if(additions.Any(m=>report.Target.CoverageLimits.Contains(m,StringComparer.Ordinal)))return null;
            return CatalogSnapshot.Create(Engine.PostgreSql,expectedObjects,report.Target.CoverageLimits.Concat(additions));
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or KeyNotFoundException or System.Text.Json.JsonException){return null;}
    }
}
