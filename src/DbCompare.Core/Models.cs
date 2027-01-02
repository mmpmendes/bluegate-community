using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DbCompare.Core;
public enum Engine { SqlServer, PostgreSql }
public enum ObjectKind { Schema, Table, Column, Constraint, Index, View, Sequence, Function, Procedure, Trigger, Type, Permission, Principal, Extension, Policy, Other }
public enum ChangeAction { Add, Change, Remove }
public enum Risk { Locking, PossibleDataLoss, Unsupported, Security, Dependency, Unknown }
public enum AlignmentState { Equal, Different, SourceOnly, TargetOnly, Indeterminate }
public enum AlignmentFilter { All, Equal, Different }
public sealed class Endpoint(Engine engine, string connectionString, bool allowInsecureLocalLab = false)
{
    public Engine Engine { get; } = engine;
    public bool AllowInsecureLocalLab { get; } = allowInsecureLocalLab;
    // Explicit secret access for provider; never serialized or included in ToString.
    public string GetConnectionString() => connectionString;
    public override string ToString() => Engine + " endpoint (redacted)";
}
public static class ModelJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
public sealed record ObjectKey(ObjectKind Kind, string Schema, string Name, string? Parent = null)
{
    // Hash of the complete structural tuple: no ambiguity from dots, quotes or separators.
    [JsonIgnore] public string Id => Kind + ":" + ModelJson.Hash(ModelJson.Serialize(new[] { Schema, Parent, Name }));
    [JsonIgnore] public string DisplayName => Parent is null ? $"{Schema}.{Name}" : $"{Schema}.{Parent}.{Name}";
}
public sealed record CatalogObject(ObjectKey Key, string Definition, bool Supported, string? UnsupportedReason,
    ImmutableArray<string> Dependencies)
{
    [JsonIgnore] public string Id => Key.Id;
}
public sealed record CatalogSnapshot(Engine Engine, ImmutableArray<CatalogObject> Objects, ImmutableArray<string> CoverageLimits)
{
    public static CatalogSnapshot Create(Engine engine, IEnumerable<CatalogObject> objects, IEnumerable<string> coverage)
    {
        var normalized = objects.Select(x => x with { Dependencies = x.Dependencies.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray() })
            .OrderBy(x => x.Id, StringComparer.Ordinal).ToImmutableArray();
        if (normalized.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != normalized.Length)
            throw new InvalidOperationException("Catalog contains duplicate object identity");
        return new(engine, normalized, coverage.Order(StringComparer.Ordinal).ToImmutableArray());
    }
    [JsonIgnore] public string Fingerprint => ModelJson.Hash(ModelJson.Serialize(this));
}
public sealed record NativeComponent(string Type,string Name,string Action,bool Excludable,int Depth);
public sealed record Difference(string Id, ObjectKey Key, ChangeAction Action, string? SourceDefinition, string? TargetDefinition,
    bool ExportSupported, string? UnsupportedReason, ImmutableArray<string> Dependencies, ImmutableArray<Risk> Risks,
    ImmutableArray<NativeComponent>? Components=null,string? SelectionGranularity=null);
public sealed record AlignedSide(string Definition,string? ChangeSql,bool CatalogSupported,string? UnsupportedReason);
public sealed record AlignedRow(string Id,ObjectKey Key,AlignmentState State,AlignedSide? Source,AlignedSide? Target,
    string? DifferenceId,bool Selectable,ImmutableArray<string> RelatedDifferenceIds,string? UnsupportedReason,
    ImmutableArray<string> Dependencies,ImmutableArray<Risk> Risks);
