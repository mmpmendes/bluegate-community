using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
static void Check(bool success,string name){if(!success)throw new Exception(name);Console.WriteLine("PASS "+name);}
static JsonObject Meta(params JsonObject[] refs)=>new()
{
    ["uses_ansi_nulls"]=true,["uses_quoted_identifier"]=true,["is_schema_bound"]=false,["uses_database_collation"]=false,["is_recompiled"]=false,
    ["null_on_null_input"]=false,["execute_as_principal_id"]=null,["uses_native_compilation"]=false,["is_signed"]=false,["has_bound_dependents"]=false,
    ["trigger_disabled"]=null,["trigger_not_for_replication"]=null,["trigger_instead_of"]=null,["refs"]=new JsonArray(refs.Select(r=>(JsonNode?)r).ToArray()),["parameters"]=null
};
static JsonObject Ref(string name,string kind="V",string? schema="dbo")=>new()
{
    ["referenced_class"]=1,["referenced_server_name"]=null,["referenced_database_name"]=null,["refSchema"]=schema,["refName"]=name,["refType"]=kind,
    ["refColumn"]=null,["is_caller_dependent"]=false,["is_ambiguous"]=false,["is_schema_bound_reference"]=false
};
static CatalogObject View(string name,string body,JsonObject? meta=null)
{
    var key=new ObjectKey(ObjectKind.View,"dbo",name);
    var obj=new JsonObject{["objectType"]="VIEW",["module"]=body,["moduleMeta"]=meta??Meta(),["columns"]=null,["indexes"]=null};
    return new(key,SqlServerModuleExport.NormalizeCatalog(key,obj.ToJsonString()),true,null,[]);
}
static CatalogSnapshot Snap(params CatalogObject[] objs)=>CatalogSnapshot.Create(Engine.SqlServer,objs.Prepend(new(new(ObjectKind.Schema,"dbo","dbo"),"same owner",true,null,[])),[]);
static string Body(CatalogObject o)=>JsonNode.Parse(o.Definition)!["module"]!.GetValue<string>();
var v=View("v","CREATE VIEW dbo.v AS SELECT 1 AS n;");
var altered=View("v","ALTER   VIEW dbo.v AS SELECT 1 AS n;");
Check(v.Definition==altered.Definition,"module header-only normalization equals CREATE and ALTER");
Check(Body(v)=="CREATE OR ALTER VIEW dbo.v AS SELECT 1 AS n;","module body preserved exactly");
Check(SqlServerModuleExport.Build(Snap(v),Snap()).ContainsKey(v.Id),"source-only qualified ordinary view");
Check(SqlServerModuleExport.Build(Snap(v),Snap(altered)).Count==0,"canonical equal module no delta");
foreach(var sql in new[]{"CREATE VIEW dbo.other AS SELECT 1 AS n;","CREATE VIEW v AS SELECT 1 AS n;","CREATE VIEW dbo.v AS SELECT * FROM x;","CREATE VIEW dbo.v AS SELECT * FROM other.dbo.x;","CREATE VIEW dbo.v AS SELECT 1 AS n;\nGO\nDROP TABLE dbo.x;","CREATE VIEW dbo.v AS SELECT 1 AS n; DROP TABLE dbo.x;","CREATE /* comment */ OR ALTER VIEW dbo.v AS SELECT 1 AS n;"})
{
    var obj=View("v",sql);Check(SqlServerModuleExport.Build(Snap(obj),Snap()).Count==0,"reject unproven module: "+sql.Replace("\n"," "));
}
foreach(var flag in new[]{"is_schema_bound","uses_database_collation","is_recompiled","uses_native_compilation","is_signed","has_bound_dependents"})
{
    var m=Meta();m[flag]=true;Check(SqlServerModuleExport.Build(Snap(View("v","CREATE VIEW dbo.v AS SELECT 1 AS n;",m)),Snap()).Count==0,"reject metadata "+flag);
}
var execution=Meta();execution["execute_as_principal_id"]=1;Check(SqlServerModuleExport.Build(Snap(View("v","CREATE VIEW dbo.v AS SELECT 1 AS n;",execution)),Snap()).Count==0,"reject EXECUTE AS metadata");
var unknown=View("v","CREATE VIEW dbo.v AS SELECT * FROM dbo.unknown;",Meta(Ref("unknown")));
Check(SqlServerModuleExport.Build(Snap(unknown),Snap()).Count==0,"reject unresolved dependency");
var dep=View("dep","CREATE VIEW dbo.dep AS SELECT * FROM dbo.v;",Meta(Ref("v")));
var map=SqlServerModuleExport.Build(Snap(v,dep),Snap());Check(map.Count==2&&map[dep.Id].Dependencies.SequenceEqual([v.Id]),"catalog dependency closure recorded");
var output=SqlServerModuleExport.Script("odd'db",[dep.Id,v.Id],map);
Check(output.IndexOf("VIEW dbo.v AS",StringComparison.Ordinal)<output.IndexOf("VIEW dbo.dep AS",StringComparison.Ordinal)&&output.Contains("N'odd''db'")&&output.Contains("ROLLBACK"),"topological export with escaped DB guard and rollback");
var cyclic=View("v","CREATE VIEW dbo.v AS SELECT * FROM dbo.dep;",Meta(Ref("dep")));
Check(SqlServerModuleExport.Build(Snap(cyclic,dep),Snap()).Count==0,"cycles rejected without implicit SQL");
var refs=Ref("v");refs["referenced_database_name"]="remote";
Check(SqlServerModuleExport.Build(Snap(v,View("dep","CREATE VIEW dbo.dep AS SELECT * FROM dbo.v;",Meta(refs))),Snap()).Count==1,"external reference metadata blocks dependent only");
static CatalogObject Proc(string body)
{
    var key=new ObjectKey(ObjectKind.Procedure,"dbo","p");
    var obj=new JsonObject{["objectType"]="SQL_STORED_PROCEDURE",["module"]=body,["moduleMeta"]=Meta(),["columns"]=null,["indexes"]=null};
    return new(key,SqlServerModuleExport.NormalizeCatalog(key,obj.ToJsonString()),false,"inventory",[]);
}
var p1=Proc("CREATE PROCEDURE dbo.p @n int=1 AS SELECT @n;");
var p2=Proc("CREATE PROCEDURE dbo.p @n int=2 AS SELECT @n;");
var p3=Proc("CREATE PROCEDURE dbo.p @n int=1 AS SELECT @n+1;");
Check(SqlServerModuleExport.Build(Snap(p1),Snap(p2)).Count==0,"changed T-SQL parameter default blocked despite equal catalog parameter metadata");
Check(SqlServerModuleExport.Build(Snap(p1),Snap(p3)).ContainsKey(p1.Id),"same exact parameter declaration permits body-only export");
var dyn=Proc("CREATE PROCEDURE dbo.p AS EXEC(N'SELECT 1');");
Check(SqlServerModuleExport.Build(Snap(dyn),Snap()).Count==0,"dynamic SQL module blocked");
using var ix=System.Text.Json.JsonDocument.Parse("""{"is_hypothetical":false,"is_padded":false,"fill_factor":0,"ignore_dup_key":false,"allow_row_locks":true,"allow_page_locks":true,"optimize_for_sequential_key":false,"stats_no_recompute":false,"stats_incremental":false,"defaultFilegroup":"PRIMARY","partitionCount":1,"compressed":false}""");
Check(SqlServerIndexExport.DefaultOptions(ix.RootElement),"known physical index options accepted");
using var custom=System.Text.Json.JsonDocument.Parse(ix.RootElement.GetRawText().Replace("\"fill_factor\":0","\"fill_factor\":80"));
Check(!SqlServerIndexExport.DefaultOptions(custom.RootElement),"non-default index fill factor blocked");

