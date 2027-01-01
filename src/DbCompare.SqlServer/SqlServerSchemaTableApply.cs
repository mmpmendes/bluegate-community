using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Draft only. No observation here is evidence of namespace completeness or of
// the existing writer's authority. The ordinary execution route stays closed.
public static class SqlServerSchemaTableApply
{
    public static bool NativeGatePassed=>false;
    public static bool IsGroupScope(ExportPlan plan)
    {
        if(plan.Engine!=Engine.SqlServer||plan.Changes.Length!=2)return false;
        var schemas=plan.Changes.Where(x=>x.Key.Kind==ObjectKind.Schema&&x.Action==ChangeAction.Add).ToArray();
        var tables=plan.Changes.Where(x=>x.Key.Kind==ObjectKind.Table&&x.Action==ChangeAction.Add).ToArray();
        return schemas.Length==1&&tables.Length==1&&schemas[0].Key.Parent is null&&tables[0].Key.Parent is null&&
            schemas[0].Key.Name==schemas[0].Key.Schema&&schemas[0].Key.Name==tables[0].Key.Schema;
    }

    internal sealed record Draft(ObjectKey Schema,ObjectKey Table,ImmutableArray<ObjectKey> Columns,string Sql,ImmutableArray<string> Closure);
    // Synthetic only: does not inspect a live catalogue or establish owner,
    // absence, permissions, dependency closure, endpoint or transaction safety.
    internal static Draft? BuildSyntheticDraft(ObjectKey schema,ObjectKey table,ObjectKey column,bool nullable)
        =>BuildSyntheticDraft(schema,table,[(column,"int",nullable)]);
    internal static Draft? BuildSyntheticDraft(ObjectKey schema,ObjectKey table,ImmutableArray<(ObjectKey Column,string Type,bool Nullable)> columns)
    {
        static bool Valid(string s)=>!string.IsNullOrWhiteSpace(s)&&!s.Any(char.IsControl)&&Encoding.Unicode.GetByteCount(s)<=256;
        static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
        if(schema.Kind!=ObjectKind.Schema||schema.Parent is not null||schema.Name!=schema.Schema||
            table.Kind!=ObjectKind.Table||table.Parent is not null||table.Schema!=schema.Name||
            !Valid(schema.Name)||!Valid(table.Name)||schema.Name.Equals("dbo",StringComparison.OrdinalIgnoreCase)||
            columns.Length is <1 or >1024||
            columns.Any(c=>c.Column.Kind!=ObjectKind.Column||c.Column.Schema!=schema.Name||c.Column.Parent!=table.Name||
                !Valid(c.Column.Name)||c.Type is not ("int" or "bigint" or "smallint" or "tinyint"))||
            columns.Select(c=>c.Column.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=columns.Length)return null;
        var createSchema="CREATE SCHEMA "+Q(schema.Name)+" AUTHORIZATION [dbo];";
        var definitions=columns.Select(c=>Q(c.Column.Name)+" "+c.Type+(c.Nullable?" NULL":" NOT NULL"));
        var sql="EXEC sys.sp_executesql N'"+createSchema.Replace("'","''",StringComparison.Ordinal)+"';\n"+
            "CREATE TABLE "+Q(schema.Name)+"."+Q(table.Name)+" ("+string.Join(", ",definitions)+");";
        var keys=columns.Select(c=>c.Column).ToImmutableArray();
        return new(schema,table,keys,sql,[schema.Id,table.Id,..keys.Select(c=>c.Id)]);
    }

    internal sealed record SyntheticArtifact(string ReviewSha256,string Script,string ScriptSha256,ImmutableArray<string> Included);
    // Test-only artifact: selection is exactly the table plus its one schema
    // dependency. It deliberately throws when run outside the future writer.
    internal static SyntheticArtifact? BuildSyntheticArtifact(Draft draft,ComparisonReport report,SelectionRequest request)
    {
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||
            report.SourceEndpoint==report.TargetEndpoint||report.SourceEndpoint!=request.SourceEndpoint||report.TargetEndpoint!=request.TargetEndpoint||
            request.SourceFingerprint!=report.SourceFingerprint||request.TargetFingerprint!=report.TargetFingerprint||request.AllowDestructive||
            !request.IncludeDependencies||request.ObjectIds.Length!=1||request.ObjectIds[0]!=draft.Table.Id)return null;
        var included=new[]{draft.Schema.Id,draft.Table.Id}.Order(StringComparer.Ordinal).ToImmutableArray();
        var script="-- Synthetic application-only schema/table review; no execution authority.\n"+
            "THROW 50000, 'Unvalidated schema/table group; do not execute', 1;\n"+string.Join("\n",draft.Sql.Split('\n').Select(line=>"-- "+line))+"\n";
        var scriptHash=ModelJson.Hash(script);
        var review=ModelJson.Hash(ModelJson.Serialize(new {report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,request.ObjectIds,included,scriptHash,draft.Closure}));
        return new(review,script,scriptHash,included);
    }