public sealed record EndpointIdentity(string Server,string Database);
public sealed record ComparisonReport(Engine Engine, CatalogSnapshot Source, CatalogSnapshot Target,
    ImmutableArray<Difference> Differences, ImmutableArray<string> CoverageLimits,AlignmentFilter Filter=AlignmentFilter.All,
    EndpointIdentity? SourceEndpoint=null,EndpointIdentity? TargetEndpoint=null)
{
    // One stable alignment key across both panels; raw catalog and engine diff both
    // retained. Unsupported/equal-looking metadata must never be shown as equal.
    public ImmutableArray<AlignedRow> Rows => FilterRows(Filter);
    public ImmutableArray<AlignedRow> FilterRows(AlignmentFilter filter)
    {
        var source=Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var target=Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var diff=Differences.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var rows=ImmutableArray.CreateBuilder<AlignedRow>();
        var children=Differences.Where(x=>x.Key.Parent is not null).ToLookup(x=>(x.Key.Schema,x.Key.Parent));
        var parents=Differences.Where(x=>x.Key.Kind is ObjectKind.Table or ObjectKind.View).ToLookup(x=>(x.Key.Schema,x.Key.Name));
        foreach(var id in source.Keys.Union(target.Keys,StringComparer.Ordinal).Union(diff.Keys,StringComparer.Ordinal))
        {
            source.TryGetValue(id,out var a);target.TryGetValue(id,out var b);diff.TryGetValue(id,out var change);
            var key=(a??b)?.Key??change!.Key;
            AlignedSide? Side(CatalogObject? item,string? sql,bool presence)
            {
                if(item is null&&sql is null&&!presence)return null;
                return new(item?.Definition??sql??"Definition unavailable",sql,item?.Supported??change?.ExportSupported??false,item?.UnsupportedReason??change?.UnsupportedReason);
            }
            var left=Side(a,change?.SourceDefinition,change is not null&&change.Action!=ChangeAction.Remove);
            var right=Side(b,change?.TargetDefinition,change is not null&&change.Action!=ChangeAction.Add);
            var state=left is null?AlignmentState.TargetOnly:right is null?AlignmentState.SourceOnly:
                change?.Risks.Contains(Risk.Unknown)==true&&left.Definition==right.Definition?AlignmentState.Indeterminate:
                change is not null||left.Definition!=right.Definition?AlignmentState.Different:
                !left.CatalogSupported||!right.CatalogSupported?AlignmentState.Indeterminate:AlignmentState.Equal;
            // "Differences" includes indeterminate entries to keep coverage holes
            // visible, but they are explicitly labeled and never selectable.
            if(filter==AlignmentFilter.Equal&&state!=AlignmentState.Equal||filter==AlignmentFilter.Different&&state==AlignmentState.Equal)continue;
            IEnumerable<Difference> relatedItems=key.Kind is ObjectKind.Table or ObjectKind.View?children[(key.Schema,key.Name)]:key.Parent is not null?parents[(key.Schema,key.Parent)]:[];
            var related=relatedItems.Select(x=>x.Id).Where(x=>x!=id).Order(StringComparer.Ordinal).ToImmutableArray();
            rows.Add(new(id,key,state,left,right,change?.Id,change?.ExportSupported==true,related,
                change?.ExportSupported==true?null:change?.UnsupportedReason??left?.UnsupportedReason??right?.UnsupportedReason,
                change?.Dependencies??[],change?.Risks??[]));
        }
        return rows.OrderBy(x=>x.Key.Schema,StringComparer.Ordinal).ThenBy(x=>x.Key.Parent??x.Key.Name,StringComparer.Ordinal)
            .ThenBy(x=>x.Key.Kind).ThenBy(x=>x.Key.Name,StringComparer.Ordinal).ThenBy(x=>x.Id,StringComparer.Ordinal).ToImmutableArray();
    }
    public string SourceFingerprint => Source.Fingerprint;
    public string TargetFingerprint => Target.Fingerprint;
    public bool NoSupportedDifferences => Differences.All(x => !x.ExportSupported);
    public bool NoObservedDifferences => Differences.Length == 0;
    // No false "global equality": currently neither provider claims exhaustive catalog coverage.
    public bool GlobalEqualityCertified => false;
}
public static class HistoricalDefaultIntents
{
    // Null means the existing engine/per-operation behavior. The second
    // mode is reserved for its separate PostgreSQL native/Web contract.
    public const string FillNewNullableRowsWithDefault="fill_new_nullable_rows_with_default";
    public const string PreserveNewNullableRowsAsNull="preserve_new_nullable_rows_as_null";
}
public sealed record SelectionRequest(string SourceFingerprint, string TargetFingerprint, ImmutableArray<string> ObjectIds,
    bool IncludeDependencies = false, bool AllowDestructive = false, EndpointIdentity? SourceEndpoint=null,EndpointIdentity? TargetEndpoint=null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? HistoricalDefaultIntent{get;init;}
}
public sealed record PlanChange(string Id,ObjectKey Key,ChangeAction Action,ImmutableArray<Risk> Risks,ImmutableArray<string> Dependencies,string? SelectionGranularity,ImmutableArray<NativeComponent>? Components);
public sealed record ExportPlan(Engine Engine, string SourceFingerprint, string TargetFingerprint,
    ImmutableArray<string> Requested, ImmutableArray<string> Included, ImmutableArray<string> AddedDependencies,
    ImmutableArray<string> NotSelected, ImmutableArray<string> Warnings, ImmutableArray<PlanChange> Changes, string Script,
    EndpointIdentity? SourceEndpoint, EndpointIdentity? TargetEndpoint, bool DependenciesAllowed, bool DestructiveAllowed)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? HistoricalDefaultIntent{get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? HistoricalDefaultRows{get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? HistoricalDefaultEffectSha256{get;init;}
    public string ScriptSha256 => ModelJson.Hash(Script);
    // The preview identity commits to exact UTF-8 SQL, destination, snapshots,
    // reviewed selection, closure, policy and warnings. M1 never executes it.
    public string PlanSha256 => HistoricalDefaultIntent is null&&HistoricalDefaultRows is null&&HistoricalDefaultEffectSha256 is null?
        ModelJson.Hash(ModelJson.Serialize(new {
        Engine,SourceEndpoint,TargetEndpoint,SourceFingerprint,TargetFingerprint,Requested,Included,AddedDependencies,NotSelected,Warnings,
        Changes,DependenciesAllowed,DestructiveAllowed,ScriptSha256
    })):ModelJson.Hash(ModelJson.Serialize(new {
        Engine,SourceEndpoint,TargetEndpoint,SourceFingerprint,TargetFingerprint,Requested,Included,AddedDependencies,NotSelected,Warnings,
        Changes,DependenciesAllowed,DestructiveAllowed,ScriptSha256,HistoricalDefaultIntent,HistoricalDefaultRows,HistoricalDefaultEffectSha256
    }));
}
public sealed class PlanBlockedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
public interface IDdlAdapter
{
    Engine Engine { get; }
    Task<ComparisonReport> CompareAsync(Endpoint source, Endpoint target, CancellationToken cancellationToken);
    Task<ExportPlan> ExportAsync(Endpoint source, Endpoint target, SelectionRequest selection, CancellationToken cancellationToken);
}
public static class Planning
{
    public static void ValidateEndpoints(Engine engine, Endpoint source, Endpoint target)
    {
        if (source.Engine != engine || target.Engine != engine)
            throw new PlanBlockedException("cross_engine", "Cross-engine comparison is not supported");
    }
    public static void ValidateFingerprints(ComparisonReport report, SelectionRequest request)
    {
        if(request.HistoricalDefaultIntent is not null&&
            !(report.Engine==Engine.SqlServer&&request.HistoricalDefaultIntent==HistoricalDefaultIntents.FillNewNullableRowsWithDefault||
              report.Engine==Engine.PostgreSql&&request.HistoricalDefaultIntent==HistoricalDefaultIntents.PreserveNewNullableRowsAsNull))
            throw new PlanBlockedException("historical_default_intent","The explicit historical DEFAULT intent is unsupported for this provider.");
        if(report.SourceEndpoint!=request.SourceEndpoint||report.TargetEndpoint!=request.TargetEndpoint)
            throw new PlanBlockedException("endpoint_changed","Connection endpoints changed since comparison");
        if (!string.Equals(report.SourceFingerprint, request.SourceFingerprint, StringComparison.Ordinal) ||
            !string.Equals(report.TargetFingerprint, request.TargetFingerprint, StringComparison.Ordinal))
            throw new PlanBlockedException("stale_comparison", "Catalog changed since comparison; review a new comparison");
    }
    public static ImmutableArray<string> CloseSelection(ComparisonReport report, SelectionRequest request)
    {
        ValidateFingerprints(report, request);
        var differences = report.Differences.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var requested = request.ObjectIds.ToHashSet(StringComparer.Ordinal);
        if (requested.Count == 0) throw new PlanBlockedException("empty_selection", "Select at least one difference");
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(requested.Order(StringComparer.Ordinal));
        while (queue.TryDequeue(out var id))
        {
            if (!selected.Add(id)) continue;
            if (!differences.TryGetValue(id, out var item))
                throw new PlanBlockedException("unknown_difference", "Selection includes an unknown difference ID");
            if (!item.ExportSupported)
                throw new PlanBlockedException("unsupported_difference", item.UnsupportedReason ?? "This difference cannot be exported");
            if (item.Risks.Contains(Risk.PossibleDataLoss) && !request.AllowDestructive)
                throw new PlanBlockedException("destructive_not_approved", "Selection contains a potentially data-losing change");
            foreach (var dependency in item.Dependencies)
            {
                if (!differences.ContainsKey(dependency)) continue; // already present and equal in target
                queue.Enqueue(dependency);
            }
        }
        var added = selected.Except(requested).Order(StringComparer.Ordinal).ToImmutableArray();
        if (added.Length != 0 && !request.IncludeDependencies)
            throw new PlanBlockedException("dependencies_required", "Selection requires " + added.Length + " other difference(s): " + string.Join(", ", added));
        return selected.Order(StringComparer.Ordinal).ToImmutableArray();
    }
    public static ExportPlan CreatePlan(ComparisonReport report, SelectionRequest request, ImmutableArray<string> included,
        string script, IEnumerable<string> warnings)
    {
        var requested = request.ObjectIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
        return new(report.Engine, report.SourceFingerprint, report.TargetFingerprint, requested, included,
            included.Except(requested).Order(StringComparer.Ordinal).ToImmutableArray(),
            report.Differences.Select(x => x.Id).Except(included).Order(StringComparer.Ordinal).ToImmutableArray(),
            warnings.Concat(report.CoverageLimits).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray(),
            report.Differences.Where(x=>included.Contains(x.Id,StringComparer.Ordinal)).OrderBy(x=>x.Id,StringComparer.Ordinal).Select(x=>new PlanChange(x.Id,x.Key,x.Action,x.Risks,x.Dependencies,x.SelectionGranularity,x.Components)).ToImmutableArray(),
            script,report.SourceEndpoint,report.TargetEndpoint,request.IncludeDependencies,request.AllowDestructive){HistoricalDefaultIntent=request.HistoricalDefaultIntent};
    }
    public static void VerifyUnchanged(ComparisonReport before, CatalogSnapshot sourceAfter, CatalogSnapshot targetAfter)
    {
        if (before.SourceFingerprint != sourceAfter.Fingerprint || before.TargetFingerprint != targetAfter.Fingerprint)
            throw new PlanBlockedException("catalog_changed_during_export", "Catalog changed while generating the plan");
    }
}