// M7b direct-projection proof requires exact existing ordinary table metadata
// and complete permission inventory; all other SQL remains manual export only.
static CatalogObject BaseTable(bool policy=false,bool sensitive=false)
{
    var col=new JsonObject{["name"]="id",["typeSchema"]="sys",["is_computed"]=false,["is_hidden"]=false,["is_masked"]=false,["is_sensitive"]=sensitive,["encryption_type"]=null,["generated_always_type"]=0};
    return new(new(ObjectKind.Table,"dbo","t"),new JsonObject{["explicitOwner"]=null,["has_explicit_owner"]=false,["has_security_policy"]=policy,["columns"]=new JsonArray(col)}.ToJsonString(),true,null,[]);
}
static CatalogObject Projection(string body)
{
    var key=new ObjectKey(ObjectKind.View,"dbo","pv");
    var obj=new JsonObject{["objectType"]="VIEW",["explicitOwner"]=null,["has_explicit_owner"]=false,["module"]=body,["moduleMeta"]=Meta(Ref("t","U")),["columns"]=null,["indexes"]=null};
    return new(key,SqlServerModuleExport.NormalizeCatalog(key,obj.ToJsonString()),true,null,[]);
}
static CatalogObject Permissions(string raw="[]")=>new(new(ObjectKind.Permission,"dbo","database_permissions"),raw,false,"inventory",[]);
var tab=BaseTable();var perms=Permissions();var pv=Projection("CREATE VIEW dbo.pv AS SELECT id FROM dbo.t;");
var ps=Snap(tab,pv,perms);var pd=Snap(tab,perms);
var pm=SqlServerModuleExport.Build(ps,pd);
Check(pm.TryGetValue(pv.Id,out var auto)&&auto.AutoViewTable==tab.Key&&auto.Sql.StartsWith("CREATE VIEW",StringComparison.Ordinal),"M7b direct projection source-only creates, never alters");
var pdiff=new Difference(pv.Id,pv.Key,ChangeAction.Add,auto!.Sql,null,true,null,[],[Risk.Locking]);
var preport=new ComparisonReport(Engine.SqlServer,ps,pd,[pdiff],[],SourceEndpoint:new("src","db"),TargetEndpoint:new("dst","db"));
var preq=new SelectionRequest(preport.SourceFingerprint,preport.TargetFingerprint,[pv.Id],SourceEndpoint:preport.SourceEndpoint,TargetEndpoint:preport.TargetEndpoint);
var pplan=Planning.CreatePlan(preport,preq,[pv.Id],SqlServerModuleExport.Script("db",[pv.Id],pm),[]);
var approvedView=SqlServerSimpleViewApply.Prepare(pplan,preport);
Check(approvedView is not null&&approvedView.Tables.SequenceEqual([tab.Key])&&approvedView.Expected.Single().Id==pv.Id&&approvedView.Sql.Contains("CREATE VIEW")&&!approvedView.Sql.Contains("ALTER VIEW"),"M7b exact script/proven parent/postcondition");
Check(SqlServerSimpleViewApply.Prepare(pplan with{Script=pplan.Script+";DROP TABLE dbo.t;"},preport) is null,"M7b changed script rejected");
foreach(var body in new[]{"CREATE VIEW dbo.pv AS SELECT * FROM dbo.t;","CREATE VIEW dbo.pv AS SELECT id FROM dbo.t WHERE id>0;","CREATE VIEW dbo.pv AS SELECT ABS(id) AS id FROM dbo.t;","CREATE VIEW dbo.pv AS SELECT id FROM dbo.t AS t;"})
{
    var uncertain=Projection(body);
    Check(SqlServerModuleExport.Build(Snap(tab,uncertain,perms),pd).Values.All(x=>x.AutoViewTable is null),"M7b expression/where/star/alias export-only: "+body);
}
foreach(var unsafeTable in new[]{BaseTable(policy:true),BaseTable(sensitive:true)})
    Check(SqlServerModuleExport.Build(Snap(unsafeTable,pv,perms),Snap(unsafeTable,perms)).Values.All(x=>x.AutoViewTable is null),"M7b sensitive/security policy table export-only");
