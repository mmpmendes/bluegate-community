using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Manual export only. A narrowly verified finite variable-width or lossless numeric widening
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
    private static string[]? WidenFields(JsonObject a,JsonObject b)
    {
        var at=S(a,"typeName");var bt=S(b,"typeName");
        int N(JsonObject x,string n)=>x[n]?.GetValue<int>()??-1;
        var wide=N(a,"max_length");var narrow=N(b,"max_length");
        if(at==bt&&at is "varchar" or "nvarchar" or "varbinary")
        {
            if(narrow<=0||wide<=narrow||wide>8000||at=="nvarchar"&&(wide%2!=0||narrow%2!=0))return null;
            return ["max_length"];
        }
        // Integer ranges are nested exactly; validate size and precision rather
        // than inferring compatibility from spelling or a coercion rule.
        var integer=new Dictionary<string,(int Bytes,int Precision,int Rank)>(StringComparer.Ordinal)
        {["tinyint"]=(1,3,1),["smallint"]=(2,5,2),["int"]=(4,10,3),["bigint"]=(8,19,4)};
        if(at is not null&&bt is not null&&integer.TryGetValue(at,out var av)&&integer.TryGetValue(bt,out var bv))
        {
            if(av.Rank<=bv.Rank||wide!=av.Bytes||narrow!=bv.Bytes||N(a,"precision")!=av.Precision||N(b,"precision")!=bv.Precision||
                N(a,"scale")!=0||N(b,"scale")!=0||a["collation_name"] is not null||b["collation_name"] is not null)return null;
            return ["typeName","max_length","precision","scale"];
        }
        if(at==bt&&at is "decimal" or "numeric")
        {
            static int Storage(int precision)=>precision<=9?5:precision<=19?9:precision<=28?13:17;
            var ap=N(a,"precision");var bp=N(b,"precision");var asc=N(a,"scale");var bsc=N(b,"scale");
            if(ap is <1 or >38||bp is <1 or >38||asc<0||asc>ap||bsc<0||bsc>bp||
                ap<bp||asc<bsc||ap-asc<bp-bsc||(ap==bp&&asc==bsc)||wide!=Storage(ap)||narrow!=Storage(bp)||
                a["collation_name"] is not null||b["collation_name"] is not null)return null;
            return ["max_length","precision","scale"];
        }
        // Increasing fractional-second precision of the same native temporal
        // type preserves every value representable at the former precision.
        // Require the engine's exact scale, display precision and byte length
        // on each side. This remains manual export only; the automatic finite
        // widening policy independently admits only its existing string scope.
        if(at==bt&&at is "time" or "datetime2" or "datetimeoffset")
        {
            int basePrecision=at switch {"time"=>8,"datetime2"=>19,_=>26};
            int addedBytes=at switch {"time"=>0,"datetime2"=>3,_=>5};
            bool Valid(JsonObject x)
            {
                var scale=N(x,"scale");
                if(scale is <0 or >7||!x.ContainsKey("collation_name")||x["collation_name"] is not null)return false;
                var expectedPrecision=basePrecision+(scale==0?0:scale+1);
                var expectedLength=addedBytes+(scale<=2?3:scale<=4?4:5);
                return N(x,"precision")==expectedPrecision&&N(x,"max_length")==expectedLength;
            }
            if(!Valid(a)||!Valid(b)||N(a,"scale")<=N(b,"scale"))return null;
            return ["max_length","precision","scale"];
        }
        return null;
    }
    private static string? Candidate(CatalogObject from,CatalogObject to,CatalogObject parentSource,CatalogObject parentTarget,CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=JsonNode.Parse(from.Definition)?.AsObject();var b=JsonNode.Parse(to.Definition)?.AsObject();
        var pa=JsonNode.Parse(parentSource.Definition)?.AsObject();var pb=JsonNode.Parse(parentTarget.Definition)?.AsObject();
        if(a is null||b is null||pa is null||pb is null||!Ordinary(parentSource,pa)||!Ordinary(parentTarget,pb)||!from.Supported||!to.Supported)return null;
        var fields=WidenFields(a,b);if(fields is null)return null;
        var definition=SqlServerAdapter.SafeColumnDefinition(from,false);
        if(definition is null||SqlServerAdapter.SafeColumnDefinition(to,false) is null)return null;
        foreach(var field in fields)a[field]=b[field]?.DeepClone();if(!JsonNode.DeepEquals(a,b))return null;
        if(pa["columns"] is not JsonArray ca||pb["columns"] is not JsonArray||
            KnownArray(pa,"indexes") is not JsonArray indexes||KnownArray(pa,"children") is not JsonArray children)return null;
        if(ca.Any(c=>!F(c,"is_computed"))||!F(a,"has_user_statistics")||!F(b,"has_user_statistics"))return null;
        var changed=ca.OfType<JsonObject>().SingleOrDefault(c=>S(c,"name")==from.Key.Name);
        if(changed is null)return null;
        foreach(var field in fields)changed[field]=b[field]?.DeepClone();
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
