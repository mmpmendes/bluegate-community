using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

public sealed record SimpleIndexExecution(string Sql,ImmutableArray<ObjectKey> Tables,ImmutableArray<CatalogObject> Expected,bool RequireCoverageUnchanged=false);

// Narrow auto-apply subset of the existing manual index generator. Existing
// nonunique NC additions keep their original policy. A separate single
// standalone UNIQUE class requires a completely independent existing heap
// with one existing int key of explicitly known nullability, or exactly
// two distinct existing int keys both already NOT NULL. No row, ownership
// or grant is changed. Single-column nullable UNIQUE keeps its native
// one-NULL policy; compound uniqueness is on the ordered tuple.
// A native uniqueidentifier key is always single and ASC. The nullable
// form is enabled only for the explicit local lab.
// IGNORE_DUP_KEY always stays OFF.
public static class SqlServerSimpleIndexApply
{
    internal static string UniqueTableEvidence(ObjectKey key)=>"SQL Server 2022 independent UNIQUE index table context: "+key.Id;
    private static string? Text(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string p,bool v)=>n?[p] is JsonValue x&&x.TryGetValue<bool>(out var b)&&b==v;
    private static bool Zero(JsonNode? n,string p)=>n?[p] is JsonValue x&&x.TryGetValue<int>(out var i)&&i==0;
    private static bool Null(JsonObject o,string p)=>o.ContainsKey(p)&&o[p] is null;
    private static JsonArray? Known(JsonObject o,string p)=>!o.ContainsKey(p)?null:o[p] is null?new JsonArray():o[p] as JsonArray;
    private static bool Ordinary(JsonObject p,bool guidCandidate)
    {
        if(Text(p,"objectType")!="USER_TABLE"||!Zero(p,"temporal_type")||!Zero(p,"ledger_type")||
            !new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table",
                "has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed",
                "has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"}.All(n=>Flag(p,n,false))||
            !Flag(p,"uses_ansi_nulls",true)||Text(p,"lock_escalation_desc")!="TABLE"||!Zero(p,"text_in_row_limit")||!Zero(p,"durability")||
            string.IsNullOrWhiteSpace(Text(p,"databaseCollation"))||string.IsNullOrWhiteSpace(Text(p,"defaultTableFilegroup"))||!Zero(p,"serverDefaultFillFactor")||
            Known(p,"children") is not {Count:0}||p["columns"] is not JsonArray cols||cols.Count==0)return false;
        foreach(var c in cols)
        {
            if(c is not JsonObject col||Text(col,"typeSchema")!="sys"||(Text(col,"typeName") is not ("tinyint" or "smallint" or "int" or "bigint")&&!(guidCandidate&&Text(col,"typeName")=="uniqueidentifier"))||
                !new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"}.All(n=>Flag(col,n,false))||
                !new[]{"encryption_type","computedDefinition","defaultDefinition","collation_name"}.All(n=>Null(col,n))||!Zero(col,"generated_always_type")||!Zero(col,"xml_collection_id"))return false;
            var name=Text(col,"name");
            if(name is null||SqlServerAdapter.SafeColumnDefinition(new(new(ObjectKind.Column,"probe",name,"probe"),col.ToJsonString(),true,null,[]),false) is null)return false;
        }
        return true;
    }
    internal static bool SimpleIndex(JsonNode? node,IReadOnlySet<string> columns,string filegroup,bool unique=false)
    {
        if(node is not JsonObject i||Text(i,"type_desc")!="NONCLUSTERED"||Text(i,"name") is not {Length:>0}||
            !Flag(i,"is_unique",unique)||!new[]{"is_primary_key","is_unique_constraint","is_disabled","has_filter"}.All(n=>Flag(i,n,false))||
            !Null(i,"filter_definition")||!Zero(i,"serverDefaultFillFactor")||Text(i,"defaultFilegroup")!=filegroup||
            !SqlServerIndexExport.DefaultOptions(JsonSerializer.SerializeToElement(i))||i["columns"] is not JsonArray keys||keys.Count==0||(unique&&keys.Count is not (1 or 2)))return false;
        var names=new HashSet<string>(StringComparer.Ordinal);int ordinal=0;
        foreach(var c in keys.OrderBy(c=>c?["key_ordinal"]?.GetValue<int>()??0))
            if(Text(c,"name") is not { } name||!columns.Contains(name)||!names.Add(name)||!Flag(c,"is_included_column",false)||
                !Zero(c,"partition_ordinal")||c?["key_ordinal"]?.GetValue<int>()!=++ordinal||
                c?["is_descending_key"] is not JsonValue d||!d.TryGetValue<bool>(out var desc)||unique&&desc&&keys.Count!=1)return false;
        return true;
    }
    internal static bool IsAutomatic(CatalogSnapshot source,CatalogSnapshot target,CatalogObject index,CatalogObject src,CatalogObject dst) =>
        IsAutomaticCore(source,target,index,src,dst,false)||IsGuidCandidate(source,target,index,src,dst);

    // Native SQL Server 2022 GUID class: a single existing NOT NULL ASC key only.
    // Other GUID shapes cannot fall through to the earlier integer/nonunique policy.
    internal static bool IsGuidCandidate(CatalogSnapshot source,CatalogSnapshot target,CatalogObject index,CatalogObject src,CatalogObject dst) =>
        IsAutomaticCore(source,target,index,src,dst,true);

    internal static bool IsNullableGuidCandidate(CatalogSnapshot source,CatalogSnapshot target,CatalogObject index,CatalogObject src,CatalogObject dst) =>
        source.Engine==Engine.SqlServer&&target.Engine==Engine.SqlServer&&
        IsAutomaticCore(source,target,index,src,dst,guidCandidate:true,nullableGuid:true);

    private static bool IsAutomaticCore(CatalogSnapshot source,CatalogSnapshot target,CatalogObject index,CatalogObject src,CatalogObject dst,
        bool guidCandidate,bool nullableGuid=false)
    {
        try
        {
            if(!index.Supported||index.Key.Kind!=ObjectKind.Index||!src.Supported||!dst.Supported||src.Key!=dst.Key||
                JsonNode.Parse(src.Definition) is not JsonObject a||JsonNode.Parse(dst.Definition) is not JsonObject b||!Ordinary(a,guidCandidate)||!Ordinary(b,guidCandidate)||
                Known(a,"indexes") is not JsonArray ai||Known(b,"indexes") is not JsonArray bi)return false;
            var sk=new ObjectKey(ObjectKind.Schema,src.Key.Schema,src.Key.Schema);
            var sa=source.Objects.SingleOrDefault(o=>o.Id==sk.Id);var sb=target.Objects.SingleOrDefault(o=>o.Id==sk.Id);
            if(sa is null||sb is null||!sa.Supported||!sb.Supported||sa.Definition!=sb.Definition)return false;
            var filegroup=Text(a,"defaultTableFilegroup")!;var columnRows=(JsonArray)a["columns"]!;
            var columns=columnRows.Select(x=>Text(x,"name")!).ToHashSet(StringComparer.Ordinal);
            if(columns.Count!=columnRows.Count)return false;
            var candidate=JsonNode.Parse(index.Definition);var unique=Flag(candidate,"is_unique",true);
            if(guidCandidate&&!unique)return false;
            if(unique)
            {
                // Unique is not just a nonunique flag flip: allow only a
                // single selected standalone index on an otherwise untouched
                // heap, with one observed nullable or NOT NULL int key, or
                // two distinct existing NOT NULL int keys, and complete static
                // independence evidence. No other index or constraint is
                // allowed on either side, and ownership remains inherited.
                if(!source.CoverageLimits.Contains(UniqueTableEvidence(src.Key),StringComparer.Ordinal)||
                    !target.CoverageLimits.Contains(UniqueTableEvidence(dst.Key),StringComparer.Ordinal)||
                    !source.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                    !target.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                    Text(JsonNode.Parse(sa.Definition),"owner")!="dbo"||ai.Count!=1||bi.Count!=0||

                    !SimpleIndex(candidate,columns,filegroup,true))return false;
                var keys=candidate!["columns"]!.AsArray();
                // Single-column nullable remains the previously reviewed policy.
                // A compound key is admitted only when both columns are already
                // and explicitly NOT NULL on the equivalent tables. No NULL
                // policy extension or nullability modification is inferred.
                if(Text(candidate,"name")!=index.Key.Name)return false;
                var singleKey=keys.Count==1?Text(keys[0],"name"):null;
                if(guidCandidate&&(singleKey is null||!Flag(keys[0],"is_descending_key",false)||
                    !columnRows.Any(c=>Text(c,"name")==singleKey&&Text(c,"typeName")=="uniqueidentifier")))return false;
                foreach(var c in columnRows)
                {
                    if(Text(c,"typeSchema")!="sys")return false;
                    if(Text(c,"typeName")=="int")continue;
                    // Additional native types are restricted to the single selected key.
                    var nativeType=Text(c,"typeName");
                    var expectedNullable=nullableGuid&&nativeType=="uniqueidentifier";
                    if(singleKey is null||Text(c,"name")!=singleKey||!Flag(c,"is_nullable",expectedNullable))return false;
                    var shape=nativeType switch {"smallint"=>(2,5),"bigint"=>(8,19),"uniqueidentifier" when guidCandidate=>(16,0),_=>(0,0)};
                    if(shape.Item1==0||c?["max_length"]?.GetValue<int>()!=shape.Item1||
                        c?["precision"]?.GetValue<int>()!=shape.Item2||!Zero(c,"scale"))return false;
                }
                foreach(var k in keys)
                {
                    var key=columnRows.SingleOrDefault(c=>Text(c,"name")==Text(k,"name"));
                    if(key is null||!(Flag(key,"is_nullable",false)||keys.Count==1&&Flag(key,"is_nullable",true)))return false;
                    // DESC is enabled only for one already NOT NULL key.
                    // SQL Server has no separate NULL positioning syntax.
                    // The exporter emits the observed native key direction.
                    if(Flag(k,"is_descending_key",true)&&!Flag(key,"is_nullable",false))return false;
                }
            }
            else if(ai.Any(i=>!SimpleIndex(i,columns,filegroup))||bi.Any(i=>!SimpleIndex(i,columns,filegroup))||
                !bi.All(x=>ai.Any(y=>JsonNode.DeepEquals(x,y))))return false;
            if(!SimpleIndex(candidate,columns,filegroup,unique)||!ai.Any(x=>JsonNode.DeepEquals(x,candidate))||
                bi.Any(x=>string.Equals(Text(x,"name"),index.Key.Name,StringComparison.OrdinalIgnoreCase)))return false;
            foreach(var (snap,items) in new[]{(source,ai),(target,bi)})
            {
                var inventory=snap.Objects.Where(o=>o.Key.Kind==ObjectKind.Index&&o.Key.Schema==src.Key.Schema&&o.Key.Parent==src.Key.Name).ToArray();
                if(inventory.Length!=items.Count||inventory.Any(o=>!o.Supported||!items.Any(i=>JsonNode.DeepEquals(i,JsonNode.Parse(o.Definition)))))return false;
                // Refuse incoming/outgoing FK or unknown reference target.
                // This is essential for UNIQUE, which otherwise could have
                // acquired dependent FK semantics in the source.
                foreach(var constraint in snap.Objects.Where(o=>o.Key.Kind==ObjectKind.Constraint))
                {
                    var c=JsonNode.Parse(constraint.Definition);
                    var kind=Text(c,"type_desc");if(kind is null)return false;
                    if(kind=="FOREIGN_KEY_CONSTRAINT"&&(Text(c,"referenceSchema") is not { } rs||Text(c,"referenceTable") is not { } rt||
                        rs==src.Key.Schema&&rt==src.Key.Name||constraint.Key.Schema==src.Key.Schema&&constraint.Key.Parent==src.Key.Name))return false;
                }
            }
            a.Remove("indexes");b.Remove("indexes");return JsonNode.DeepEquals(a,b);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException){return false;}
    }

    private static bool Version(CatalogSnapshot snapshot)=>snapshot.CoverageLimits.Any(x=>x is "SQL Server catalog major version: 16" or "SQL Server catalog major version: 17");
    public static SimpleIndexExecution? Prepare(ExportPlan plan,ComparisonReport report) =>
        Prepare(plan,report,allowNullableGuidApply:true);

    public static SimpleIndexExecution? Prepare(ExportPlan plan,ComparisonReport report,bool allowNullableGuidApply)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||plan.TargetEndpoint is null||plan.Included.Length==0||
            !Version(report.Source)||!Version(report.Target)||plan.Changes.Any(c=>c.Key.Kind!=ObjectKind.Index||c.Action!=ChangeAction.Add)||
            !plan.Changes.Select(c=>c.Id).ToHashSet(StringComparer.Ordinal).SetEquals(plan.Included))return null;
        var candidates=SqlServerIndexExport.Build(report.Source,report.Target,allowNullableGuidApply);
        if(plan.Included.Any(id=>!candidates.TryGetValue(id,out var c)||c.AutoIndexTable is null||c.Dependencies.Length!=0))return null;
        var unique=plan.Included.Any(id=>candidates[id].AutoUniqueIndex);
        if(unique&&(plan.Included.Length!=1||plan.Requested.Length!=1||plan.Requested[0]!=plan.Included[0]||
            !plan.AddedDependencies.IsEmpty||plan.Changes.Length!=1||plan.Changes[0].Id!=plan.Included[0]))return null;
        var nullableGuid=unique&&candidates[plan.Included[0]].AutoUniqueIndexGuid&&candidates[plan.Included[0]].AutoUniqueIndexNullable;
        if(nullableGuid&&(plan.SourceEndpoint is null||plan.SourceEndpoint==plan.TargetEndpoint||
            !plan.Changes[0].Dependencies.IsEmpty||plan.Changes[0].Risks.Contains(Risk.PossibleDataLoss)))return null;
        if(plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,candidates))return null;
        var selected=plan.Included.Order(StringComparer.Ordinal).ToArray();
        var source=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var target=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        if(nullableGuid&&plan.Changes[0].Key!=source[selected[0]].Key)return null;
        var tables=selected.Select(id=>candidates[id].AutoIndexTable!).Distinct().OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Name,StringComparer.Ordinal).ToImmutableArray();
        var expected=new Dictionary<string,CatalogObject>(StringComparer.Ordinal);
        try
        {
            foreach(var table in tables)
            {
                var a=JsonNode.Parse(source[table.Id].Definition)?.AsObject();var b=JsonNode.Parse(target[table.Id].Definition)?.AsObject();
                if(a is null||b is null||Known(a,"indexes") is not JsonArray ai||Known(b,"indexes") is not JsonArray bi)return null;
                var add=selected.Where(id=>candidates[id].AutoIndexTable==table).Select(id=>source[id]).ToArray();
                if(add.Length==0||add.Any(x=>target.ContainsKey(x.Id)))return null;
                var newIndexes=add.Select(o=>JsonNode.Parse(o.Definition)).ToArray();
                var exact=ai.Where(i=>bi.Any(j=>JsonNode.DeepEquals(i,j))||newIndexes.Any(j=>JsonNode.DeepEquals(i,j))).ToArray();
                if(exact.Length!=bi.Count+add.Length)return null;
                b["indexes"]=new JsonArray(exact.Select(i=>i?.DeepClone()).ToArray());
                expected.Add(table.Id,target[table.Id] with {Definition=b.ToJsonString()});
                foreach(var index in add)expected.Add(index.Id,index);
            }
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException){return null;}
        string Literal(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
        var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n"+
            string.Join("\n",selected.Select(id=>"EXEC sys.sp_executesql "+Literal(candidates[id].Sql)+";"));
        return new(sql,tables,expected.Values.OrderBy(o=>o.Id,StringComparer.Ordinal).ToImmutableArray(),RequireCoverageUnchanged:unique);
    }
}
