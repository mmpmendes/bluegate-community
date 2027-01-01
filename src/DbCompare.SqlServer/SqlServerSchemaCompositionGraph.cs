using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Catalog-only proposal. There is deliberately no SQL, planner, route, or writer.
internal static class SqlServerSchemaCompositionGraph
{
    internal enum Kind { Schema, Table, Column, PrimaryKey, UniqueConstraint, BackingIndex, Index, ForeignKey }
    internal sealed record Node(Kind Kind, ObjectKey Key, string DefinitionHash, ImmutableArray<string> Dependencies);
    internal sealed record Proposal(ImmutableArray<Node> Nodes, ImmutableArray<string> Closure,
        string SourceFingerprint, string TargetFingerprint, string ReviewSha256)
    {
        internal bool NativeQualified => false;
    }
    private static string? S(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string p,bool v)=>n?[p] is JsonValue x&&x.TryGetValue<bool>(out var b)&&b==v;
    private static bool KnownNull(JsonObject n,string p)=>n.ContainsKey(p)&&n[p] is null;
    private static JsonArray? Array(JsonObject n,string p)=>!n.ContainsKey(p)?null:n[p] is null?new JsonArray():n[p] as JsonArray;
    private static bool Safe(string? s)=>!string.IsNullOrEmpty(s)&&!s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
    private static bool Equal(JsonNode? a,JsonNode? b)=>JsonNode.DeepEquals(a,b);

    internal static Proposal? Build(CatalogSnapshot source,CatalogSnapshot target,ObjectKey schemaKey)
        =>BuildForOwner(source,target,schemaKey,"dbo");

