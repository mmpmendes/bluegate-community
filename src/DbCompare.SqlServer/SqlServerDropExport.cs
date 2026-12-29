using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.SqlServer;

internal sealed record ObservedSqlDatabase(string Server,string Database,int DatabaseId,string Address,int Port);
internal sealed record DropPhysicalObject(ObjectKey Key,int SchemaId,int ObjectId,string Type,string? Modified,string? ModuleHash=null,string? SequenceCurrent=null);
internal sealed record DropObservation(ObservedSqlDatabase? Identity,bool DdlSafe,ImmutableDictionary<string,DropPhysicalObject> Objects);
internal sealed record DropCandidate(string Sql,DropPhysicalObject Guard,string? ExtraGuard=null);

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
    private static string NamespaceName(string schema,string name)=>schema+"\0"+name;
    private sealed record Permissions(HashSet<string> Schemas,HashSet<string> Objects)
    {
        public bool None(ObjectKey key)=>key.Kind==ObjectKind.Schema?!Schemas.Contains(key.Name):!Objects.Contains(NamespaceName(key.Schema,key.Name));
    }
    private static Permissions? PermissionsOf(CatalogSnapshot target)
    {
        var p=target.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        if(p is null)return null;
        using var j=JsonDocument.Parse(p.Definition);if(j.RootElement.ValueKind!=JsonValueKind.Array)return null;
        var schemas=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var objects=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in j.RootElement.EnumerateArray())
        {
            var cls=row.GetProperty("class_desc").GetString();
            if(cls=="SCHEMA")
            {var schema=row.GetProperty("objectName").GetString();if(schema is null)return null;schemas.Add(schema);}
            if(cls=="OBJECT_OR_COLUMN")
            {var schema=row.GetProperty("objectSchema").GetString();var name=row.GetProperty("objectName").GetString();if(schema is null||name is null)return null;objects.Add(NamespaceName(schema,name));}
        }
        return new(schemas,objects);
    }
    private static HashSet<string>? DefaultSchemas(CatalogSnapshot target)
    {
        var principal=target.Objects.SingleOrDefault(x=>x.Key.Kind==ObjectKind.Principal&&x.Key.Name=="database_principals");
        if(principal is null)return null;
        using var p=JsonDocument.Parse(principal.Definition);if(p.RootElement.ValueKind!=JsonValueKind.Array)return null;
        return p.RootElement.EnumerateArray().Select(x=>x.GetProperty("default_schema_name").GetString()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
    private static HashSet<string>? InboundReferences(CatalogSnapshot target,IReadOnlySet<string> ids)
    {
        // Parse each module once, not once per target-only object. Unknown or
        // dynamic callers are not evidence of absence of inbound dependencies.
        var result=new HashSet<string>(StringComparer.Ordinal);
        foreach(var module in target.Objects.Where(o=>IsModule(o.Key.Kind)))
        {
            if(!SqlServerModuleExport.HasProvenDefinition(module))return null;
            using var j=JsonDocument.Parse(module.Definition);
            var refs=j.RootElement.GetProperty("moduleMeta").GetProperty("refs");
            if(refs.ValueKind==JsonValueKind.Null)continue;
            if(refs.ValueKind!=JsonValueKind.Array)return null;
            foreach(var r in refs.EnumerateArray())
            {
                if(r.GetProperty("referenced_class").GetInt32()!=1||r.GetProperty("referenced_server_name").ValueKind!=JsonValueKind.Null||r.GetProperty("referenced_database_name").ValueKind!=JsonValueKind.Null||
                    r.GetProperty("is_caller_dependent").GetBoolean()||r.GetProperty("is_ambiguous").GetBoolean())return null;
                var schema=r.GetProperty("refSchema").GetString();var name=r.GetProperty("refName").GetString();
                var kind=r.GetProperty("refType").GetString() switch {"U"=>ObjectKind.Table,"V"=>ObjectKind.View,"FN" or "IF" or "TF"=>ObjectKind.Function,"P"=>ObjectKind.Procedure,"SO"=>ObjectKind.Sequence,_=>ObjectKind.Other};
                if(schema is null||name is null||kind==ObjectKind.Other)return null;
                var key=new ObjectKey(kind,schema,name).Id;if(!ids.Contains(key))return null;result.Add(key);
            }
        }
        return result;
    }
    private static bool ValidHash(string? hash)=>hash is { Length:64 }&&hash.All(Uri.IsHexDigit);
    private static string? SequenceGuard(CatalogObject o,DropPhysicalObject g)
    {
        if(string.IsNullOrWhiteSpace(g.SequenceCurrent))return null;
        using var j=JsonDocument.Parse(o.Definition);var s=j.RootElement.GetProperty("sequence")[0];
        string Value(string property)=>s.GetProperty(property).GetString()??throw new InvalidOperationException("Missing sequence metadata");
        var cache=s.GetProperty("cache_size");
        return "IF NOT EXISTS(SELECT 1 FROM sys.sequences q WHERE q.object_id="+N(g.ObjectId)+
            " AND "+Match("TYPE_NAME(q.user_type_id)",Value("typeName"))+
            " AND "+Match("q.start_value",Value("startValue"))+" AND "+Match("q.increment",Value("incrementValue"))+
            " AND "+Match("q.minimum_value",Value("minValue"))+" AND "+Match("q.maximum_value",Value("maxValue"))+
            " AND q.is_cycling="+(s.GetProperty("is_cycling").GetBoolean()?"1":"0")+" AND q.is_cached="+(s.GetProperty("is_cached").GetBoolean()?"1":"0")+
            " AND q.cache_size "+(cache.ValueKind==JsonValueKind.Null?"IS NULL":"="+N(cache.GetInt32()))+
            " AND "+Match("q.current_value",g.SequenceCurrent)+") THROW 50000, 'Reviewed sequence configuration or counter changed', 1;";
    }
    internal static Dictionary<string,DropCandidate> Build(CatalogSnapshot source,CatalogSnapshot target,DropObservation? src,DropObservation? dst)
    {
        var output=new Dictionary<string,DropCandidate>(StringComparer.Ordinal);
        if(src is null||dst is null||!dst.DdlSafe||!Distinct(src.Identity,dst.Identity))return output;
        // Synonyms and other unmodelled object families may hide dependencies.
        // Also require every observed module to exist in the visible catalogue.
        var targetById=target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var targetIds=targetById.Keys.ToHashSet(StringComparer.Ordinal);
        if(target.Objects.Any(o=>o.Key.Kind==ObjectKind.Other)||
            dst.Objects.Values.Any(o=>IsModule(o.Key.Kind)&&(!targetIds.Contains(o.Key.Id)||!ValidHash(o.ModuleHash))))return output;
        Permissions? permissions;HashSet<string>? defaultSchemas;HashSet<string>? inbound;
        try{permissions=PermissionsOf(target);defaultSchemas=DefaultSchemas(target);inbound=InboundReferences(target,targetIds);}
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException){return output;}
        if(permissions is null||defaultSchemas is null||inbound is null)return output;
        var occupiedSchemas=target.Objects.Where(o=>o.Key.Kind is not (ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal)).Select(o=>o.Key.Schema).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sourceIds=source.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        var sourceNames=source.Objects.Where(o=>o.Key.Kind is not (ObjectKind.Permission or ObjectKind.Principal)).Select(o=>NamespaceName(o.Key.Schema,o.Key.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var o in target.Objects.Where(o=>o.Key.Kind is ObjectKind.Schema or ObjectKind.Sequence or ObjectKind.View))
        {
            if(sourceIds.Contains(o.Id)||!o.Supported||!dst.Objects.TryGetValue(o.Id,out var guard))continue;
            if(sourceNames.Contains(NamespaceName(o.Key.Schema,o.Key.Name)))continue;
            try
            {
                if(!permissions.None(o.Key)||inbound.Contains(o.Id))continue;
                if(o.Key.Kind==ObjectKind.Schema)
                {
                    using var schemaJson=JsonDocument.Parse(o.Definition);
                    if(guard.SchemaId<=0||guard.Type!="SCHEMA"||schemaJson.RootElement.GetProperty("owner").GetString()!="dbo"||occupiedSchemas.Contains(o.Key.Name)||defaultSchemas.Contains(o.Key.Name))continue;
                    output.Add(o.Id,new("DROP SCHEMA "+Q(o.Key.Name)+";",guard));continue;
                }
                if(guard.ObjectId<=0||guard.SchemaId<=0||string.IsNullOrWhiteSpace(guard.Modified))continue;
                if(!targetById.TryGetValue(new ObjectKey(ObjectKind.Schema,o.Key.Schema,o.Key.Schema).Id,out var schema)||!schema.Supported||!permissions.None(schema.Key))continue;
                using(var j=JsonDocument.Parse(schema.Definition))if(j.RootElement.GetProperty("owner").GetString()!="dbo")continue;
                if(o.Key.Kind==ObjectKind.Sequence&&guard.Type=="SO"&&SqlServerStructuralExport.IndependentSequence(o)&&SequenceGuard(o,guard) is { } sequenceGuard)
                    output.Add(o.Id,new("DROP SEQUENCE "+Q(o.Key.Schema)+"."+Q(o.Key.Name)+";",guard,sequenceGuard));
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
        "IF NOT EXISTS(SELECT 1 FROM sys.objects WHERE object_id="+N(g.ObjectId)+" AND schema_id="+N(g.SchemaId)+" AND "+Match("name",g.Key.Name)+" AND "+Match("RTRIM(type)",g.Type)+" AND "+Match("CONVERT(nvarchar(30),modify_date,126)",g.Modified!)+
        (ValidHash(g.ModuleHash)?" AND HASHBYTES('SHA2_256',CONVERT(varbinary(max),OBJECT_DEFINITION(object_id)))=0x"+g.ModuleHash:"")+") THROW 50000, 'Reviewed object metadata changed', 1;";
    // Shared runtime checks for operations requiring the physical observation.
    // These are the identical guards used by DROP; no bypass for relaxation.
    private static List<string> ObservedRuntimeGuards(DropObservation observation)
    {
        var i=observation.Identity??throw new PlanBlockedException("physical_identity","Physical destination identity is required");
        var statements=new List<string>{
            "IF NOT ("+Match("SERVERPROPERTY('ServerName')",i.Server)+" AND "+Match("DB_NAME()",i.Database)+" AND ISNULL(DB_ID(),-1)="+N(i.DatabaseId)+" AND "+Match("CONNECTIONPROPERTY('local_net_address')",i.Address)+" AND ISNULL(CONVERT(int,CONNECTIONPROPERTY('local_tcp_port')),-1)="+N(i.Port)+") THROW 50000, 'Reviewed physical destination mismatch', 1;",
            "IF ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")<>1 THROW 50000, 'Complete catalog visibility required', 1;",
            "IF ("+SqlServerDropObservation.CompleteServerMetadataQuery+")<>1 THROW 50000, 'Complete server trigger visibility required', 1;",
            "IF EXISTS(SELECT 1 FROM sys.triggers WHERE parent_class=0 AND is_disabled=0) OR EXISTS(SELECT 1 FROM sys.server_triggers WHERE is_disabled=0) THROW 50000, 'Enabled DDL trigger', 1;"
        };
        statements.Add("IF EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND parent_object_id=0 AND type NOT IN ('U','V','P','PC','FN','IF','TF','FS','FT','SO','TR','TA')) THROW 50000, 'Unproven object dependencies', 1;");
        var modules=observation.Objects.Values.Where(o=>IsModule(o.Key.Kind)).OrderBy(x=>x.ObjectId).ToArray();
        statements.Add("IF (SELECT COUNT_BIG(*) FROM sys.objects WHERE is_ms_shipped=0 AND type IN ('V','P','PC','FN','IF','TF','FS','FT','TR','TA'))<>"+N(modules.Length)+" THROW 50000, 'Module inventory changed since review', 1;");
        foreach(var m in modules)statements.Add(ObjectGuard(m));
        return statements;
    }
    internal static string? RelaxationGuard(CatalogSnapshot source,CatalogSnapshot target,DropObservation? src,DropObservation? dst,ObjectKey table)
    {
        if(src is null||dst is null||!src.DdlSafe||!dst.DdlSafe||!Distinct(src.Identity,dst.Identity)||table.Kind!=ObjectKind.Table||
            !src.Objects.TryGetValue(table.Id,out var s)||!dst.Objects.TryGetValue(table.Id,out var t)||s.Type!="U"||t.Type!="U"||
            s.ObjectId<=0||t.ObjectId<=0||s.SchemaId<=0||t.SchemaId<=0||string.IsNullOrWhiteSpace(s.Modified)||string.IsNullOrWhiteSpace(t.Modified))return null;
        static bool CompleteModules(CatalogSnapshot c,DropObservation o)
        {
            var known=c.Objects.Where(x=>IsModule(x.Key.Kind)).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            var observed=o.Objects.Values.Where(x=>IsModule(x.Key.Kind)).ToArray();
            return known.SetEquals(observed.Select(x=>x.Key.Id))&&observed.All(x=>x.ObjectId>0&&x.SchemaId>0&&!string.IsNullOrWhiteSpace(x.Modified)&&ValidHash(x.ModuleHash));
        }
        if(!CompleteModules(source,src)||!CompleteModules(target,dst))return null;
        var guard=ObservedRuntimeGuards(dst);
        guard.Add(ObjectGuard(t));
        return string.Join("\n",guard);
    }
    internal static string Script(DropObservation observation,ImmutableArray<string> selected,Dictionary<string,DropCandidate> drops)
    {
        if(observation.Identity is null)throw new PlanBlockedException("drop_identity","Destructive export requires physical destination identity");
        if(!observation.DdlSafe||selected.Any(id=>!drops.ContainsKey(id)))throw new PlanBlockedException("drop_metadata","Destructive export requires complete metadata");
        var statements=new List<string>{
            "-- SQL Server reviewed DESTRUCTIVE manual drop export only; verify a current backup and exclusive maintenance window.",
            "SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;",
            "BEGIN TRY","BEGIN TRANSACTION;"
        };
        // Same destination, metadata, trigger and caller guards as before.
        statements.AddRange(ObservedRuntimeGuards(observation));
        foreach(var id in selected.Order(StringComparer.Ordinal))
        {
            var g=drops[id].Guard;
            if(g.Key.Kind==ObjectKind.Schema)
            {
                statements.Add("IF NOT EXISTS(SELECT 1 FROM sys.schemas WHERE schema_id="+N(g.SchemaId)+" AND "+Match("name",g.Key.Name)+" AND USER_NAME(principal_id)=N'dbo') OR EXISTS(SELECT 1 FROM sys.objects WHERE schema_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.types WHERE schema_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id="+N(g.SchemaId)+") OR EXISTS(SELECT 1 FROM sys.database_principals WHERE "+"default_schema_name="+L(g.Key.Name)+") THROW 50000, 'Reviewed schema no longer empty/independent', 1;");
            }
            else
            {
                statements.Add(ObjectGuard(g));
                statements.Add("IF NOT EXISTS(SELECT 1 FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id WHERE o.object_id="+N(g.ObjectId)+" AND o.principal_id IS NULL AND USER_NAME(s.principal_id)=N'dbo') OR EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id="+N(g.SchemaId)+") THROW 50000, 'Reviewed ownership/schema permissions changed', 1;");
                if(drops[id].ExtraGuard is { } extra)statements.Add(extra);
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