Check(SqlServerModuleExport.Build(ps,Snap(tab)).Values.All(x=>x.AutoViewTable is null),"M7b missing permission inventory export-only");
var denied=Permissions("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"t","state_desc":"DENY"}]""");
Check(SqlServerModuleExport.Build(ps,Snap(tab,denied)).Values.All(x=>x.AutoViewTable is null),"M7b explicit underlying table deny prevents auto creation");
var grant=Permissions("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"pv","state_desc":"GRANT"}]""");
Check(SqlServerModuleExport.Build(Snap(tab,pv,grant),pd).Values.All(x=>x.AutoViewTable is null),"M7b source view grants require manual review");

var revoke=Permissions("""[{"class_desc":"OBJECT_OR_COLUMN","objectSchema":"dbo","objectName":"t","state_desc":"REVOKE"}]""");
Check(SqlServerModuleExport.Build(ps,Snap(tab,revoke)).Values.All(x=>x.AutoViewTable is null),"M7b underlying table column revoke prevents auto creation");
var collision=new CatalogObject(new(ObjectKind.Table,"dbo","PV"),"collision",true,null,[]);
Check(SqlServerModuleExport.Build(ps,Snap(tab,perms,collision)).Values.All(x=>x.AutoViewTable is null),"M7b cross-kind case-insensitive name collision prevents auto creation");


