using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal static class SqlServerIndexExport
{
    internal static bool DefaultOptions(JsonElement i)
    {
        bool Flag(string n,bool expected)=>i.TryGetProperty(n,out var v)&&v.ValueKind is JsonValueKind.True or JsonValueKind.False&&v.GetBoolean()==expected;
        return Flag("is_hypothetical",false)&&Flag("is_padded",false)&&i.GetProperty("fill_factor").GetInt32()==0&&Flag("ignore_dup_key",false)&&
            Flag("allow_row_locks",true)&&Flag("allow_page_locks",true)&&Flag("optimize_for_sequential_key",false)&&Flag("stats_no_recompute",false)&&Flag("stats_incremental",false)&&
            i.GetProperty("defaultFilegroup").ValueKind==JsonValueKind.String&&i.GetProperty("partitionCount").GetInt32()==1&&Flag("compressed",false);
    }
    private static string Q(string value)=>"["+value.Replace("]","]]")+"]";
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target,bool allowNullableGuidApply=true)
    {
        var a=source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var answers=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        foreach(var o in a.Values.Where(o=>o.Key.Kind==ObjectKind.Index&&o.Supported&&!b.ContainsKey(o.Id)))
        {
            var parentId=new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent!).Id;
            if(!a.TryGetValue(parentId,out var parent)||!b.TryGetValue(parentId,out var dest)||!parent.Supported||!dest.Supported)continue;
            var ap=JsonNode.Parse(parent.Definition)?.AsObject();var bp=JsonNode.Parse(dest.Definition)?.AsObject();if(ap is null||bp is null||ap["objectType"]?.GetValue<string>()!="USER_TABLE"||bp["objectType"]?.GetValue<string>()!="USER_TABLE"||ap["has_security_policy"]?.GetValue<bool>()!=false||bp["has_security_policy"]?.GetValue<bool>()!=false||ap["has_explicit_owner"]?.GetValue<bool>()!=false||bp["has_explicit_owner"]?.GetValue<bool>()!=false)continue;
            // All non-index schema must be exactly the same and a matching
            // target index proves the same default filegroup is available.
            if(!bp.ContainsKey("indexes")||bp["indexes"] is not (null or JsonArray))continue;
            var existing=bp["indexes"] as JsonArray??new JsonArray();
            if(existing.Any(x=>string.Equals(x?["name"]?.GetValue<string>(),o.Key.Name,StringComparison.OrdinalIgnoreCase)))continue;
            var tableFilegroup=bp["defaultTableFilegroup"]?.GetValue<string>();var defaultFill=bp["serverDefaultFillFactor"]?.GetValue<int>();
            ap.Remove("indexes");bp.Remove("indexes");if(!JsonNode.DeepEquals(ap,bp))continue;
            using var j=JsonDocument.Parse(o.Definition);var i=j.RootElement;
            if(i.GetProperty("type_desc").GetString()!="NONCLUSTERED"||i.GetProperty("is_primary_key").GetBoolean()||
                i.GetProperty("is_unique_constraint").GetBoolean()||i.GetProperty("is_disabled").GetBoolean()||!DefaultOptions(i))continue;
            var filegroup=i.GetProperty("defaultFilegroup").GetString()!;
            if(!i.TryGetProperty("serverDefaultFillFactor",out var sourceFill)||sourceFill.ValueKind!=JsonValueKind.Number||sourceFill.GetInt32()!=0||!(tableFilegroup==filegroup&&defaultFill==0)&&!existing.Any(x=>x?["defaultFilegroup"]?.GetValue<string>()==filegroup&&x?["serverDefaultFillFactor"]?.GetValue<int>()==0))continue;
            var columns=i.GetProperty("columns").EnumerateArray().ToArray();
            if(columns.Length==0||columns.Any(c=>c.GetProperty("name").ValueKind!=JsonValueKind.String||c.GetProperty("partition_ordinal").GetInt32()!=0))continue;
            var keys=columns.Where(c=>!c.GetProperty("is_included_column").GetBoolean()).OrderBy(c=>c.GetProperty("key_ordinal").GetInt32()).ToArray();
            var include=columns.Where(c=>c.GetProperty("is_included_column").GetBoolean()).ToArray();
            if(keys.Length==0||keys.Where((c,n)=>c.GetProperty("key_ordinal").GetInt32()!=n+1).Any()||include.Any(c=>c.GetProperty("key_ordinal").GetInt32()!=0))continue;
            var nullableGuid=allowNullableGuidApply&&SqlServerSimpleIndexApply.IsNullableGuidCandidate(source,target,o,parent,dest);
            var automatic=nullableGuid||SqlServerSimpleIndexApply.IsAutomatic(source,target,o,parent,dest);
            var autoUnique=automatic&&i.GetProperty("is_unique").GetBoolean();
            var autoUniqueGuid=autoUnique&&(nullableGuid||SqlServerSimpleIndexApply.IsGuidCandidate(source,target,o,parent,dest));
            // Single-column nullable uses its own native NULL policy.
            // The compound candidate requires two NOT NULL keys. Surface both
            // restrictions in the reviewed/downloadable plan without changing the execution SQL.
            var nullableUnique=autoUnique&&keys.Length==1&&ap["columns"] is JsonArray tableColumns&&
                tableColumns.Any(c=>c?["name"]?.GetValue<string>()==keys[0].GetProperty("name").GetString()&&c?["is_nullable"]?.GetValue<bool>()==true);
            var statement="CREATE "+(i.GetProperty("is_unique").GetBoolean()?"UNIQUE ":"")+"NONCLUSTERED INDEX "+Q(o.Key.Name)+" ON "+Q(o.Key.Schema)+"."+Q(o.Key.Parent!)+" ("+
                string.Join(", ",keys.Select(c=>Q(c.GetProperty("name").GetString()!)+(c.GetProperty("is_descending_key").GetBoolean()?" DESC":" ASC")))+")";
            if(include.Length!=0)statement+=" INCLUDE ("+string.Join(", ",include.Select(c=>Q(c.GetProperty("name").GetString()!)))+")";
            if(i.GetProperty("has_filter").GetBoolean())
            {
                if(i.GetProperty("filter_definition").ValueKind!=JsonValueKind.String)continue;
                statement+=" WHERE "+i.GetProperty("filter_definition").GetString();
            }
            else if(i.GetProperty("filter_definition").ValueKind!=JsonValueKind.Null)continue;
            statement+=" WITH (PAD_INDEX=OFF, "+(autoUnique?"IGNORE_DUP_KEY=OFF, ":"")+"STATISTICS_NORECOMPUTE=OFF, ALLOW_ROW_LOCKS=ON, ALLOW_PAGE_LOCKS=ON, OPTIMIZE_FOR_SEQUENTIAL_KEY=OFF) ON "+Q(filegroup)+";";
            using var reader=new StringReader(statement);var parser=new TSql160Parser(true);var parsed=parser.Parse(reader,out var errors);
            if(errors.Count!=0||parsed is not TSqlScript script||script.Batches.Count!=1||script.Batches[0].Statements.Count!=1||script.Batches[0].Statements[0] is not CreateIndexStatement)continue;
            answers.Add(o.Id,new(statement,[],AutoIndexTable:automatic?parent.Key:null,AutoUniqueIndex:autoUnique,AutoUniqueIndexNullable:nullableUnique,AutoUniqueIndexComposite:autoUnique&&keys.Length==2,AutoUniqueIndexGuid:autoUniqueGuid));
        }
        return answers;
    }
}
