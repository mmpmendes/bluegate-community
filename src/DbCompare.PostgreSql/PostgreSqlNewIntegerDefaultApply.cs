using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlNewIntegerDefaultExecution(string Sql,ObjectKey Table,string RequiredOwner,CatalogObject Expected,int Literal,ImmutableArray<string> ExpectedCoverage);

public sealed partial class PostgreSqlAdapter
{
    // Fixed closed until a real PG17 integration/rollback/metadata proof and
    // review. This is deliberately not configurable by a client or environment.
    public static bool NewIntegerDefaultApplyValidated=>false;

    public static PostgreSqlNewIntegerDefaultExecution? PrepareNewIntegerDefaultApply(ExportPlan plan,ComparisonReport report)
        =>NewIntegerDefaultApplyValidated&&AddDefaultCatalogWitnessNativeGatePassed?PrepareNewIntegerDefaultCandidate(plan,report):null;

    // Pure candidate for focused tests only. It is not authorization to apply.
    internal static PostgreSqlNewIntegerDefaultExecution? PrepareNewIntegerDefaultCandidate(ExportPlan plan,ComparisonReport report)
    {
        try
        {
            if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
                plan.SourceEndpoint is null||plan.TargetEndpoint is null||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.DestructiveAllowed||plan.Changes.Length!=1||plan.Requested.Length!=1||plan.Included.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
            var change=plan.Changes[0];var k=change.Key;
            if(k.Kind!=ObjectKind.Column||k.Parent is null||change.Action!=ChangeAction.Add||change.Id!=k.Id||plan.Requested[0]!=k.Id||plan.Included[0]!=k.Id||change.Risks.Contains(Risk.PossibleDataLoss))return null;
            var actual=report.Differences.SingleOrDefault(x=>x.Id==k.Id);
            if(actual is not {ExportSupported:true,Action:ChangeAction.Add}||actual.Key!=k||actual.TargetDefinition is not null||!change.Dependencies.SequenceEqual(actual.Dependencies)||!change.Risks.SequenceEqual(actual.Risks)||change.SelectionGranularity!=actual.SelectionGranularity||!IsNewIntegerDefaultPreview(actual))return null;
            var candidate=TryNewIntegerDefaultCatalog(report,k);
            return candidate is not null&&MatchesColumnSql(plan,candidate.Sql)?candidate:null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or OverflowException){return null;}
    }

    // Same typed catalog eligibility shared by the read-only preview and the
    // disabled writer. No assumption of destination emptiness or row count.
    private static PostgreSqlNewIntegerDefaultExecution? TryNewIntegerDefaultCatalog(ComparisonReport report,ObjectKey k)
    {
        try
        {
            var actual=report.Differences.SingleOrDefault(x=>x.Id==k.Id);
            if(report.Engine!=Engine.PostgreSql||k.Kind!=ObjectKind.Column||k.Parent is null||actual is not {Action:ChangeAction.Add}||actual.Key!=k||actual.TargetDefinition is not null||actual.Risks.Contains(Risk.PossibleDataLoss))return null;
            var literal=ObserveNewIntegerDefaultSource(report,k);
            if(literal is null)return null;
            var source=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var target=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var selected=source[k.Id];if(actual.SourceDefinition!=selected.Definition||!actual.Dependencies.SequenceEqual(selected.Dependencies))return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var table=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var schema=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            foreach(var snap in new[]{report.Source,report.Target})
                if(!snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(CheckTableEvidence(table),StringComparer.Ordinal)||
                   !snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal))return null;
            if(!source.TryGetValue(table.Id,out var st)||!target.TryGetValue(table.Id,out var dt)||!st.Supported||!dt.Supported||st.Definition!=dt.Definition||!st.Dependencies.SequenceEqual(dt.Dependencies)||
               !source.TryGetValue(schema.Id,out var ss)||!target.TryGetValue(schema.Id,out var ds)||!ss.Supported||!ds.Supported||ss.Definition!=ds.Definition||!ss.Dependencies.SequenceEqual(ds.Dependencies))return null;
            var t=Parse<TableDef>(st.Definition);
            if(t.Kind!="r"||t.Persistence!="p"||t.Partition||t.Rls||t.ForceRls||t.Inheritance||t.Options is not null||t.Tablespace is not null||t.AccessMethod!="heap"||t.ReplicaIdentity!="d")return null;
            var tp=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+schema.Name);
            if(!source.TryGetValue(tp.Id,out var a)||!target.TryGetValue(tp.Id,out var b)||a.Definition!=b.Definition||
               !source.TryGetValue(sp.Id,out var c)||!target.TryGetValue(sp.Id,out var d)||c.Definition!=d.Definition)return null;
            var owner=Parse<PermissionDef>(a.Definition).Owner;var srcOwner=OwnerRole(report.Source,owner);var dstOwner=OwnerRole(report.Target,owner);
            if(srcOwner is null||dstOwner is null||srcOwner!=dstOwner)return null;
            bool Child(CatalogObject o)=>o.Key.Schema==k.Schema&&o.Key.Parent==k.Parent;
            var left=source.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column&&o.Id!=k.Id).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var right=target.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(left.Count==0||left.Count!=right.Count||left.Values.Any(o=>!o.Supported||!right.TryGetValue(o.Id,out var other)||!other.Supported||o.Definition!=other.Definition||!o.Dependencies.SequenceEqual(other.Dependencies)||
                !OrdinaryDefaultColumn(Parse<ColumnDef>(o.Definition))||Parse<ColumnDef>(o.Definition).Default is not null||!o.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([table.Id])))return null;
            if(Parse<ColumnDef>(selected.Definition).Position!=right.Count+1)return null;
            foreach(var snap in new[]{report.Source,report.Target})
            {
                if(snap.Objects.Any(o=>Child(o)&&o.Key.Kind is ObjectKind.Constraint or ObjectKind.Index or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission)||
                   snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Dependencies.Contains(table.Id,StringComparer.Ordinal))||
                   left.Keys.Any(id=>!snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(source[id].Key),StringComparer.Ordinal)))return null;
            }
            var independent=IndependentDefaultColumnEvidence(k);var proof=DefaultEvidence(k,literal)!;
            if(report.Target.CoverageLimits.Contains(independent,StringComparer.Ordinal)||report.Target.CoverageLimits.Any(x=>x.StartsWith(DefaultProofPrefix,StringComparison.Ordinal)&&Parse<DefaultProof>(x[DefaultProofPrefix.Length..]).Id==k.Id))return null;
            var sql="ALTER TABLE "+Name(table)+" ADD COLUMN "+Q(k.Name)+" integer DEFAULT "+literal+" NOT NULL;";
            return new(sql,table,owner,selected,int.Parse(literal,CultureInfo.InvariantCulture),[independent,proof]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or OverflowException){return null;}
    }
}
