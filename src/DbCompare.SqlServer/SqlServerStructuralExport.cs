using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// DDL metadata, not inferred text. Source-only dbo-owned schemas and
// standalone integer sequence creation/configuration. Never copy a live
// counter, issue RESTART, change owner/grants, or auto-apply sequences.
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
    private static BigInteger? Integer(JsonElement node,string key)
    {
        var val=node.GetProperty(key).GetString();
        return BigInteger.TryParse(val,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var n)&&n.ToString(CultureInfo.InvariantCulture)==val?n:null;
    }
    private static string Number(BigInteger value)=>value.ToString(CultureInfo.InvariantCulture);
    private sealed record SequenceSpec(string Type,BigInteger Start,BigInteger Increment,BigInteger Min,BigInteger Max,bool Cycling,bool Cached,int? CacheSize)
    {
        public string Options=>"INCREMENT BY "+Number(Increment)+" MINVALUE "+Number(Min)+" MAXVALUE "+Number(Max)+" "+(Cycling?"CYCLE":"NO CYCLE")+" "+(Cached?"CACHE"+(CacheSize is { } n?" "+n.ToString(CultureInfo.InvariantCulture):""):"NO CACHE");
    }
    private static SequenceSpec? Sequence(CatalogObject o)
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
            var (low,high)=type switch {"tinyint"=>(new BigInteger(byte.MinValue),new BigInteger(byte.MaxValue)),"smallint"=>(new BigInteger(short.MinValue),new BigInteger(short.MaxValue)),"int"=>(new BigInteger(int.MinValue),new BigInteger(int.MaxValue)),_=>(new BigInteger(long.MinValue),new BigInteger(long.MaxValue))};
            if(min<low||max>high||min>=max||start<min||start>max||inc==0||inc<low&&type!="tinyint"||inc>high)return null;
            var cache=s.GetProperty("cache_size");var cached=s.GetProperty("is_cached").GetBoolean();
            if(!cached&&cache.ValueKind!=JsonValueKind.Null)return null;
            int? size=null;if(cached&&cache.ValueKind!=JsonValueKind.Null){if(!cache.TryGetInt32(out var n)||n<1)return null;size=n;}
            return new(type,start.Value,inc.Value,min.Value,max.Value,s.GetProperty("is_cycling").GetBoolean(),cached,size);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException){return null;}
    }
    internal static bool IndependentSequence(CatalogObject o)=>Sequence(o) is not null;
    private static bool SameOtherMetadata(CatalogObject a,CatalogObject b)
    {
        try
        {
            var x=JsonNode.Parse(a.Definition)?.AsObject();var y=JsonNode.Parse(b.Definition)?.AsObject();
            if(x is null||y is null||!x.Remove("sequence")||!y.Remove("sequence"))return false;
            return JsonNode.DeepEquals(x,y);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException){return false;}
    }
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var b=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var output=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        foreach(var s in a.Values.Where(x=>x.Key.Kind==ObjectKind.Schema&&!b.ContainsKey(x.Id)))
            if(s.Key.Schema==s.Key.Name&&!b.Values.Any(x=>x.Key.Kind==ObjectKind.Schema&&x.Key.Name.Equals(s.Key.Name,StringComparison.OrdinalIgnoreCase))&&NoSchemaPermissions(source,s.Key.Name)&&NoSchemaPermissions(target,s.Key.Name))
            {
                var owner=SqlServerEmptySchemaApply.IndependentOwner(source,target,s);
                if(owner is not null)output.Add(s.Id,new("CREATE SCHEMA "+Q(s.Key.Name)+" AUTHORIZATION "+Q(owner)+";",[],AutoEmptySchema:true));
                else if(DboSchema(s))output.Add(s.Id,new("CREATE SCHEMA "+Q(s.Key.Name)+" AUTHORIZATION [dbo];",[]));
            }
        foreach(var s in a.Values.Where(x=>x.Key.Kind==ObjectKind.Sequence))
        {
            var sid=new ObjectKey(ObjectKind.Schema,s.Key.Schema,s.Key.Schema).Id;
            if(!a.TryGetValue(sid,out var sourceSchema)||!DboSchema(sourceSchema)||!NoSchemaPermissions(source,s.Key.Schema)||!NoSchemaPermissions(target,s.Key.Schema)||Sequence(s) is not { } desired)continue;
            ImmutableArray<string> deps=[];
            if(b.TryGetValue(sid,out var targetSchema)){if(!DboSchema(targetSchema)||sourceSchema.Definition!=targetSchema.Definition)continue;}
            else if(output.ContainsKey(sid))deps=[sid];else continue;
            var name=Q(s.Key.Schema)+"."+Q(s.Key.Name);
            if(b.TryGetValue(s.Id,out var existing))
            {
                if(deps.Length!=0||existing.Definition==s.Definition||Sequence(existing) is not { } previous||!SameOtherMetadata(s,existing))continue;
                // Alter only monotone non-cycling integer sequences, preserve
                // type and original start, never shrink bounds or flip direction.
                // ALTER without RESTART deliberately leaves the live counter
                // under destination control; generation cadence/cache may change.
                if(desired.Type!=previous.Type||desired.Start!=previous.Start||desired.Cycling||previous.Cycling||
                    desired.Increment.Sign!=previous.Increment.Sign||desired.Min>previous.Min||desired.Max<previous.Max)continue;
                output.Add(s.Id,new("ALTER SEQUENCE "+name+" "+desired.Options+";",[]));continue;
            }
            if(b.Values.Any(x=>x.Key.Parent is null&&x.Key.Kind is not (ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)&&x.Key.Schema.Equals(s.Key.Schema,StringComparison.OrdinalIgnoreCase)&&x.Key.Name.Equals(s.Key.Name,StringComparison.OrdinalIgnoreCase)))continue;
            output.Add(s.Id,new("CREATE SEQUENCE "+name+" AS "+desired.Type+" START WITH "+Number(desired.Start)+" "+desired.Options+";",deps));
        }
        return output;
    }
}
