using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;

static void Check(bool success,string label)
{ if(!success)throw new Exception(label);Console.WriteLine("PASS "+label); }
static CatalogObject Obj(ObjectKey key,object definition,bool supported=true,params string[] deps)=>
    new(key,ModelJson.Serialize(definition),supported,supported?null:"fixture unsupported",deps.ToImmutableArray());
static ObjectKey Schema(string s)=>new(ObjectKind.Schema,s,s);
static CatalogObject SchemaPermission(string s,string owner="postgres",string? acl=null)=>
    Obj(new(ObjectKind.Permission,s,"Schema:"+s),new{Kind="Schema",Owner=owner,Acl=acl},false,Schema(s).Id);
static CatalogObject Defaults(bool custom=false,string encoding="UTF8",int max=63)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL default type privileges"),new{HasCustomTypeDefaults=custom,ServerEncoding=encoding,MaxIdentifierLength=max},false);
static CatalogObject Enum(ObjectKey key,string[] labels,bool ext=false,string? acl=null,string owner="postgres",bool support=true,bool otherDeps=false)=>
    Obj(key,new{Kind="e",Base=(string?)null,Enum=ModelJson.Serialize(labels),NotNull=false,Default=(string?)null,Owner=owner,Acl=acl,ExtensionOwned=ext,HasOtherDependencies=otherDeps},support,Schema(key.Schema).Id);
static CatalogObject Table(ObjectKey table)=>Obj(table,new{Kind="r"},true,Schema(table.Schema).Id);
static CatalogObject Column(ObjectKey table,ObjectKey type,string name="state",string? defaultSql=null,bool notNull=false)=>
    Obj(new(ObjectKind.Column,table.Schema,name,table.Name),new
    {
        Position=1,Type="\""+type.Schema.Replace("\"","\"\"")+"\".\""+type.Name.Replace("\"","\"\"")+"\"",TypeSchema=type.Schema,NotNull=notNull,
        Default=defaultSql,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,
        Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0
    },true,table.Id,type.Id);
static CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.PostgreSql,objects,[]);
static ComparisonReport Report(CatalogObject[] from,CatalogObject[] to)=>PostgreSqlAdapter.Compare(Snap(from),Snap(to));
static SelectionRequest Select(ComparisonReport report,bool deps,params string[] ids)=>
    new(report.SourceFingerprint,report.TargetFingerprint,ids.ToImmutableArray(),IncludeDependencies:deps);
static Difference Delta(ComparisonReport r,string id)=>r.Differences.Single(x=>x.Id==id);
static void Block(Action a,string code,string label)
{ try{a();throw new Exception("Unexpected export: "+label);}catch(PlanBlockedException e){Check(e.Code==code,label+" ("+e.Code+")");} }

