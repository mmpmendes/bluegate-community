using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// DDL metadata, not inferred text. Intentionally restricted to source-only
// dbo-owned schemas and standalone integer sequences. No owner/grant copying,
// ALTER, DROP, restart of a live sequence, or automatic application.
internal static class SqlServerStructuralExport
{
    private static string Q(string v)=>"["+v.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static bool DboSchema(CatalogObject schema)
    {
        try { using var j=JsonDocument.Parse(schema.Definition);return schema.Supported&&j.RootElement.GetProperty("owner").GetString()=="dbo"; }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException){return false;}
    }
    private static bool NoSchemaPermissions(CatalogSnapshot snapshot,string schema)
    {
        var permission=snapshot.Objects.SingleOrDefault(x=>x.Key.Kind==ObjectKind.Permission&&x.Key.Name=="database_permissions");
        if(permission is null)return false;
        try
        {
            using var j=JsonDocument.Parse(permission.Definition);
            return j.RootElement.ValueKind==JsonValueKind.Array&&!j.RootElement.EnumerateArray().Any(x=>x.GetProperty("class_desc").GetString()=="SCHEMA"&&string.Equals(x.GetProperty("objectName").GetString(),schema,StringComparison.OrdinalIgnoreCase));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException){return false;}
    }
    private static string? Integer(JsonElement node,string key)
    {
        var val=node.GetProperty(key).GetString();
        return BigInteger.TryParse(val,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var n)&&n.ToString(CultureInfo.InvariantCulture)==val?val:null;
    }
    private static string? Sequence(CatalogObject o)
    {
        if(!o.Supported)return null;
        try
        {
            using var j=JsonDocument.Parse(o.Definition);var root=j.RootElement;
            if(root.GetProperty("objectType").GetString()!="SEQUENCE_OBJECT"||root.GetProperty("has_explicit_owner").GetBoolean()||
                root.GetProperty("has_security_policy").GetBoolean())return null;
            var sequence=root.GetProperty("sequence");if(sequence.ValueKind!=JsonValueKind.Array||sequence.GetArrayLength()!=1)return null;
            var s=sequence[0];if(s.GetProperty("is_user_defined").GetBoolean()||s.GetProperty("has_catalog_dependents").GetBoolean())return null;
            var type=s.GetProperty("typeName").GetString();
            if(type is not ("tinyint" or "smallint" or "int" or "bigint"))return null;
            var start=Integer(s,"startValue");var inc=Integer(s,"incrementValue");var min=Integer(s,"minValue");var max=Integer(s,"maxValue");
            if(start is null||inc is null||min is null||max is null)return null;
            BigInteger N(string val)=>BigInteger.Parse(val,CultureInfo.InvariantCulture);
            var (low,high)=type switch {"tinyint"=>(new BigInteger(byte.MinValue),new BigInteger(byte.MaxValue)),"smallint"=>(new BigInteger(short.MinValue),new BigInteger(short.MaxValue)),"int"=>(new BigInteger(int.MinValue),new BigInteger(int.MaxValue)),_=>(new BigInteger(long.MinValue),new BigInteger(long.MaxValue))};
            if(N(min)<low||N(max)>high||N(min)>=N(max)||N(start)<N(min)||N(start)>N(max)||N(inc)==0||N(inc)<low&&type!="tinyint"||N(inc)>high)return null;
            var cache=s.GetProperty("cache_size");var cached=s.GetProperty("is_cached").GetBoolean();
            if(!cached&&cache.ValueKind!=JsonValueKind.Null)return null;
            string cacheSql="NO CACHE";
            if(cached)
            {
                cacheSql="CACHE";
                if(cache.ValueKind!=JsonValueKind.Null){if(!cache.TryGetInt32(out var size)||size<1)return null;cacheSql+=" "+size.ToString(CultureInfo.InvariantCulture);}
            }
            return "CREATE SEQUENCE "+Q(o.Key.Schema)+"."+Q(o.Key.Name)+" AS "+type+" START WITH "+start+" INCREMENT BY "+inc+" MINVALUE "+min+" MAXVALUE "+max+" "+(s.GetProperty("is_cycling").GetBoolean()?"CYCLE":"NO CYCLE")+" "+cacheSql+";";
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){return null;}
    }
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var b=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var output=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        foreach(var s in a.Values.Where(x=>x.Key.Kind==ObjectKind.Schema&&!b.ContainsKey(x.Id)))
            if(s.Key.Schema==s.Key.Name&&!b.Values.Any(x=>x.Key.Kind==ObjectKind.Schema&&x.Key.Name.Equals(s.Key.Name,StringComparison.OrdinalIgnoreCase))&&DboSchema(s)&&NoSchemaPermissions(source,s.Key.Name)&&NoSchemaPermissions(target,s.Key.Name))
                output.Add(s.Id,new("CREATE SCHEMA "+Q(s.Key.Name)+" AUTHORIZATION [dbo];",[]));
        foreach(var s in a.Values.Where(x=>x.Key.Kind==ObjectKind.Sequence&&!b.ContainsKey(x.Id)))
        {
            if(b.Values.Any(x=>x.Key.Parent is null&&x.Key.Kind is not (ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)&&x.Key.Schema.Equals(s.Key.Schema,StringComparison.OrdinalIgnoreCase)&&x.Key.Name.Equals(s.Key.Name,StringComparison.OrdinalIgnoreCase)))continue;
            var sid=new ObjectKey(ObjectKind.Schema,s.Key.Schema,s.Key.Schema).Id;
            if(!a.TryGetValue(sid,out var sourceSchema)||!DboSchema(sourceSchema)||!NoSchemaPermissions(source,s.Key.Schema)||!NoSchemaPermissions(target,s.Key.Schema))continue;
            ImmutableArray<string> deps=[];
            if(b.TryGetValue(sid,out var targetSchema)){if(!DboSchema(targetSchema)||sourceSchema.Definition!=targetSchema.Definition)continue;}
            else if(output.ContainsKey(sid))deps=[sid];else continue;
            if(Sequence(s) is { } sql)output.Add(s.Id,new(sql,deps));
        }
        return output;
    }
}