    // The new variable-shape proposal binds the catalog owner explicitly. The
    // previous dbo-only call and admitted writer remain unchanged.
    internal static Proposal? BuildForOwner(CatalogSnapshot source,CatalogSnapshot target,ObjectKey schemaKey,string expectedOwner,bool existingNamespace=false)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||schemaKey.Kind!=ObjectKind.Schema||schemaKey.Parent is not null||
                schemaKey.Name!=schemaKey.Schema||!Safe(schemaKey.Name)||!source.CoverageLimits.Contains("SQL Server catalog major version: 16")||
                !target.CoverageLimits.Contains("SQL Server catalog major version: 16"))return null;
            var group=source.Objects.Where(o=>string.Equals(o.Key.Schema,schemaKey.Name,StringComparison.OrdinalIgnoreCase)).ToArray();
            var targetGroup=target.Objects.Where(o=>string.Equals(o.Key.Schema,schemaKey.Name,StringComparison.OrdinalIgnoreCase)).ToArray();
            if((!existingNamespace&&targetGroup.Length!=0)||(existingNamespace&&targetGroup.All(o=>o.Key!=schemaKey))||
                group.Any(o=>o.Key.Schema!=schemaKey.Name||!o.Supported||!Safe(o.Key.Name)||o.Key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||
                    o.Key.Kind is not (ObjectKind.Schema or ObjectKind.Table or ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index)))return null;
            var all=group.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var ids=all.Keys.ToHashSet(StringComparer.Ordinal);
            // Existing namespace scope initially accepts complete equivalent
            // existing tables, not modifying an existing object piecemeal.
            // A target-only object within this namespace or a changed nested
            // definition is not silently dropped or recreated.
            if(existingNamespace&&targetGroup.Any(t=>!all.TryGetValue(t.Id,out var a)||a.Key!=t.Key||!t.Supported||
                a.Definition!=t.Definition||!a.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals(t.Dependencies)))return null;
            if(existingNamespace)
            {
                var present=targetGroup.Select(t=>t.Id).ToHashSet(StringComparer.Ordinal);
                foreach(var table in group.Where(o=>o.Key.Kind==ObjectKind.Table))
                    if(group.Where(o=>o.Key.Parent==table.Key.Name).Any(o=>present.Contains(o.Id)!=present.Contains(table.Id)))return null;
            }
            if(source.Objects.Concat(target.Objects).Where(o=>!ids.Contains(o.Id)).Any(o=>o.Dependencies.Any(ids.Contains)||
                o.Key.Kind is ObjectKind.Other or ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger or ObjectKind.Type))return null;
            var schema=group.SingleOrDefault(o=>o.Key==schemaKey);
            var tables=group.Where(o=>o.Key.Kind==ObjectKind.Table).OrderBy(o=>o.Id,StringComparer.Ordinal).ToArray();
            if(schema is null||!Safe(expectedOwner)||S(JsonNode.Parse(schema.Definition),"owner")!=expectedOwner||!schema.Dependencies.IsEmpty||
                group.Count(o=>o.Key.Kind==ObjectKind.Schema)!=1||tables.Length is <1 or >32||
                tables.Select(o=>o.Key.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=tables.Length)return null;
            var nodes=new List<Node>();var seen=new HashSet<string>(StringComparer.Ordinal);
            bool Add(Kind kind,CatalogObject o,params string[] deps)
            {
                if(!seen.Add(o.Id))return false;
                nodes.Add(new(kind,o.Key,ModelJson.Hash(o.Definition),deps.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray()));return true;
            }
            if(!Add(Kind.Schema,schema))return null;
            var tableData=new Dictionary<string,(CatalogObject Object,JsonObject Json,Dictionary<string,JsonObject> Columns)>();
            foreach(var table in tables)
            {
                if(table.Key.Parent is not null||table.Dependencies.Any(d=>d!=schema.Id)||JsonNode.Parse(table.Definition) is not JsonObject t||
                    Array(t,"children") is null||Array(t,"indexes") is null||t["columns"] is not JsonArray cols||cols.Count==0||cols.Count>1024)return null;
                // Reuse the unchanged table predicate on a clone with just the
                // two separately inventoried child arrays removed from its test.
                var shape=(JsonObject)t.DeepClone();shape["children"]=new JsonArray();shape["indexes"]=new JsonArray();
                if(!SqlServerSchemaCompositionDraft.TableShape(shape)||!Safe(S(t,"defaultTableFilegroup"))||
                    t["serverDefaultFillFactor"]?.GetValue<int>()!=0||!Add(Kind.Table,table,schema.Id))return null;
                var columns=new Dictionary<string,JsonObject>(StringComparer.Ordinal);
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int n=0;n<cols.Count;n++)
                {
                    if(cols[n] is not JsonObject c||S(c,"name") is not { } name||!Safe(name)||!names.Add(name)||
                        S(c,"typeName") is not { } type||!SqlServerSchemaCompositionDraft.ColumnShape(c,type)||
                        c["ordinal"]?.GetValue<int>()!=n+1||c["is_nullable"] is not JsonValue v||!v.TryGetValue<bool>(out _)||
                        !all.TryGetValue(new ObjectKey(ObjectKind.Column,schemaKey.Name,name,table.Key.Name).Id,out var co)||
                        !co.Dependencies.SequenceEqual([table.Id])||!Equal(c,JsonNode.Parse(co.Definition))||!Add(Kind.Column,co,table.Id))return null;
                    columns.Add(name,c);
                }
                tableData.Add(table.Id,(table,t,columns));
            }
            // Every child in the embedded inventory must match its separate
            // catalog object exactly and every object must be consumed once.
            var keys=new List<(CatalogObject Obj,JsonObject Json,CatalogObject Ix,JsonObject Index,string Table)>();
            var indexes=new List<(CatalogObject Obj,JsonObject Json,string Table)>();
            var foreign=new List<(CatalogObject Obj,JsonObject Json,string Table)>();
            var constraintNames=tables.Select(t=>t.Key.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var (tableId,data) in tableData)
            {
                var childNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var c in Array(data.Json,"children")!)
                {
                    if(c is not JsonObject child||S(child,"name") is not { } name||!Safe(name)||!childNames.Add(name)||!constraintNames.Add(name)||!KnownNull(child,"definition")||
                        !all.TryGetValue(new ObjectKey(ObjectKind.Constraint,schemaKey.Name,name,data.Object.Key.Name).Id,out var obj)||
                        !obj.Dependencies.SequenceEqual([tableId])||!Equal(child,JsonNode.Parse(obj.Definition)))return null;
                    var type=S(child,"type_desc");
                    if(type=="FOREIGN_KEY_CONSTRAINT")foreign.Add((obj,child,tableId));
                    else if(type is "PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT")
                    {
                        if(!all.TryGetValue(new ObjectKey(ObjectKind.Index,schemaKey.Name,name,data.Object.Key.Name).Id,out var ix)||
                            JsonNode.Parse(ix.Definition) is not JsonObject ij)return null;
                        keys.Add((obj,child,ix,ij,tableId));
                    }
                    else return null;
                }
                var indexNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var i in Array(data.Json,"indexes")!)
                {
                    if(i is not JsonObject index||S(index,"name") is not { } name||!Safe(name)||!indexNames.Add(name)||
                        !all.TryGetValue(new ObjectKey(ObjectKind.Index,schemaKey.Name,name,data.Object.Key.Name).Id,out var obj)||
                        !obj.Dependencies.SequenceEqual([tableId])||!Equal(index,JsonNode.Parse(obj.Definition)))return null;
                    indexes.Add((obj,index,tableId));
                }
                if(keys.Count(k=>k.Table==tableId&&S(k.Json,"type_desc")=="PRIMARY_KEY_CONSTRAINT")>1)return null;
            }
            foreach(var k in keys.OrderBy(x=>x.Obj.Id,StringComparer.Ordinal))
            {
                var data=tableData[k.Table];var pk=S(k.Json,"type_desc")=="PRIMARY_KEY_CONSTRAINT";
                var cols=SqlServerConstraintExport.OrderedKeys(k.Index);
                if(!indexes.Any(i=>i.Obj.Id==k.Ix.Id)||S(k.Index,"type_desc")!="NONCLUSTERED"||
                    !Flag(k.Index,"is_unique",true)||!Flag(k.Index,"is_primary_key",pk)||!Flag(k.Index,"is_unique_constraint",!pk)||
                    !Flag(k.Index,"is_disabled",false)||!Flag(k.Index,"has_filter",false)||!KnownNull(k.Index,"filter_definition")||
                    k.Index["serverDefaultFillFactor"]?.GetValue<int>()!=0||S(k.Index,"defaultFilegroup")!=S(data.Json,"defaultTableFilegroup")||
                    !SqlServerIndexExport.DefaultOptions(JsonSerializer.SerializeToElement(k.Index))||cols is null||
                    cols.Select(c=>S(c,"name")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=cols.Length||
                    cols.Any(c=>S(c,"name") is not { } n||!data.Columns.ContainsKey(n)||
                        c["is_descending_key"] is not JsonValue v||!v.TryGetValue<bool>(out _)||pk&&!Flag(data.Columns[n],"is_nullable",false)))return null;
                var keyDeps=new[]{k.Table}.Concat(cols.Select(c=>new ObjectKey(ObjectKind.Column,schemaKey.Name,S(c,"name")!,data.Object.Key.Name).Id)).ToArray();
                if(!Add(pk?Kind.PrimaryKey:Kind.UniqueConstraint,k.Obj,keyDeps)||!Add(Kind.BackingIndex,k.Ix,k.Obj.Id))return null;
            }
            foreach(var i in indexes.Where(i=>!seen.Contains(i.Obj.Id)).OrderBy(i=>i.Obj.Id,StringComparer.Ordinal))
            {
                var data=tableData[i.Table];var names=data.Columns.Keys.ToHashSet(StringComparer.Ordinal);
                var unique=Flag(i.Json,"is_unique",true);
                if(!SqlServerSimpleIndexApply.SimpleIndex(i.Json,names,S(data.Json,"defaultTableFilegroup")!,unique))return null;
                // Keep the first composed standalone unique class to one int key;
                // no claim that its existing-table automatic gate transfers here.
                if(unique&&(i.Json["columns"] is not JsonArray {Count:1} arr||S(data.Columns[S(arr[0],"name")!],"typeName")!="int"))return null;
                var indexDeps=new[]{i.Table}.Concat(i.Json["columns"]!.AsArray().Select(c=>new ObjectKey(ObjectKind.Column,schemaKey.Name,S(c,"name")!,data.Object.Key.Name).Id)).ToArray();
                if(!Add(Kind.Index,i.Obj,indexDeps))return null;
            }
            foreach(var f in foreign.OrderBy(x=>x.Obj.Id,StringComparer.Ordinal))
            {
                var d=tableData[f.Table];var j=f.Json;var rs=S(j,"referenceSchema");var rt=S(j,"referenceTable");var ri=S(j,"referenceIndex");
                if(!Flag(j,"is_disabled",false)||!Flag(j,"is_not_trusted",false)||!Flag(j,"fk_not_for_replication",false)||
                    S(j,"delete_referential_action_desc")!="NO_ACTION"||S(j,"update_referential_action_desc")!="NO_ACTION"||
                    rs!=schemaKey.Name||!Safe(rt)||!Safe(ri)||rt==d.Object.Key.Name||
                    !tableData.TryGetValue(new ObjectKey(ObjectKind.Table,rs!,rt!).Id,out var referenced))return null;
                var key=keys.SingleOrDefault(k=>k.Table==referenced.Object.Id&&k.Ix.Key.Name==ri);
                var standalone=indexes.SingleOrDefault(i=>i.Table==referenced.Object.Id&&i.Obj.Key.Name==ri&&
                    nodes.Any(n=>n.Kind==Kind.Index&&n.Key==i.Obj.Key)&&Flag(i.Json,"is_unique",true));
                var referenceIndex=key.Obj is not null?key.Index:standalone.Json;
                if(referenceIndex is null||SqlServerConstraintExport.OrderedKeys(referenceIndex) is not { } keyCols||j["fkColumns"] is not JsonArray pairs||pairs.Count!=keyCols.Length||pairs.Count==0)return null;
                var referenceId=key.Obj is not null?key.Obj.Id:standalone.Obj.Id;
                var backingId=key.Obj is not null?key.Ix.Id:standalone.Obj.Id;
                var dependencies=new List<string>{f.Table,referenced.Object.Id,referenceId,backingId};
                var parentNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int n=0;n<pairs.Count;n++)
                {
                    var p=S(pairs[n],"parentColumn");var r=S(pairs[n],"referenceColumn");
                    if(p is null||r is null||!parentNames.Add(p)||!d.Columns.TryGetValue(p,out var pc)||!referenced.Columns.TryGetValue(r,out var rc)||
                        r!=S(keyCols[n],"name")||new[]{"typeSchema","typeName","max_length","precision","scale","collation_name"}.Any(x=>!Equal(pc[x],rc[x])))return null;
                    dependencies.Add(new ObjectKey(ObjectKind.Column,schemaKey.Name,p,d.Object.Key.Name).Id);
                    dependencies.Add(new ObjectKey(ObjectKind.Column,schemaKey.Name,r,referenced.Object.Key.Name).Id);
                }
                if(!Add(Kind.ForeignKey,f.Obj,dependencies.ToArray()))return null;
            }
            if(!seen.SetEquals(ids))return null;
            // Stages are ordered, with stable order within each stage. The
            // backing index is evidence for its constraint, not another action.
            var ordered=nodes.OrderBy(n=>n.Kind switch {Kind.Schema=>0,Kind.Table=>1,Kind.Column=>2,Kind.PrimaryKey or Kind.UniqueConstraint or Kind.BackingIndex=>3,Kind.Index=>4,_=>5})
                .ThenBy(n=>n.Kind==Kind.BackingIndex?1:0).ThenBy(n=>n.Key.Id,StringComparer.Ordinal).ToImmutableArray();
            var closure=seen.Order(StringComparer.Ordinal).ToImmutableArray();
            var hash=ModelJson.Hash(ModelJson.Serialize(new{Source=source.Fingerprint,Target=target.Fingerprint,Nodes=ordered,Closure=closure}));
            return new(ordered,closure,source.Fingerprint,target.Fingerprint,hash);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException or NullReferenceException){return null;}
    }
}