    // This verifies only unselected inventory and exact coverage. Selected
    // object definitions and native identity require separate proof; coverage
    // deltas not yet proved are rejected, not silently ignored.
    internal static bool SyntheticUnselectedUnchanged(CatalogSnapshot before,CatalogSnapshot after,IReadOnlySet<string> selected)
    {
        if(before.Engine!=Engine.SqlServer||after.Engine!=Engine.SqlServer)return false;
        var a=before.Objects.Where(x=>!selected.Contains(x.Id)).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var b=after.Objects.Where(x=>!selected.Contains(x.Id)).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        return a.Count==b.Count&&a.All(x=>b.TryGetValue(x.Key,out var value)&&x.Value.Definition==value.Definition&&
            x.Value.Supported==value.Supported&&x.Value.UnsupportedReason==value.UnsupportedReason&&x.Value.Dependencies.SequenceEqual(value.Dependencies))&&
            before.CoverageLimits.Order(StringComparer.Ordinal).SequenceEqual(after.CoverageLimits.Order(StringComparer.Ordinal));
    }

    internal const string PreviewLabel="Non-executable schema/table group draft (native dependency/owner proof pending)";
    internal static Draft? CatalogDraft(CatalogSnapshot source,CatalogSnapshot target,CatalogObject table,DropObservation? sourceDrop,DropObservation? targetDrop)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||sourceDrop is not { DdlSafe:true }||targetDrop is not { DdlSafe:true }||
                !SqlServerDropExport.Distinct(sourceDrop.Identity,targetDrop.Identity)||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16")||!target.CoverageLimits.Contains("SQL Server catalog major version: 16")||
                !source.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence)||!target.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence)||
                !table.Supported||table.Key.Kind!=ObjectKind.Table||table.Key.Parent is not null)return null;
            var k=table.Key;
            var schemaKey=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            bool InSchema(CatalogObject o)=>StringComparer.OrdinalIgnoreCase.Equals(o.Key.Schema,k.Schema);
            var group=source.Objects.Where(InSchema).ToArray();
            if(group.Length is <3 or >1026||target.Objects.Any(InSchema))return null;
            var schema=group.SingleOrDefault(x=>x.Id==schemaKey.Id);
            var columns=group.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Parent==k.Name&&x.Key.Schema==k.Schema).ToArray();
            if(schema is null||columns.Length!=group.Length-2||!schema.Supported||schema.Dependencies.Length!=0||
                table.Dependencies.Any(x=>x!=schema.Id)||columns.Any(c=>!c.Supported||!c.Dependencies.SequenceEqual([table.Id]))||
                JsonNode.Parse(schema.Definition)?["owner"]?.GetValue<string>()!="dbo")return null;
            if(!sourceDrop.Objects.TryGetValue(schema.Id,out var sp)||!sourceDrop.Objects.TryGetValue(table.Id,out var tp)||
                sp.SchemaId<=0||tp.SchemaId!=sp.SchemaId||tp.ObjectId<=0||tp.Type!="U"||
                targetDrop.Objects.Values.Any(x=>string.Equals(x.Key.Schema,k.Schema,StringComparison.OrdinalIgnoreCase)))return null;
            var aContext=source.CoverageLimits.Where(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal)).ToArray();
            var bContext=target.CoverageLimits.Where(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal)).ToArray();
            if(aContext.Length!=1||!aContext.SequenceEqual(bContext))return null;
            var context=JsonNode.Parse(aContext[0][SqlServerExtendedTableExport.ContextPrefix.Length..])!.AsObject();
            if(context["databaseCollation"]?.GetValue<string>() is not {Length:>0} collation||
               context["defaultTableFilegroup"]?.GetValue<string>()!="PRIMARY"||
               context["serverDefaultFillFactor"]?.GetValue<int>()!=0||context["compatibilityLevel"]?.GetValue<int>()!=160)return null;
            static JsonArray? Inventory(CatalogSnapshot c,ObjectKind kind,string name)
                =>c.Objects.SingleOrDefault(x=>x.Key.Kind==kind&&x.Key.Name==name) is { } item?JsonNode.Parse(item.Definition) as JsonArray:null;
            var ap=Inventory(source,ObjectKind.Principal,"database_principals");var bp=Inventory(target,ObjectKind.Principal,"database_principals");
            var ar=Inventory(source,ObjectKind.Permission,"database_permissions");var br=Inventory(target,ObjectKind.Permission,"database_permissions");
            if(ap is null||bp is null||ar is null||br is null||!JsonNode.DeepEquals(ap,bp)||!JsonNode.DeepEquals(ar,br))return null;
            var owner=ap.SingleOrDefault(x=>x?["name"]?.GetValue<string>()=="dbo");
            if(owner?["type_desc"]?.GetValue<string>()!="SQL_USER"||owner["is_fixed_role"]?.GetValue<bool>()!=false||
                owner["authentication_type_desc"]?.GetValue<string>()!="INSTANCE"||
                ap.Any(x=>x is not JsonObject j||!j.ContainsKey("default_schema_name")||StringComparer.OrdinalIgnoreCase.Equals(j["default_schema_name"]?.GetValue<string>(),k.Schema)))return null;
            if(ar.Any(x=>x is not JsonObject j||!j.ContainsKey("objectSchema")||!j.ContainsKey("objectName")||
                StringComparer.OrdinalIgnoreCase.Equals(j["objectSchema"]?.GetValue<string>(),k.Schema)||
                j["class_desc"]?.GetValue<string>()=="SCHEMA"&&StringComparer.OrdinalIgnoreCase.Equals(j["objectName"]?.GetValue<string>(),k.Schema)))return null;
            // Known named dependencies and unsupported module/type/synonym
            // inventory prevent even this draft. A quiet inventory is NOT
            // treated as proof against deferred/hidden native dependencies.
            var ids=group.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            foreach(var o in source.Objects.Concat(target.Objects).Where(x=>!ids.Contains(x.Id)))
            {
                if(o.Dependencies.Any(ids.Contains)||o.Key.Kind is ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger or ObjectKind.Type or ObjectKind.Other)return null;
                if(o.Key.Kind==ObjectKind.Constraint&&JsonNode.Parse(o.Definition)?["type_desc"]?.GetValue<string>()=="FOREIGN_KEY_CONSTRAINT")return null;
            }
            var t=JsonNode.Parse(table.Definition)!.AsObject();
            if(t["objectType"]?.GetValue<string>()!="USER_TABLE"||t["databaseCollation"]?.GetValue<string>()!=collation||
                t["defaultTableFilegroup"]?.GetValue<string>()!="PRIMARY"||t["serverDefaultFillFactor"]?.GetValue<int>()!=0||
                t["temporal_type"]?.GetValue<int>()!=0||t["ledger_type"]?.GetValue<int>()!=0||
                t["text_in_row_limit"]?.GetValue<int>()!=0||t["durability"]?.GetValue<int>()!=0||
                t["uses_ansi_nulls"]?.GetValue<bool>()!=true||t["lock_escalation_desc"]?.GetValue<string>()!="TABLE"||
                !new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"}.All(n=>t[n]?.GetValue<bool>()==false)||
                !new[]{"children","indexes"}.All(n=>t.ContainsKey(n)&&(t[n] is null||t[n] is JsonArray {Count:0}))||
                t["columns"] is not JsonArray cols||cols.Count!=columns.Length)return null;
            var definitions=ImmutableArray.CreateBuilder<(ObjectKey Column,string Type,bool Nullable)>();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<cols.Count;i++)
            {
                if(cols[i] is not JsonObject c||c["name"]?.GetValue<string>() is not { } name||
                    !names.Add(name)||c["ordinal"]?.GetValue<int>()!=i+1)return null;
                var column=columns.SingleOrDefault(o=>o.Key.Name==name);
                if(column is null||!JsonNode.DeepEquals(c,JsonNode.Parse(column.Definition)))return null;
                var type=c["typeName"]?.GetValue<string>();
                var shape=type switch {"tinyint"=>(1,3),"smallint"=>(2,5),"int"=>(4,10),"bigint"=>(8,19),_=>(0,0)};
                if(shape.Item1==0||c["typeSchema"]?.GetValue<string>()!="sys"||
                   c["max_length"]?.GetValue<int>()!=shape.Item1||c["precision"]?.GetValue<int>()!=shape.Item2||c["scale"]?.GetValue<int>()!=0||
                   !new[]{"defaultDefinition","identitySeed","identityIncrement","identityNotForReplication","computedDefinition","collation_name","encryption_type"}.All(n=>c.ContainsKey(n)&&c[n] is null)||
                   !new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"}.All(n=>c[n]?.GetValue<bool>()==false)||
                   c["is_nullable"] is not JsonValue nullability||!nullability.TryGetValue<bool>(out var nullable)||
                   SqlServerAdapter.SafeColumnDefinition(column,false) is not { } typed||
                   typed!="["+name.Replace("]","]]",StringComparison.Ordinal)+"] "+type+(nullable?" NULL":" NOT NULL"))return null;
                definitions.Add((column.Key,type!,nullable));
            }
            return BuildSyntheticDraft(schema.Key,k,definitions.ToImmutable());
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or NullReferenceException){return null;}
    }

    internal static ExportPlan Preview(Draft draft,ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected)
    {
        if(request.ObjectIds.Length!=1||request.ObjectIds[0]!=draft.Table.Id||!request.IncludeDependencies||request.AllowDestructive||
           !selected.ToHashSet(StringComparer.Ordinal).SetEquals([draft.Schema.Id,draft.Table.Id]))
            throw new PlanBlockedException("schema_table_review_scope","Select only the proposed table and explicitly include its schema dependency");
        // No executable DDL at all in this review, although the exact typed
        // text is shown. Do not trust a client to stop after an error.
        var script="-- "+PreviewLabel+"\nTHROW 50000, 'Unvalidated schema/table group; do not execute', 1;\n"+
            string.Join("\n",draft.Sql.Split('\n').Select(line=>"-- "+line))+"\n";
        return Planning.CreatePlan(report,request,selected,script,
            ["Catalog-derived draft only; neither the authenticated writer's ownership nor complete namespace/dependency visibility or transaction safety has been proved.",
             "Proposed schema/table creation copies no rows, grants, or users. No executable DDL emitted; automatic Apply remains blocked."]);
    }

    // No product plan can be emitted until a scoped native catalogue witness,
    // physical identities, actual principal and exact after-catalogue proof are
    // implemented and tested. Never treat a synthetic draft as such a witness.
    public static bool CanPrepare(ExportPlan plan,ComparisonReport report)=>false;
}
