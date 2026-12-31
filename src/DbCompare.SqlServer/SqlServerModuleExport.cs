using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal sealed record ModuleExport(string Sql,ImmutableArray<string> Dependencies,ObjectKey? AutoViewTable=null,ObjectKey? AutoConstraintTable=null,bool AutoEmptySchema=false,ObjectKey? AutoIndexTable=null,bool RequiresPhysicalObservation=false,bool AutoUniqueIndex=false,ObjectKey? AutoNullabilityTable=null,bool AutoUniqueIndexNullable=false,bool AutoNullabilityTighten=false,bool AutoUniqueIndexComposite=false,bool AutoUniqueIndexGuid=false);

internal static class SqlServerModuleExport
{
    private static bool ModuleKind(ObjectKind kind)=>kind is ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger;
    // Parse exactly one module, not arbitrary text. The catalog definition can contain
    // CREATE or ALTER after a previous deployment; only the leading verb is normalized.
    private static string? NormalizeHeader(ObjectKey key,string text,bool quoted)=>NormalizeHeader(key,text,quoted,out _);
    private static string? NormalizeHeader(ObjectKey key,string text,bool quoted,out ImmutableArray<string> staticCalls)
    {
        staticCalls=[];
        using var reader=new StringReader(text);
        var parser=new TSql160Parser(quoted);
        var fragment=parser.Parse(reader,out var errors);
        if(errors.Count!=0||fragment is not TSqlScript script||script.Batches.Count!=1||script.Batches[0].Statements.Count!=1)return null;
        var statement=script.Batches[0].Statements[0];
        SchemaObjectName? name=statement switch {
            ViewStatementBody v when key.Kind==ObjectKind.View=>v.SchemaObjectName,
            ProcedureStatementBody p when key.Kind==ObjectKind.Procedure&&p.ProcedureReference.Number is null=>p.ProcedureReference.Name,
            FunctionStatementBody f when key.Kind==ObjectKind.Function=>f.Name,
            TriggerStatementBody tr when key.Kind==ObjectKind.Trigger&&tr.TriggerObject.Name is { } parent&&parent.SchemaIdentifier?.Value==key.Schema&&parent.BaseIdentifier?.Value==key.Parent=>tr.Name,
            _=>null
        };
        if(name is null||name.Identifiers.Count!=2||name.SchemaIdentifier?.Value!=key.Schema||name.BaseIdentifier?.Value!=key.Name)return null;
        // Reject caller-dependent or dynamic execution and cross-database references
        // even if dependency catalog happens to omit them.
        var visitor=new UnsafeReferences(key.Kind);statement.Accept(visitor);if(visitor.Unsafe)return null;
        var tokens=statement.ScriptTokenStream.Skip(statement.FirstTokenIndex).Take(statement.LastTokenIndex-statement.FirstTokenIndex+1)
            .Where(t=>t.TokenType is not (TSqlTokenType.WhiteSpace or TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment)).Take(4).ToArray();
        if(tokens.Length<2)return null;
        var first=tokens[0];
        var verb=first.Text.ToUpperInvariant();
        if(verb is not ("CREATE" or "ALTER"))return null;
        var end=first.Offset+first.Text.Length;var next=tokens[1];
        if(verb=="CREATE"&&tokens.Length>=4&&tokens[1].Text.Equals("OR",StringComparison.OrdinalIgnoreCase)&&tokens[2].Text.Equals("ALTER",StringComparison.OrdinalIgnoreCase))
        {
            if(!text[end..tokens[1].Offset].All(char.IsWhiteSpace)||!text[(tokens[1].Offset+tokens[1].Text.Length)..tokens[2].Offset].All(char.IsWhiteSpace))return null;
            end=tokens[2].Offset+tokens[2].Text.Length;next=tokens[3];
        }
        // SQL Server stores CREATE OR ALTER as CREATE plus extra spaces. Normalize
        // that whitespace only; every token/body after the module class is exact.
        if(!text[end..next.Offset].All(char.IsWhiteSpace))return null;
        staticCalls=visitor.Calls.Order(StringComparer.Ordinal).ToImmutableArray();
        return text[..first.Offset]+"CREATE OR ALTER "+text[next.Offset..];
    }
    private sealed class UnsafeReferences(ObjectKind kind):TSqlFragmentVisitor
    {
        public bool Unsafe;
        public readonly HashSet<string> Calls=new(StringComparer.Ordinal);
        public override void ExplicitVisit(ExecuteStatement node)
        {
            // Only a static, exactly two-part ordinary procedure call inside a
            // stored procedure. Never permit a variable executable, dynamic SQL,
            // return-status assignment, remote/ad-hoc source or execution context.
            var spec=node.ExecuteSpecification;
            if(kind!=ObjectKind.Procedure||spec is null||spec.Variable is not null||spec.LinkedServer is not null||
                spec.ExecuteContext is not null||node.Options.Count!=0||
                spec.ExecutableEntity is not ExecutableProcedureReference call||call.AdHocDataSource is not null||
                call.ProcedureReference?.ProcedureVariable is not null||
                call.ProcedureReference?.ProcedureReference is not { } proc||proc.Number is not null||
                proc.Name?.Identifiers.Count!=2||proc.Name.SchemaIdentifier is null||
                proc.Name.SchemaIdentifier.Value.Equals("sys",StringComparison.OrdinalIgnoreCase)||
                proc.Name.SchemaIdentifier.Value.Equals("INFORMATION_SCHEMA",StringComparison.OrdinalIgnoreCase))
            {Unsafe=true;return;}
            Calls.Add(new ObjectKey(ObjectKind.Procedure,proc.Name.SchemaIdentifier.Value,proc.Name.BaseIdentifier.Value).Id);
            base.ExplicitVisit(node);
        }
        public override void ExplicitVisit(ExecuteAsStatement node){Unsafe=true;}
        public override void ExplicitVisit(RevertStatement node){Unsafe=true;}
        public override void ExplicitVisit(ExecuteInsertSource node){Unsafe=true;}
        public override void ExplicitVisit(AdHocTableReference node){Unsafe=true;}
        public override void ExplicitVisit(OpenQueryTableReference node){Unsafe=true;}
        public override void ExplicitVisit(OpenRowsetTableReference node){Unsafe=true;}
        public override void ExplicitVisit(BulkOpenRowset node){Unsafe=true;}
        public override void ExplicitVisit(InternalOpenRowset node){Unsafe=true;}
        public override void ExplicitVisit(OpenRowsetCosmos node){Unsafe=true;}
        public override void ExplicitVisit(NamedTableReference node)
        {
            var n=node.SchemaObject;
            if(n.Identifiers.Count!=2&&!(kind==ObjectKind.Trigger&&n.Identifiers.Count==1&&n.BaseIdentifier.Value.ToLowerInvariant() is "inserted" or "deleted"))Unsafe=true;
            base.ExplicitVisit(node);
        }
        public override void ExplicitVisit(SchemaObjectFunctionTableReference node)
        {
            if(node.SchemaObject.Identifiers.Count!=2)Unsafe=true;
            base.ExplicitVisit(node);
        }
        public override void ExplicitVisit(SchemaObjectName node){if(node.Identifiers.Count>2)Unsafe=true;base.ExplicitVisit(node);}
    }
    internal static string NormalizeCatalog(ObjectKey key,string raw)
    {
        if(key.Kind==ObjectKind.Table)
        {
            var table=JsonNode.Parse(raw)?.AsObject();
            if(table?["children"] is not JsonArray children)return raw;
            bool changed=false;
            foreach(var child in children)
            {
                if(child?["type_desc"]?.GetValue<string>()!="SQL_TRIGGER"||child["definition"] is not JsonValue body||child["moduleUsesQuotedIdentifier"] is not JsonValue quotedChild)continue;
                var trigger=new ObjectKey(ObjectKind.Trigger,key.Schema,child["name"]!.GetValue<string>(),key.Name);
                if(NormalizeHeader(trigger,body.GetValue<string>(),quotedChild.GetValue<bool>()) is { } canonical)
                {child["definition"]=canonical;changed=true;}
            }
            return changed?table.ToJsonString():raw;
        }
        if(!ModuleKind(key.Kind))return raw;
        var root=JsonNode.Parse(raw)?.AsObject();
        if(root is null||root["module"] is not JsonValue definition||root["moduleMeta"] is not JsonObject meta||meta["uses_quoted_identifier"] is not JsonValue quoted)return raw;
        var normalized=NormalizeHeader(key,definition.GetValue<string>(),quoted.GetValue<bool>());
        if(normalized is null)return raw;
        root["module"]=normalized;
        return root.ToJsonString();
    }
    private static string[]? ParameterSignature(ObjectKey key,string text)
    {
        if(key.Kind is not (ObjectKind.Function or ObjectKind.Procedure))return [];
        using var reader=new StringReader(text);
        var parsed=new TSql160Parser(true).Parse(reader,out var errors);
        if(errors.Count!=0||parsed is not TSqlScript script||script.Batches.Count!=1||script.Batches[0].Statements.Count!=1||
            script.Batches[0].Statements[0] is not ProcedureStatementBodyBase module)return null;
        string Exact(TSqlFragment fragment)=>text.Substring(fragment.StartOffset,fragment.FragmentLength);
        var signature=module.Parameters.Select(Exact).ToList();
        if(module is FunctionStatementBody function)signature.Add(Exact(function.ReturnType));
        return signature.ToArray();
    }
    private sealed record CatalogReference(string Id,ObjectKind Kind);
    private static CatalogReference[]? References(CatalogObject o,ImmutableArray<string> staticCalls)
    {
        using var j=JsonDocument.Parse(o.Definition);var m=j.RootElement.GetProperty("moduleMeta");
        if(!m.TryGetProperty("refs",out var refs)||refs.ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))return null;
        var results=new List<CatalogReference>();var calls=new HashSet<string>(StringComparer.Ordinal);
        if(refs.ValueKind==JsonValueKind.Array)foreach(var r in refs.EnumerateArray())
        {
            if(r.GetProperty("referenced_class").GetInt32()!=1||r.GetProperty("referenced_server_name").ValueKind!=JsonValueKind.Null||r.GetProperty("referenced_database_name").ValueKind!=JsonValueKind.Null||
                r.GetProperty("is_caller_dependent").ValueKind!=JsonValueKind.False||r.GetProperty("is_ambiguous").ValueKind!=JsonValueKind.False)return null;
            // Pseudo-tables are allowed only by the trigger AST visitor.
            if(o.Key.Kind==ObjectKind.Trigger&&r.GetProperty("refSchema").ValueKind==JsonValueKind.Null&&r.GetProperty("refType").ValueKind==JsonValueKind.Null&&
                r.GetProperty("refName").ValueKind==JsonValueKind.String&&r.GetProperty("refName").GetString()!.ToLowerInvariant() is "inserted" or "deleted")continue;
            if(r.GetProperty("refSchema").ValueKind!=JsonValueKind.String||r.GetProperty("refName").ValueKind!=JsonValueKind.String||r.GetProperty("refType").ValueKind!=JsonValueKind.String)return null;
            var schema=r.GetProperty("refSchema").GetString()!;var name=r.GetProperty("refName").GetString()!;
            var kind=r.GetProperty("refType").GetString() switch {"U"=>ObjectKind.Table,"V"=>ObjectKind.View,"FN" or "IF" or "TF"=>ObjectKind.Function,"P"=>ObjectKind.Procedure,_=>ObjectKind.Other};
            var id=new ObjectKey(kind,schema,name).Id;
            if(kind==ObjectKind.Other||id==o.Id)return null;
            if(kind==ObjectKind.Procedure)
            {
                if(r.GetProperty("refColumn").ValueKind!=JsonValueKind.Null)return null;
                calls.Add(id);
            }
            results.Add(new(id,kind));
        }
        // Every AST call must match a resolved catalog procedure dependency,
        // and no catalog procedure reference may escape the AST proof.
        return calls.SetEquals(staticCalls)?results.Distinct().ToArray():null;
    }
    private static string? Candidate(CatalogObject source,CatalogObject? target)
    {
        try{return CandidateCore(source,target);}
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException){return null;}
    }
    private static string? CandidateCore(CatalogObject source,CatalogObject? target)
    {
        using var j=JsonDocument.Parse(source.Definition);var p=j.RootElement;
        if(!p.TryGetProperty("moduleMeta",out var m)||m.ValueKind!=JsonValueKind.Object||p.GetProperty("module").ValueKind!=JsonValueKind.String||
            p.GetProperty("has_explicit_owner").ValueKind!=JsonValueKind.False||p.GetProperty("has_security_policy").ValueKind!=JsonValueKind.False)return null;
        bool Flag(string n)=>m.GetProperty(n).ValueKind==JsonValueKind.True;
        if(p.GetProperty("objectType").GetString() is not ("VIEW" or "SQL_SCALAR_FUNCTION" or "SQL_INLINE_TABLE_VALUED_FUNCTION" or "SQL_TABLE_VALUED_FUNCTION" or "SQL_STORED_PROCEDURE" or "SQL_TRIGGER")||
            !Flag("uses_ansi_nulls")||!Flag("uses_quoted_identifier")||Flag("is_schema_bound")||Flag("has_bound_dependents")||Flag("uses_database_collation")||Flag("is_recompiled")||Flag("uses_native_compilation")||Flag("is_signed")||m.GetProperty("execute_as_principal_id").ValueKind!=JsonValueKind.Null||
            Flag("trigger_disabled")||Flag("trigger_not_for_replication")||Flag("trigger_instead_of")||
            source.Key.Kind==ObjectKind.Trigger&&new[]{"FirstInsert","LastInsert","FirstUpdate","LastUpdate","FirstDelete","LastDelete"}.Any(n=>m.GetProperty("trigger_order_"+n).ValueKind!=JsonValueKind.False)||p.GetProperty("indexes").ValueKind==JsonValueKind.Array&&p.GetProperty("indexes").GetArrayLength()!=0)return null;
        if(source.Key.Kind==ObjectKind.Trigger&&(m.GetProperty("trigger_disabled").ValueKind!=JsonValueKind.False||
            m.GetProperty("trigger_not_for_replication").ValueKind!=JsonValueKind.False||m.GetProperty("trigger_instead_of").ValueKind!=JsonValueKind.False||
            m.GetProperty("trigger_events").ValueKind!=JsonValueKind.Array||m.GetProperty("trigger_events").GetArrayLength()==0))return null;
        if(target is not null)
        {
            using var t=JsonDocument.Parse(target.Definition);var q=t.RootElement;
            if(!q.TryGetProperty("moduleMeta",out var tm)||tm.ValueKind!=JsonValueKind.Object||Candidate(target,null) is null)return null;
            // A changed signature or result shape can break callers. Only body changes.
            if(!JsonNode.DeepEquals(JsonNode.Parse(p.GetProperty("columns").GetRawText()),JsonNode.Parse(q.GetProperty("columns").GetRawText()))||
                !JsonNode.DeepEquals(JsonNode.Parse(m.GetProperty("parameters").GetRawText()),JsonNode.Parse(tm.GetProperty("parameters").GetRawText()))||
                p.GetProperty("objectType").GetString()!=q.GetProperty("objectType").GetString())return null;
            var signature=ParameterSignature(source.Key,p.GetProperty("module").GetString()!);
            var previousSignature=ParameterSignature(target.Key,q.GetProperty("module").GetString()!);
            if(signature is null||previousSignature is null||!signature.SequenceEqual(previousSignature,StringComparer.Ordinal))return null;
            // T-SQL parameter defaults are not fully represented by sys.parameters;
            // exact AST declaration comparison prevents accidental signature widening.
            if(source.Key.Kind==ObjectKind.Trigger&&!JsonNode.DeepEquals(JsonNode.Parse(m.GetProperty("trigger_events").GetRawText()),JsonNode.Parse(tm.GetProperty("trigger_events").GetRawText())))return null;
            foreach(var n in new[]{"uses_ansi_nulls","uses_quoted_identifier","null_on_null_input","trigger_disabled","trigger_not_for_replication","trigger_instead_of"})
                if(m.GetProperty(n).GetRawText()!=tm.GetProperty(n).GetRawText())return null;
        }
        var sql=NormalizeHeader(source.Key,p.GetProperty("module").GetString()!,true,out var calls);
        return sql is null||References(source,calls) is null?null:sql;
    }
    internal static bool HasProvenDefinition(CatalogObject o)
    {
        try{return Candidate(o,null) is not null;}
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    private static bool TriggerParentCompatible(CatalogObject source,CatalogObject? target,ObjectKey trigger)
    {
        if(target is null)return false;
        try
        {
            var a=JsonNode.Parse(source.Definition)?.AsObject();var b=JsonNode.Parse(target.Definition)?.AsObject();
            if(a is null||b is null)return false;
            foreach(var p in new[]{a,b})
            {
                if(p["objectType"]?.GetValue<string>()!="USER_TABLE"||p["temporal_type"]?.GetValue<int>()!=0||
                    p["ledger_type"]?.GetValue<int>()!=0||p["is_dropped_ledger_table"]?.GetValue<bool>()!=false||
                    new[]{"is_memory_optimized","is_filetable","is_external","is_node","is_edge","has_explicit_owner","has_security_policy"}.Any(n=>p[n]?.GetValue<bool>()!=false)||
                    string.IsNullOrEmpty(p["defaultTableFilegroup"]?.GetValue<string>()))return false;
                if(p["columns"] is not JsonArray columns||columns.Count==0||columns.Any(c=>c is not JsonObject col||col["typeSchema"]?.GetValue<string>()!="sys"||
                    col["generated_always_type"]?.GetValue<int>()!=0||col["xml_collection_id"]?.GetValue<int>()!=0||!col.ContainsKey("encryption_type")||col["encryption_type"] is not null||
                    new[]{"is_sparse","is_hidden","is_filestream","is_column_set","is_masked","is_sensitive","is_computed"}.Any(n=>col[n]?.GetValue<bool>()!=false)))return false;
                if(!p.ContainsKey("indexes")||p["indexes"] is not (null or JsonArray))return false;
                if(p["indexes"] is JsonArray indexes&&indexes.Any(i=>i?["type_desc"]?.GetValue<string>() is not ("CLUSTERED" or "NONCLUSTERED")||
                    i?["partitionCount"]?.GetValue<int>()!=1||i?["compressed"]?.GetValue<bool>()!=false||
                    i?["is_disabled"]?.GetValue<bool>()!=false||i?["is_hypothetical"]?.GetValue<bool>()!=false||
                    string.IsNullOrEmpty(i?["defaultFilegroup"]?.GetValue<string>())))return false;
                // JSON_QUERY(FOR JSON PATH) returns null for empty. Missing
                // properties are not evidence of an empty catalog collection.
                if(!p.ContainsKey("children")||p["children"] is not (null or JsonArray))return false;
                if(p["children"] is JsonArray children)
                {
                    var triggers=children.Where(c=>c?["type_desc"]?.GetValue<string>() is "SQL_TRIGGER" or "CLR_TRIGGER").ToArray();
                    if(triggers.Any(c=>c?["name"]?.GetValue<string>()!=trigger.Name||c?["type_desc"]?.GetValue<string>()!="SQL_TRIGGER")||triggers.Length>1)return false;
                    foreach(var c in triggers)children.Remove(c);
                    if(children.Count==0)p["children"]=null;
                }
            }
            return JsonNode.DeepEquals(a,b);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return false;}
    }
    private static bool MatchingSchema(ObjectKey key,Dictionary<string,CatalogObject> a,Dictionary<string,CatalogObject> b)
    {
        var id=new ObjectKey(ObjectKind.Schema,key.Schema,key.Schema).Id;
        return a.TryGetValue(id,out var src)&&b.TryGetValue(id,out var dst)&&src.Supported&&dst.Supported&&src.Definition==dst.Definition;
    }
    private static bool EqualProcedureClosure(string id,Dictionary<string,CatalogObject> a,Dictionary<string,CatalogObject> b,HashSet<string> checking,HashSet<string> verified)
    {
        if(verified.Contains(id))return true;
        // Bound recursive proof for large or adversarial catalog dependency chains.
        // A deeper unresolved chain remains inventory-only, never a stack overflow.
        if(checking.Count>=128||!checking.Add(id))return false;
        try
        {
            if(!a.TryGetValue(id,out var src)||!b.TryGetValue(id,out var dst)||src.Key.Kind!=ObjectKind.Procedure||src.Definition!=dst.Definition||
                !MatchingSchema(src.Key,a,b)||Candidate(src,dst) is not { } sql||NormalizeHeader(src.Key,sql,true,out var calls) is null||References(src,calls) is not { } refs)return false;
            foreach(var r in refs)
            {
                if(!a.TryGetValue(r.Id,out var dep)||!b.TryGetValue(r.Id,out var current)||dep.Definition!=current.Definition)return false;
                if(r.Kind==ObjectKind.Procedure){if(!EqualProcedureClosure(r.Id,a,b,checking,verified))return false;}
                else if(!dep.Supported||!current.Supported)return false;
            }
            verified.Add(id);return true;
        }
        finally{checking.Remove(id);}
    }
    private static string? StrictCreate(string sql)
    {
        using var reader=new StringReader(sql);var script=new TSql160Parser(true).Parse(reader,out var errors);
        if(errors.Count!=0||script is not TSqlScript ast||ast.Batches.Count!=1||ast.Batches[0].Statements.Count!=1)return null;
        var offset=ast.Batches[0].Statements[0].StartOffset;const string verb="CREATE OR ALTER";
        return sql.AsSpan(offset).StartsWith(verb,StringComparison.Ordinal)?sql[..offset]+"CREATE"+sql[(offset+verb.Length)..]:null;
    }
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var candidates=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        var verifiedEqualProcedures=new HashSet<string>(StringComparer.Ordinal);
        foreach(var o in a.Values.Where(o=>ModuleKind(o.Key.Kind)))
        {
            b.TryGetValue(o.Id,out var prev);if(o.Definition==prev?.Definition||Candidate(o,prev) is not { } sql)continue;
            if(!MatchingSchema(o.Key,a,b))continue;
            // A new name must not collide with another catalog object under a
            // possibly case-insensitive database collation.
            if(prev is null&&b.Values.Any(x=>x.Key.Kind is not (ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal or ObjectKind.Column or ObjectKind.Index)&&
                x.Key.Schema.Equals(o.Key.Schema,StringComparison.OrdinalIgnoreCase)&&x.Key.Name.Equals(o.Key.Name,StringComparison.OrdinalIgnoreCase)))continue;
            if(NormalizeHeader(o.Key,sql,true,out var calls) is null||References(o,calls) is not { } refs)continue;
            var dependencies=new HashSet<string>(StringComparer.Ordinal);bool valid=true;
            string? parentId=null;
            if(o.Key.Kind==ObjectKind.Trigger)
            {
                if(o.Key.Parent is null)continue;
                parentId=new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent).Id;
                if(!a.TryGetValue(parentId,out var parent)||!b.TryGetValue(parentId,out var targetParent)||!TriggerParentCompatible(parent,targetParent,o.Key))continue;
            }
            foreach(var r in refs)
            {
                if(!a.TryGetValue(r.Id,out var dep)){valid=false;break;}
                if(r.Id==parentId)continue; // Same parent already proven apart from this one trigger.
                if(b.TryGetValue(r.Id,out var current)&&dep.Definition==current.Definition)
                {
                    if(r.Kind==ObjectKind.Procedure)
                    {
                        if(EqualProcedureClosure(r.Id,a,b,new HashSet<string>(StringComparer.Ordinal),verifiedEqualProcedures))continue;
                        // Equal SQL alone does not establish a callable transitive
                        // dependency; require evidence or block this caller.
                        valid=false;break;
                    }
                    if(dep.Supported&&current.Supported)continue;
                }
                if(!ModuleKind(r.Kind)){valid=false;break;}
                dependencies.Add(r.Id);
            }
            if(!valid)continue;
            if(prev is null&&dependencies.Count==0&&SqlServerSimpleViewApply.TryCandidate(o,sql,source,target) is { } simple)
                candidates.Add(o.Id,new(simple.Sql,[],simple.Table));
            else
            {
                // Source-only procedures/triggers use CREATE, never silently
                // replace a name that appears after the manual preview.
                if(prev is null&&o.Key.Kind is ObjectKind.Procedure or ObjectKind.Trigger)
                {
                    if(StrictCreate(sql) is not { } create)continue;
                    sql=create;
                }
                candidates.Add(o.Id,new(sql,dependencies.Order(StringComparer.Ordinal).ToImmutableArray()));
            }
        }
        // Iteratively remove missing dependencies, then reject cycles rather than
        // generating topologically ambiguous output.
        bool removed;
        do {removed=false;foreach(var id in candidates.Keys.ToArray())if(candidates[id].Dependencies.Any(d=>!candidates.ContainsKey(d))){candidates.Remove(id);removed=true;}}while(removed);
        var completed=new HashSet<string>(StringComparer.Ordinal);
        do {removed=false;foreach(var id in candidates.Keys)if(!completed.Contains(id)&&candidates[id].Dependencies.All(completed.Contains)){completed.Add(id);removed=true;}}while(removed);
        return candidates.Where(kv=>completed.Contains(kv.Key)).ToDictionary(kv=>kv.Key,kv=>kv.Value,StringComparer.Ordinal);
    }
    private static string Literal(string s)=>"N'"+s.Replace("'","''")+"'";
    internal static string Script(string database,ImmutableArray<string> selected,Dictionary<string,ModuleExport> modules)
    {
        var pending=selected.ToHashSet(StringComparer.Ordinal);var ordered=new List<string>();
        while(pending.Count!=0)
        {
            var next=pending.Where(id=>modules[id].Dependencies.All(ordered.Contains)).Order(StringComparer.Ordinal).FirstOrDefault();
            if(next is null)throw new PlanBlockedException("module_dependency","Module dependencies missing or cyclic");
            ordered.Add(next);pending.Remove(next);
        }
        var header=selected.Length==1&&modules[selected[0]].AutoNullabilityTable is not null?(modules[selected[0]].AutoNullabilityTighten?"-- SQL Server reviewed independent integer NULL to NOT NULL tightening":"-- SQL Server reviewed independent integer NOT NULL to NULL relaxation"):selected.All(id=>modules[id].AutoViewTable is not null)?"-- SQL Server reviewed simple view creation":selected.All(id=>modules[id].AutoConstraintTable is not null)?"-- SQL Server reviewed independent constraint creation":selected.All(id=>modules[id].AutoEmptySchema)?"-- SQL Server reviewed empty schema creation":selected.Length==1&&modules[selected[0]].AutoUniqueIndex?"-- SQL Server reviewed independent UNIQUE index creation":selected.All(id=>modules[id].AutoIndexTable is not null&&!modules[id].AutoUniqueIndex)?"-- SQL Server reviewed independent nonunique index creation":"-- SQL Server catalog structural/module/index export only; review manually";
        var nullableUniqueWarning=selected.Length==1&&modules[selected[0]].AutoUniqueIndexNullable?
            "\n-- SQL Server single-column UNIQUE permits at most one NULL; duplicate values (including NULL) reject CREATE. Existing nullability and rows are not changed.":"";
        var compoundUniqueWarning=selected.Length==1&&modules[selected[0]].AutoUniqueIndexComposite?
            "\n-- SQL Server two-column UNIQUE validates the ordered tuple; duplicates of the entire tuple reject CREATE. Both keys must already be NOT NULL; existing rows and nullability are not changed.":"";
        var guidUniqueWarning=selected.Length==1&&modules[selected[0]].AutoUniqueIndexGuid?
            (modules[selected[0]].AutoUniqueIndexNullable?
                "\n-- SQL Server native uniqueidentifier UNIQUE validates one existing nullable ASC key; IGNORE_DUP_KEY stays OFF.":
                "\n-- SQL Server native uniqueidentifier UNIQUE validates one existing NOT NULL ASC key; duplicates reject CREATE. Existing rows and nullability are not changed."):"";
        return header+nullableUniqueWarning+compoundUniqueWarning+guidUniqueWarning+"\nSET XACT_ABORT ON;\n"+(selected.Any(id=>modules[id].RequiresPhysicalObservation)?"SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;\n":"")+"SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\nIF DB_NAME() <> "+Literal(database)+" THROW 50000, 'Review target database', 1;\nBEGIN TRY\nBEGIN TRANSACTION;\n"+
            string.Join("\n",ordered.Select(id=>"EXEC sys.sp_executesql "+Literal(modules[id].Sql)+";"))+"\nCOMMIT;\nEND TRY\nBEGIN CATCH\nIF @@TRANCOUNT > 0 ROLLBACK;\nTHROW;\nEND CATCH;\n";
    }
}
