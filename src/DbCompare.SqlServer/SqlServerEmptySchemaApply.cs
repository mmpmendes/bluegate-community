using System.Collections.Immutable;
using DbCompare.Core;
using System.Text.Json.Nodes;

namespace DbCompare.SqlServer;

public sealed record EmptySchemaExecution(string Sql,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage,string Owner);

// The automatic class is much narrower than structural manual export.
// A source-only schema must be independently empty with an equivalent SQL user owner, including
// non-object schema contents/lifetime dependencies checked by the catalogue.
public static class SqlServerEmptySchemaApply
{
    private const string Prefix="SQL Server independently empty schema: ";
    public static string Evidence(string id)=>Prefix+id;
    // A name alone is not evidence of the built-in principal or physical database ownership.
    public const string DboPrincipalEvidence="SQL Server 2022 built-in dbo principal matches database owner";
    public static string DboIndependenceEvidence(string id)=>"SQL Server 2022 independently empty dbo schema without named dependencies: "+id;
    static bool DboPrincipalObserved(CatalogSnapshot snapshot)=>
        snapshot.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)&&
        snapshot.CoverageLimits.Contains(DboPrincipalEvidence,StringComparer.Ordinal);
    static bool ReferencesSchema(CatalogSnapshot snapshot,CatalogObject schema)
    {
        foreach(var o in snapshot.Objects.Where(o=>o.Id!=schema.Id))
        {
            if(o.Dependencies.Contains(schema.Id,StringComparer.Ordinal))return true;
            // SQL Server catalog rows carry observed references (including unresolved, explicitly
            // named namespaces). Do not treat existing references as an independent empty schema.
            if(JsonNode.Parse(o.Definition) is JsonObject item)
            {
                static bool Named(JsonNode? refs,string name)=>refs is JsonArray rows&&rows.Any(r=>
                    string.Equals(r?["refSchema"]?.GetValue<string>(),name,StringComparison.OrdinalIgnoreCase));
                if(Named(item["refs"],schema.Key.Name)||Named(item["moduleMeta"]?["refs"],schema.Key.Name))return true;
            }
        }
        return false;
    }
    internal static string? IndependentOwner(CatalogSnapshot source,CatalogSnapshot target,CatalogObject schema)
    {
        var k=schema.Key;
        if(!schema.Supported||k.Kind!=ObjectKind.Schema||k.Parent is not null||k.Name!=k.Schema||string.IsNullOrWhiteSpace(k.Name)||
            !source.CoverageLimits.Contains(Evidence(schema.Id),StringComparer.Ordinal)||
            source.Objects.Any(x=>x.Key.Kind==ObjectKind.Schema&&x.Id!=schema.Id&&string.Equals(x.Key.Name,k.Name,StringComparison.OrdinalIgnoreCase))||
            source.Objects.Any(x=>x.Key.Kind is not (ObjectKind.Schema or ObjectKind.Principal or ObjectKind.Permission)&&
                string.Equals(x.Key.Schema,k.Name,StringComparison.OrdinalIgnoreCase))||
            target.Objects.Any(x=>string.Equals(x.Key.Schema,k.Name,StringComparison.OrdinalIgnoreCase)))return null;
        try
        {
            var owner=JsonNode.Parse(schema.Definition)?["owner"]?.GetValue<string>();
            if(string.IsNullOrWhiteSpace(owner)||owner.Length>128||owner.Equals("guest",StringComparison.OrdinalIgnoreCase))return null;
            if(owner.Equals("dbo",StringComparison.OrdinalIgnoreCase))
            {
                if(owner!="dbo"||!DboPrincipalObserved(source)||!DboPrincipalObserved(target)||
                    !source.CoverageLimits.Contains(DboIndependenceEvidence(schema.Id),StringComparer.Ordinal)||
                    ReferencesSchema(source,schema)||ReferencesSchema(target,schema))return null;
            }
            JsonNode? Principal(CatalogSnapshot snapshot)
            {
                var item=snapshot.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Principal&&o.Key.Name=="database_principals");
                if(item is null||JsonNode.Parse(item.Definition) is not JsonArray rows)return null;
                // Creating a previously nonexistent default schema can change
                // another principal's unqualified name resolution. Unknown or
                // reserved defaults therefore block the automatic namespace.
                if(rows.Any(n=>n is not JsonObject user||!user.ContainsKey("default_schema_name")||
                    string.Equals(user["default_schema_name"]?.GetValue<string>(),k.Name,StringComparison.OrdinalIgnoreCase)))return null;
                var p=rows.SingleOrDefault(n=>n?["name"]?.GetValue<string>()==owner);
                return p?["type_desc"]?.GetValue<string>()=="SQL_USER"&&p["is_fixed_role"]?.GetValue<bool>()==false&&
                    p["authentication_type_desc"]?.GetValue<string>() is "INSTANCE" or "DATABASE"?p:null;
            }
            var a=Principal(source);var b=Principal(target);
            return a is not null&&b is not null&&JsonNode.DeepEquals(a,b)?owner:null;
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return null;}
    }
    private static bool Version(CatalogSnapshot snapshot)=>snapshot.CoverageLimits.Any(x=>x is "SQL Server catalog major version: 16" or "SQL Server catalog major version: 17");
    public static EmptySchemaExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.TargetEndpoint is null||plan.Included.Length==0||
            !Version(report.Source)||!Version(report.Target)||plan.Changes.Any(c=>c.Key.Kind!=ObjectKind.Schema||c.Action!=ChangeAction.Add)||
            !plan.Changes.Select(c=>c.Id).ToHashSet(StringComparer.Ordinal).SetEquals(plan.Included))return null;
        var candidates=SqlServerStructuralExport.Build(report.Source,report.Target);
        if(plan.Included.Any(id=>!candidates.TryGetValue(id,out var c)||!c.AutoEmptySchema||c.Dependencies.Length!=0))return null;
        if(plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,candidates))return null;
        var selected=plan.Included.Order(StringComparer.Ordinal).ToArray();
        var source=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var owners=selected.Select(id=>IndependentOwner(report.Source,report.Target,source[id])).Distinct(StringComparer.Ordinal).ToArray();
        if(owners.Length!=1||owners[0] is not { } owner)return null;
        // Dbo-specific multi-command rollback has not been established. Retain
        // the existing ordinary-owner policy, but never apply grouped dbo schemas.
        if(owner=="dbo"&&(selected.Length!=1||plan.Requested.Length!=1||plan.Requested[0]!=selected[0]||
            !plan.AddedDependencies.IsEmpty||plan.Changes.Length!=1||plan.Changes[0].Id!=selected[0]))return null;
        string Literal(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
        // CREATE SCHEMA must be the first statement of its batch. Recreate the
        // exact typed SQL in sp_executesql, inside the bound serializable fixed
        // identity writer transaction; no raw/modified script is executed.
        var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n"+
            string.Join("\n",selected.Select(id=>"EXEC sys.sp_executesql "+Literal(candidates[id].Sql)+";"));
        return new(sql,selected.Select(id=>source[id]).ToImmutableArray(),selected.SelectMany(id=>owner=="dbo"?
            new[]{Evidence(id),DboIndependenceEvidence(id)}:new[]{Evidence(id)}).ToImmutableArray(),owner);
    }
}