var schema=Schema("odd\"schema");
var enumKey=new ObjectKey(ObjectKind.Type,schema.Schema,"state\"kind");
var labels=new[]{"queued","O'Reilly","line\\break","x'); DROP TABLE victim;--",""};
var type=Enum(enumKey,labels);
var baseline=new[]{Obj(schema,new{Kind="schema"}),SchemaPermission(schema.Schema),Defaults()};
var report=Report([..baseline,type],baseline);
Check(Delta(report,type.Id).ExportSupported,"PG enum standalone creation is selectable");
var plan=PostgreSqlAdapter.Plan(report,Select(report,false,type.Id));
Check(plan.Script.Contains("CREATE TYPE \"odd\"\"schema\".\"state\"\"kind\" AS ENUM (E'queued', E'O''Reilly', E'line\\\\break', E'x''); DROP TABLE victim;--', E'');",StringComparison.Ordinal),"PG enum exact escaping and ordered labels");
Check(!plan.Script.Contains("ALTER OWNER",StringComparison.Ordinal)&&!plan.Script.Contains("GRANT ",StringComparison.Ordinal),"PG enum does not copy owners or ACL");
Check(plan.ScriptSha256==ModelJson.Hash(plan.Script),"PG enum exact reviewed script hash");
var table=new ObjectKey(ObjectKind.Table,schema.Schema,"tasks");
var column=Column(table,enumKey);
var grouped=Report([..baseline,type,Table(table),column],baseline);
Block(()=>PostgreSqlAdapter.Plan(grouped,Select(grouped,false,table.Id)),"dependencies_required","PG enum table selection requires type and column dependencies");
var tablePlan=PostgreSqlAdapter.Plan(grouped,Select(grouped,true,table.Id));
Check(tablePlan.AddedDependencies.ToHashSet().SetEquals([type.Id,column.Id]),"PG enum closure adds only required enum and column");
Check(tablePlan.Script.IndexOf("CREATE TYPE",StringComparison.Ordinal)<tablePlan.Script.IndexOf("CREATE TABLE",StringComparison.Ordinal)&&tablePlan.Script.Contains("\"state\" \"odd\"\"schema\".\"state\"\"kind\""),"PG enum emitted before table with fully quoted direct type");
var columnReport=Report([..baseline,type,Table(table),column],[..baseline,type,Table(table)]);
var columnPlan=PostgreSqlAdapter.Plan(columnReport,Select(columnReport,false,column.Id));
Check(columnPlan.Script.Contains("ADD COLUMN \"state\" \"odd\"\"schema\".\"state\"\"kind\"")&&!columnPlan.Script.Contains("CREATE TYPE"),"PG nullable direct enum column uses already matching target type");
var typeMismatch=Report([..baseline,type,Table(table),column],[..baseline,Enum(enumKey,["other"]),Table(table)]);
Check(!Delta(typeMismatch,column.Id).ExportSupported&&!Delta(typeMismatch,type.Id).ExportSupported,"PG enum label mismatch blocks dependent column and enum replacement");
var removed=Report(baseline,[..baseline,type]);
Check(!Delta(removed,type.Id).ExportSupported,"PG enum removal blocked");
foreach(var unsuitable in new[]{Enum(enumKey,labels,ext:true),Enum(enumKey,labels,acl:"{postgres=U/postgres}"),Enum(enumKey,[],support:true),Enum(enumKey,labels,owner:""),Enum(enumKey,labels,otherDeps:true)})
{
    var unsupported=Report([..baseline,unsuitable],baseline);
    Check(!Delta(unsupported,type.Id).ExportSupported,"PG invalid/extension/ACL enum metadata rejected even if catalog flag unproven");
}
var customTarget=new[]{baseline[0],baseline[1],Defaults(true)};
Check(!Delta(Report([..baseline,type],customTarget),type.Id).ExportSupported,"PG destination custom default type ACL blocks creation");
Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1]]),type.Id).ExportSupported,"PG missing destination default ACL metadata blocks creation");
Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1],Defaults(encoding:"LATIN1")]),type.Id).ExportSupported,"PG unverified destination encoding blocks enum creation");
Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1],Defaults(max:10)]),type.Id).ExportSupported,"PG destination label/identifier byte length limit blocks unsafe truncation");
var schemaDifferent=new[]{baseline[0],SchemaPermission(schema.Schema,owner:"another"),Defaults()};
Check(!Delta(Report([..baseline,type],schemaDifferent),type.Id).ExportSupported,"PG enum schema owner/ACL mismatch blocks creation");
Check(!Delta(Report([..baseline,type],[..baseline,Table(new(ObjectKind.Table,schema.Schema,enumKey.Name))]),type.Id).ExportSupported,"PG enum target relation namespace collision blocked");
var newSchema=Report([..baseline,type],[Defaults()]);
var schemaPlan=PostgreSqlAdapter.Plan(newSchema,Select(newSchema,true,type.Id));
Check(schemaPlan.Script.IndexOf("CREATE SCHEMA",StringComparison.Ordinal)<schemaPlan.Script.IndexOf("CREATE TYPE",StringComparison.Ordinal),"PG schema before enum type in dependency closure");
var withDefault=Column(table,enumKey,defaultSql:"'queued'");
Check(!Delta(Report([..baseline,type,Table(table),withDefault],[..baseline,type,Table(table)]),withDefault.Id).ExportSupported,"PG enum column default still blocked");
var withRequired=Column(table,enumKey,notNull:true);
Check(!Delta(Report([..baseline,type,Table(table),withRequired],[..baseline,type,Table(table)]),withRequired.Id).ExportSupported,"PG required enum column on existing table blocked");
var wrongType=Obj(column.Key,new{Position=1,Type="unproven",TypeSchema=schema.Schema,NotNull=false,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id,type.Id);
Check(!Delta(Report([..baseline,type,Table(table),wrongType],[..baseline,type,Table(table)]),column.Id).ExportSupported,"PG mismatched textual custom type blocked");

var removeColumn=Report([..baseline,type,Table(table)],[..baseline,type,Table(table),column]);
Check(!Delta(removeColumn,column.Id).ExportSupported,"PG direct enum column removal remains blocked");
var changeColumn=Report([..baseline,type,Table(table),column],[..baseline,type,Table(table),withRequired]);
Check(!Delta(changeColumn,column.Id).ExportSupported,"PG direct enum column modification remains blocked");
