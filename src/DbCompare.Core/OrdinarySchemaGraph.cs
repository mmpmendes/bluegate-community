using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace DbCompare.Core;

// The engine provider supplies the kind and dependency edges from its typed
// catalog checks. This shared layer does not interpret provider SQL or confer
// writer eligibility, native namespace visibility, or physical proof.
public enum OrdinarySchemaKind { Schema, Table, Column, PrimaryKey, UniqueConstraint, BackingIndex, Index, ForeignKey, Default, Check }
public enum OrdinarySchemaState { Equivalent, Absent, Collision }
public sealed record OrdinarySchemaMember(OrdinarySchemaKind Kind,ObjectKey Key,ImmutableArray<string> Dependencies);
public sealed record OrdinarySchemaNode(OrdinarySchemaKind Kind,ObjectKey Key,OrdinarySchemaState State,string DefinitionSha256,ImmutableArray<string> Dependencies)
{
    [JsonIgnore] public string Id=>Key.Id;
}
public sealed record OrdinarySchemaGraphPlan(Engine Engine,ObjectKey Schema,string SourceFingerprint,string TargetFingerprint,
    EndpointIdentity? SourceEndpoint,EndpointIdentity? TargetEndpoint,ImmutableArray<string> Requested,ImmutableArray<string> Closure,
    ImmutableArray<string> AddedDependencies,ImmutableArray<OrdinarySchemaNode> Ordered,ImmutableArray<OrdinarySchemaNode> Inventory,
    bool WholeSchema,bool IncludeDependencies,bool AllowDestructive,string ComparisonSha256)
{
    // Descriptive graph only. No execution permission follows from catalog absence.
    public bool CanApply=>false;
    public string ReviewSha256=>ModelJson.Hash(ModelJson.Serialize(new{Engine,Schema,SourceFingerprint,TargetFingerprint,SourceEndpoint,TargetEndpoint,
        Requested,Closure,AddedDependencies,Ordered,Inventory,WholeSchema,IncludeDependencies,AllowDestructive,ComparisonSha256}));
}

