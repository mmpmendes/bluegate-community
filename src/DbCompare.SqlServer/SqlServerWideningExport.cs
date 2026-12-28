using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Manual export only. A narrowly verified finite variable-width widening
// changes neither scalar type, nullability, collation, nor any other metadata.
// Dependencies block rather than attempting to drop/rebuild arbitrary objects.
internal static class SqlServerWideningExport
{
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string? S(JsonNode? o,string n)=>o?[n]?.GetValue<string>();
    private static bool F(JsonNode? o,string n)=>o?[n] is JsonValue v&&v.TryGetValue<bool>(out var b)&&!b;
    private static bool Ordinary(CatalogObject o,JsonObject j)=>o.Supported&&S(j,"objectType")=="USER_TABLE"&&F(j,"has_security_policy")&&F(j,"has_explicit_owner");
    private static JsonArray? KnownArray(JsonObject o,string p)=>!o.ContainsKey(p)?null:o[p] is null?new JsonArray():o[p] as JsonArray;
    private static bool KnownTableDependents(CatalogSnapshot c,ObjectKey table)
    {
        // FKs pointing at the table and catalog-known module references. No
        // assumption that absent dynamic SQL calls means no application risk;
        // the operator is required to review unknown callers manually.
        foreach(var o in c.Objects.Where(o=>o.Key.Kind is ObjectKind.Constraint or ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger))
        {
            var j=JsonNode.Parse(o.Definition);
            if(o.Key.Kind==ObjectKind.Constraint&&S(j,"type_desc")=="FOREIGN_KEY_CONSTRAINT"&&S(j,"referenceSchema")==table.Schema&&S(j,"referenceTable")==table.Name)return true;
            if(o.Key.Kind!=ObjectKind.Constraint&&j?["moduleMeta"]?["refs"] is JsonArray refs&&refs.Any(r=>S(r,"refSchema")==table.Schema&&S(r,"refName")==table.Name))return true;
        }
        return false;
    }
    private static string? Candidate(CatalogObject from,CatalogObject to,CatalogObject parentSource,CatalogObject parentTarget,CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=JsonNode.Parse(from.Definition)?.AsObject();var b=JsonNode.Parse(to.Definition)?.AsObject();
        var pa=JsonNode.Parse(parentSource.Definition)?.AsObject();var pb=JsonNode.Parse(parentTarget.Definition)?.AsObject();
        if(a is null||b is null||pa is null||pb is null||!Ordinary(parentSource,pa)||!Ordinary(parentTarget,pb)||!from.Supported||!to.Supported)return null;
        if(S(a,"typeName") is not ("varchar" or "nvarchar" or "varbinary")||S(a,"typeName")!=S(b,"typeName"))return null;
        if(a["max_length"] is not JsonValue av||b["max_length"] is not JsonValue bv||!av.TryGetValue<int>(out var wide)||!bv.TryGetValue<int>(out var narrow)||narrow<=0||wide<=narrow||wide>8000)return null;
        if(S(a,"typeName")=="nvarchar"&&(wide%2!=0||narrow%2!=0))return null;
        var definition=SqlServerAdapter.SafeColumnDefinition(from,false);
        if(definition is null||SqlServerAdapter.SafeColumnDefinition(to,false) is null)return null;
        a["max_length"]=narrow;if(!JsonNode.DeepEquals(a,b))return null;
        if(pa["columns"] is not JsonArray ca||pb["columns"] is not JsonArray||
            KnownArray(pa,"indexes") is not JsonArray indexes||KnownArray(pa,"children") is not JsonArray children)return null;
        if(ca.Any(c=>!F(c,"is_computed"))||!F(a,"has_user_statistics")||!F(b,"has_user_statistics"))return null;
        var changed=ca.OfType<JsonObject>().SingleOrDefault(c=>S(c,"name")==from.Key.Name);
        if(changed is null)return null;
        changed["max_length"]=narrow;
        if(!JsonNode.DeepEquals(pa,pb))return null;
        // A matching ordinary key on other columns is acceptable. Any CHECK,
        // FK, default or other child metadata requires a separate proof.
        if(children.Any(c=>S(c,"type_desc") is not ("PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT")))return null;
        if(indexes.Any(i=>!F(i,"has_filter")||i?["columns"] is not JsonArray ic||ic.Any(col=>S(col,"name")==from.Key.Name)))return null;
        if(KnownTableDependents(source,parentSource.Key)||KnownTableDependents(target,parentTarget.Key))return null;
        var sql="ALTER TABLE "+Q(from.Key.Schema)+"."+Q(from.Key.Parent!)+" ALTER COLUMN "+definition+";";
        using var r=new StringReader(sql);var parser=new TSql160Parser(true);var ast=parser.Parse(r,out var errors);
        if(errors.Count!=0||ast is not TSqlScript script||script.Batches.Count!=1||script.Batches[0].Statements.Count!=1||
            script.Batches[0].Statements[0] is not AlterTableAlterColumnStatement)return null;
        return sql;
    }
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var result=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        foreach(var o in a.Values.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Parent is not null&&b.ContainsKey(x.Id)&&x.Definition!=b[x.Id].Definition))
        {
            var tid=new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent!).Id;
            var sid=new ObjectKey(ObjectKind.Schema,o.Key.Schema,o.Key.Schema).Id;
            if(!a.TryGetValue(tid,out var src)||!b.TryGetValue(tid,out var dst)||!a.TryGetValue(sid,out var ss)||!b.TryGetValue(sid,out var ts)||!ss.Supported||!ts.Supported||ss.Definition!=ts.Definition)continue;
            try { if(Candidate(o,b[o.Id],src,dst,source,target) is { } sql)result.Add(o.Id,new(sql,[])); }
            catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { /* Unknown metadata: no export. */ }
        }
        return result;
    }
}
