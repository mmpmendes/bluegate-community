using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// A source-only table with complete ordinary metadata. Never copies rows or
// live identity allocation, never upgrades the narrow automatic table policy.
internal static class SqlServerExtendedTableExport
{
    internal const string ContextPrefix="SQL Server database DDL context: ";
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string L(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
    private static string? Text(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string p,bool v)=>n?[p] is JsonValue j&&j.TryGetValue<bool>(out var b)&&b==v;
    private static JsonArray? Known(JsonObject n,string p)=>!n.ContainsKey(p)?null:n[p] is null?new JsonArray():n[p] as JsonArray;
    private static string? Context(CatalogSnapshot c)=>c.CoverageLimits.SingleOrDefault(x=>x.StartsWith(ContextPrefix,StringComparison.Ordinal))?[ContextPrefix.Length..];
    private static bool NameEquals(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    private static bool NoPermissions(CatalogSnapshot snapshot,string schema,IReadOnlySet<string> affected)
    {
        var p=snapshot.Objects.SingleOrDefault(x=>x.Key.Kind==ObjectKind.Permission&&x.Key.Name=="database_permissions");
        if(p is null||JsonNode.Parse(p.Definition) is not JsonArray permissions)return false;
        foreach(var n in permissions)
        {
            if(Text(n,"class_desc") is not { } kind)return false;
            if(kind=="SCHEMA"&&(Text(n,"objectName") is not { } schemaName||NameEquals(schemaName,schema)))return false;
            if(kind=="OBJECT_OR_COLUMN"&&(Text(n,"objectSchema") is not { } objectSchema||Text(n,"objectName") is not { } name||NameEquals(objectSchema,schema)&&affected.Contains(name)))return false;
        }
        return true;
    }
    private static BigInteger? Integer(JsonNode c,string p)
    {
        var s=Text(c,p);return BigInteger.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var number)&&number.ToString(CultureInfo.InvariantCulture)==s?number:null;
    }
    private static string? Identity(JsonObject c)
    {
        if(!Flag(c,"is_identity",true)||!Flag(c,"identityNotForReplication",false)||!Flag(c,"is_nullable",false)||c["defaultDefinition"] is not null)return null;
        var bounds=Text(c,"typeName") switch {"tinyint"=>(new BigInteger(byte.MinValue),new BigInteger(byte.MaxValue)),"smallint"=>(new BigInteger(short.MinValue),new BigInteger(short.MaxValue)),"int"=>(new BigInteger(int.MinValue),new BigInteger(int.MaxValue)),"bigint"=>(new BigInteger(long.MinValue),new BigInteger(long.MaxValue)),_=>(BigInteger.Zero,BigInteger.Zero)};
        if(Integer(c,"identitySeed") is not { } seed||Integer(c,"identityIncrement") is not { } inc||inc.IsZero||seed<bounds.Item1||seed>bounds.Item2||inc<bounds.Item1||inc>bounds.Item2)return null;
        return "IDENTITY("+seed.ToString(CultureInfo.InvariantCulture)+", "+inc.ToString(CultureInfo.InvariantCulture)+")";
    }
    private static bool PlainDefinition(JsonObject c)=>new[]{"is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"}.All(x=>Flag(c,x,false))&&
        new[]{"encryption_type","computedDefinition","is_persisted"}.All(x=>c.ContainsKey(x)&&c[x] is null)&&c["generated_always_type"]?.GetValue<int>()==0&&c["xml_collection_id"]?.GetValue<int>()==0;
    private sealed class Refs:TSqlFragmentVisitor
    {
        public HashSet<string> Names {get;}=new(StringComparer.Ordinal);
        public override void ExplicitVisit(ColumnReferenceExpression node){if(node.MultiPartIdentifier?.Identifiers.Count==1)Names.Add(node.MultiPartIdentifier.Identifiers[0].Value);base.ExplicitVisit(node);}
    }
    private static bool SafeLiteralForColumn(ScalarExpression expression,JsonObject col)
    {
        if(!SqlServerConstraintExport.LiteralOnly(expression))return false;
        while(expression is ParenthesisExpression p)expression=p.Expression;
        if(expression is NullLiteral)return Flag(col,"is_nullable",true);
        var type=Text(col,"typeName");
        return expression switch
        {
            StringLiteral=>type is "char" or "nchar" or "varchar" or "nvarchar",
            BinaryLiteral=>type is "binary" or "varbinary",
            IntegerLiteral or NumericLiteral or UnaryExpression=>type is "tinyint" or "smallint" or "int" or "bigint" or "decimal" or "numeric" or "bit" or "money" or "smallmoney",
            _=>false
        };
    }
    private static bool Named(string? n)=>!string.IsNullOrEmpty(n)&&!n.StartsWith("<system-generated:",StringComparison.Ordinal)&&n.Length<=128;
    private static CreateTableStatement? Parse(string statement)
    {
        using var r=new StringReader(statement);
        var f=new TSql160Parser(true).Parse(r,out var errors);
        return errors.Count==0&&f is TSqlScript script&&script.Batches.Count==1&&script.Batches[0].Statements.Count==1?script.Batches[0].Statements[0] as CreateTableStatement:null;
    }
    internal static Dictionary<string,ModuleExport> Build(CatalogSnapshot source,CatalogSnapshot target,IReadOnlySet<string> alreadyTyped)
    {
        var output=new Dictionary<string,ModuleExport>(StringComparer.Ordinal);
        string? ctx;JsonObject context;
        try{ctx=Context(source);if(ctx is null||ctx!=Context(target)||JsonNode.Parse(ctx) is not JsonObject parsedContext)return output;context=parsedContext;}
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return output;}
        if(context["databaseCollation"] is not JsonValue cv||!cv.TryGetValue<string>(out var collation)||string.IsNullOrEmpty(collation)||context["defaultTableFilegroup"] is not JsonValue fv||!fv.TryGetValue<string>(out var fg)||string.IsNullOrEmpty(fg)||context["serverDefaultFillFactor"] is not JsonValue ff||!ff.TryGetValue<int>(out var fill)||fill!=0||context["compatibilityLevel"] is not JsonValue cl||!cl.TryGetValue<int>(out var compatibility)||compatibility is not (160 or 170))return output;
        var a=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var existingNames=target.Objects.Where(o=>o.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Permission or ObjectKind.Principal or ObjectKind.Schema)).Select(o=>o.Key.Schema+"\0"+o.Key.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var children=source.Objects.Where(o=>o.Key.Parent is not null).ToLookup(o=>(o.Key.Schema,o.Key.Parent));
        foreach(var table in source.Objects.Where(o=>o.Key.Kind==ObjectKind.Table&&o.Supported&&!b.ContainsKey(o.Id)&&!alreadyTyped.Contains(o.Id)))
        {
            try
            {
                var schemaKey=new ObjectKey(ObjectKind.Schema,table.Key.Schema,table.Key.Schema);
                if(!a.TryGetValue(schemaKey.Id,out var ss)||!b.TryGetValue(schemaKey.Id,out var ts)||!ss.Supported||!ts.Supported||ss.Definition!=ts.Definition||Text(JsonNode.Parse(ss.Definition),"owner")!="dbo")continue;
                if(JsonNode.Parse(table.Definition) is not JsonObject root||Text(root,"objectType")!="USER_TABLE"||Text(root,"databaseCollation")!=collation||Text(root,"defaultTableFilegroup")!=fg||root["serverDefaultFillFactor"]?.GetValue<int>()!=0||root["temporal_type"]?.GetValue<int>()!=0||root["ledger_type"]?.GetValue<int>()!=0||
                   !new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"}.All(n=>Flag(root,n,false))||!Flag(root,"uses_ansi_nulls",true)||Text(root,"lock_escalation_desc")!="TABLE"||root["text_in_row_limit"]?.GetValue<int>()!=0||root["durability"]?.GetValue<int>()!=0||root["columns"] is not JsonArray cols||cols.Count==0||Known(root,"children") is not { } constraints||Known(root,"indexes") is not { } indexes)continue;
                var affected=new HashSet<string>(StringComparer.OrdinalIgnoreCase){table.Key.Name};
                var inventoried=children[(table.Key.Schema,table.Key.Name)].ToArray();
                if(inventoried.Length!=cols.Count+constraints.Count+indexes.Count||inventoried.Any(c=>!c.Supported||c.Key.Kind is not (ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index)))continue;
                if(!new[]{(ObjectKind.Column,cols),(ObjectKind.Constraint,constraints),(ObjectKind.Index,indexes)}.All(group=>group.Item2.All(node=>Text(node,"name") is { } n&&inventoried.Any(row=>row.Key.Kind==group.Item1&&row.Key.Name==n&&JsonNode.DeepEquals(JsonNode.Parse(row.Definition),node)))))continue;
                var defs=new List<string>();var columnNames=new HashSet<string>(StringComparer.Ordinal);var colNodes=new Dictionary<string,JsonObject>(StringComparer.Ordinal);var defaultNames=new Dictionary<string,string>(StringComparer.Ordinal);var inlineChecks=new Dictionary<string,List<string>>(StringComparer.Ordinal);var checks=new Dictionary<string,(string? Column,string Sql)>(StringComparer.Ordinal);var expectedKeys=new Dictionary<string,bool>(StringComparer.Ordinal);var expectedDefaults=new Dictionary<string,string>(StringComparer.Ordinal);
                bool valid=true;int identityCount=0;int ordinal=0;
                foreach(var c in cols)
                {
                    if(c is not JsonObject col||Text(col,"name") is not { } name||!Named(name)||!columnNames.Add(name)||col["ordinal"]?.GetValue<int>()!=++ordinal||!PlainDefinition(col)||col["max_length"]?.GetValue<int>() is not >0||Text(col,"typeName") is not { } type||(type is "char" or "varchar" or "nchar" or "nvarchar" or "binary" or "varbinary")&&!Flag(col,"is_ansi_padded",true)||!col.ContainsKey("defaultDefinition")||!col.ContainsKey("identitySeed")||!col.ContainsKey("identityIncrement")||!col.ContainsKey("identityNotForReplication")||col["is_identity"] is not JsonValue idFlag||!idFlag.TryGetValue<bool>(out var isIdentity)||col["is_nullable"] is not JsonValue nullFlag||!nullFlag.TryGetValue<bool>(out _)){valid=false;break;}
                    bool character=type is "char" or "nchar" or "varchar" or "nvarchar";
                    if(!col.ContainsKey("collation_name")||(character?string.IsNullOrEmpty(Text(col,"collation_name")):col["collation_name"] is not null)){valid=false;break;}
                    if(isIdentity){if(Identity(col) is null||++identityCount!=1){valid=false;break;}}
                    else if(col["identitySeed"] is not null||col["identityIncrement"] is not null||col["identityNotForReplication"] is not null){valid=false;break;}
                    if(Text(col,"defaultDefinition") is { } d)expectedDefaults.Add(name,d);
                    colNodes.Add(name,col);
                }
                if(!valid)continue;
                foreach(var c in constraints)
                {
                    var name=Text(c,"name");var kind=Text(c,"type_desc");if(!Named(name)||!affected.Add(name!)){valid=false;break;}
                    if(kind=="DEFAULT_CONSTRAINT")
                    {
                        if(Text(c,"constraintColumn") is not { } col||Text(c,"definition") is not { } definition||!expectedDefaults.TryGetValue(col,out var expected)||expected!=definition||!defaultNames.TryAdd(col,name!)){valid=false;break;}
                    }
                    else if(kind=="CHECK_CONSTRAINT")
                    {
                        if(c is not JsonObject check||!check.ContainsKey("constraintColumn")||Text(c,"definition") is not { } condition||!new[]{"check_disabled","check_not_trusted","check_not_for_replication"}.All(n=>Flag(check,n,false))||check["check_uses_database_collation"] is not JsonValue checkCollation||!checkCollation.TryGetValue<bool>(out _)){valid=false;break;}
                        var col=Text(check,"constraintColumn");var sql="CONSTRAINT "+Q(name!)+" CHECK "+condition;
                        if(col is not null){if(!columnNames.Contains(col)){valid=false;break;}if(!inlineChecks.TryGetValue(col,out var list))inlineChecks[col]=list=[];list.Add(sql);}else defs.Add(sql);
                        checks.Add(name!,(col,sql));
                    }
                    else if(kind is "PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT")expectedKeys.Add(name!,kind=="PRIMARY_KEY_CONSTRAINT");
                    else {valid=false;break;}
                }
                if(!valid||defaultNames.Count!=expectedDefaults.Count||indexes.Count!=expectedKeys.Count||expectedKeys.Values.Count(x=>x)>1||checks.Count+defaultNames.Count+identityCount==0||affected.Any(n=>existingNames.Contains(table.Key.Schema+"\0"+n))||!NoPermissions(source,table.Key.Schema,affected)||!NoPermissions(target,table.Key.Schema,affected))continue;
                // Recover key/index pairs only when every option and user key ordinal is exactly represented.
                int clustered=0;var seenKeys=new HashSet<string>(StringComparer.Ordinal);
                foreach(var ix in indexes)
                {
                    var n=Text(ix,"name");var kind=Text(ix,"type_desc");
                    if(n is null||!expectedKeys.TryGetValue(n,out var pk)||!seenKeys.Add(n)||kind is not ("CLUSTERED" or "NONCLUSTERED")||kind=="CLUSTERED"&&++clustered>1||!Flag(ix,"is_unique",true)||!Flag(ix,"is_disabled",false)||!Flag(ix,"has_filter",false)||!Flag(ix,"is_primary_key",pk)||!Flag(ix,"is_unique_constraint",!pk)||Text(ix,"defaultFilegroup")!=fg||ix?["serverDefaultFillFactor"]?.GetValue<int>()!=0||!SqlServerIndexExport.DefaultOptions(JsonSerializer.SerializeToElement(ix))||ix?["columns"] is not JsonArray keys||keys.Count==0){valid=false;break;}
                    var names=new HashSet<string>(StringComparer.Ordinal);var parts=new List<string>();int order=0;
                    foreach(var k in keys.OrderBy(k=>k?["key_ordinal"]?.GetValue<int>()??0))
                    {
                        if(Text(k,"name") is not { } key||!columnNames.Contains(key)||!names.Add(key)||k?["key_ordinal"]?.GetValue<int>()!=++order||k?["partition_ordinal"]?.GetValue<int>()!=0||!Flag(k,"is_included_column",false)||k?["is_descending_key"] is not JsonValue desc||!desc.TryGetValue<bool>(out var descending)||pk&&!Flag(colNodes[key],"is_nullable",false)){valid=false;break;}
                        parts.Add(Q(key)+(descending?" DESC":" ASC"));
                    }
                    if(!valid)break;defs.Add("CONSTRAINT "+Q(n)+" "+(pk?"PRIMARY KEY":"UNIQUE")+" "+kind+" ("+string.Join(", ",parts)+")");
                }
                if(!valid)continue;
                var columnDefs=new List<string>();
                foreach(var (name,col) in colNodes)
                {
                    var clone=(JsonObject)col.DeepClone();clone["defaultDefinition"]=null;clone["is_identity"]=false;
                    var key=new ObjectKey(ObjectKind.Column,table.Key.Schema,name,table.Key.Name);
                    if(SqlServerAdapter.SafeColumnDefinition(new(key,clone.ToJsonString(),true,null,[]),false) is not { } def){valid=false;break;}
                    if(Flag(col,"is_identity",true))def=def[..^" NOT NULL".Length]+" "+Identity(col)+" NOT NULL";
                    if(defaultNames.TryGetValue(name,out var df))def+=" CONSTRAINT "+Q(df)+" DEFAULT "+expectedDefaults[name];
                    if(inlineChecks.TryGetValue(name,out var list))def+=" "+string.Join(" ",list);
                    columnDefs.Add(def);
                }
                if(!valid)continue;
                string statement="CREATE TABLE "+Q(table.Key.Schema)+"."+Q(table.Key.Name)+" (\n  "+string.Join(",\n  ",columnDefs.Concat(defs))+"\n) ON "+Q(fg)+";";
                if(Parse(statement) is not { } parsed||parsed.SchemaObjectName.Identifiers.Count!=2||parsed.SchemaObjectName.SchemaIdentifier?.Value!=table.Key.Schema||parsed.SchemaObjectName.BaseIdentifier.Value!=table.Key.Name||parsed.Definition.ColumnDefinitions.Count!=cols.Count)continue;
                // Parse the entire final statement exactly once and validate every DEFAULT/CHECK AST.
                var observed=new HashSet<string>(StringComparer.Ordinal);
                bool Validate(ConstraintDefinition item,string? column)
                {
                    if(item is NullableConstraintDefinition nullable) return column is not null && nullable.Nullable==Flag(colNodes[column],"is_nullable",true);
                    var name=item.ConstraintIdentifier?.Value;if(name is null||!observed.Add(name))return false;
                    if(item is DefaultConstraintDefinition df)return column is not null&&defaultNames.TryGetValue(column,out var n)&&n==name&&!df.WithValues&&SafeLiteralForColumn(df.Expression,colNodes[column]);
                    if(item is CheckConstraintDefinition ck)
                    {
                        if(!checks.TryGetValue(name,out var c)||c.Column!=column||ck.NotForReplication||!SqlServerConstraintExport.Predicate(ck.CheckCondition,columnNames))return false;
                        var refs=new Refs();ck.CheckCondition.Accept(refs);return refs.Names.All(n=>Text(colNodes[n],"typeName") is "tinyint" or "smallint" or "int" or "bigint" or "decimal" or "numeric" or "bit" or "money" or "smallmoney" or "char" or "nchar" or "varchar" or "nvarchar" or "binary" or "varbinary")&&(column is null||refs.Names.Count==1&&refs.Names.Contains(column));
                    }
                    return column is null&&item is UniqueConstraintDefinition&&expectedKeys.ContainsKey(name);
                }
                if(!parsed.Definition.ColumnDefinitions.All(c=>colNodes.ContainsKey(c.ColumnIdentifier.Value)&&c.Constraints.All(x=>Validate(x,c.ColumnIdentifier.Value))&&(c.DefaultConstraint is null||Validate(c.DefaultConstraint,c.ColumnIdentifier.Value)))||!parsed.Definition.TableConstraints.All(x=>Validate(x,null))||observed.Count!=constraints.Count)continue;
                // Runtime free of arbitrary collation, filegroup or ownership substitution. The surrounding
                // manual export transaction guards target DB name and a collision cannot replace a table.
                var pre="IF NOT EXISTS(SELECT 1 FROM sys.schemas WHERE name="+L(table.Key.Schema)+" AND USER_NAME(principal_id)=N'dbo') OR CONVERT(nvarchar(128),DATABASEPROPERTYEX(DB_NAME(),'Collation')) COLLATE Latin1_General_100_BIN2<>"+L(collation)+" OR NOT EXISTS(SELECT 1 FROM sys.filegroups WHERE name="+L(fg)+" AND is_default=1 AND type='FG') OR NOT EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0) OR NOT EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND compatibility_level="+compatibility.ToString(CultureInfo.InvariantCulture)+") THROW 50000, 'Reviewed table context changed', 1;\n";
                pre+="IF ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")<>1 THROW 50000, 'Complete catalog visibility required', 1;\n"+
                    "IF ISNULL(HAS_PERMS_BY_NAME(NULL,NULL,'VIEW ANY DEFINITION'),0)<>1 OR EXISTS(SELECT 1 FROM sys.server_permissions p JOIN sys.login_token tok ON tok.principal_id=p.grantee_principal_id WHERE p.state='D' AND p.permission_name IN ('VIEW ANY DEFINITION','VIEW ANY SECURITY DEFINITION','VIEW ANY PERFORMANCE DEFINITION','CONTROL SERVER')) THROW 50000, 'Complete server metadata visibility required', 1;\n"+
                    "IF EXISTS(SELECT 1 FROM sys.triggers WHERE parent_class=0 AND is_disabled=0) OR EXISTS(SELECT 1 FROM sys.server_triggers WHERE is_disabled=0) THROW 50000, 'Enabled DDL trigger', 1;\n"+
                    "IF EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id=SCHEMA_ID("+L(table.Key.Schema)+")) THROW 50000, 'Reviewed schema permissions changed', 1;\n";
                output.Add(table.Id,new(pre+statement,[]));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or OverflowException) { /* Unproven catalogue metadata: no script. */ }
        }
        return output;
    }
}
