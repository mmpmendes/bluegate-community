using System.Collections.Immutable;

namespace DbCompare.Core;

public enum OrdinaryTableAtomicKind { PostgreSqlOwnedSequence, PostgreSqlInlineDefault, PostgreSqlKeyBackingIndex }
public sealed record OrdinaryTableAtomicComponent(OrdinaryTableAtomicKind Kind,ObjectKey Owner,ObjectKey? Component,
    string? ObservedDefinitionSha256)
{
    // Even observed logical definitions do not prove the native ownership,
    // dependency edges, exact text deparser, or absence in the target catalog.
    public bool RequiresNativeEvidence=>true;
}
public sealed record OrdinaryTableObservedComponent(ObjectKey Key,string DefinitionSha256,bool CatalogSupported,
    OrdinarySchemaState State,ImmutableArray<string> Dependencies);
public sealed record OrdinaryTableScopedReview(Engine Engine,ObjectKey Table,EndpointIdentity Source,EndpointIdentity Target,
    string SourceFingerprint,string TargetFingerprint,string SpecSha256,string ReviewSha256,ImmutableArray<string> Requested,
    bool IncludeDependencies,ImmutableArray<OrdinaryTableObservedComponent> Components,ImmutableArray<OrdinaryTableAtomicComponent> AtomicComponents,
    ImmutableArray<OrdinarySchemaNode> OrdinaryGraph)
{
    // A structural/catalog-only binding. No script or provider authorization.
    public bool CanApply=>false;
}

// Bind the provider's already parsed typed specification to the exact review
// and its observed scope. No parsing of provider SQL, synthetic normalization
// of native definitions, or claim of full physical namespace/dependency proof.
public static class OrdinaryTableScopeReview
{
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static PlanBlockedException Block(string code,string message)=>new(code,message);
    private static Dictionary<string,T> Unique<T>(IEnumerable<T> items,Func<T,string> id)
    {
        var result=new Dictionary<string,T>(Ordinal);
        foreach(var item in items)
            if(!result.TryAdd(id(item),item))throw Block("ordinary_table_scope_inventory","Duplicate observed identity.");
        return result;
    }
    private static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        !a.Dependencies.IsDefault&&!b.Dependencies.IsDefault&&a.Dependencies.Order(Ordinal).SequenceEqual(b.Dependencies.Order(Ordinal));
    private static bool EndpointValid(EndpointIdentity? e)=>e is not null&&!string.IsNullOrWhiteSpace(e.Server)&&!string.IsNullOrWhiteSpace(e.Database)&&
        !e.Server.Any(char.IsControl)&&!e.Database.Any(char.IsControl);
    private static OrdinaryTableObservedComponent Observed(CatalogObject o,OrdinarySchemaState state)=>new(o.Key,ModelJson.Hash(o.Definition),o.Supported,state,o.Dependencies.Order(Ordinal).ToImmutableArray());

