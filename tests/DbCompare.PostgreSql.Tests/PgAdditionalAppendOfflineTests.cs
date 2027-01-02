using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using static DbCompare.PostgreSql.PostgreSqlAdapter;
internal static class PgAdditionalAppendOfflineTests
{
    internal static void Run()
    {
        var coll=new W.EffectiveCollation(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C","C",null,null,null,null);
        T.Observation Obs(uint oid,string name,int mod,string format,short len,bool by,string send,string storage="p",bool textual=false)=>
            new(new(oid,"pg_catalog",name,mod,format,len,by,storage,textual?100U:0U,textual?100U:0U,textual?coll:null),100,"pg_catalog",send,oid,17,true,true,true,0,0);
        var real=Obs(700,"float4",-1,"real",4,true,"float4send");var dbl=Obs(701,"float8",-1,"double precision",8,true,"float8send");
        var tz=Obs(1266,"timetz",3,"time(3) with time zone",12,false,"timetz_send");
        var iv=Obs(1186,"interval",(7176<<16)|3,"interval day to second(3)",16,false,"interval_send");
        var text=Obs(25,"text",-1,"text",-1,false,"textsend","x",true);
        var table=new ObjectKey(ObjectKind.Table,"bg_id_scope","bg_col_append_additional");var sk=Schema(table.Schema);const string owner="dbcmp_writer";
        AdditionalAppendColumn Col(string name,int ordinal,T.Observation o,bool source)=>new(new(ObjectKind.Column,table.Schema,name,table.Name),ordinal,true,o,T.Describe(o),S.Describe(o),10,ModelJson.Hash(name+(source?"src":"dst")));
        var old=Col("r",1,real,false);var oldLeft=Col("r",1,real,true);
        foreach(var toastCase in new[]{false,true})
        {
            var suffix=new[]{Col("tail_double",2,dbl,true),Col("tail_timetz",3,tz,true),Col("tail_interval",4,iv,true)}.ToImmutableArray();
            if(toastCase)suffix=suffix.Add(Col("tail_text",5,text,true));
            var se=new EndpointIdentity("127.0.0.1:5432","dbcmp");var te=new EndpointIdentity("127.0.0.1:5433","dbcmp");
            var src=new AdditionalAppendScope(new(new("dbcmp",1,"1234","127.0.0.1",5432),10,owner),se,table,100,101,102,103,
                toastCase?new(104,105,106,107,ModelJson.Hash("source toast")):null,[oldLeft,..suffix]);
            var dst=new AdditionalAppendScope(new(new("dbcmp",1,"5678","127.0.0.1",5433),20,owner),te,table,200,201,202,203,null,[old]);
            var common=new[]{Defaults(version:170012),Roles(),Obj(sk,new{Kind="schema"}),SchemaPermission(table.Schema,owner),PgIndexTable(table),PgIndexPermission(table)};
            CatalogObject CatalogCol(AdditionalAppendColumn c)=>Obj(c.Key,new{Position=c.Ordinal,Type=c.Canonical,TypeSchema="pg_catalog",NotNull=!c.Nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage=c.Native.Native.Storage,TypeStorage=c.Native.Native.Storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id);
            var env=new[]{CheckEnvironmentEvidence,"PostgreSQL independent CHECK table: "+table.Id,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,"PostgreSQL direct view base type context: "+table.Id,UniqueEnvironmentEvidence,"PostgreSQL UNIQUE table outbound context: "+table.Id};
            var left=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(src.Columns.Select(CatalogCol)),env);
            var right=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(dst.Columns.Select(CatalogCol)),env);
            var report=Compare(left,right) with{SourceEndpoint=se,TargetEndpoint=te};var ids=suffix.Select(c=>c.Key.Id).Reverse().ToImmutableArray();
            var request=new SelectionRequest(left.Fingerprint,right.Fingerprint,ids,false,false,se,te);
            ImmutableArray<NativeScalarValue> R(string hex)=>[NativeScalarValue.NativeBytes(Convert.FromHexString(hex).ToImmutableArray()),..Enumerable.Repeat(NativeScalarValue.Null,suffix.Length)];
            ImmutableArray<ImmutableArray<NativeScalarValue>> values=[R("80000000"),R("80000000"),R("7fc00001")];
            var witness=S.Capture(AdditionalAppendProjection(src),values);var draft=BindAdditionalAppendDraft(report,request,src,dst,witness);
            Check(draft is not null&&!draft.CanApply&&!AdditionalNullableAppendNativeGatePassed&&draft.ExpectedTarget.Fingerprint==left.Fingerprint&&draft.CreatesToast==toastCase,"exact additional append closed native projection, TOAST="+toastCase);
            Check(draft!.Commands.SequenceEqual(suffix.Select(c=>"ALTER TABLE \"bg_id_scope\".\"bg_col_append_additional\" ADD COLUMN \""+c.Key.Name+"\" "+c.Sql+" NULL;"))&&draft.Before(left,right,src,dst,witness),"native type declarations and original order");
            var after=dst with{Toast=toastCase?new(204,205,206,207,ModelJson.Hash("target toast")):null,Columns=[old,..suffix.Select(c=>c with{NativeSha256=ModelJson.Hash(c.Key.Id+"r"),AttributeVersion=11})]};
            Check(draft.After(left,left,src,after,witness)&&!draft.After(left,left,src,after with{FileNode=999},witness),"exact physical identity and append projection");
            var lost=S.Capture(AdditionalAppendProjection(src),values.RemoveAt(0));var positive=S.Capture(AdditionalAppendProjection(src),values.SetItem(0,R("00000000")));
            Check(!draft.After(left,left,src,after,lost)&&!draft.After(left,left,src,after,positive),"loss of duplicate or negative zero rejected");
            Check(BindAdditionalAppendDraft(report,request with{ObjectIds=ids.RemoveAt(0)},src,dst,witness) is null&&BindAdditionalAppendDraft(report,request with{ObjectIds=ids.Add(ids[0])},src,dst,witness) is null,"partial or duplicate tail refused");
            Check(BindAdditionalAppendDraft(report,request,src with{Columns=src.Columns.SetItem(1,src.Columns[1] with{Ordinal=9})},dst,witness) is null&&
                BindAdditionalAppendDraft(report,request,src with{Columns=src.Columns.SetItem(1,src.Columns[1] with{Native=src.Columns[1].Native with{SendOid=18000}})},dst,witness) is null,"skipped ordinal or unpinned native send rejected");
            // Separate required mode: exact zero witness (not merely a zero
            // counter), all suffix columns required, no Web/export path.
            var required=src with{Columns=[oldLeft,..suffix.Select(c=>c with{Nullable=false})]};
            var requiredLeft=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(required.Columns.Select(CatalogCol)),env);
            var requiredReport=Compare(requiredLeft,right) with{SourceEndpoint=se,TargetEndpoint=te};
            var requiredRequest=request with{SourceFingerprint=requiredLeft.Fingerprint};
            var empty=S.Capture(AdditionalAppendProjection(required),Array.Empty<ImmutableArray<NativeScalarValue>>());
            var rd=BindAdditionalAppendDraft(requiredReport,requiredRequest,required,dst,empty,true);
            Check(rd is {EmptyRequired:true,CanApply:false}&&!AdditionalEmptyRequiredAppendNativeGatePassed&&
                rd.OriginalRows==empty&&rd.Commands.All(q=>q.EndsWith(" NOT NULL;",StringComparison.Ordinal)),"closed additional empty required suffix, exact zero rows and required SQL");
            var requiredAfter=after with{Columns=[old,..after.Columns.Skip(1).Select(c=>c with{Nullable=false})]};
            Check(rd!.Before(requiredLeft,right,required,dst,empty)&&rd.After(requiredLeft,requiredLeft,required,requiredAfter,empty),"empty-required exact ordered metadata and original physical identity");
            Check(BindAdditionalAppendDraft(requiredReport,requiredRequest,required,dst,empty with{ValueSha256=ModelJson.Hash("forged")},true) is null&&
                BindAdditionalAppendDraft(requiredReport,requiredRequest,required,dst,empty with{RowCount=1},true) is null&&
                BindAdditionalAppendDraft(requiredReport,requiredRequest,required,dst,empty) is null,"forged empty witness, nonempty or ordinary nullable route rejected");
            Check(BindAdditionalAppendDraft(requiredReport,requiredRequest with{ObjectIds=ids.RemoveAt(0)},required,dst,empty,true) is null&&
                BindAdditionalAppendDraft(requiredReport,requiredRequest,required with{Columns=required.Columns.SetItem(1,required.Columns[1] with{Nullable=true})},dst,empty,true) is null,
                "additional required append rejects skipped or mixed nullable suffix");
            Check(!rd.After(requiredLeft,requiredLeft,required,requiredAfter,empty with{RowCount=1})&&
                !rd.After(requiredLeft,requiredLeft,required,requiredAfter with{FileNode=999},empty),"required append late row or replaced heap rejected");
        }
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