public static class OrdinarySchemaGraph
{
    private static readonly StringComparer IdComparer=StringComparer.Ordinal;
    private static PlanBlockedException Block(string code,string detail)=>new(code,detail);
    private static bool Safe(string? name)=>!string.IsNullOrWhiteSpace(name)&&!name.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
    private static bool ValidKey(OrdinarySchemaMember n)=>Safe(n.Key.Schema)&&Safe(n.Key.Name)&&Enum.IsDefined(n.Kind)&&n.Kind switch
    {
        OrdinarySchemaKind.Schema=>n.Key.Kind==ObjectKind.Schema&&n.Key.Parent is null&&n.Key.Schema==n.Key.Name,
        OrdinarySchemaKind.Table=>n.Key.Kind==ObjectKind.Table&&n.Key.Parent is null,
        OrdinarySchemaKind.Column=>n.Key.Kind==ObjectKind.Column&&Safe(n.Key.Parent),
        OrdinarySchemaKind.Index or OrdinarySchemaKind.BackingIndex=>n.Key.Kind==ObjectKind.Index&&Safe(n.Key.Parent),
        OrdinarySchemaKind.PrimaryKey or OrdinarySchemaKind.UniqueConstraint or OrdinarySchemaKind.ForeignKey or OrdinarySchemaKind.Default or OrdinarySchemaKind.Check
            =>n.Key.Kind==ObjectKind.Constraint&&Safe(n.Key.Parent),
        _=>false
    };
    private static int Stage(OrdinarySchemaKind kind)=>kind switch
    {
        OrdinarySchemaKind.Schema=>0,OrdinarySchemaKind.Table=>1,OrdinarySchemaKind.Column=>2,
        OrdinarySchemaKind.Default or OrdinarySchemaKind.Check=>3,OrdinarySchemaKind.PrimaryKey or OrdinarySchemaKind.UniqueConstraint=>4,
        OrdinarySchemaKind.BackingIndex=>5,OrdinarySchemaKind.Index=>6,OrdinarySchemaKind.ForeignKey=>7,_=>8
    };
    // Conservative *catalog* name collision screen. SQL Server names are
    // compared case-insensitively here; an absent native name still requires
    // provider-specific permission/default-collation and namespace evidence.
    // PostgreSQL relation names include tables/views/indexes/sequences, while
    // constraint names are local to tables and columns to their parent.
    private readonly record struct Slot(string Category,string Schema,string? Parent,string Name);
    private static IEnumerable<Slot> Slots(Engine engine,ObjectKey k)
    {
        string N(string s)=>engine==Engine.SqlServer?s.ToUpperInvariant():s;
        var s=N(k.Schema);var p=k.Parent is null?null:N(k.Parent);var n=N(k.Name);
        if(k.Kind==ObjectKind.Schema){yield return new("schema","",null,n);yield break;}
        if(k.Kind==ObjectKind.Column){yield return new("column",s,p,n);yield break;}
        if(engine==Engine.PostgreSql)
        {
            if(k.Kind is ObjectKind.Table or ObjectKind.View or ObjectKind.Sequence or ObjectKind.Index)yield return new("relation",s,null,n);
            if(k.Kind is ObjectKind.Table or ObjectKind.View or ObjectKind.Type)yield return new("type",s,null,n);
            if(k.Kind==ObjectKind.Constraint)yield return new("constraint",s,p,n);
            yield break;
        }
        if(k.Kind is ObjectKind.Table or ObjectKind.View or ObjectKind.Constraint or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger or ObjectKind.Sequence)
            yield return new("object",s,null,n);
        else if(k.Kind==ObjectKind.Index)yield return new("index",s,p,n);
    }
    private static Dictionary<string,T> Unique<T>(IEnumerable<T> items,Func<T,string> id,string code)
    {
        var result=new Dictionary<string,T>(IdComparer);
        foreach(var item in items)if(!result.TryAdd(id(item),item))throw Block(code,"Duplicate observed schema graph identity");
        return result;
    }
    private static ImmutableArray<OrdinarySchemaMember> SortGraph(Dictionary<string,OrdinarySchemaMember> members)
    {
        var incoming=members.ToDictionary(x=>x.Key,x=>x.Value.Dependencies.Length,IdComparer);
        var outgoing=members.Keys.ToDictionary(x=>x,x=>new List<string>(),IdComparer);
        foreach(var (id,n) in members)
            foreach(var dep in n.Dependencies)
            {
                if(!members.ContainsKey(dep))throw Block("schema_graph_dependency_unobserved","A graph dependency is missing from the typed source inventory: "+dep);
                outgoing[dep].Add(id);
            }
        var ready=new SortedSet<string>(Comparer<string>.Create((a,b)=>{
            var cmp=Stage(members[a].Kind).CompareTo(Stage(members[b].Kind));return cmp==0?IdComparer.Compare(a,b):cmp;}));
        foreach(var (id,count) in incoming)if(count==0)ready.Add(id);
        var ordered=ImmutableArray.CreateBuilder<OrdinarySchemaMember>(members.Count);
        while(ready.Count>0)
        {
            var id=ready.Min!;ready.Remove(id);ordered.Add(members[id]);
            foreach(var child in outgoing[id])if(--incoming[child]==0)ready.Add(child);
        }
        if(ordered.Count!=members.Count)throw Block("schema_graph_cycle","The typed dependency graph contains a cycle; no partial plan was produced");
        return ordered.MoveToImmutable();
    }
    private static HashSet<string> Ancestors(string id,Dictionary<string,OrdinarySchemaMember> members)
    {
        var found=new HashSet<string>(IdComparer);var todo=new Stack<string>(members[id].Dependencies);
        while(todo.TryPop(out var dep))if(found.Add(dep))foreach(var edge in members[dep].Dependencies)todo.Push(edge);
        return found;
    }
    private static string ComparisonDigest(ComparisonReport report)=>ModelJson.Hash(ModelJson.Serialize(new{
        report.Engine,report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
        Coverage=report.CoverageLimits.Order(IdComparer),
        Differences=report.Differences.OrderBy(d=>d.Id,IdComparer).Select(d=>d with{Dependencies=d.Dependencies.Order(IdComparer).ToImmutableArray(),Risks=d.Risks.Order().ToImmutableArray()})
    }));

