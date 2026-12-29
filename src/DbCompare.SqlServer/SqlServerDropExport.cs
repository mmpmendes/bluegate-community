using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.SqlServer;

internal sealed record ObservedSqlDatabase(string Server,string Database,int DatabaseId,string Address,int Port);
internal sealed record DropPhysicalObject(ObjectKey Key,int SchemaId,int ObjectId,string Type,string? Modified);
internal sealed record DropObservation(ObservedSqlDatabase? Identity,bool DdlSafe,ImmutableDictionary<string,DropPhysicalObject> Objects);
internal sealed record DropCandidate(string Sql,DropPhysicalObject Guard);

// Deliberately narrow destructive manual export. No automatic DROP. Both
// physical identities must be distinct, catalogue and server metadata proven,
// and target-only independent objects rechecked at execution by emitted guards.
internal static class SqlServerDropExport
{
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string L(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
    private static string N(int i)=>i.ToString(CultureInfo.InvariantCulture);
    private static bool Same(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static string Match(string expression,string expected)=>"CONVERT(varbinary(max),COALESCE(CONVERT(nvarchar(4000),"+expression+"),N''))=CONVERT(varbinary(max),"+L(expected)+")";
    internal static bool Distinct(ObservedSqlDatabase? a,ObservedSqlDatabase? b)=>
        a is not null&&b is not null&&a.DatabaseId>0&&b.DatabaseId>0&&a.Port>0&&b.Port>0&&
        !string.IsNullOrWhiteSpace(a.Server)&&!string.IsNullOrWhiteSpace(b.Server)&&!string.IsNullOrWhiteSpace(a.Address)&&!string.IsNullOrWhiteSpace(b.Address)&&
        !string.IsNullOrWhiteSpace(a.Database)&&!string.IsNullOrWhiteSpace(b.Database)&&
        !(a.DatabaseId==b.DatabaseId&&(Same(a.Server,b.Server)||Same(a.Address,b.Address)&&a.Port==b.Port));
    internal static bool SameObservation(DropObservation? a,DropObservation? b)=>
        a is not null&&b is not null&&a.Identity==b.Identity&&a.DdlSafe==b.DdlSafe&&a.Objects.Count==b.Objects.Count&&
        a.Objects.All(x=>b.Objects.TryGetValue(x.Key,out var value)&&x.Value==value);
    private static bool IsModule(ObjectKind k)=>k is ObjectKind.View or ObjectKind.Procedure or ObjectKind.Function or ObjectKind.Trigger;
    private static bool NoPermissions(CatalogSnapshot target,ObjectKey key)
    {
        var p=target.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        if(p is null)return false;
        using var j=JsonDocument.Parse(p.Definition);if(j.RootElement.ValueKind!=JsonValueKind.Array)return false;
        foreach(var row in j.RootElement.EnumerateArray())
        {
            var cls=row.GetProperty("class_desc").GetString();
            if(key.Kind==ObjectKind.Schema&&cls=="SCHEMA"&&Same(row.GetProperty("objectName").GetString(),key.Name))return false;
            if(key.Kind!=ObjectKind.Schema&&cls=="OBJECT_OR_COLUMN"&&Same(row.GetProperty("objectSchema").GetString(),key.Schema)&&Same(row.GetProperty("objectName").GetString(),key.Name))return false;
        }
        return true;
    }
    private static bool EmptyOrdinarySchema(CatalogSnapshot target,CatalogObject o)
    {
        using var j=JsonDocument.Parse(o.Definition);
        if(!o.Supported||j.RootElement.GetProperty("owner").GetString()!="dbo"||
            target.Objects.Any(x=>x.Id!=o.Id&&Same(x.Key.Schema,o.Key.Name)&&x.Key.Kind is not (ObjectKind.Permission or ObjectKind.Principal)))return false;
        var principal=target.Objects.SingleOrDefault(x=>x.Key.Kind==ObjectKind.Principal&&x.Key.Name=="database_principals");
        if(principal is null)return false;
        using var p=JsonDocument.Parse(principal.Definition);
        return p.RootElement.ValueKind==JsonValueKind.Array&&!p.RootElement.EnumerateArray().Any(x=>Same(x.GetProperty("default_schema_name").GetString(),o.Key.Name));
    }
    private static bool NoInbound(CatalogSnapshot target,CatalogObject selected)
    {
        foreach(var module in target.Objects.Where(o=>IsModule(o.Key.Kind)&&o.Id!=selected.Id))
        {
            // Unknown/dynamic/deferred references are not absence of dependencies.
            if(!SqlServerModuleExport.HasProvenDefinition(module))return false;
            using var j=JsonDocument.Parse(module.Definition);
            var refs=j.RootElement.GetProperty("moduleMeta").GetProperty("refs");
            if(refs.ValueKind==JsonValueKind.Null)continue;
            if(refs.ValueKind!=JsonValueKind.Array)return false;
            foreach(var r in refs.EnumerateArray())
            {
                if(r.GetProperty("referenced_class").GetInt32()!=1||r.GetProperty("referenced_server_name").ValueKind!=JsonValueKind.Null||r.GetProperty("referenced_database_name").ValueKind!=JsonValueKind.Null||
                    r.GetProperty("is_caller_dependent").GetBoolean()||r.GetProperty("is_ambiguous").GetBoolean())return false;
                var schema=r.GetProperty("refSchema").GetString();var name=r.GetProperty("refName").GetString();
                var kind=r.GetProperty("refType").GetString() switch {"U"=>ObjectKind.Table,"V"=>ObjectKind.View,"FN" or "IF" or "TF"=>ObjectKind.Function,"P"=>ObjectKind.Procedure,"SO"=>ObjectKind.Sequence,_=>ObjectKind.Other};
                if(schema is null||name is null||kind==ObjectKind.Other||!target.Objects.Any(x=>x.Id==new ObjectKey(kind,schema,name).Id)||Same(schema,selected.Key.Schema)&&Same(name,selected.Key.Name))return false;
            }
        }
        return true;
    }
    internal static Dictionary<string,DropCandidate> Build(CatalogSnapshot source,CatalogSnapshot target,DropObservation? src,DropObservation? dst)
    {
        var output=new Dictionary<string,DropCandidate>(StringComparer.Ordinal);
        if(src is null||dst is null||!dst.DdlSafe||!Distinct(src.Identity,dst.Identity))return output;
        // Synonyms and other unmodelled object families may hide dependencies.
        // Also require every observed module to exist in the visible catalogue.
        if(target.Objects.Any(o=>o.Key.Kind==ObjectKind.Other)||
            dst.Objects.Values.Any(o=>IsModule(o.Key.Kind)&&!target.Objects.Any(x=>x.Id==o.Key.Id)))return output;
        var sourceIds=source.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var o in target.Objects.Where(o=>o.Key.Kind is ObjectKind.Schema or ObjectKind.Sequence or ObjectKind.View))
        {
            if(sourceIds.Contains(o.Id)||!o.Supported||!dst.Objects.TryGetValue(o.Id,out var guard))continue;
            if(source.Objects.Any(x=>Same(x.Key.Schema,o.Key.Schema)&&Same(x.Key.Name,o.Key.Name)&&x.Key.Kind is not (ObjectKind.Permission or ObjectKind.Principal)))continue;
            try
            {
                if(!NoPermissions(target,o.Key)||!NoInbound(target,o))continue;
                if(o.Key.Kind==ObjectKind.Schema)
                {
                    if(guard.SchemaId<=0||guard.Type!="SCHEMA"||!EmptyOrdinarySchema(target,o))continue;
                    output.Add(o.Id,new("DROP SCHEMA "+Q(o.Key.Name)+";",guard));continue;
                }
                if(guard.ObjectId<=0||guard.SchemaId<=0||string.IsNullOrWhiteSpace(guard.Modified))continue;
                var schema=target.Objects.SingleOrDefault(x=>x.Key.Kind==ObjectKind.Schema&&x.Key.Schema==o.Key.Schema);
                if(schema is null||!schema.Supported||!NoPermissions(target,schema.Key))continue;
                using(var j=JsonDocument.Parse(schema.Definition))if(j.RootElement.GetProperty("owner").GetString()!="dbo")continue;
                if(o.Key.Kind==ObjectKind.Sequence&&guard.Type=="SO"&&SqlServerStructuralExport.IndependentSequence(o))
                    output.Add(o.Id,new("DROP SEQUENCE "+Q(o.Key.Schema)+"."+Q(o.Key.Name)+";",guard));
                else if(o.Key.Kind==ObjectKind.View&&guard.Type=="V"&&SqlServerModuleExport.HasProvenDefinition(o))
                {
                    using var view=JsonDocument.Parse(o.Definition);
                    if(view.RootElement.GetProperty("has_explicit_owner").ValueKind!=JsonValueKind.False||view.RootElement.GetProperty("has_security_policy").ValueKind!=JsonValueKind.False)continue;
                    output.Add(o.Id,new("DROP VIEW "+Q(o.Key.Schema)+"."+Q(o.Key.Name)+";",guard));
                }
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException){/* Unknown metadata; no destructive script. */}
        }
        return output;
    }
    private static string ObjectGuard(DropPhysicalObject g)=>
        "IF NOT EXISTS(SELECT 1 FROM sys.objects WHERE object_id="+N(g.ObjectId)+" AND schema_id="+N(g.SchemaId)+" AND "+Match("name",g.Key.Name)+" AND "+Match("RTRIM(type)",g.Type)+" AND "+Match("CONVERT(nvarchar(30),modify_date,126)",g.Modified!)+") THROW 50000, 'Reviewed object metadata changed', 1;";
    internal static string Script(DropObservation observation,ImmutableArray<string> selected,Dictionary<string,DropCandidate> drops)
    {
        var i=observation.Identity??throw new PlanBlockedException("drop_identity","Destructive export requires physical destination identity");
        if(!observation.DdlSafe||selected.Any(id=>!drops.ContainsKey(id)))throw new PlanBlockedException("drop_metadata","Destructive export requires complete metadata");
        var statements=new List<string>{
            "-- SQL Server reviewed DESTRUCTIVE manual drop export only; verify a current backup and exclusive maintenance window.",
            "SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;",
            "BEGIN TRY","BEGIN TRANSACTION;",
            "IF NOT ("+Match("SERVERPROPERTY('ServerName')",i.Server)+" AND "+Match("DB_NAME()",i.Database)+" AND ISNULL(DB_ID(),-1)="+N(i.DatabaseId)+" AND "+Match("CONNECTIONPROPERTY('local_net_address')",i.Address)+" AND ISNULL(CONVERT(int,CONNECTIONPROPERTY('local_tcp_port')),-1)="+N(i.Port)+") THROW 50000, 'Reviewed physical destination mismatch', 1;",
            "IF ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")<>1 THROW 50000, 'Complete catalog visibility required', 1;",
            "IF ("+SqlServerDropObservation.CompleteServerMetadataQuery+")<>1 THROW 50000, 'Complete server trigger visibility required', 1;",
            "IF EXISTS(SELECT 1 FROM sys.triggers WHERE parent_class=0 AND is_disabled=0) OR EXISTS(SELECT 1 FROM sys.server_triggers WHERE is_disabled=0) THROW 50000, 'Enabled DDL trigger', 1;"
        };
        // Invalidate if any known caller was added/replaced/modified since review.
        statements.Add("IF EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND parent_object_id=0 AND type NOT IN ('U','V','P','PC','FN','IF','TF','FS','FT','SO','TR','TA')) THROW 50000, 'Unproven object dependencies', 1;");
        var modules=observation.Objects.Values.Where(o=>IsModule(o.Key.Kind)).OrderBy(x=>x.ObjectId).ToArray();
        statements.Add("IF (SELECT COUNT_BIG(*) FROM sys.objects WHERE is_ms_shipped=0 AND type IN ('V','P','PC','FN','IF','TF','FS','FT','TR','TA'))<>"+N(modules.Length)+" THROW 50000, 'Module inventory changed since review', 1;");
        foreach(var m in modules)statements.Add(ObjectGuard(m));
        foreach(var id in selected.Order(StringComparer.Ordinal))
        {
            var g=drops[id].Guard;
            if(g.Key.Kind==ObjectKind.Schema)
            {
                statements.Add("IF NOT EXISTS(SELECT 1 FROM sys.schemas WHERE schema_id="+N(g.SchemaId)+" AND "+Match("name",g.Key.Name)+" AND USER_NAME(principal_id)=N'dbo') OR EXISTS(SELECT 1 FROM sys.objects WHERE schema_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.types WHERE schema_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.database_principals WHERE "+Match("default_schema_name",g.Key.Name)+") THROW 50000, 'Reviewed schema no longer empty/independent', 1;");
            }
            else
            {
                statements.Add(ObjectGuard(g));
                statements.Add("IF EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=1 AND major_id="+N(g.ObjectId)+") OR EXISTS(SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_id="+N(g.ObjectId)+" OR ("+Match("referenced_schema_name",g.Key.Schema)+" AND "+Match("referenced_entity_name",g.Key.Name)+")) THROW 50000, 'Reviewed object has permissions or dependencies', 1;");
                if(g.Key.Kind==ObjectKind.View)statements.Add("IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id="+N(g.ObjectId)+" AND index_id>0) THROW 50000, 'Reviewed view is indexed', 1;");
            }
        }
        // All guards first; any failure rolls back the whole selected set.
        statements.AddRange(selected.Order(StringComparer.Ordinal).Select(id=>drops[id].Sql));
        statements.AddRange(["COMMIT;","END TRY","BEGIN CATCH","IF @@TRANCOUNT>0 ROLLBACK;","THROW;","END CATCH;"]);
        return string.Join("\n",statements)+"\n";
    }
}