// Catalog-only distribution spike: same typed assembler through the actual
// plan generator. Unsupported changes remain visible; no guessed native SQL.
static JsonObject TypedColumn(string name,int ordinal,bool nullable=true,string type="int",string? defaultSql=null)=>new()
{
    ["ordinal"]=ordinal,["name"]=name,["typeSchema"]="sys",["typeName"]=type,["max_length"]=4,["precision"]=10,["scale"]=0,
    ["is_nullable"]=nullable,["is_identity"]=false,["is_computed"]=false,["is_sparse"]=false,["is_hidden"]=false,
    ["is_rowguidcol"]=false,["is_filestream"]=false,["is_column_set"]=false,["is_masked"]=false,["is_sensitive"]=false,
    ["generated_always_type"]=0,["xml_collection_id"]=0,["encryption_type"]=null,["defaultDefinition"]=defaultSql,["collation_name"]=null
};
static CatalogObject[] TypedTable(string name,params JsonObject[] cols)
{
    var tableKey=new ObjectKey(ObjectKind.Table,"dbo",name);
    var table=new CatalogObject(tableKey,new JsonObject{["objectType"]="USER_TABLE",["explicitOwner"]=null,["has_explicit_owner"]=false,["has_security_policy"]=false,["databaseCollation"]="SQL_Latin1_General_CP1_CI_AS",
        ["columns"]=new JsonArray(cols.Select(c=>(JsonNode?)c.DeepClone()).ToArray()),["children"]=new JsonArray(),["indexes"]=new JsonArray()}.ToJsonString(),true,null,[]);
    return [table,..cols.Select(c=>new CatalogObject(new(ObjectKind.Column,"dbo",c["name"]!.GetValue<string>(),name),c.ToJsonString(),true,null,[table.Id]))];
}
static CatalogSnapshot VersionSnap(int version,params CatalogObject[] objs)=>CatalogSnapshot.Create(Engine.SqlServer,
    objs.Prepend(new(new(ObjectKind.Schema,"dbo","dbo"),"same owner",true,null,[])),["SQL Server catalog major version: "+version]);