    // Inspect returns collisions explicitly, but it is not a claim of complete
    // native visibility. Whole-schema composition requires every source ordinary
    // member and refuses nonordinary objects in that namespace (ACL/permission
    // metadata is deliberately not an executable node and remains with provider).
    public static ImmutableArray<OrdinarySchemaNode> Inspect(ComparisonReport report,ObjectKey schema,IEnumerable<OrdinarySchemaMember> members,bool wholeSchema=false)
    {
        if(!Enum.IsDefined(report.Engine)||report.Source.Engine!=report.Engine||report.Target.Engine!=report.Engine)
            throw Block("cross_engine","A schema graph requires matching source, destination and report engines");
        if(schema.Kind!=ObjectKind.Schema||schema.Parent is not null||schema.Schema!=schema.Name||!Safe(schema.Name))
            throw Block("schema_graph_scope","Select exactly one observed schema");
        var source=Unique(report.Source.Objects,o=>o.Id,"schema_graph_duplicate_catalog");
        var target=Unique(report.Target.Objects,o=>o.Id,"schema_graph_duplicate_catalog");
        var differences=Unique(report.Differences,o=>o.Id,"schema_graph_duplicate_difference");
        var normalized=new List<OrdinarySchemaMember>();
        foreach(var m in members)
        {
            if(m is null||m.Key is null||!ValidKey(m)||m.Key.Schema!=schema.Name||m.Dependencies.IsDefault||m.Dependencies.Any(string.IsNullOrWhiteSpace)||m.Dependencies.Distinct(IdComparer).Count()!=m.Dependencies.Length)
                throw Block("schema_graph_member","Graph members must be unique typed objects of the selected schema with explicit edges");
            normalized.Add(m with{Dependencies=m.Dependencies.Order(IdComparer).ToImmutableArray()});
        }
        var all=Unique(normalized,n=>n.Key.Id,"schema_graph_duplicate_member");
        if(!all.TryGetValue(schema.Id,out var root)||root.Key!=schema||root.Kind!=OrdinarySchemaKind.Schema||root.Dependencies.Length!=0||all.Values.Count(n=>n.Kind==OrdinarySchemaKind.Schema)!=1)
            throw Block("schema_graph_scope","The selected schema node must occur once, with no parent dependency");
        // Conservative collision screen for same-schema aliases in SQL Server.
        var comparer=report.Engine==Engine.SqlServer?StringComparer.OrdinalIgnoreCase:IdComparer;
        if(wholeSchema)
            foreach(var o in source.Values.Where(x=>comparer.Equals(x.Key.Schema,schema.Name)))
                if(o.Key.Schema!=schema.Name||o.Key.Kind!=ObjectKind.Permission&&!all.ContainsKey(o.Id))
                    throw Block("schema_graph_incomplete_scope","The selected schema contains an unmodeled member: "+o.Key.Id);
        var ordered=SortGraph(all);
        var backingKeys=new HashSet<string>(IdComparer);
        foreach(var m in ordered)
        {
            var id=m.Key.Id;
            if(!source.TryGetValue(id,out var observed)||observed.Key!=m.Key||!observed.Supported||observed.Dependencies.IsDefault)
                throw Block("schema_graph_source_unobserved","The typed graph member has no eligible observed source definition: "+id);
            var ancestors=Ancestors(id,all);
            if(observed.Dependencies.Any(dep=>!ancestors.Contains(dep)))
                throw Block("schema_graph_dependency_omitted","The typed graph did not cover every observed source dependency: "+id);
            if(id!=schema.Id&&!ancestors.Contains(schema.Id))
                throw Block("schema_graph_disconnected","A graph member is disconnected from its selected schema: "+id);
            if(m.Key.Parent is { } parent)
            {
                var pid=new ObjectKey(ObjectKind.Table,schema.Name,parent).Id;
                if(!all.TryGetValue(pid,out var table)||table.Kind!=OrdinarySchemaKind.Table||!ancestors.Contains(pid))
                    throw Block("schema_graph_parent","A graph member has no typed required parent table: "+id);
                if(m.Kind==OrdinarySchemaKind.BackingIndex)
                {
                    var backing=m.Dependencies.Where(d=>all[d].Kind is OrdinarySchemaKind.PrimaryKey or OrdinarySchemaKind.UniqueConstraint).ToArray();
                    if(backing.Length!=1||all[backing[0]].Key.Parent!=parent||!backingKeys.Add(backing[0]))
                        throw Block("schema_graph_backing_index","A backing index must belong to one distinct typed key constraint on its parent table");
                }
            }
        }
        var sourceSlots=new Dictionary<Slot,HashSet<string>>();
        foreach(var o in source.Values)
            foreach(var slot in Slots(report.Engine,o.Key))
            {
                if(!sourceSlots.TryGetValue(slot,out var ids))sourceSlots[slot]=ids=new(IdComparer);
                ids.Add(o.Id);
            }
        foreach(var m in ordered)
            foreach(var slot in Slots(report.Engine,m.Key))
                if(sourceSlots[slot].Any(id=>id!=m.Key.Id))
                    throw Block("schema_graph_source_collision","Typed source member shares an engine namespace slot with another observed source object");
        var targetSlots=new Dictionary<Slot,HashSet<string>>();
        foreach(var o in target.Values)
            foreach(var slot in Slots(report.Engine,o.Key))
            {
                if(!targetSlots.TryGetValue(slot,out var ids))targetSlots[slot]=ids=new(IdComparer);
                ids.Add(o.Id);
            }
        var inventory=ImmutableArray.CreateBuilder<OrdinarySchemaNode>(ordered.Length);
        var states=new Dictionary<string,OrdinarySchemaState>(IdComparer);
        foreach(var m in ordered)
        {
            var a=source[m.Key.Id];target.TryGetValue(a.Id,out var b);differences.TryGetValue(a.Id,out var diff);
            var nameCollision=Slots(report.Engine,m.Key).Any(slot=>targetSlots.TryGetValue(slot,out var ids)&&ids.Any(id=>id!=a.Id));
            var equal=b is not null&&b.Key==a.Key&&b.Supported&&a.Definition==b.Definition&&!b.Dependencies.IsDefault&&a.Dependencies.ToHashSet(IdComparer).SetEquals(b.Dependencies)&&diff is null;
            var absent=b is null&&(diff is null||diff.Key==a.Key&&diff.Action==ChangeAction.Add&&diff.TargetDefinition is null);
            // An observed equal child cannot have an absent or conflicting
            // required parent/backing dependency. Such contradictory catalog
            // coverage is collision/indeterminate, not an executable repair.
            var state=nameCollision?OrdinarySchemaState.Collision:equal&&m.Dependencies.All(d=>states[d]==OrdinarySchemaState.Equivalent)?OrdinarySchemaState.Equivalent:absent?OrdinarySchemaState.Absent:OrdinarySchemaState.Collision;
            states.Add(a.Id,state);
            inventory.Add(new(m.Kind,m.Key,state,ModelJson.Hash(a.Definition),m.Dependencies));
        }
        return inventory.MoveToImmutable();
    }

