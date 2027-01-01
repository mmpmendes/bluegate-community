using System.Collections.Immutable;
using DbCompare.Core;

internal static class OrdinarySchemaGraphTests
{
    private static void Reject(string code,Action fn,Action<bool,string> check)
    {try{fn();}catch(PlanBlockedException e) when(e.Code==code){check(true,"schema graph refuses "+code);return;}throw new Exception("Expected schema graph block "+code);}
    internal static void Run(Action<bool,string> check)
    {
        foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
        {
            var schema=new ObjectKey(ObjectKind.Schema,"s","s");
            var members=new List<OrdinarySchemaMember>();var objects=new List<CatalogObject>();
            ObjectKey Add(OrdinarySchemaKind kind,ObjectKey key,ObjectKey[] deps,ObjectKey[]? observed=null)
            {members.Add(new(kind,key,deps.Select(x=>x.Id).ToImmutableArray()));objects.Add(new(key,"observed:"+kind+":"+key.DisplayName,true,null,(observed??deps).Select(x=>x.Id).ToImmutableArray()));return key;}
            Add(OrdinarySchemaKind.Schema,schema,[]);
            var parent=Add(OrdinarySchemaKind.Table,new(ObjectKind.Table,"s","parent"),[schema]);
            var pCol=Add(OrdinarySchemaKind.Column,new(ObjectKind.Column,"s","id","parent"),[parent]);
            var pk=Add(OrdinarySchemaKind.PrimaryKey,new(ObjectKind.Constraint,"s","pk_parent","parent"),[pCol],[parent]);
            var pkIx=Add(OrdinarySchemaKind.BackingIndex,new(ObjectKind.Index,"s","pk_parent","parent"),[pk],[parent]);
            var child=Add(OrdinarySchemaKind.Table,new(ObjectKind.Table,"s","child"),[schema]);
            var cCol=Add(OrdinarySchemaKind.Column,new(ObjectKind.Column,"s","id","child"),[child]);
            var unique=Add(OrdinarySchemaKind.UniqueConstraint,new(ObjectKind.Constraint,"s","uq_child","child"),[cCol],[child]);
            var uqIx=Add(OrdinarySchemaKind.BackingIndex,new(ObjectKind.Index,"s","uq_child","child"),[unique],[child]);
            var ix=Add(OrdinarySchemaKind.Index,new(ObjectKind.Index,"s","ix_child","child"),[cCol],[child]);
            var fk=Add(OrdinarySchemaKind.ForeignKey,new(ObjectKind.Constraint,"s","fk_child_parent","child"),[cCol,pCol,pk,pkIx],[child,parent]);
            var grand=Add(OrdinarySchemaKind.Table,new(ObjectKind.Table,"s","grand"),[schema]);
            var gCol=Add(OrdinarySchemaKind.Column,new(ObjectKind.Column,"s","id","grand"),[grand]);
            var fk2=Add(OrdinarySchemaKind.ForeignKey,new(ObjectKind.Constraint,"s","fk_grand_child","grand"),[gCol,cCol,unique,uqIx],[grand,child]);
            var perm=new CatalogObject(new(ObjectKind.Permission,"s","Schema:s"),"observed permissions",false,"metadata",[schema.Id]);objects.Add(perm);
            var source=CatalogSnapshot.Create(engine,objects,["observed; not native evidence"]);
            ComparisonReport Report(CatalogSnapshot src,IEnumerable<CatalogObject> dest)
            {
                var dst=CatalogSnapshot.Create(engine,dest,["observed; not native evidence"]);
                var map=dst.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
                return new(engine,src,dst,src.Objects.Where(o=>!map.TryGetValue(o.Id,out var b)||b.Definition!=o.Definition).Select(o=>new Difference(o.Id,o.Key,map.ContainsKey(o.Id)?ChangeAction.Change:ChangeAction.Add,o.Definition,map.TryGetValue(o.Id,out var b)?b.Definition:null,o.Supported,o.UnsupportedReason,o.Dependencies,[])).ToImmutableArray(),[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","db"));
            }
            var report=Report(source,[]);
            SelectionRequest Request(ComparisonReport r,params ObjectKey[] keys)=>new(r.SourceFingerprint,r.TargetFingerprint,keys.Select(k=>k.Id).ToImmutableArray(),SourceEndpoint:r.SourceEndpoint,TargetEndpoint:r.TargetEndpoint);
            var plan=OrdinarySchemaGraph.Build(report,Request(report,schema),schema,members,true);
            check(plan.Ordered.Length==members.Count&&plan.Ordered.All(n=>n.State==OrdinarySchemaState.Absent)&&!plan.CanApply&&plan.Requested.SequenceEqual([schema.Id]),engine+" complete catalog-only schema graph; permission not executable");
            var positions=plan.Ordered.Select((n,i)=>(n.Id,i)).ToDictionary(x=>x.Id,x=>x.i);
            check(plan.Ordered.All(n=>n.Dependencies.All(d=>positions[d]<positions[n.Id]))&&positions[pkIx.Id]<positions[fk.Id]&&positions[uqIx.Id]<positions[fk2.Id],engine+" FK chain respects typed backing keys and columns");
            var reversed=OrdinarySchemaGraph.Build(report with{Differences=report.Differences.Reverse().ToImmutableArray()},Request(report,schema),schema,members.AsEnumerable().Reverse().Select(m=>m with{Dependencies=m.Dependencies.Reverse().ToImmutableArray()}),true);
            check(plan.ReviewSha256==reversed.ReviewSha256&&plan.Ordered.Select(n=>n.Id).SequenceEqual(reversed.Ordered.Select(n=>n.Id)),engine+" stable order and digest across inventory/edge permutation");
            var existing=Report(source,objects.Where(o=>o.Id==schema.Id||o.Id==parent.Id||o.Id==pCol.Id||o.Id==pk.Id||o.Id==pkIx.Id||o.Id==perm.Id));
            var existingPlan=OrdinarySchemaGraph.Build(existing,Request(existing,schema),schema,members,true);
            check(existingPlan.Ordered.Single(n=>n.Id==schema.Id).State==OrdinarySchemaState.Equivalent&&existingPlan.Ordered.Single(n=>n.Id==parent.Id).State==OrdinarySchemaState.Equivalent&&existingPlan.Ordered.Single(n=>n.Id==child.Id).State==OrdinarySchemaState.Absent,engine+" existing equivalent schema and table, missing children classified separately");
            check(existingPlan.ReviewSha256!=plan.ReviewSha256,engine+" target identity/state changes bind review digest");
            Reject("dependencies_required",()=>OrdinarySchemaGraph.Build(report,Request(report,fk),schema,members),check);
            var partial=OrdinarySchemaGraph.Build(report,Request(report,fk) with{IncludeDependencies=true},schema,members);
            check(partial.Closure.Contains(pkIx.Id)&&partial.Closure.Contains(cCol.Id)&&!partial.Closure.Contains(ix.Id)&&!partial.Closure.Contains(grand.Id)&&!partial.Closure.Contains(fk2.Id),engine+" explicit closure includes necessary backing key/columns, excludes unrelated member");
            var existingChild=OrdinarySchemaGraph.Build(existing,Request(existing,child,cCol),schema,members);
            check(existingChild.AddedDependencies.SequenceEqual([schema.Id])&&existingChild.Ordered.Single(n=>n.Id==schema.Id).State==OrdinarySchemaState.Equivalent,engine+" equivalent parent dependency is observed without approving SQL");
            Reject("schema_graph_selection",()=>OrdinarySchemaGraph.Build(report,Request(report,child),schema,members,true),check);
            Reject("stale_comparison",()=>OrdinarySchemaGraph.Build(report,Request(report,schema) with{TargetFingerprint="stale"},schema,members,true),check);
            Reject("endpoint_changed",()=>OrdinarySchemaGraph.Build(report,Request(report,schema) with{TargetEndpoint=new("other","db")},schema,members,true),check);
            Reject("schema_graph_selection",()=>OrdinarySchemaGraph.Build(report,Request(report,schema) with{AllowDestructive=true},schema,members,true),check);
            var collision=Report(source,[new CatalogObject(new(ObjectKind.View,"s","child"),"different object namespace",true,null,[])]);
            check(OrdinarySchemaGraph.Inspect(collision,schema,members,true).Single(n=>n.Id==child.Id).State==OrdinarySchemaState.Collision,engine+" observed same-name different-object namespace conflict classified collision");
            Reject("schema_graph_collision",()=>OrdinarySchemaGraph.Build(collision,Request(collision,schema),schema,members,true),check);
            var changed=Report(source,[objects.Single(o=>o.Id==schema.Id),objects.Single(o=>o.Id==child.Id) with{Definition="different existing table"}]);
            Reject("schema_graph_collision",()=>OrdinarySchemaGraph.Build(changed,Request(changed,schema),schema,members,true),check);
            var orphanedTarget=Report(source,[objects.Single(o=>o.Id==schema.Id),objects.Single(o=>o.Id==pkIx.Id)]);
            check(OrdinarySchemaGraph.Inspect(orphanedTarget,schema,members,true).Single(n=>n.Id==pkIx.Id).State==OrdinarySchemaState.Collision,engine+" contradictory equivalent backing index without its constraint is not accepted");
            Reject("schema_graph_collision",()=>OrdinarySchemaGraph.Build(orphanedTarget,Request(orphanedTarget,schema),schema,members,true),check);
            var unknown=Report(CatalogSnapshot.Create(engine,objects.Append(new CatalogObject(new(ObjectKind.View,"s","unmodeled"),"unsupported",false,"not scoped",[schema.Id])),[]),[]);
            Reject("schema_graph_incomplete_scope",()=>OrdinarySchemaGraph.Build(unknown,Request(unknown,schema),schema,members,true),check);
            Reject("schema_graph_incomplete_scope",()=>OrdinarySchemaGraph.Build(report,Request(report,schema),schema,members.Where(n=>n.Key!=ix),true),check);
            Reject("schema_graph_incomplete_table",()=>OrdinarySchemaGraph.Build(report,Request(report,parent) with{IncludeDependencies=true},schema,members.Where(n=>n.Key==schema||n.Key==parent)),check);
            Reject("schema_graph_duplicate_member",()=>OrdinarySchemaGraph.Build(report,Request(report,schema),schema,members.Append(members[0]),true),check);
            Reject("schema_graph_dependency_unobserved",()=>OrdinarySchemaGraph.Build(report,Request(report,schema),schema,members.Select(n=>n.Key==fk?n with{Dependencies=["unobserved"]}:n),true),check);
            Reject("schema_graph_dependency_omitted",()=>OrdinarySchemaGraph.Build(report,Request(report,schema),schema,members.Select(n=>n.Key==fk?n with{Dependencies=[cCol.Id]}:n),true),check);
            Reject("schema_graph_cycle",()=>OrdinarySchemaGraph.Build(report,Request(report,schema),schema,members.Select(n=>n.Key==parent?n with{Dependencies=[schema.Id,fk.Id]}:n),true),check);
            var disconnectedSource=CatalogSnapshot.Create(engine,objects.Select(o=>o.Id==grand.Id?o with{Dependencies=[]}:o),[]);
            var disconnected=Report(disconnectedSource,[]);
            Reject("schema_graph_disconnected",()=>OrdinarySchemaGraph.Build(disconnected,Request(disconnected,schema),schema,members.Select(n=>n.Key==grand?n with{Dependencies=[]}:n),true),check);
            var duplicateBacking=new ObjectKey(ObjectKind.Index,"s","other_backing","parent");
            var duplicateSource=CatalogSnapshot.Create(engine,objects.Append(new CatalogObject(duplicateBacking,"unexpected index",true,null,[parent.Id])),[]);
            var duplicate=Report(duplicateSource,[]);
            Reject("schema_graph_backing_index",()=>OrdinarySchemaGraph.Build(duplicate,Request(duplicate,schema),schema,members.Append(new OrdinarySchemaMember(OrdinarySchemaKind.BackingIndex,duplicateBacking,[pk.Id])),true),check);
            var equal=Report(source,objects);
            Reject("schema_graph_no_changes",()=>OrdinarySchemaGraph.Build(equal,Request(equal,schema),schema,members,true),check);
            if(engine==Engine.SqlServer)
            {
                var alias=Report(source,[new CatalogObject(new(ObjectKind.Schema,"S","S"),"case-folded schema",true,null,[])]);
                Reject("schema_graph_collision",()=>OrdinarySchemaGraph.Build(alias,Request(alias,schema),schema,members,true),check);
            }
            else
            {
                var alias=Report(source,[new CatalogObject(new(ObjectKind.Schema,"S","S"),"distinct quoted schema",true,null,[])]);
                check(OrdinarySchemaGraph.Build(alias,Request(alias,schema),schema,members,true).Ordered.Single(n=>n.Id==schema.Id).State==OrdinarySchemaState.Absent,"PostgreSQL case-sensitive quoted schemas remain distinct in observed graph");
            }
        }
    }
}