static SqlServerAdapter.State State(CatalogSnapshot a,CatalogSnapshot b)=>SqlServerAdapter.CatalogOnly(a,b,"Server=fixture-src;Database=fixture","Server=fixture-dst;Database=fixture");
static SelectionRequest Selection(ComparisonReport report,params string[] ids)=>new(report.SourceFingerprint,report.TargetFingerprint,ids.ToImmutableArray(),SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
var ts=TypedTable("odd]table",TypedColumn("id",1,false),TypedColumn("new]a",2),TypedColumn("new_b",3));
var td=TypedTable("odd]table",TypedColumn("id",1,false));
var cs=State(VersionSnap(16,ts),VersionSnap(16,td));
Check(cs.Report.Differences.Count(d=>d.ExportSupported)==2,"Catalog-only independent additions remain separately selectable");
var cplan=SqlServerAdapter.PlanCatalog(cs,Selection(cs.Report,ts[2].Id));
Check(cplan.Script.Contains("ALTER TABLE [dbo].[odd]]table] ADD [new]]a] int NULL;")&&!cplan.Script.Contains("[new_b]")&&cplan.Included.SequenceEqual([ts[2].Id]),"Catalog-only exact selected column and escaped identifiers");
var unsupportedSource=TypedTable("odd]table",TypedColumn("id",1,false),TypedColumn("unsafe_default",2,defaultSql:"(42)"));
var unsupportedState=State(VersionSnap(16,unsupportedSource),VersionSnap(16,td));
Check(!unsupportedState.Report.Differences.Any(x=>x.ExportSupported),"Unproven default addition remains inventory-only");
try{SqlServerAdapter.PlanCatalog(unsupportedState,Selection(unsupportedState.Report,unsupportedSource[2].Id));throw new Exception("Unsafe catalog DDL exported");}
catch(PlanBlockedException e){Check(e.Code=="unsupported_difference","Unsupported catalog DDL cannot produce a script");}
var same=State(VersionSnap(16,td),VersionSnap(16,td));
Check(same.Report.Rows.Any(r=>r.Key.Name=="Native schema comparison not included"&&r.State==AlignmentState.Indeterminate&&!r.Selectable),"No false global equality in otherwise identical catalog");
var modern=State(VersionSnap(17,ts),VersionSnap(17,td));
Check(modern.Report.Differences.Count(x=>x.ExportSupported)==2,"SQL Server 2025 known typed catalog family");
var future=State(VersionSnap(18,ts),VersionSnap(18,td));
Check(!future.Report.Differences.Any(x=>x.ExportSupported),"Unknown future version inventory-only");
var manual=State(VersionSnap(16,v),VersionSnap(16));
Check(manual.Report.Differences.Any(x=>x.Id==v.Id&&x.ExportSupported&&x.SelectionGranularity!.Contains("manual review")),"Verified ordinary module remains manual export");
Check(SqlServerAdapter.PlanCatalog(manual,Selection(manual.Report,v.Id)).Script.Contains("CREATE OR ALTER VIEW"),"Exact manual module SQL retained");
var direct=State(VersionSnap(16,tab,pv,perms),VersionSnap(16,tab,perms));
Check(direct.Report.Differences.Any(x=>x.Id==pv.Id&&x.ExportSupported&&x.SelectionGranularity!.Contains("simple view creation")),"Direct projection view retains auto-eligible classification");
var directPlan=SqlServerAdapter.PlanCatalog(direct,Selection(direct.Report,pv.Id));
Check(SqlServerSimpleViewApply.Prepare(directPlan,direct.Report) is not null,"Direct projection review still passes exact execution proof");
var schemaOnly=new CatalogObject(new(ObjectKind.Schema,"other","other"),"owner",true,null,[]);
var nativeOnly=State(VersionSnap(16,schemaOnly),VersionSnap(16));
Check(nativeOnly.Report.Differences.Any(x=>x.Id==schemaOnly.Id&&!x.ExportSupported),"Removed native schema creation is explicitly inventory-only");
static CatalogObject SchemaP1(string name,string owner="dbo")=>new(new(ObjectKind.Schema,name,name),new JsonObject{["owner"]=owner}.ToJsonString(),true,null,[]);
static CatalogObject PermissionsP1(string raw="[]")=>new(new(ObjectKind.Permission,"dbo","database_permissions"),raw,false,null,[]);
static CatalogObject SequenceP1(string schema,string name, bool alias=false,bool dependent=false,string inc="2")=>new(new(ObjectKind.Sequence,schema,name),new JsonObject{
 ["objectType"]="SEQUENCE_OBJECT",["has_explicit_owner"]=false,["has_security_policy"]=false,
 ["sequence"]=new JsonArray(new JsonObject{["typeName"]="int",["startValue"]="11",["incrementValue"]=inc,["minValue"]="-10",["maxValue"]="100",
 ["is_cycling"]=false,["is_cached"]=true,["cache_size"]=20,["is_user_defined"]=alias,["has_catalog_dependents"]=dependent})}.ToJsonString(),true,null,[]);
var sch=SchemaP1("p1]schema");var seq=SequenceP1(sch.Key.Name,"a]seq");
var p1struct=State(VersionSnap(16,sch,seq,PermissionsP1()),VersionSnap(16,PermissionsP1()));
Check(p1struct.Report.Differences.Single(x=>x.Id==sch.Id).ExportSupported,"P1 dbo-owned source-only schema export");
Check(p1struct.Report.Differences.Single(x=>x.Id==seq.Id).Dependencies.SequenceEqual([sch.Id]),"P1 sequence names new schema dependency");
var pp=SqlServerAdapter.PlanCatalog(p1struct,Selection(p1struct.Report,sch.Id));
Check(pp.Script.Contains("CREATE SCHEMA [p1]]schema] AUTHORIZATION [dbo]")&&!pp.Script.Contains("CREATE SEQUENCE"),"P1 single schema export excludes sequence");
var both=SqlServerAdapter.PlanCatalog(p1struct,Selection(p1struct.Report,seq.Id,sch.Id));
Check(both.Script.IndexOf("CREATE SCHEMA",StringComparison.Ordinal)<both.Script.IndexOf("CREATE SEQUENCE",StringComparison.Ordinal)&&both.Script.Contains("[p1]]schema].[a]]seq] AS int START WITH 11 INCREMENT BY 2 MINVALUE -10 MAXVALUE 100 NO CYCLE CACHE 20"),"P1 topologically ordered exact escaped schema and sequence");
foreach(var bad in new[]{SequenceP1(sch.Key.Name,"a]seq",alias:true),SequenceP1(sch.Key.Name,"a]seq",dependent:true),SequenceP1(sch.Key.Name,"a]seq",inc:"2; DROP TABLE t"),SequenceP1(sch.Key.Name,"a]seq",inc:"0")})
 Check(!State(VersionSnap(16,sch,bad,PermissionsP1()),VersionSnap(16,PermissionsP1())).Report.Differences.Single(x=>x.Id==bad.Id).ExportSupported,"P1 sequence unsupported metadata rejected");
Check(!State(VersionSnap(16,sch,seq),VersionSnap(16)).Report.Differences.Any(x=>x.ExportSupported),"P1 absent permissions metadata rejects structural export");
Check(!State(VersionSnap(16,SchemaP1("unsafe","guest"),PermissionsP1()),VersionSnap(16,PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 non-dbo owner rejected");
Check(!State(VersionSnap(16,sch,PermissionsP1("[{\"class_desc\":\"SCHEMA\",\"objectName\":\"p1]schema\"}]")),VersionSnap(16,PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 explicit schema permissions rejected");
Check(!State(VersionSnap(16,sch,seq,PermissionsP1()),VersionSnap(16,sch,SequenceP1(sch.Key.Name,seq.Key.Name,inc:"3"),PermissionsP1())).Report.Differences.Any(x=>x.ExportSupported),"P1 alteration of existing sequence rejected");
static CatalogObject[] ConstraintTable(string name,JsonObject[] columns,params JsonObject[] constraints)
{
    var set=TypedTable(name,columns);var root=JsonNode.Parse(set[0].Definition)!.AsObject();root["children"]=new JsonArray(constraints.Select(c=>(JsonNode?)c.DeepClone()).ToArray());
    set[0]=set[0] with { Definition=root.ToJsonString() };
    return [..set,..constraints.Select(c=>new CatalogObject(new(ObjectKind.Constraint,"dbo",c["name"]!.GetValue<string>(),name),c.ToJsonString(),true,null,[set[0].Id]))];
}
static JsonObject DefaultP1(string definition="((42))")=>new(){["name"]="DF_one",["type_desc"]="DEFAULT_CONSTRAINT",["definition"]=definition,["constraintColumn"]="n"};
static JsonObject CheckP1(string definition="([n]>=(0))",bool untrusted=false,bool disabled=false,string? column="n")=>new(){["name"]="CK_one",["type_desc"]="CHECK_CONSTRAINT",["definition"]=definition,["constraintColumn"]=column,
    ["check_disabled"]=disabled,["check_not_trusted"]=untrusted,["check_not_for_replication"]=false,["check_uses_database_collation"]=true};
var dsrc=ConstraintTable("defaults",[TypedColumn("n",1,defaultSql:"((42))")],DefaultP1());
var ddst=ConstraintTable("defaults",[TypedColumn("n",1)]);
var dp=State(VersionSnap(16,dsrc),VersionSnap(16,ddst));
Check(dp.Report.Differences.Single(x=>x.Id==dsrc[^1].Id).ExportSupported,"P1 literal default independently selectable");
var dsql=SqlServerAdapter.PlanCatalog(dp,Selection(dp.Report,dsrc[^1].Id)).Script;
Check(dsql.Contains("ALTER TABLE [dbo].[defaults] ADD CONSTRAINT [DF_one] DEFAULT ((42)) FOR [n];")&&!dsql.Contains("WITH VALUES"),"P1 default exact existing rows untouched");
foreach(var definition in new[]{"(getdate())","(NEXT VALUE FOR dbo.seq)","((42));DROP TABLE dbo.defaults;","(dbo.unproven())"})
{
    var ds=ConstraintTable("defaults",[TypedColumn("n",1,defaultSql:definition)],DefaultP1(definition));
    Check(!State(VersionSnap(16,ds),VersionSnap(16,ddst)).Report.Differences.Any(x=>x.ExportSupported),"P1 default nonliteral or multiple statements blocked");
}
var changed=ConstraintTable("defaults",[TypedColumn("n",1,defaultSql:"(7)")],DefaultP1("(7)"));
Check(!State(VersionSnap(16,dsrc),VersionSnap(16,changed)).Report.Differences.Any(x=>x.ExportSupported),"P1 existing default change blocked");
var checkSrc=ConstraintTable("checks",[TypedColumn("n",1)],CheckP1());
var checkDst=ConstraintTable("checks",[TypedColumn("n",1)]);
var checkState=State(VersionSnap(16,checkSrc),VersionSnap(16,checkDst));
Check(checkState.Report.Differences.Single(x=>x.Id==checkSrc[^1].Id).ExportSupported,"P1 trusted table CHECK selectable");
Check(SqlServerAdapter.PlanCatalog(checkState,Selection(checkState.Report,checkSrc[^1].Id)).Script.Contains("ALTER TABLE [dbo].[checks] WITH CHECK ADD CONSTRAINT [CK_one] CHECK ([n]>=(0));"),"P1 CHECK validates existing rows and preserves expression");
foreach(var unsafeCheck in new[]{CheckP1(untrusted:true),CheckP1(disabled:true),CheckP1(column:"wrong"),CheckP1("([missing]>0)"),CheckP1("(dbo.fn([n])>0)"),CheckP1("([n]>0);DROP TABLE dbo.checks;")})
{
    var cs2=ConstraintTable("checks",[TypedColumn("n",1)],unsafeCheck);
    Check(!State(VersionSnap(16,cs2),VersionSnap(16,checkDst)).Report.Differences.Any(x=>x.ExportSupported),"P1 CHECK unsafe metadata/expression blocked");
}

static CatalogObject[] NullEmptyArrays(CatalogObject[] set)
{
    var clone=set.ToArray();var root=JsonNode.Parse(clone[0].Definition)!.AsObject();
    foreach(var key in new[]{"indexes","children"})if(root[key] is JsonArray v&&v.Count==0)root[key]=null;
    clone[0]=clone[0] with { Definition=root.ToJsonString() };return clone;
}
Check(State(VersionSnap(16,NullEmptyArrays(dsrc)),VersionSnap(16,NullEmptyArrays(ddst))).Report.Differences.Single(x=>x.Id==dsrc[^1].Id).ExportSupported,"P1 actual SQL Server explicit null empty JSON arrays supported");
var missingIndexes=NullEmptyArrays(ddst);var mroot=JsonNode.Parse(missingIndexes[0].Definition)!.AsObject();mroot.Remove("indexes");missingIndexes[0]=missingIndexes[0] with { Definition=mroot.ToJsonString() };
Check(!State(VersionSnap(16,NullEmptyArrays(dsrc)),VersionSnap(16,missingIndexes)).Report.Differences.Any(x=>x.ExportSupported),"P1 missing array metadata remains blocked");

var altCollation=checkDst.ToArray();var altRoot=JsonNode.Parse(altCollation[0].Definition)!.AsObject();altRoot["databaseCollation"]="Latin1_General_100_CI_AS";altCollation[0]=altCollation[0] with { Definition=altRoot.ToJsonString() };
Check(!State(VersionSnap(16,checkSrc),VersionSnap(16,altCollation)).Report.Differences.Any(x=>x.ExportSupported),"P1 different database collation blocks CHECK");
