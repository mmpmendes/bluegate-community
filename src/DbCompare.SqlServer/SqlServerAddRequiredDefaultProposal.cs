using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Catalog-only proposal for a single int NOT NULL column + named literal DEFAULT.
// Separate from the nullable path. Not an export or execution capability.
// This is not an export or execution capability; physical evidence and runtime
// transaction, namespace, statistics and dependency defenses are still required.
internal sealed record SqlServerAddRequiredDefaultProposal(ObjectKey Table,ObjectKey Seed,ObjectKey Column,ObjectKey Constraint,string Sql,
    long Literal,ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget)
{
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool expected)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b==expected;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray {Count:0});
    private static bool Null(JsonObject n,string key)=>n.ContainsKey(key)&&n[key] is null;
    private static bool Child(CatalogObject o,ObjectKey table)=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name;
    internal static SqlServerAddRequiredDefaultProposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint)
    {
        if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||column.Kind!=ObjectKind.Column||constraint.Kind!=ObjectKind.Constraint||
            column.Schema!="dbo"||constraint.Schema!=column.Schema||column.Parent is null||constraint.Parent!=column.Parent||
            constraint.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||
            !source.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||!target.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal))return null;
        try
        {
            var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent);
            var a=source.Objects.SingleOrDefault(x=>x.Id==table.Id);var b=target.Objects.SingleOrDefault(x=>x.Id==table.Id);
            var newCol=source.Objects.SingleOrDefault(x=>x.Id==column.Id);var newDefault=source.Objects.SingleOrDefault(x=>x.Id==constraint.Id);
            if(a is not {Supported:true}||b is not {Supported:true}||newCol is not {Supported:true}||newDefault is not {Supported:true}||
                target.Objects.Any(x=>x.Id==column.Id||x.Id==constraint.Id||x.Key.Schema.Equals(constraint.Schema,StringComparison.OrdinalIgnoreCase)&&x.Key.Name.Equals(constraint.Name,StringComparison.OrdinalIgnoreCase)&&x.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)))return null;
            if(JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||
                !SqlServerExistingDefaultReview.OrdinaryTable(st)||!SqlServerExistingDefaultReview.OrdinaryTable(tt)||
                st["columns"] is not JsonArray {Count:2} sc||tt["columns"] is not JsonArray {Count:1} tc||
                st["children"] is not JsonArray {Count:1} dc||!Empty(tt,"children")||
                sc[0] is not JsonObject seed||sc[1] is not JsonObject nc||tc[0] is not JsonObject oldSeed||dc[0] is not JsonObject def||
                !SqlServerExistingDefaultReview.OrdinaryColumn(seed,"bigint")||!SqlServerExistingDefaultReview.OrdinaryColumn(nc,"int",2)||
                !Flag(seed,"is_nullable",false)||!Null(seed,"defaultDefinition")||!Flag(nc,"is_nullable",false)||
                !JsonNode.DeepEquals(seed,oldSeed)||S(nc,"name")!=column.Name||S(seed,"name") is not {Length:>0} seedName||
                seedName.Equals(column.Name,StringComparison.OrdinalIgnoreCase)||S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"name")!=constraint.Name||S(def,"constraintColumn")!=column.Name||
                S(def,"definition") is not { } expression||S(nc,"defaultDefinition")!=expression)return null;
            // Exactly a canonical, positive integer in the int range, wrapped as
            // SQL Server's literal DEFAULT catalog representation. No functions.
            var literalMatch=Regex.Match(expression,@"^\((?:\(([1-9][0-9]{0,9})\)|([1-9][0-9]{0,9}))\)$",RegexOptions.CultureInvariant);
            if(!literalMatch.Success||!int.TryParse(literalMatch.Groups[1].Success?literalMatch.Groups[1].Value:literalMatch.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var literal))return null;
            var seedKey=new ObjectKey(ObjectKind.Column,table.Schema,seedName,table.Name);
            var srcSeed=source.Objects.SingleOrDefault(x=>x.Id==seedKey.Id);var dstSeed=target.Objects.SingleOrDefault(x=>x.Id==seedKey.Id);
            if(srcSeed is not {Supported:true}||dstSeed is not {Supported:true}||
                !JsonNode.DeepEquals(JsonNode.Parse(srcSeed.Definition),seed)||!JsonNode.DeepEquals(JsonNode.Parse(dstSeed.Definition),oldSeed)||
                !JsonNode.DeepEquals(JsonNode.Parse(newCol.Definition),nc)||!JsonNode.DeepEquals(JsonNode.Parse(newDefault.Definition),def)||
                !a.Dependencies.SequenceEqual(b.Dependencies)||new[]{srcSeed,dstSeed,newCol,newDefault}.Any(x=>!x.Dependencies.SequenceEqual([table.Id]))||
                !source.Objects.Where(o=>Child(o,table)).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals([seedKey.Id,column.Id,constraint.Id])||
                !target.Objects.Where(o=>Child(o,table)).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals([seedKey.Id]))return null;
            // Compare all table attributes other than the two selected additions.
            st.Remove("columns");tt.Remove("columns");st.Remove("children");tt.Remove("children");
            if(!JsonNode.DeepEquals(st,tt))return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(x=>x.Id==table.Id?a:x).Concat([newCol,newDefault]),target.CoverageLimits);
            return new(table,seedKey,column,constraint,"ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+Q(column.Name)+" int NOT NULL CONSTRAINT "+Q(constraint.Name)+" DEFAULT "+expression+";",literal,[a,newCol,newDefault],expected);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }
}
