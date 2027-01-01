using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.SqlServer;

public sealed record NullabilityExecution(string Sql,ObjectKey Table,ImmutableArray<CatalogObject> Expected,bool Tightening=false);

// The physical observation is a server-side, session-ephemeral capability.
// A deserialized, cloned or fabricated report does not carry the observation.
// Regenerate the typed export (including exact object IDs and modify dates)
// from that observation; never execute arbitrary SQL from a report or plan.
public static class SqlServerNullabilityApply
{
    // Expected JSON covers the new definitions. The two selected objects are
    // excluded from the generic unchanged-object check, including their edges.
    public static bool PreservesSelectedMetadata(ObjectKey column,
        IReadOnlyDictionary<string, CatalogObject> before, IReadOnlyDictionary<string, CatalogObject> after)
    {
        if (column.Kind != ObjectKind.Column || string.IsNullOrEmpty(column.Parent)) return false;
        var table = new ObjectKey(ObjectKind.Table, column.Schema, column.Parent);
        return Matches(table, []) && Matches(column, [table.Id]);

        bool Matches(ObjectKey key, ImmutableArray<string> dependencies) =>
            before.TryGetValue(key.Id, out var previous) && after.TryGetValue(key.Id, out var current) &&
            previous.Key == key && current.Key == key && previous.Supported && current.Supported &&
            previous.UnsupportedReason is null && current.UnsupportedReason is null &&
            !previous.Dependencies.IsDefault && !current.Dependencies.IsDefault &&
            previous.Dependencies.SequenceEqual(dependencies) && current.Dependencies.SequenceEqual(dependencies);
    }

    private sealed record Observation(DropObservation Source,DropObservation Target);
    private static readonly ConditionalWeakTable<ComparisonReport,Observation> Observations=new();
    internal static void Remember(ComparisonReport report,DropObservation? source,DropObservation? target)
    {
        if(source is not null&&target is not null&&source.DdlSafe&&target.DdlSafe&&SqlServerDropExport.Distinct(source.Identity,target.Identity))
            Observations.Add(report,new(source,target));
    }

    public static NullabilityExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||plan.SourceEndpoint is null||plan.TargetEndpoint is null||
            plan.Changes.Length!=1||plan.Included.Length!=1||plan.Requested.Length!=1||plan.Included[0]!=plan.Requested[0]||!plan.AddedDependencies.IsEmpty||
            plan.Changes[0].Action!=ChangeAction.Change||plan.Changes[0].Key.Kind!=ObjectKind.Column||plan.Changes[0].Id!=plan.Included[0]||
            !Observations.TryGetValue(report,out var observation))return null;
        try
        {
            var id=plan.Included[0];
            var key=plan.Changes[0].Key;
            if(key.Parent is null||key.Id!=id||!plan.Changes[0].Dependencies.IsEmpty||plan.Changes[0].Risks.Contains(Risk.PossibleDataLoss))return null;
            var difference=report.Differences.SingleOrDefault(x=>x.Id==id);
            if(difference is null||difference.Key!=key||difference.Action!=ChangeAction.Change||!difference.ExportSupported||!difference.Dependencies.IsEmpty||
                !difference.Risks.SequenceEqual(plan.Changes[0].Risks)||difference.SelectionGranularity!=plan.Changes[0].SelectionGranularity)return null;
            var candidates=SqlServerNullabilityExport.Build(report.Source,report.Target,t=>SqlServerDropExport.RelaxationGuard(report.Source,report.Target,observation.Source,observation.Target,t));
            if(!candidates.TryGetValue(id,out var candidate)||candidate.AutoNullabilityTable is not { } table||
                table!=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent)||candidate.Dependencies.Length!=0||!candidate.RequiresPhysicalObservation||
                difference.SourceDefinition!=candidate.Sql||plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,candidates))return null;
            var column=report.Source.Objects.SingleOrDefault(o=>o.Id==id);
            var parent=report.Source.Objects.SingleOrDefault(o=>o.Id==table.Id);
            if(column is null||parent is null||!column.Supported||!parent.Supported)return null;
            // DdlApply owns the serializable transaction and locks. Preserve
            // the reviewed guard/ALTER batch, not the standalone transaction
            // wrapper, and verify both column and parent (plus all unselected
            // objects and native coverage) inside the same transaction.
            string Literal(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
            var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n"+
                "EXEC sys.sp_executesql "+Literal(candidate.Sql)+";";
            return new(sql,table,[column,parent],candidate.AutoNullabilityTighten);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException){return null;}
    }
}
