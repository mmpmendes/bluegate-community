using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

public sealed record SimpleConstraintExecution(string Sql,ImmutableArray<ObjectKey> Tables,ImmutableArray<CatalogObject> Expected);

// Reconstruct the exact reviewed script from the same restricted typed
// candidates; no arbitrary ALTER SQL can enter the execution policy.
public static class SqlServerSimpleConstraintApply
{
    private static bool Version(CatalogSnapshot snapshot)=>snapshot.CoverageLimits.Any(x=>x is "SQL Server catalog major version: 16" or "SQL Server catalog major version: 17");
    private static JsonArray? KnownArray(JsonObject root,string property)=>!root.ContainsKey(property)?null:root[property] is null?new JsonArray():root[property] as JsonArray;
    public static SimpleConstraintExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.TargetEndpoint is null||plan.Included.Length==0||
            !Version(report.Source)||!Version(report.Target)||plan.Changes.Any(c=>c.Key.Kind!=ObjectKind.Constraint||c.Action!=ChangeAction.Add)||
            !plan.Changes.Select(c=>c.Id).ToHashSet(StringComparer.Ordinal).SetEquals(plan.Included))return null;
        var candidates=SqlServerConstraintExport.Build(report.Source,report.Target);
        if(plan.Included.Any(id=>!candidates.TryGetValue(id,out var m)||m.AutoConstraintTable is null||m.Dependencies.Length!=0))return null;
        if(plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,candidates))return null;
        var source=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var target=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        if(plan.Included.Length!=1&&plan.Included.Any(id=>source.TryGetValue(id,out var o)&&SqlServerConstraintExport.IsArithmeticCheck(o)))return null;
        var expected=new Dictionary<string,CatalogObject>(StringComparer.Ordinal);
        var selected=plan.Included.Order(StringComparer.Ordinal).ToArray();
        var changedTables=selected.Select(id=>candidates[id].AutoConstraintTable!).Distinct().ToArray();
        var lockedTables=changedTables.ToHashSet();
        try
        {
            foreach(var table in changedTables)
            {
                if(!source.TryGetValue(table.Id,out var a)||!target.TryGetValue(table.Id,out var b)||!a.Supported||!b.Supported)return null;
                var src=JsonNode.Parse(a.Definition)?.AsObject();var dst=JsonNode.Parse(b.Definition)?.AsObject();
                if(src is null||dst is null||KnownArray(src,"children") is not JsonArray sourceChildren||KnownArray(dst,"children") is not JsonArray targetChildren||
                    src["columns"] is not JsonArray sourceColumns||dst["columns"] is not JsonArray targetColumns||
                    KnownArray(src,"indexes") is not JsonArray sourceIndexes||KnownArray(dst,"indexes") is not JsonArray targetIndexes)return null;
                var added=new List<JsonNode>();var addedIndexes=new List<JsonNode>();
                foreach(var id in selected.Where(id=>candidates[id].AutoConstraintTable==table))
                {
                    if(!source.TryGetValue(id,out var constraint)||target.ContainsKey(id))return null;
                    var child=JsonNode.Parse(constraint.Definition);
                    if(child is null||!sourceChildren.Any(x=>JsonNode.DeepEquals(x,child)))return null;
                    added.Add(child);expected.Add(id,constraint);
                    if(child["type_desc"]?.GetValue<string>()=="DEFAULT_CONSTRAINT")
                    {
                        var column=child["constraintColumn"]?.GetValue<string>();if(column is null)return null;
                        var key=new ObjectKey(ObjectKind.Column,table.Schema,column,table.Name);
                        if(!source.TryGetValue(key.Id,out var sc)||!target.TryGetValue(key.Id,out var tc)||!sc.Supported||!tc.Supported)return null;
                        var si=sourceColumns.OfType<JsonObject>().SingleOrDefault(x=>x["name"]?.GetValue<string>()==column);
                        var ti=targetColumns.OfType<JsonObject>().SingleOrDefault(x=>x["name"]?.GetValue<string>()==column);
                        if(si is null||ti is null||ti["defaultDefinition"] is not null)return null;
                        var ix=targetColumns.IndexOf(ti);targetColumns[ix]=si.DeepClone();expected.Add(key.Id,sc);
                    }
                    else if(child["type_desc"]?.GetValue<string>() is "PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT")
                    {
                        var indexKey=new ObjectKey(ObjectKind.Index,table.Schema,constraint.Key.Name,table.Name);
                        if(!source.TryGetValue(indexKey.Id,out var ix)||target.ContainsKey(indexKey.Id)||!ix.Supported)return null;
                        var index=JsonNode.Parse(ix.Definition);
                        if(index is null||index["type_desc"]?.GetValue<string>()!="NONCLUSTERED"||!sourceIndexes.Any(x=>JsonNode.DeepEquals(x,index)))return null;
                        addedIndexes.Add(index);expected.Add(ix.Id,ix);
                    }
                    else if(child["type_desc"]?.GetValue<string>()=="FOREIGN_KEY_CONSTRAINT")
                    {
                        var rs=child["referenceSchema"]?.GetValue<string>();var rt=child["referenceTable"]?.GetValue<string>();
                        if(rs is null||rt is null||child["delete_referential_action_desc"]?.GetValue<string>()!="NO_ACTION"||child["update_referential_action_desc"]?.GetValue<string>()!="NO_ACTION")return null;
                        var reference=new ObjectKey(ObjectKind.Table,rs,rt);
                        if(!source.TryGetValue(reference.Id,out var ra)||!target.TryGetValue(reference.Id,out var rb)||!ra.Supported||!rb.Supported||ra.Definition!=rb.Definition)return null;
                        lockedTables.Add(reference);
                    }
                    else if(child["type_desc"]?.GetValue<string>()!="CHECK_CONSTRAINT")return null;
                }
                // Source catalog is canonically ordered. Retain exactly the
                // previously existing target children and the selected new ones.
                // If order/metadata or normalized duplicate identity is ambiguous,
                // refuse the execution spec rather than broadening the change.
                var retained=sourceChildren.Where(x=>targetChildren.Any(y=>JsonNode.DeepEquals(x,y))||added.Any(y=>JsonNode.DeepEquals(x,y))).ToArray();
                if(retained.Length!=targetChildren.Count+added.Count)return null;
                dst["children"]=new JsonArray(retained.Select(x=>x?.DeepClone()).ToArray());
                if(addedIndexes.Count!=0)
                {
                    var retainedIndexes=sourceIndexes.Where(x=>targetIndexes.Any(y=>JsonNode.DeepEquals(x,y))||addedIndexes.Any(y=>JsonNode.DeepEquals(x,y))).ToArray();
                    if(retainedIndexes.Length!=targetIndexes.Count+addedIndexes.Count)return null;
                    dst["indexes"]=new JsonArray(retainedIndexes.Select(x=>x?.DeepClone()).ToArray());
                }
                expected.Add(table.Id,b with {Definition=dst.ToJsonString()});
            }
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException){return null;}
        string Literal(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
        var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n"+
            string.Join("\n",selected.Select(id=>"EXEC sys.sp_executesql "+Literal(candidates[id].Sql)+";"));
        return new(sql,lockedTables.OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Name,StringComparer.Ordinal).ToImmutableArray(),expected.Values.OrderBy(o=>o.Id,StringComparer.Ordinal).ToImmutableArray());
    }
}
