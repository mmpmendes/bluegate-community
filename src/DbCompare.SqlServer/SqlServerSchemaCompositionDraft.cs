using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Offline catalog-derived proposal only. No registration with comparison,
// export or DdlApply. An observed inventory is not native namespace closure,
// physical identity, writer authority, transaction or concurrency evidence.
internal static class SqlServerSchemaCompositionDraft
{
    internal sealed record TableStep(ObjectKey Table,ImmutableArray<ObjectKey> Columns,string TypedCreate,ImmutableArray<string> Dependencies);
    internal sealed record Plan(ObjectKey Schema,ImmutableArray<TableStep> Tables,ImmutableArray<string> Closure,
        string SourceFingerprint,string TargetFingerprint,string ReviewSha256,string Script)
    {
        internal bool NativeQualified=>false;
    }
    private static bool SafeCommentName(string s)=>!s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
    private static string? S(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool False(JsonNode? n,string p)=>n?[p] is JsonValue v&&v.TryGetValue<bool>(out var b)&&!b;
    private static bool Zero(JsonNode? n,string p)=>n?[p] is JsonValue v&&v.TryGetValue<int>(out var i)&&i==0;
    private static bool Empty(JsonObject n,string p)=>n.ContainsKey(p)&&(n[p] is null||n[p] is JsonArray {Count:0});
    private static bool Null(JsonObject n,string p)=>n.ContainsKey(p)&&n[p] is null;
    internal static bool TableShape(JsonObject t)=>S(t,"objectType")=="USER_TABLE"&&
        new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"}.All(p=>False(t,p))&&
        new[]{"temporal_type","ledger_type","text_in_row_limit","durability"}.All(p=>Zero(t,p))&&
        t["uses_ansi_nulls"]?.GetValue<bool>()==true&&S(t,"lock_escalation_desc")=="TABLE"&&Empty(t,"children")&&Empty(t,"indexes");
    internal static bool ColumnShape(JsonObject c,string type)=>S(c,"typeSchema")=="sys"&&
        new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"}.All(p=>False(c,p))&&
        new[]{"generated_always_type","xml_collection_id","scale"}.All(p=>Zero(c,p))&&
        new[]{"defaultDefinition","identitySeed","identityIncrement","identityNotForReplication","computedDefinition","collation_name","encryption_type"}.All(p=>Null(c,p))&&
        (type switch {"tinyint"=>c["max_length"]?.GetValue<int>()==1&&c["precision"]?.GetValue<int>()==3,
            "smallint"=>c["max_length"]?.GetValue<int>()==2&&c["precision"]?.GetValue<int>()==5,
            "int"=>c["max_length"]?.GetValue<int>()==4&&c["precision"]?.GetValue<int>()==10,
            "bigint"=>c["max_length"]?.GetValue<int>()==8&&c["precision"]?.GetValue<int>()==19,_=>false});

    internal static Plan? Build(CatalogSnapshot source,CatalogSnapshot target,ObjectKey schemaKey)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||schemaKey.Kind!=ObjectKind.Schema||schemaKey.Parent is not null||schemaKey.Name!=schemaKey.Schema||!SafeCommentName(schemaKey.Name)||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16")||!target.CoverageLimits.Contains("SQL Server catalog major version: 16"))return null;
            var group=source.Objects.Where(o=>string.Equals(o.Key.Schema,schemaKey.Name,StringComparison.OrdinalIgnoreCase)).ToArray();
            // Absence from inventory is necessary, never sufficient for native
            // namespace absence; every output remains non-executable.
            if(target.Objects.Any(o=>string.Equals(o.Key.Schema,schemaKey.Name,StringComparison.OrdinalIgnoreCase)))return null;
            var schema=group.SingleOrDefault(o=>o.Key==schemaKey);var tables=group.Where(o=>o.Key.Kind==ObjectKind.Table).OrderBy(o=>o.Key.Name,StringComparer.Ordinal).ToArray();
            if(schema is null||!schema.Supported||!schema.Dependencies.IsEmpty||S(JsonNode.Parse(schema.Definition),"owner")!="dbo"||tables.Length is <1 or >32||
                tables.Select(t=>t.Key.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=tables.Length||
                group.Any(o=>o.Key.Kind is not (ObjectKind.Schema or ObjectKind.Table or ObjectKind.Column))||
                group.Count(o=>o.Key.Kind==ObjectKind.Schema)!=1)return null;
            var ids=group.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            if(source.Objects.Concat(target.Objects).Where(o=>!ids.Contains(o.Id)).Any(o=>o.Dependencies.Any(ids.Contains)||o.Key.Kind is ObjectKind.Other or ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger or ObjectKind.Type))return null;
            var steps=ImmutableArray.CreateBuilder<TableStep>();var closure=new HashSet<string>(StringComparer.Ordinal){schema.Id};string? schemaCommand=null;
            foreach(var table in tables)
            {
                if(!table.Supported||table.Key.Parent is not null||table.Key.Schema!=schemaKey.Name||!SafeCommentName(table.Key.Name)||table.Dependencies.Any(x=>x!=schema.Id)||
                    JsonNode.Parse(table.Definition) is not JsonObject t||!TableShape(t)||t["columns"] is not JsonArray cols||cols.Count==0)return null;
                var defs=ImmutableArray.CreateBuilder<(ObjectKey Column,string Type,bool Nullable)>();
                for(var i=0;i<cols.Count;i++)
                {
                    if(cols[i] is not JsonObject c||S(c,"name") is not {Length:>0} name||!SafeCommentName(name)||S(c,"typeName") is not { } type||!ColumnShape(c,type)||
                        c["ordinal"]?.GetValue<int>()!=i+1||c["is_nullable"] is not JsonValue v||!v.TryGetValue<bool>(out var nullable))return null;
                    var key=new ObjectKey(ObjectKind.Column,schemaKey.Name,name,table.Key.Name);
                    var col=group.SingleOrDefault(o=>o.Key==key);
                    if(col is null||!col.Supported||!col.Dependencies.SequenceEqual([table.Id])||!JsonNode.DeepEquals(c,JsonNode.Parse(col.Definition)))return null;
                    defs.Add((key,type,nullable));
                }
                var draft=SqlServerSchemaTableApply.BuildSyntheticDraft(schemaKey,table.Key,defs.ToImmutable());
                if(draft is null)return null;
                var parts=draft.Sql.Split('\n');if(parts.Length!=2||schemaCommand is not null&&schemaCommand!=parts[0])return null;
                schemaCommand=parts[0];closure.Add(table.Id);foreach(var key in draft.Columns)if(!closure.Add(key.Id))return null;
                steps.Add(new(table.Key,draft.Columns,parts[1],[schema.Id]));
            }
            if(!closure.SetEquals(ids)||schemaCommand is null)return null;
            var ordered=steps.ToImmutable();var all=closure.Order(StringComparer.Ordinal).ToImmutableArray();
            var script="-- Offline proposal: native namespace, writer and transaction evidence unqualified.\n"+
                "THROW 50000, 'Unvalidated schema composition; do not execute', 1;\n"+
                string.Join("\n",new[]{schemaCommand}.Concat(ordered.Select(x=>x.TypedCreate)).Select(x=>"-- "+x))+"\n";
            var digest=ModelJson.Hash(ModelJson.Serialize(new{source.Fingerprint,Target=target.Fingerprint,Schema=schemaKey,Tables=ordered,Closure=all,Script=ModelJson.Hash(script)}));
            return new(schemaKey,ordered,all,source.Fingerprint,target.Fingerprint,digest,script);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException or NullReferenceException){return null;}
    }
}
