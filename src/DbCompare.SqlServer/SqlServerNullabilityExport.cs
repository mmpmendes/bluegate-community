using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Guarded export, deliberately narrow: one integer nullability change
// in an otherwise identical ordinary heap with proven empty dependencies.
// A physical target guard is supplied by the adapter, never inferred from an
// endpoint name. Runtime checks are complementary to the maintenance window.
internal static class SqlServerNullabilityExport
{
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string L(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
    private static string N(int value)=>value.ToString(CultureInfo.InvariantCulture);
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool expected)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b==expected;
    private static bool Zero(JsonNode? n,string key)=>n?[key] is JsonValue v&&v.TryGetValue<int>(out var i)&&i==0;
    private static bool Null(JsonObject n,string key)=>n.ContainsKey(key)&&n[key] is null;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray {Count:0});
    private static readonly string[] ColumnFlags=["has_bound_rule","has_legacy_default","is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics"];
    private static readonly string[] TableFlags=["is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","has_change_tracking","has_fulltext_index","has_extended_properties","large_value_types_out_of_row","is_remote_data_archive_enabled","has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table"];
    private static readonly Dictionary<string,(int Length,int Precision)> Types=new(StringComparer.Ordinal)
    { ["tinyint"]=(1,3),["smallint"]=(2,5),["int"]=(4,10),["bigint"]=(8,19) };

    internal static bool OrdinaryColumn(JsonObject c)=>S(c,"typeSchema")=="sys"&&ColumnFlags.All(n=>Flag(c,n,false))&&
        Zero(c,"generated_always_type")&&Zero(c,"xml_collection_id")&&Null(c,"encryption_type")&&Null(c,"defaultDefinition")&&
        Null(c,"computedDefinition")&&Null(c,"identitySeed")&&Null(c,"identityIncrement")&&Null(c,"identityNotForReplication")&&
        (Flag(c,"is_ansi_padded",false)||Flag(c,"is_ansi_padded",true));

    internal static bool OrdinaryTable(CatalogObject o,JsonObject p)=>o.Supported&&S(p,"objectType")=="USER_TABLE"&&TableFlags.All(n=>Flag(p,n,false))&&
        Zero(p,"temporal_type")&&Zero(p,"ledger_type")&&Zero(p,"text_in_row_limit")&&Flag(p,"uses_ansi_nulls",true)&&S(p,"lock_escalation_desc")=="TABLE"&&Zero(p,"durability")&&!string.IsNullOrEmpty(S(p,"databaseCollation"))&&!string.IsNullOrEmpty(S(p,"defaultTableFilegroup"))&&
        Empty(p,"children")&&Empty(p,"indexes")&&p["columns"] is JsonArray a&&a.Count!=0&&a.All(c=>c is JsonObject x&&OrdinaryColumn(x));
    internal static bool DboSchema(CatalogObject s)=>s.Supported&&JsonNode.Parse(s.Definition) is JsonObject o&&S(o,"owner")=="dbo";

    // Any unknown object or module proof defeats absence of dependencies.
    // Unknown consumers outside the database still require operator review.
    private static bool IndependentStructure(CatalogSnapshot snap,ObjectKey table)
    {
        if(snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Other))return false;
        var ids=snap.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        foreach(var o in snap.Objects)
        {
            if(o.Key.Kind is ObjectKind.Constraint or ObjectKind.Index && o.Key.Schema==table.Schema&&o.Key.Parent==table.Name)return false;
            if(o.Key.Kind==ObjectKind.Constraint)
            {
                var j=JsonNode.Parse(o.Definition);
                if(S(j,"type_desc")=="FOREIGN_KEY_CONSTRAINT"&&
                    (S(j,"referenceSchema") is null||S(j,"referenceTable") is null||
                    (S(j,"referenceSchema")==table.Schema&&S(j,"referenceTable")==table.Name)))return false;
            }
            if(o.Key.Kind is ObjectKind.View or ObjectKind.Procedure or ObjectKind.Function or ObjectKind.Trigger)
            {
                if(!SqlServerModuleExport.HasProvenDefinition(o))return false;
                var meta=JsonNode.Parse(o.Definition)?["moduleMeta"] as JsonObject;
                if(meta is null||!meta.ContainsKey("refs"))return false;
                if(meta["refs"] is null)continue;
                if(meta["refs"] is not JsonArray refs)return false;
                foreach(var r in refs)
                {
                    var schema=S(r,"refSchema");var name=S(r,"refName");
                    var kind=S(r,"refType") switch {"U"=>ObjectKind.Table,"V"=>ObjectKind.View,"FN" or "IF" or "TF"=>ObjectKind.Function,"P"=>ObjectKind.Procedure,_=>ObjectKind.Other};
                    if(schema is null||name is null||kind==ObjectKind.Other||!ids.Contains(new ObjectKey(kind,schema,name).Id)||schema==table.Schema&&name==table.Name)return false;
                }
            }
        }
        return true;
    }

    private enum AclObservation { Incomplete, Applicable, NoApplicableEntry }

    // Shared facts only. No inference about effective rights or visibility.
    private static AclObservation ObserveAcl(CatalogSnapshot snap, ObjectKey table)
    {
        var permissions=snap.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        if (permissions is null || JsonNode.Parse(permissions.Definition) is not JsonArray rows)
            return AclObservation.Incomplete;
        foreach (var row in rows)
        {
            var kind = S(row, "class_desc");
            if (kind is null) return AclObservation.Incomplete;
            if (kind is not ("SCHEMA" or "OBJECT_OR_COLUMN")) continue;
            var name = S(row, "objectName");
            if (name is null) return AclObservation.Incomplete;
            if (kind == "SCHEMA")
            {
                if (name == table.Schema) return AclObservation.Applicable;
                continue;
            }
            var schema = S(row, "objectSchema");
            if (schema is null) return AclObservation.Incomplete;
            if (schema == table.Schema && name == table.Name) return AclObservation.Applicable;
        }
        return AclObservation.NoApplicableEntry;
    }

    // Existing policy for other operations.
    internal static bool Independent(CatalogSnapshot snap, ObjectKey table) =>
        IndependentStructure(snap, table) && ObserveAcl(snap, table) == AclObservation.NoApplicableEntry;

    internal enum NullabilityProfile { IncompleteObservation, IndependenceUnproven, ExplicitAclUnqualified, Ordinary }

    // Only the independence stage of nullability planning. All other checks still apply.
    internal static NullabilityProfile AssessNullability(CatalogSnapshot snap, ObjectKey table)
    {
        if (!IndependentStructure(snap, table)) return NullabilityProfile.IndependenceUnproven;
        return ObserveAcl(snap, table) switch
        {
            AclObservation.NoApplicableEntry => NullabilityProfile.Ordinary,
            AclObservation.Applicable => NullabilityProfile.ExplicitAclUnqualified,
            _ => NullabilityProfile.IncompleteObservation
        };
    }

    private static string? Candidate(CatalogObject source,CatalogObject target,CatalogObject tableSource,CatalogObject tableTarget,CatalogSnapshot a,CatalogSnapshot b,string physicalGuard)
    {
        var c=JsonNode.Parse(source.Definition)?.AsObject();var d=JsonNode.Parse(target.Definition)?.AsObject();
        var p=JsonNode.Parse(tableSource.Definition)?.AsObject();var q=JsonNode.Parse(tableTarget.Definition)?.AsObject();
        if(c is null||d is null||p is null||q is null||!source.Supported||!target.Supported||
            !OrdinaryTable(tableSource,p)||!OrdinaryTable(tableTarget,q)||!OrdinaryColumn(c)||!OrdinaryColumn(d)||
            !(Flag(c,"is_nullable",true)&&Flag(d,"is_nullable",false)||Flag(c,"is_nullable",false)&&Flag(d,"is_nullable",true)))return null;
        var tighten=Flag(c,"is_nullable",false);
        var type=S(c,"typeName");if(type is null||!Types.TryGetValue(type,out var t)||c["max_length"]?.GetValue<int>()!=t.Length||
            c["precision"]?.GetValue<int>()!=t.Precision||!Zero(c,"scale")||!Null(c,"collation_name"))return null;
        var definition=SqlServerAdapter.SafeColumnDefinition(source,!tighten);
        if(definition is null||SqlServerAdapter.SafeColumnDefinition(target,false) is null)return null;
        var original=(JsonObject)c.DeepClone();c["is_nullable"]=tighten;if(!JsonNode.DeepEquals(c,d))return null;
        var columns=(JsonArray)p["columns"]!;var changed=columns.OfType<JsonObject>().SingleOrDefault(x=>S(x,"name")==source.Key.Name);
        var targetParent=((JsonArray)q["columns"]!).OfType<JsonObject>().SingleOrDefault(x=>S(x,"name")==source.Key.Name);
        if(changed is null||targetParent is null||!JsonNode.DeepEquals(changed,original)||!JsonNode.DeepEquals(targetParent,d))return null;
        changed["is_nullable"]=tighten;if(!JsonNode.DeepEquals(p,q))return null;
        if (AssessNullability(a, tableSource.Key) != NullabilityProfile.Ordinary ||
            AssessNullability(b, tableTarget.Key) != NullabilityProfile.Ordinary) return null;
        var table=Q(source.Key.Schema)+"."+Q(source.Key.Parent!);var column=Q(source.Key.Name);
        var alter="ALTER TABLE "+table+" ALTER COLUMN "+definition+";";
        using var r=new StringReader(alter);var parsed=new TSql160Parser(true).Parse(r,out var errors);
        if(errors.Count!=0||parsed is not TSqlScript script||script.Batches.Count!=1||script.Batches[0].Statements.Count!=1||
            script.Batches[0].Statements[0] is not AlterTableAlterColumnStatement)return null;
        var ordinal=d["ordinal"]?.GetValue<int>()??0;if(ordinal<=0)return null;
        var guard=physicalGuard+"\nDECLARE @lockProbe int; SELECT TOP(1) @lockProbe=1 FROM "+table+" WITH (TABLOCKX,HOLDLOCK);\n"+physicalGuard+"\n"+
            "IF ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")<>1 THROW 50000, 'Complete catalog visibility required', 1;\n"+
            "DECLARE @t int=OBJECT_ID("+L(table)+",N'U'); IF @t IS NULL THROW 50000,'Reviewed table missing',1;\n"+
            "IF NOT EXISTS(SELECT 1 FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.object_id=@t AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),"+L(source.Key.Schema)+") AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),"+L(source.Key.Parent!)+") AND t.principal_id IS NULL AND USER_NAME(s.principal_id)=N'dbo' AND t.temporal_type=0 AND t.ledger_type=0 AND t.is_dropped_ledger_table=0 AND t.is_memory_optimized=0 AND t.is_filetable=0 AND t.is_external=0 AND t.is_node=0 AND t.is_edge=0 AND t.is_replicated=0 AND t.is_merge_published=0 AND t.is_sync_tran_subscribed=0 AND t.has_replication_filter=0 AND t.is_tracked_by_cdc=0 AND t.uses_ansi_nulls=1 AND t.lock_escalation_desc=N'TABLE' AND t.durability=0 AND t.text_in_row_limit=0 AND t.large_value_types_out_of_row=0 AND t.is_remote_data_archive_enabled=0) THROW 50000,'Reviewed ordinary heap changed',1;\n"+
            "IF CONVERT(nvarchar(128),DATABASEPROPERTYEX(DB_NAME(),'Collation'))<>"+L(S(q,"databaseCollation")!)+" OR NOT EXISTS(SELECT 1 FROM sys.indexes i JOIN sys.filegroups f ON i.data_space_id=f.data_space_id WHERE i.object_id=@t AND i.index_id=0 AND f.is_default=1 AND f.name="+L(S(q,"defaultTableFilegroup")!)+") OR (SELECT COUNT(*) FROM sys.columns WHERE object_id=@t)<>"+N(columns.Count)+" THROW 50000,'Reviewed heap context changed',1;\n"+
            "IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=@t AND index_id>0) OR EXISTS(SELECT 1 FROM sys.objects WHERE parent_object_id=@t) OR EXISTS(SELECT 1 FROM sys.foreign_keys WHERE referenced_object_id=@t OR parent_object_id=@t) OR EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=@t) OR EXISTS(SELECT 1 FROM sys.change_tracking_tables WHERE object_id=@t) OR EXISTS(SELECT 1 FROM sys.fulltext_indexes WHERE object_id=@t) OR EXISTS(SELECT 1 FROM sys.extended_properties e WHERE e.class IN (1,7) AND (e.major_id=@t OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@t AND o.object_id=e.major_id))) OR EXISTS(SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_id=@t) OR EXISTS(SELECT 1 FROM sys.database_permissions WHERE (class=1 AND major_id=@t) OR (class=3 AND major_id=SCHEMA_ID("+L(source.Key.Schema)+"))) THROW 50000,'Reviewed heap dependencies changed',1;\n"+
            "IF EXISTS(SELECT 1 FROM sys.columns c JOIN sys.types ty ON c.user_type_id=ty.user_type_id WHERE c.object_id=@t AND (ty.is_user_defined=1 OR c.is_identity=1 OR c.is_computed=1 OR c.is_sparse=1 OR c.is_hidden=1 OR c.is_rowguidcol=1 OR c.is_filestream=1 OR c.is_column_set=1 OR c.generated_always_type<>0 OR c.xml_collection_id<>0 OR c.encryption_type IS NOT NULL OR c.default_object_id<>0 OR c.rule_object_id<>0)) OR EXISTS(SELECT 1 FROM sys.stats WHERE object_id=@t AND user_created=1) OR EXISTS(SELECT 1 FROM sys.masked_columns WHERE object_id=@t AND is_masked=1) OR EXISTS(SELECT 1 FROM sys.sensitivity_classifications WHERE major_id=@t) OR EXISTS(SELECT 1 FROM sys.partitions WHERE object_id=@t AND data_compression<>0) THROW 50000,'Reviewed column features changed',1;\n"+
            "IF NOT EXISTS(SELECT 1 FROM sys.columns c JOIN sys.types ty ON c.user_type_id=ty.user_type_id WHERE c.object_id=@t AND c.column_id="+N(ordinal)+" AND CONVERT(varbinary(512),c.name)=CONVERT(varbinary(512),"+L(source.Key.Name)+") AND ty.user_type_id=ty.system_type_id AND ty.name="+L(type)+" AND c.max_length="+N(t.Length)+" AND c.precision="+N(t.Precision)+" AND c.scale=0 AND c.collation_name IS NULL AND c.is_ansi_padded="+(Flag(d,"is_ansi_padded",true)?"1":"0")+" AND c.is_nullable="+(tighten?"1":"0")+") THROW 50000,'Reviewed "+(tighten?"NULL":"NOT NULL")+" column changed',1;";
        // SQL statement remains the exact reviewed type, never a conversion.
        // Confirm intended catalog outcome before enclosing transaction commits.
        // The exclusive lock is held through the native ALTER and its postconditions.
        // Never fill NULLs or alter values. The native NOT NULL validation remains authoritative.
        // The engine may require UPDATE permission even though the application
        // issues no UPDATE statement and preserves existing values. Do not grant it.
        var nullGuard=tighten?"\nIF ISNULL(HAS_PERMS_BY_NAME("+L(table)+",N'OBJECT',N'UPDATE'),0)<>1 THROW 50000,'Existing UPDATE permission is required for native NOT NULL validation; no rights are granted',1;"+
            "\nIF EXISTS(SELECT 1 FROM "+table+" WITH (TABLOCKX,HOLDLOCK) WHERE "+column+" IS NULL) THROW 50000,'Existing NULL values prevent tightening; no values changed',1;":"";
        return guard+nullGuard+"\n"+alter+"\nIF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=@t AND column_id="+N(ordinal)+" AND is_nullable="+(tighten?"0":"1")+" AND max_length="+N(t.Length)+" AND precision="+N(t.Precision)+" AND scale=0) THROW 50000,'"+(tighten?"Tightening":"Relaxation")+" postcondition failed',1;";
    }

    // Automatic support is deliberately narrower than the manual export.
    // Reuse the native dependency/visibility evidence required by independent
    // SQL Server 2022 UNIQUE indexes, and never infer it from table text.
    private static bool IsAutomatic(CatalogSnapshot source,CatalogSnapshot target,CatalogObject column,ObjectKey table)
    {
        const string version="SQL Server catalog major version: 16";
        var evidence=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
        return source.CoverageLimits.Contains(version)&&target.CoverageLimits.Contains(version)&&
            source.CoverageLimits.Contains(evidence)&&target.CoverageLimits.Contains(evidence)&&
            S(JsonNode.Parse(column.Definition),"typeName") is "int" or "bigint";
    }

    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target,Func<ObjectKey,string?>? guardForTable)
    {
        var result=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        if(guardForTable is null)return result;
        var a=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        foreach(var o in a.Values.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Parent is not null&&b.ContainsKey(x.Id)&&x.Definition!=b[x.Id].Definition))
        {
            var tid=new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent!).Id;
            var sid=new ObjectKey(ObjectKind.Schema,o.Key.Schema,o.Key.Schema).Id;
            if(!a.TryGetValue(tid,out var src)||!b.TryGetValue(tid,out var dst)||!a.TryGetValue(sid,out var ss)||!b.TryGetValue(sid,out var ts)||ss.Definition!=ts.Definition)continue;
            try
            {
                var physicalGuard=guardForTable(dst.Key);
                var tighten=Flag(JsonNode.Parse(o.Definition),"is_nullable",false);
                var automatic=IsAutomatic(source,target,o,dst.Key);
                // Tightening has no broader manual fallback: only the SQL Server 2022
                // independently proven int/bigint class is admitted.
                if(tighten&&!automatic)continue;
                if(!string.IsNullOrWhiteSpace(physicalGuard)&&DboSchema(ss)&&DboSchema(ts)&&Candidate(o,b[o.Id],src,dst,source,target,physicalGuard) is { } sql)result.Add(o.Id,new(sql,[],RequiresPhysicalObservation:true,AutoNullabilityTable:automatic?dst.Key:null,AutoNullabilityTighten:tighten));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException){/* Unknown metadata: no export. */}
        }
        return result;
    }
}
