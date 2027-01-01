using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgNullableAppendOfflineTests
{
internal static void Run(){
    const string owner="dbcmp_writer",sc="bg_columns";
    var appendTable=new ObjectKey(ObjectKind.Table,sc,"bg_col_append_ints");
    var sk=Schema(sc);var sentinel=new ObjectKey(ObjectKind.Table,sc,"unselected");
    CatalogObject a=WithDefault(PgIndexColumn(appendTable,"id",1),null,false),b=PgIndexColumn(appendTable,"tail_small",2,"smallint"),
        c=PgIndexColumn(appendTable,"tail_int",3,"integer"),d=PgIndexColumn(appendTable,"tail_big",4,"bigint");
    var other=PgIndexColumn(sentinel,"other",1);
    var baseObjs=new[]{Defaults(version:170012),Roles(),Obj(sk,new{Kind="schema"}),SchemaPermission(sc,owner),PgIndexTable(appendTable),PgIndexPermission(appendTable),PgIndexTable(sentinel),PgIndexPermission(sentinel),other};
    string[] env=[PostgreSqlAdapter.CheckEnvironmentEvidence,"PostgreSQL independent CHECK table: "+appendTable.Id,PostgreSqlAdapter.DefaultEnvironmentEvidence,
        PostgreSqlAdapter.ViewEnvironmentEvidence,"PostgreSQL direct view base type context: "+appendTable.Id,PostgreSqlAdapter.UniqueEnvironmentEvidence,"PostgreSQL UNIQUE table outbound context: "+appendTable.Id];
    string Coverage(CatalogObject item)=>"PostgreSQL independent DEFAULT column: "+item.Id;
    var left=CatalogSnapshot.Create(Engine.PostgreSql,baseObjs.Concat([a,b,c,d]),env.Concat(new[]{a,b,c,d,other}.Select(Coverage)));
    var right=CatalogSnapshot.Create(Engine.PostgreSql,baseObjs.Concat([a]),env.Concat(new[]{a,other}.Select(Coverage)));
    var se=new EndpointIdentity("127.0.0.1:5432","dbcmp");var te=new EndpointIdentity("127.0.0.1:5433","dbcmp");
    var appendReport=PostgreSqlAdapter.Compare(left,right) with{SourceEndpoint=se,TargetEndpoint=te};
    var selection=new SelectionRequest(left.Fingerprint,right.Fingerprint,[d.Id,c.Id,b.Id],false,false,se,te);
    var srcEnv=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",5,"1234","127.0.0.1",5432),10,owner);
    var dstEnv=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",5,"5678","127.0.0.1",5433),12,owner);
    ImmutableArray<PostgreSqlAdapter.NullableAppendColumn> prefix=[new("id",1,23,"integer",true,10)];
    ImmutableArray<PostgreSqlAdapter.NullableAppendColumn> suffix=[new("tail_small",2,21,"smallint",false,11),new("tail_int",3,23,"integer",false,12),new("tail_big",4,20,"bigint",false,13)];
    var src=new PostgreSqlAdapter.NullableAppendNative(srcEnv,se,appendTable,100,101,102,103,prefix.AddRange(suffix));
    var dst=new PostgreSqlAdapter.NullableAppendNative(dstEnv,te,appendTable,200,201,202,203,prefix);
    ImmutableArray<ImmutableArray<long?>> values=[[9],[9],[int.MinValue],[int.MaxValue]];
    var rows=PostgreSqlAdapter.MakeNullableAppendRows(values,prefix,0)!;
    var draft=PostgreSqlAdapter.BindNullableAppendDraft(appendReport,selection,src,dst,rows);
    Check(draft is not null&&!draft.CanApply&&PostgreSqlAdapter.NullableAppendNativeGatePassed,"nullable append native admitted but standalone draft non-executable");
    Check(draft!.Selected.SequenceEqual([b.Id,c.Id,d.Id])&&draft.Commands.SequenceEqual([
      "ALTER TABLE \"bg_columns\".\"bg_col_append_ints\" ADD COLUMN \"tail_small\" pg_catalog.int2 NULL;",
      "ALTER TABLE \"bg_columns\".\"bg_col_append_ints\" ADD COLUMN \"tail_int\" pg_catalog.int4 NULL;",
      "ALTER TABLE \"bg_columns\".\"bg_col_append_ints\" ADD COLUMN \"tail_big\" pg_catalog.int8 NULL;"]),"nullable append exact source ordinal ignores selection hash order");
    Check(draft.TypedColumns.Select(x=>x.Type.Kind).SequenceEqual([NativeScalarKind.SmallInt,NativeScalarKind.Int,NativeScalarKind.BigInt])&&draft.ExpectedTarget.Fingerprint==left.Fingerprint,"nullable append typed projection and unrelated unchanged");
    Check(draft.MatchesBefore(left,right,src,dst,rows),"nullable append complete precondition");
    var reordered=PostgreSqlAdapter.MakeNullableAppendRows(values.Reverse().ToImmutableArray(),prefix,0);
    Check(reordered==rows&&PostgreSqlAdapter.MakeNullableAppendRows(values.RemoveAt(0),prefix,0)!=rows,"nullable append exact multiset rows preserve duplicate");
    var afterRows=PostgreSqlAdapter.MakeNullableAppendRows(values.Select(x=>x.AddRange(ImmutableArray.Create<long?>(null,null,null))).ToImmutableArray(),prefix,3)!;
    var after=dst with{Columns=prefix.AddRange(suffix.Select(x=>x with{Version=x.Version+100}))};
    Check(draft.MatchesAfter(left,left,src,after,afterRows),"nullable append exact physical identity and all new cells NULL");
    Check(!draft.MatchesAfter(left,left,src,after with{FileNode=999},afterRows)&&!draft.MatchesAfter(left,left,src,after with{RelationOid=999},afterRows)&&
        !draft.MatchesAfter(left,left,src,after with{Columns=after.Columns.SetItem(0,prefix[0] with{Version=11})},afterRows),"nullable append replacement or rewrite rejected");
    Check(PostgreSqlAdapter.MakeNullableAppendRows([[9,1,null,null]],prefix,3) is null&&PostgreSqlAdapter.MakeNullableAppendRows([[null]],prefix,0) is null&&
        PostgreSqlAdapter.MakeNullableAppendRows([[long.MaxValue]],prefix,0) is null,"nullable append invalid generated rows and required prefix rejected");
    bool AppendBlocked(SelectionRequest req,PostgreSqlAdapter.NullableAppendNative s,PostgreSqlAdapter.NullableAppendNative t)=>PostgreSqlAdapter.BindNullableAppendDraft(appendReport,req,s,t,rows) is null;
    Check(AppendBlocked(selection with{ObjectIds=[b.Id,d.Id]},src,dst)&&AppendBlocked(selection with{ObjectIds=[b.Id,b.Id,d.Id]},src,dst)&&AppendBlocked(selection with{AllowDestructive=true},src,dst)&&
        AppendBlocked(selection with{IncludeDependencies=true},src,dst),"nullable append skipped and duplicate selection or unrelated policies rejected");
    Check(AppendBlocked(selection,src with{Columns=src.Columns.SetItem(2,src.Columns[2] with{Position=7})},dst)&&
        AppendBlocked(selection,src with{Columns=src.Columns.SetItem(0,src.Columns[0] with{Name="tail_small"})},dst)&&
        AppendBlocked(selection,src with{Columns=src.Columns.SetItem(1,src.Columns[1] with{NotNull=true})},dst),"nullable append middle/gap/required unsupported");
    Check(AppendBlocked(selection,src with{Columns=src.Columns.SetItem(1,src.Columns[1] with{TypeOid=90000})},dst)&&AppendBlocked(selection with{SourceFingerprint=new string('0',64)},src,dst)&&
        AppendBlocked(selection,src,dst with{Environment=srcEnv}),"nullable append wrong native type, stale fingerprint and same database rejected");
    var altered=CatalogSnapshot.Create(Engine.PostgreSql,left.Objects.Select(o=>o.Id==other.Id?o with{Definition="unrelated change"}:o),left.CoverageLimits);
    Check(!draft.MatchesAfter(left,altered,src,after,rows),"nullable append unselected catalog delta rejected");
    Check(AppendBlocked(selection,src with{Endpoint=te},dst),"nullable append actual endpoint must match reviewed endpoint");
    var marker=PostgreSqlAdapter.SingleTableSchemaEvidence(sc,appendTable.Name,"id","_"+appendTable.Name);
    var oneLeft=CatalogSnapshot.Create(Engine.PostgreSql,left.Objects.Where(o=>o.Id!=sentinel.Id&&o.Id!=other.Id&&o.Id!=PgIndexPermission(sentinel).Id),left.CoverageLimits.Where(x=>x!=Coverage(other)));
    var oneRight=CatalogSnapshot.Create(Engine.PostgreSql,right.Objects.Where(o=>o.Id!=sentinel.Id&&o.Id!=other.Id&&o.Id!=PgIndexPermission(sentinel).Id),right.CoverageLimits.Where(x=>x!=Coverage(other)).Append(marker));
    var oneReport=PostgreSqlAdapter.Compare(oneLeft,oneRight) with{SourceEndpoint=se,TargetEndpoint=te};
    Check(PostgreSqlAdapter.BindNullableAppendDraft(oneReport,selection with{SourceFingerprint=oneLeft.Fingerprint,TargetFingerprint=oneRight.Fingerprint},src,dst,rows)?.ExpectedTarget.Fingerprint==oneLeft.Fingerprint,"nullable append removes obsolete exact single-table proof only");
    var nullablePrefix=prefix.SetItem(0,prefix[0] with{NotNull=false});
    Check(PostgreSqlAdapter.MakeNullableAppendRows([[null],[null]],nullablePrefix,0)?.Count==2&&
        PostgreSqlAdapter.MakeNullableAppendRows(Enumerable.Repeat(ImmutableArray.Create<long?>(1),10001).ToImmutableArray(),prefix,0) is null,"nullable append bounded complete null/duplicate multiset");
    // The actual generic planner is the normal legacy export entry; it
    // cannot claim a multi/partial/middle append as a generic exact plan.
    var synthetic=Planning.CreatePlan(appendReport,selection,selection.ObjectIds.Order(StringComparer.Ordinal).ToImmutableArray(),"-- unreviewed",[]);
    Check(!PostgreSqlAdapter.LegacyNullableAppendOrderAllowed(synthetic,appendReport),"nullable append Web generic multi fallback blocked");
    bool StaticPlanBlocked(ComparisonReport r,SelectionRequest q)
    {try{_=PostgreSqlAdapter.Plan(r,q);return false;}catch(PlanBlockedException){return true;}}
    Check(StaticPlanBlocked(appendReport,selection)&&StaticPlanBlocked(appendReport,selection with{ObjectIds=[b.Id]}),"nullable append Web generic planner refuses multi and incomplete suffix");
    var singleSource=CatalogSnapshot.Create(Engine.PostgreSql,right.Objects.Append(b),right.CoverageLimits.Append(Coverage(b)));
    var singleReport=PostgreSqlAdapter.Compare(singleSource,right) with{SourceEndpoint=se,TargetEndpoint=te};
    var singleRequest=selection with{ObjectIds=[b.Id],SourceFingerprint=singleSource.Fingerprint};
    var singlePlan=PostgreSqlAdapter.Plan(singleReport,singleRequest);
    Check(PostgreSqlAdapter.LegacyNullableAppendOrderAllowed(singlePlan,singleReport)&&!PostgreSqlAdapter.IsNullableAppendWebReview(singlePlan),"nullable append Web preserves qualified exact legacy single-tail export");
    var shifted=b with{Definition=b.Definition.Replace("\"position\": 2","\"position\": 3",StringComparison.Ordinal)};
    var middleSource=CatalogSnapshot.Create(Engine.PostgreSql,right.Objects.Append(shifted),right.CoverageLimits.Append(Coverage(b)));
    var middleReport=PostgreSqlAdapter.Compare(middleSource,right) with{SourceEndpoint=se,TargetEndpoint=te};
    Check(StaticPlanBlocked(middleReport,singleRequest with{SourceFingerprint=middleSource.Fingerprint}),"nullable append Web rejects incompatible native visible ordinal");
    var forged=synthetic with{Changes=synthetic.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL nullable append (typed review)"}).ToImmutableArray()};
    Check(PostgreSqlAdapter.IsNullableAppendWebReview(forged)&&PostgreSqlAdapter.NullableAppendWebQualified&&
        PostgreSqlAdapter.PrepareNullableAppendWebExecution(forged,appendReport) is null,"nullable append Web admitted typed gate still refuses detached metadata");
    return;
}

static void Check(bool success,string label)
{ if(!success)throw new Exception(label);Console.WriteLine("PASS "+label); }
static CatalogObject Obj(ObjectKey key,object definition,bool supported=true,params string[] deps)=>
    new(key,ModelJson.Serialize(definition),supported,supported?null:"fixture unsupported",deps.ToImmutableArray());
static ObjectKey Schema(string s)=>new(ObjectKind.Schema,s,s);
static CatalogObject SchemaPermission(string s,string owner="postgres",string? acl=null)=>
    Obj(new(ObjectKind.Permission,s,"Schema:"+s),new{Kind="Schema",Owner=owner,Acl=acl},false,Schema(s).Id);
static CatalogObject Defaults(bool custom=false,string encoding="UTF8",int max=63,int version=170000,bool eventTriggers=false)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL default type privileges"),new{HasCustomTypeDefaults=custom,ServerEncoding=encoding,MaxIdentifierLength=max,ServerVersionNum=version,HasActiveEventTriggers=eventTriggers},false);
static CatalogObject Roles(bool observed=true,string name="dbcmp_writer",bool login=true,bool inherit=true,bool superuser=false,bool createRole=false,bool createDb=false,bool replication=false,bool bypassRls=false,int connLimit=-1,bool noExpiry=true,bool membership=false,bool config=false,bool dbOwner=false)=>
    Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL enum owner role evidence"),new{Observed=observed,Roles=new[]{new{Name=name,CanLogin=login,Inherit=inherit,Superuser=superuser,CreateRole=createRole,CreateDb=createDb,Replication=replication,BypassRls=bypassRls,ConnectionLimit=connLimit,NoPasswordExpiry=noExpiry,HasMembership=membership,HasRoleConfig=config,IsDatabaseOwner=dbOwner}}},false);
static CatalogObject PgIndexTable(ObjectKey table)=>Obj(table,new{Kind="r",Persistence="p",Partition=false,Rls=false,ForceRls=false,Options=(string?)null,PartitionKey=(string?)null,PartitionBound=(string?)null,AccessMethod="heap",Tablespace=(string?)null,ReplicaIdentity="d",Inheritance=false},true,Schema(table.Schema).Id);
static CatalogObject PgIndexColumn(ObjectKey table,string name="id",int pos=1,string type="integer")=>Obj(new(ObjectKind.Column,table.Schema,name,table.Name),new
{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=false,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id);
static CatalogObject PgIndexPermission(ObjectKey table,string owner="dbcmp_writer")=>Obj(new(ObjectKind.Permission,table.Schema,"Table:"+table.Name),new{Kind="Table",Owner=owner,Acl=(string?)null},false,table.Id);
static CatalogObject WithDefault(CatalogObject c,string? literal,bool nullable)
{
    var obj=System.Text.Json.Nodes.JsonNode.Parse(c.Definition)!.AsObject();obj["default"]=literal;obj["notNull"]=!nullable;
    return c with{Definition=obj.ToJsonString(ModelJson.Options)};
}
}
