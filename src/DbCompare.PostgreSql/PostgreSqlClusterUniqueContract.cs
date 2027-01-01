using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal enum ClusterUniqueTargetState { MissingConstraint, ExistingEquivalentConstraint }

    // Logical classification only: the catalog model intentionally does not
    // assert that a constraint-backed heap is physically ordered. In particular
    // a missing ordinary UNIQUE proof does not mean the source is clustered.
    // The dedicated native reader must observe that flag and physical identity
    // independently before either clustering action can be reviewed.
    internal sealed record ClusterUniqueSelection(ObjectKey Table,ObjectKey Constraint,ObjectKey Column,string Owner,
        ClusterUniqueTargetState TargetState,string SourceFingerprint,string TargetFingerprint);

    internal static ClusterUniqueSelection? SelectClusterUniqueKey(ComparisonReport report,ObjectKey key)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
                key.Kind!=ObjectKind.Constraint||key.Parent is null||!PlainViewName(key.Schema)||!PlainViewName(key.Parent)||!PlainViewName(key.Name))return null;
            var tableKey=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
            var schemaKey=new ObjectKey(ObjectKind.Schema,key.Schema,key.Schema);
            var tablePermission=new ObjectKey(ObjectKind.Permission,key.Schema,"Table:"+key.Parent);
            var schemaPermission=new ObjectKey(ObjectKind.Permission,key.Schema,"Schema:"+key.Schema);
            var source=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var target=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Supported==b.Supported&&a.Definition==b.Definition&&
                a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
            bool Shared(ObjectKey k,bool supported)=>source.TryGetValue(k.Id,out var a)&&target.TryGetValue(k.Id,out var b)&&
                (!supported||a.Supported)&&Same(a,b);
            if(!source.TryGetValue(key.Id,out var selected)||selected.Key!=key||!selected.Supported||
                !Shared(tableKey,true)||!Shared(schemaKey,true)||!Shared(tablePermission,false)||!Shared(schemaPermission,false))return null;
            var table=Parse<TableDef>(source[tableKey.Id].Definition);
            if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||
                table.Inheritance||table.Options is not null||table.Tablespace is not null||table.AccessMethod!="heap"||
                table.ReplicaIdentity!="d"||table.PartitionKey is not null||table.PartitionBound is not null)return null;
            var permission=Parse<PermissionDef>(source[tablePermission.Id].Definition);
            if(permission.Kind!="Table"||!PlainViewName(permission.Owner)||OwnerRole(report.Source,permission.Owner) is not {} role||
                OwnerRole(report.Target,permission.Owner)!=role)return null;

            bool Child(CatalogObject o)=>o.Key.Schema==key.Schema&&o.Key.Parent==key.Parent;
            var columns=source.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToArray();
            if(columns.Length!=1||!columns[0].Supported||!Shared(columns[0].Key,true)||!PlainViewName(columns[0].Key.Name))return null;
            var column=columns[0].Key;
            var field=Parse<ColumnDef>(columns[0].Definition);
            var constraint=Parse<ConstraintDef>(selected.Definition);
            // Exact native default UNIQUE null semantics. No primary key,
            // deferred key, nullable-column policy or secondary index is admitted.
            if(!OrdinaryDefaultColumn(field)||!field.NotNull||field.Position!=1||field.Default is not null||
                constraint.Type!="u"||!constraint.Valid||constraint.RiTriggers is not null||
                constraint.Sql!="UNIQUE ("+column.Name+")"||
                !selected.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tableKey.Id,column.Id])||
                !columns[0].Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tableKey.Id]))return null;
            var hasTarget=target.TryGetValue(key.Id,out var targetConstraint);
            if(hasTarget&&!Same(selected,targetConstraint!))return null;
            if(!source.Values.Where(Child).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals([key.Id,column.Id])||
                !target.Values.Where(Child).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(hasTarget?[key.Id,column.Id]:[column.Id]))return null;
            foreach(var snap in new[]{report.Source,report.Target})
            {
                var environment=SafeTypeEnvironment(snap);
                if(environment is null||environment.ServerVersionNum is not (>=170000 and <180000)||environment.HasActiveEventTriggers!=false||
                    environment.ServerEncoding!="UTF8"||environment.MaxIdentifierLength is not >0||
                    new[]{key.Schema,key.Parent,key.Name,column.Name}.Any(n=>n.Length>environment.MaxIdentifierLength)||
                    !snap.CoverageLimits.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(ViewBaseEvidence(tableKey),StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(UniqueTableEvidence(tableKey),StringComparer.Ordinal)||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Id!=key.Id&&
                        (o.Dependencies.Contains(tableKey.Id,StringComparer.Ordinal)||o.Dependencies.Contains(column.Id,StringComparer.Ordinal))))return null;
            }
            var observedSource=IndexEvidence(report.Source);
            var observedTarget=IndexEvidence(report.Target);
            var sourceNames=RelationNames(report.Source);
            var targetNames=RelationNames(report.Target);
            if(observedSource is null||observedTarget is null||sourceNames is null||targetNames is null||
                !sourceNames.Names.Contains(new RelationNamespaceName(key.Schema,key.Name,"i")))return null;
            bool ValidIndex(OrdinaryIndexProof ix)=>ix.Schema==key.Schema&&ix.Table==key.Parent&&ix.Name==key.Name&&
                ix.Owner==permission.Owner&&ix.Ordinary==false&&ix.Keys.SequenceEqual([column.Name],StringComparer.Ordinal);
            var sourceIndexes=observedSource.Indexes.Where(ix=>ix.Schema==key.Schema&&ix.Table==key.Parent).ToArray();
            var targetIndexes=observedTarget.Indexes.Where(ix=>ix.Schema==key.Schema&&ix.Table==key.Parent).ToArray();
            if(sourceIndexes.Length!=1||!ValidIndex(sourceIndexes[0]))return null;
            if(hasTarget)
            {
                if(targetIndexes.Length!=1||!ValidIndex(targetIndexes[0])||
                    !targetNames.Names.Contains(new RelationNamespaceName(key.Schema,key.Name,"i")))return null;
            }
            else if(targetIndexes.Length!=0||targetNames.Names.Any(n=>n.Schema==key.Schema&&n.Name==key.Name)||
                report.Target.CoverageLimits.Count(x=>x==CheckTableEvidence(tableKey))!=1||
                report.Target.CoverageLimits.Count(x=>x==IndependentDefaultColumnEvidence(column))!=1)return null;

            return new(tableKey,key,column,permission.Owner,hasTarget?ClusterUniqueTargetState.ExistingEquivalentConstraint:
                ClusterUniqueTargetState.MissingConstraint,report.SourceFingerprint,report.TargetFingerprint);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    // Existing ordinary Apply remains unchanged. It is permitted only for its
    // already qualified unmarked-source proof and reviewed exact one-key plan.
    // A marked source instead needs a separate native logical-create witness;
    // never inject an ordinary evidence marker or strip indisclustered from SQL.
    internal static PostgreSqlUniqueExecution? PrepareClusterUniqueOrdinaryPrerequisite(ExportPlan plan,ComparisonReport report,ObjectKey key)
    {
        if(SelectClusterUniqueKey(report,key) is not {TargetState:ClusterUniqueTargetState.MissingConstraint} selection||
            plan.Changes.Length!=1||plan.Changes[0].Key!=key||plan.DestructiveAllowed||plan.DependenciesAllowed||
            PrepareUniqueApply(plan,report) is not {} spec||spec.Table!=selection.Table||spec.RequiredOwner!=selection.Owner)return null;
        return spec;
    }

    // Native marked-source missing-key case: the shared observer provides the
    // real source flag/identity and independent target absence/row witness.
    // This wrapper prevents a PRIMARY KEY from entering the UNIQUE route and
    // keeps the exact logical draft distinct from subsequent physical actions.
    internal static ClusterKeyCreationDraft? PrepareClusterUniqueMissingDraft(ComparisonReport report,
        ClusterPreferenceObservation source,ClusterMissingHeapObservation target)
    {
        if(source.KeyKind!=ClusterKeyKind.UniqueConstraint||
            SelectClusterUniqueKey(report,source.Constraint) is not {TargetState:ClusterUniqueTargetState.MissingConstraint} selection||
            selection.Table!=source.Table||selection.Column.Name!=source.Column||selection.Owner!=source.Owner)return null;
        return PrepareClusterKeyCreationDraft(report,source,target,ClusterKeyKind.UniqueConstraint);
    }

    // The already-equivalent case cannot return SQL to recreate a key. The
    // shared native contract requires a fresh identity and exact action digest
    // for each distinct metadata preference or one-time physical rewrite.
    internal static ClusterPreferenceDraft? PrepareClusterUniqueExistingDraft(ComparisonReport report,
        ClusterPreferenceObservation source,ClusterPreferenceObservation target,ClusterPreferenceAction action)
    {
        if(source.KeyKind!=ClusterKeyKind.UniqueConstraint||target.KeyKind!=ClusterKeyKind.UniqueConstraint||
            SelectClusterUniqueKey(report,source.Constraint) is not {TargetState:ClusterUniqueTargetState.ExistingEquivalentConstraint} selection||
            selection.Table!=source.Table||selection.Column.Name!=source.Column||selection.Owner!=source.Owner)return null;
        return PrepareClusterPreferenceDraft(report,source,target,action);
    }
}