    public static OrdinaryTableScopedReview Bind(ComparisonReport report,SelectionRequest request,OrdinaryTableSpec input)
    {
        var spec=OrdinaryTableContract.Validate(input);var engine=spec.Engine;var t=spec.Table;var schema=new ObjectKey(ObjectKind.Schema,t.Schema,t.Schema);
        if(report.Engine!=engine||report.Source.Engine!=engine||report.Target.Engine!=engine)
            throw Block("cross_engine","Typed table and catalog engines must agree.");
        Planning.ValidateFingerprints(report,request);
        if(!EndpointValid(report.SourceEndpoint)||!EndpointValid(report.TargetEndpoint)||report.SourceEndpoint==report.TargetEndpoint)
            throw Block("ordinary_table_scope_endpoint","Distinct observed source and destination endpoints are required.");
        if(request.ObjectIds.IsDefault||!request.ObjectIds.SequenceEqual([t.Id])||request.AllowDestructive)
            throw Block("ordinary_table_scope_selection","Select exactly the whole new table, not component IDs, additional tables, or destructive changes.");
        if(report.Source.Objects.IsDefault||report.Target.Objects.IsDefault||report.Differences.IsDefault)
            throw Block("ordinary_table_scope_inventory","Observed catalogs and comparison are required.");
        var left=Unique(report.Source.Objects,o=>o.Id);var right=Unique(report.Target.Objects,o=>o.Id);
        var differences=Unique(report.Differences,d=>d.Id);
        if(!left.TryGetValue(schema.Id,out var ls)||!right.TryGetValue(schema.Id,out var rs)||!ls.Supported||!Same(ls,rs)||
            !ls.Dependencies.IsEmpty||differences.ContainsKey(schema.Id))
            throw Block("ordinary_table_scope_schema","The existing namespace must be observed equivalent.");
        if(right.ContainsKey(t.Id))throw Block("ordinary_table_scope_collision","The selected table already exists at destination.");
        if(!differences.TryGetValue(t.Id,out var selected)||selected.Key!=t)
            throw Block("ordinary_table_scope_selection","The new table must be explicitly present in the comparison.");
        var members=OrdinaryTableContract.Members(spec);
        var typed=members.ToDictionary(m=>m.Key.Id,Ordinal);
        var pgIdentity=spec.Columns.Where(c=>engine==Engine.PostgreSql&&c.Identity is not null).ToArray();
        var atomic=new List<OrdinaryTableAtomicComponent>();
        var required=typed.Keys.ToHashSet(Ordinal);var preserved=new HashSet<string>(Ordinal){schema.Id};
        var nativeOnly=new HashSet<string>(pgIdentity.Select(c=>c.Key.Id),Ordinal);
        var sequenceDeps=new Dictionary<string,HashSet<string>>(Ordinal);
        var permissionDeps=new Dictionary<string,string>(Ordinal);
        foreach(var c in pgIdentity)
        {
            var sequence=c.Identity!.Sequence!;
            if(!left.TryGetValue(sequence.Id,out var observed)||observed.Key!=sequence||observed.Supported)
                throw Block("ordinary_table_scope_atomic","An owned identity sequence must be separately present as native-only catalog inventory.");
            required.Add(sequence.Id);nativeOnly.Add(sequence.Id);
            sequenceDeps.Add(sequence.Id,new([schema.Id,t.Id,c.Key.Id],Ordinal));
            atomic.Add(new(OrdinaryTableAtomicKind.PostgreSqlOwnedSequence,c.Key,sequence,ModelJson.Hash(observed.Definition)));
        }
        if(engine==Engine.PostgreSql)
        {
            foreach(var c in spec.Columns.Where(c=>c.Default is not null))
            {
                if(!left.TryGetValue(c.Key.Id,out var col))throw Block("ordinary_table_scope_inventory","The inline default column is not observed.");
                atomic.Add(new(OrdinaryTableAtomicKind.PostgreSqlInlineDefault,c.Key,null,ModelJson.Hash(col.Definition)));
            }
            foreach(var k in spec.Keys)
            {
                // The key owns the physical index. Do not invent a logical
                // catalog row when pg_constraint's backing index is omitted.
                var backing=k.BackingIndex??new ObjectKey(ObjectKind.Index,t.Schema,k.Key.Name,t.Name);
                if(left.ContainsKey(backing.Id)||right.ContainsKey(backing.Id))
                    throw Block("ordinary_table_scope_atomic","A PostgreSQL backing index is not a separate ordinary logical catalog member.");
                atomic.Add(new(OrdinaryTableAtomicKind.PostgreSqlKeyBackingIndex,k.Key,backing,null));
            }
            void Permission(ObjectKey parent,bool equivalent)
            {
                var p=new ObjectKey(ObjectKind.Permission,parent.Schema,parent.Kind+":"+parent.Name,parent.Parent);
                required.Add(p.Id);permissionDeps.Add(p.Id,parent.Id);nativeOnly.Add(p.Id);
                if(equivalent)preserved.Add(p.Id);
                if(!left.TryGetValue(p.Id,out var o)||o.Key!=p||o.Supported||o.Dependencies.IsDefault||!o.Dependencies.SequenceEqual([parent.Id]))
                    throw Block("ordinary_table_scope_permission","Required provider permission/owner inventory is absent.");
                if(equivalent&&(!right.TryGetValue(p.Id,out var b)||!Same(o,b)))
                    throw Block("ordinary_table_scope_permission","Existing namespace permission inventory is not equivalent.");
            }
            Permission(schema,true);Permission(t,false);
            foreach(var c in pgIdentity)Permission(c.Identity!.Sequence!,false);
        }
        var created=required.Except(preserved,Ordinal).ToHashSet(Ordinal);
        var comparer=engine==Engine.SqlServer?StringComparer.OrdinalIgnoreCase:Ordinal;
        bool LocalChild(CatalogObject o)=>comparer.Equals(o.Key.Schema,t.Schema)&&comparer.Equals(o.Key.Parent,t.Name);
        if(left.Values.Any(o=>LocalChild(o)&&!required.Contains(o.Id))||right.Values.Any(LocalChild)||
            created.Any(right.ContainsKey)||left.Values.Any(o=>!required.Contains(o.Id)&&o.Dependencies.Any(created.Contains))||
            right.Values.Any(o=>o.Dependencies.Any(created.Contains)))
            throw Block("ordinary_table_scope_collision","The scope contains an unselected child, an existing destination object, or an external incident dependency.");
        // Screen observed namespace aliases/collisions, including PG physical
        // key index names. Synthetic type/relation namespace completeness and
        // generated array names still require the real provider witness.
        var reserved=new List<ObjectKey>{t};
        reserved.AddRange(members.Where(m=>m.Kind is OrdinarySchemaKind.PrimaryKey or OrdinarySchemaKind.UniqueConstraint or OrdinarySchemaKind.Default or OrdinarySchemaKind.Check or OrdinarySchemaKind.Index or OrdinarySchemaKind.BackingIndex).Select(m=>m.Key));
        reserved.AddRange(atomic.Where(a=>a.Component is not null).Select(a=>a.Component!));
        bool Collision(ObjectKey x,ObjectKey y)
        {
            if(x==y||!comparer.Equals(x.Schema,y.Schema)||!comparer.Equals(x.Name,y.Name))return false;
            if(engine==Engine.SqlServer)
            {
                // The SQL Server catalog maps unsupported sys.objects kinds
                // (e.g. synonym SN) to Other with a native type in Parent.
                // They still occupy the schema-wide object namespace; absence
                // of an ordinary-kind match must not hide that collision.
                bool Global(ObjectKey k)=>k.Kind is ObjectKind.Table or ObjectKind.Constraint or ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger or ObjectKind.Sequence or ObjectKind.Other;
                return Global(x)&&Global(y)||x.Kind==ObjectKind.Index&&y.Kind==ObjectKind.Index&&comparer.Equals(x.Parent,y.Parent);
            }
            bool Relation(ObjectKey k)=>k.Kind is ObjectKind.Table or ObjectKind.View or ObjectKind.Index or ObjectKind.Sequence;
            return Relation(x)&&Relation(y)||x.Kind is ObjectKind.Table or ObjectKind.View&&y.Kind==ObjectKind.Type||
                y.Kind is ObjectKind.Table or ObjectKind.View&&x.Kind==ObjectKind.Type||
                x.Kind==ObjectKind.Constraint&&y.Kind==ObjectKind.Constraint&&comparer.Equals(x.Parent,y.Parent);
        }
        if(reserved.Any(x=>left.Values.Any(o=>Collision(x,o.Key))||right.Values.Any(o=>Collision(x,o.Key)||x==o.Key))||
            left.Values.Concat(right.Values).Any(o=>o.Key.Kind==ObjectKind.Schema&&o.Key!=schema&&comparer.Equals(o.Key.Name,schema.Name)))
            throw Block("ordinary_table_scope_collision","An observed namespace identity conflicts with a selected physical component.");
        // Bound exact local dependency directions from the typed structure
        // (SQL Server commonly reports only parent-table edges; stronger native
        // dependencies/owned-object relationships must be separately proved).
        HashSet<string> Ancestors(string id)
        {
            var found=new HashSet<string>(Ordinal);var pending=new Stack<string>(typed[id].Dependencies);
            while(pending.TryPop(out var p))if(found.Add(p))foreach(var dep in typed[p].Dependencies)pending.Push(dep);
            return found;
        }
        var observations=new List<OrdinaryTableObservedComponent>();
        foreach(var id in required.Order(Ordinal))
        {
            if(!left.TryGetValue(id,out var o)||o.Dependencies.IsDefault||o.Dependencies.Distinct(Ordinal).Count()!=o.Dependencies.Length||
                (!nativeOnly.Contains(id)&&!o.Supported))
                throw Block("ordinary_table_scope_inventory","The typed source component is missing or unsupported.");
            if(typed.TryGetValue(id,out var m))
            {
                var allowed=Ancestors(id);
                if(o.Key!=m.Key||o.Dependencies.Any(dep=>!allowed.Contains(dep))||
                    m.Kind!=OrdinarySchemaKind.Schema&&m.Kind!=OrdinarySchemaKind.Table&&
                    !o.Dependencies.Contains(t.Id)&&!(m.Kind==OrdinarySchemaKind.BackingIndex&&o.Dependencies.Any(allowed.Contains)))
                    throw Block("ordinary_table_scope_dependency","Observed component dependency is not represented by the local typed graph.");
            }
            else if(sequenceDeps.TryGetValue(id,out var allowed))
            {
                if(o.Dependencies.IsEmpty||o.Dependencies.Any(dep=>!allowed.Contains(dep)))
                    throw Block("ordinary_table_scope_dependency","Owned sequence has an unmodeled catalog dependency.");
            }
            else if(!permissionDeps.ContainsKey(id))throw Block("ordinary_table_scope_inventory","Unmodeled source metadata.");
            if(differences.TryGetValue(id,out var diff))
            {
                if(preserved.Contains(id)||diff.Key!=o.Key||diff.Action!=ChangeAction.Add||diff.TargetDefinition is not null||
                    diff.Dependencies.IsDefault||diff.Risks.IsDefault||diff.Risks.Contains(Risk.PossibleDataLoss)||diff.Dependencies.Any(dep=>!required.Contains(dep)))
                    throw Block("ordinary_table_scope_selection","A scoped difference is not a non-destructive local creation.");
            }
            observations.Add(Observed(o,preserved.Contains(id)?OrdinarySchemaState.Equivalent:OrdinarySchemaState.Absent));
        }
        if(differences.Values.Any(d=>!required.Contains(d.Id)&&d.Dependencies.Any(created.Contains)))
            throw Block("ordinary_table_scope_dependency","An unselected difference depends on the selected new table.");
        // Use the ordinary graph only when every real graph member is supported.
        // Never mark an unsupported identity component supported or synthesize a
        // Sequence node. Empty graph deliberately means separate native path.
        var graph=ImmutableArray<OrdinarySchemaNode>.Empty;
        if(members.All(m=>left[m.Key.Id].Supported))
        {
            graph=OrdinarySchemaGraph.Inspect(report,schema,members,wholeSchema:false);
            if(graph.Length!=members.Length||graph.Any(n=>n.State!=(preserved.Contains(n.Id)?OrdinarySchemaState.Equivalent:OrdinarySchemaState.Absent)))
                throw Block("ordinary_table_scope_collision","Ordinary graph did not reproduce observed table absence and equivalent schema.");
        }
        var orderedAtomic=atomic.OrderBy(a=>a.Kind).ThenBy(a=>a.Owner.Id,Ordinal).ToImmutableArray();
        var components=observations.ToImmutableArray();var specHash=OrdinaryTableContract.Digest(spec);
        var diffHash=ModelJson.Hash(ModelJson.Serialize(differences.Values.Where(d=>required.Contains(d.Id)).OrderBy(d=>d.Id,Ordinal)
            .Select(d=>d with{Dependencies=d.Dependencies.Order(Ordinal).ToImmutableArray(),Risks=d.Risks.Order().ToImmutableArray()})));
        var hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="ordinary_table_scope_v1",engine,t,report.SourceEndpoint,report.TargetEndpoint,
            report.SourceFingerprint,report.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,SpecSha256=specHash,Components=components,Atomic=orderedAtomic,Graph=graph,DiffSha256=diffHash}));
        return new(engine,t,report.SourceEndpoint!,report.TargetEndpoint!,report.SourceFingerprint,report.TargetFingerprint,specHash,hash,
            request.ObjectIds,request.IncludeDependencies,components,orderedAtomic,graph);
    }
}