    // wholeSchema binds one selected schema root to its complete typed member
    // group, rather than pretending those atomic components were independent
    // generic dependencies. It is a scope flag supplied by the caller after
    // explicit whole-schema review, not a native qualification flag.
    public static OrdinarySchemaGraphPlan Build(ComparisonReport report,SelectionRequest request,ObjectKey schema,IEnumerable<OrdinarySchemaMember> members,bool wholeSchema=false)
    {
        Planning.ValidateFingerprints(report,request);
        if(request.ObjectIds.IsDefaultOrEmpty)throw Block("empty_selection","Select at least one schema graph difference");
        if(request.ObjectIds.Any(string.IsNullOrWhiteSpace)||request.AllowDestructive)
            throw Block("schema_graph_selection","Only non-destructive typed schema operations are supported");
        var requested=request.ObjectIds.Distinct(IdComparer).Order(IdComparer).ToImmutableArray();
        if(wholeSchema&&!requested.SequenceEqual([schema.Id]))
            throw Block("schema_graph_selection","Whole-schema review requires the one explicit schema root");
        var inventory=Inspect(report,schema,members,wholeSchema);
        var all=inventory.ToDictionary(n=>n.Id,IdComparer);
        if(requested.Any(id=>!all.ContainsKey(id)))throw Block("unknown_difference","Selection is not a member of the typed schema graph");
        var selected=new HashSet<string>(IdComparer);var todo=new Stack<string>(wholeSchema?all.Keys:requested);
        while(todo.TryPop(out var id))
        {
            if(!selected.Add(id))continue;
            var n=all[id];
            if(n.State==OrdinarySchemaState.Collision)throw Block("schema_graph_collision","An included target member conflicts with the observed source: "+id);
            foreach(var dep in n.Dependencies)todo.Push(dep);
            // CREATE TABLE must include every observed physical column. Do not
            // silently leave a missing column out of a reviewed table creation.
            if(n.Kind==OrdinarySchemaKind.Table&&n.State==OrdinarySchemaState.Absent)
            {
                var columns=report.Source.Objects.Where(c=>c.Key.Kind==ObjectKind.Column&&c.Key.Schema==schema.Name&&c.Key.Parent==n.Key.Name).ToArray();
                if(columns.Length==0||columns.Any(c=>!all.TryGetValue(c.Id,out var typed)||typed.Kind!=OrdinarySchemaKind.Column))
                    throw Block("schema_graph_incomplete_table","Every observed physical column of a new table must be included in its typed graph");
                foreach(var c in columns)todo.Push(c.Id);
            }
            // An included absent constraint owns its backing index; it is
            // evidence/component of the same command, never autonomous SQL.
            if(n.Kind is OrdinarySchemaKind.PrimaryKey or OrdinarySchemaKind.UniqueConstraint&&n.State==OrdinarySchemaState.Absent)
                foreach(var c in inventory.Where(c=>c.Kind==OrdinarySchemaKind.BackingIndex&&c.Dependencies.Contains(id)))todo.Push(c.Id);
        }
        var closure=selected.Order(IdComparer).ToImmutableArray();
        var added=closure.Except(requested,IdComparer).Order(IdComparer).ToImmutableArray();
        if(!wholeSchema&&!request.IncludeDependencies&&added.Any(id=>all[id].State==OrdinarySchemaState.Absent))
            throw Block("dependencies_required","The selection requires additional absent graph members; review them explicitly before proceeding");
        var ordered=inventory.Where(n=>selected.Contains(n.Id)).ToImmutableArray();
        if(!ordered.Any(n=>n.State==OrdinarySchemaState.Absent))throw Block("schema_graph_no_changes","All included graph objects already match the observed destination");
        return new(report.Engine,schema,report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,
            requested,closure,added,ordered,inventory,wholeSchema,request.IncludeDependencies,request.AllowDestructive,ComparisonDigest(report));
    }
}
