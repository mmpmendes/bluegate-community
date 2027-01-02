using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgEmptyRequiredAppendOfflineTests
{
    internal static void Run()
    {
        var coll=new W.EffectiveCollation(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C","C",null,null,null,null);
        W.NativeType Native(uint oid,string name,int mod,string format,short len,bool by,string storage,bool textual=false)=>new(oid,"pg_catalog",name,mod,format,len,by,storage,textual?100U:0U,textual?100U:0U,textual?coll:null);
        var cases=new (W.NativeType Native,string Send,NativeScalarKind Kind,string Sql)[]{
            (Native(21,"int2",-1,"smallint",2,true,"p"),"int2send",NativeScalarKind.SmallInt,"pg_catalog.int2"),
            (Native(23,"int4",-1,"integer",4,true,"p"),"int4send",NativeScalarKind.Int,"pg_catalog.int4"),
            (Native(20,"int8",-1,"bigint",8,true,"p"),"int8send",NativeScalarKind.BigInt,"pg_catalog.int8"),
            (Native(16,"bool",-1,"boolean",1,true,"p"),"boolsend",NativeScalarKind.Boolean,"pg_catalog.bool"),
            (Native(2950,"uuid",-1,"uuid",16,false,"p"),"uuid_send",NativeScalarKind.Uuid,"pg_catalog.uuid"),
            (Native(17,"bytea",-1,"bytea",-1,false,"x"),"byteasend",NativeScalarKind.Bytea,"pg_catalog.bytea"),
            (Native(25,"text",-1,"text",-1,false,"x",true),"textsend",NativeScalarKind.Text,"pg_catalog.text"),
            (Native(1042,"bpchar",8,"character(4)",-1,false,"x",true),"bpcharsend",NativeScalarKind.Char,"pg_catalog.bpchar(4)"),
            (Native(1043,"varchar",16,"character varying(12)",-1,false,"x",true),"varcharsend",NativeScalarKind.VarChar,"pg_catalog.varchar(12)"),
            (Native(1043,"varchar",-1,"character varying",-1,false,"x",true),"varcharsend",NativeScalarKind.VarChar,"pg_catalog.varchar"),
            (Native(1700,"numeric",(18<<16)+4+4,"numeric(18,4)",-1,false,"m"),"numeric_send",NativeScalarKind.Numeric,"pg_catalog.numeric(18,4)"),
            (Native(1700,"numeric",(8<<16)+2046+4,"numeric(8,-2)",-1,false,"m"),"numeric_send",NativeScalarKind.Numeric,"pg_catalog.numeric(8,-2)"),
            (Native(1700,"numeric",-1,"numeric",-1,false,"m"),"numeric_send",NativeScalarKind.Numeric,"pg_catalog.numeric"),
            (Native(1082,"date",-1,"date",4,true,"p"),"date_send",NativeScalarKind.Date,"pg_catalog.date"),
            (Native(1083,"time",6,"time(6) without time zone",8,true,"p"),"time_send",NativeScalarKind.Time,"pg_catalog.time(6)"),
            (Native(1114,"timestamp",6,"timestamp(6) without time zone",8,true,"p"),"timestamp_send",NativeScalarKind.Timestamp,"pg_catalog.timestamp(6)"),
            (Native(1184,"timestamptz",3,"timestamp(3) with time zone",8,true,"p"),"timestamptz_send",NativeScalarKind.TimestampTz,"pg_catalog.timestamptz(3)"),
            (Native(1114,"timestamp",-1,"timestamp without time zone",8,true,"p"),"timestamp_send",NativeScalarKind.Timestamp,"pg_catalog.timestamp")
        };
        T.Observation Obs((W.NativeType Native,string Send,NativeScalarKind Kind,string Sql) c)=>new(c.Native,100,"pg_catalog",c.Send,c.Native.Oid,17,true,true,true,0,0);
        foreach(var c in cases)
        {
            var o=Obs(c);var d=T.Describe(o);
            Check(d is not null&&!d.CanApply&&d.Type.Kind==c.Kind&&d.Sql==c.Sql&&d.SendSql=="pg_catalog."+c.Send&&d.Digest.Length==64,"PG broad append native declaration "+c.Native.FormatType);
            Check(T.Describe(o with{SendOid=18000}) is null&&T.Describe(o with{SendName="other"}) is null&&T.Describe(o with{Dimensions=1}) is null&&
                T.Describe(o with{Native=o.Native with{FormatType="injected"}}) is null,"PG broad append native send/type refusal "+c.Native.FormatType);
        }
        Check(T.Describe(Obs(cases[6]) with{Native=cases[6].Native with{Collation=coll with{DatabaseActualVersion="changed"}}}) is null,"PG broad append altered live collation rejected");
        var table=new ObjectKey(ObjectKind.Table,"bg_id_scope","bg_empty_req_broad");var sk=Schema(table.Schema);const string owner="dbcmp_writer";
        BroadAppendColumn Col(string name,int ordinal,bool nullable,(W.NativeType Native,string Send,NativeScalarKind Kind,string Sql) c,bool source)
        {
            var key=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);var o=Obs(c);return new(key,ordinal,nullable,o,T.Describe(o)!,10,ModelJson.Hash(key.Id+(source?"l":"r")));
        }
        var oldLeft=Col("id",1,false,cases[1],true);var old=Col("id",1,false,cases[1],false);
        var suffix=new[]{("tail_numeric",cases[10]),("tail_char",cases[7]),("tail_varchar",cases[8]),("tail_bytes",cases[5]),("tail_date",cases[13]),
            ("tail_time",cases[14]),("tail_stamp",cases[15]),("tail_tz",cases[16]),("tail_uuid",cases[4]),("tail_bool",cases[3])}.Select((x,i)=>Col(x.Item1,i+2,false,x.Item2,true)).ToImmutableArray();
        var se=new EndpointIdentity("127.0.0.1:5432","dbcmp");var te=new EndpointIdentity("127.0.0.1:5433","dbcmp");
        var src=new BroadAppendScope(new(new("dbcmp",1,"1234","127.0.0.1",5432),10,owner),se,table,100,101,102,103,new(104,105,106,107,ModelJson.Hash("source toast")),[oldLeft,..suffix]);
        var dst=new BroadAppendScope(new(new("dbcmp",1,"5678","127.0.0.1",5433),20,owner),te,table,200,201,202,203,null,[old]);
        var common=new[]{Defaults(version:170012),Roles(),Obj(sk,new{Kind="schema"}),SchemaPermission(table.Schema,owner),PgIndexTable(table),PgIndexPermission(table)};
        CatalogObject CatalogCol(BroadAppendColumn c)=>Obj(c.Key,new{Position=c.Ordinal,Type=c.Declaration.Canonical,TypeSchema="pg_catalog",NotNull=!c.Nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage=c.Native.Native.Storage,TypeStorage=c.Native.Native.Storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id);
        var env=new[]{CheckEnvironmentEvidence,"PostgreSQL independent CHECK table: "+table.Id,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,"PostgreSQL direct view base type context: "+table.Id,UniqueEnvironmentEvidence,"PostgreSQL UNIQUE table outbound context: "+table.Id};
        var left=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(src.Columns.Select(CatalogCol)),env);
        var right=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(dst.Columns.Select(CatalogCol)),env.Append("PostgreSQL independent DEFAULT column: "+old.Key.Id).Append(SingleTableSchemaEvidence(table.Schema,table.Name,"id","_"+table.Name)));
        var report=Compare(left,right) with{SourceEndpoint=se,TargetEndpoint=te};var ids=suffix.Select(c=>c.Key.Id).Reverse().ToImmutableArray();
        var request=new SelectionRequest(left.Fingerprint,right.Fingerprint,ids,false,false,se,te);
        ImmutableArray<ImmutableArray<NativeScalarValue>> values=[[NativeScalarValue.NativeBytes([0,0,0,9])],[NativeScalarValue.NativeBytes([0,0,0,9])]];
        var empty=NativeScalarWitness.Capture(BroadAppendColumns(dst,1),Array.Empty<ImmutableArray<NativeScalarValue>>(),mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
        var nonempty=NativeScalarWitness.Capture(BroadAppendColumns(dst,1),values,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
        var draft=BindEmptyRequiredAppendDraft(report,request,src,dst,empty);
        Check(draft is not null&&!draft.CanApply&&!EmptyRequiredAppendNativeGatePassed&&draft.Commands.Length==10&&draft.CreatesToast&&draft.ExpectedTarget.Fingerprint==left.Fingerprint,
            "PG exact closed required empty suffix projection ten native families and new TOAST");
        Check(draft!.Commands.SequenceEqual(suffix.Select(c=>"ALTER TABLE \"bg_id_scope\".\"bg_empty_req_broad\" ADD COLUMN \""+c.Key.Name+"\" "+c.Declaration.Sql+" NOT NULL;"))&&
            draft.TypedColumns.All(c=>!c.Nullable)&&draft.Before(left,right,src,dst,empty)&&
            report.Differences.Where(d=>ids.Contains(d.Id)).All(d=>d.ExportSupported&&
                d.SelectionGranularity=="Independent PostgreSQL empty-table NOT NULL append (typed review)"),"PG ordered required no-DEFAULT SQL and exact specialized review only");
        try{Plan(report,request);throw new Exception("generic empty required append accepted");}
        catch(PlanBlockedException e){Check(e.Code=="pg_empty_required_append_web_review","PG ordered required no-DEFAULT generic route remains refused");}
        Check(BindEmptyRequiredAppendDraft(report,request,src,dst,nonempty)is null&&
            BindEmptyRequiredAppendDraft(report,request,src,dst,nonempty with{RowCount=0,ByteCount=0})is null&&
            !draft.Before(left,right,src,dst,nonempty),"PG actual exact zero rows required; nonempty and forged zero witness refused");
        var metadata=BindEmptyRequiredAppendMetadataDraft(report,request,src,dst);
        Check(metadata is not null&&!metadata.OwnerRowsObserved&&metadata.OriginalRows is null&&draft.OwnerRowsObserved&&
            metadata.Digest!=draft.Digest&&!metadata.Before(left,right,src,dst,empty),"metadata-only empty required preview contains no row witness and cannot authorize native boundary");
        var sr=new BroadAppendRead(left,src,"dbcmp_reader",ModelJson.Hash("source raw"),null);
        var tr=new BroadAppendRead(right,dst,"dbcmp_reader",ModelJson.Hash("target raw"),null);
        var ownerRead=new BroadAppendRead(right,dst,owner,tr.RawDigest,empty);
        Check(EmptyRequiredAppendWebExecution.MetadataDigest(metadata!,sr,tr)==EmptyRequiredAppendWebExecution.MetadataDigest(draft,sr,tr),
            "same metadata digest binds later actual owner proof without pretending metadata knows row count");
        var neverOpened=new Endpoint(Engine.PostgreSql,"synthetic-never-open",true);
        var fake=new EmptyRequiredAppendExecutionReview(report,request,metadata!,sr,tr,ownerRead);
        var blocked=ExecuteEmptyRequiredAppendNativeAsync(fake,new(fake.Hash,true,true,true),neverOpened,neverOpened,neverOpened,false,CancellationToken.None).GetAwaiter().GetResult();
        Check(blocked.State=="rejected","metadata draft cannot execute even with a forged owner row witness");
        var after=dst with{Toast=new(204,205,206,207,ModelJson.Hash("target toast")),Columns=[old,..suffix.Select(c=>c with{NativeSha256=ModelJson.Hash(c.Key.Id+"r"),AttributeVersion=11})]};
        Check(draft.After(left,left,src,after,empty)&&!draft.After(left,left,src,after with{Toast=null},empty)&&
            !draft.After(left,left,src,after with{FileNode=999},empty)&&!draft.After(left,left,src,after,nonempty),
            "PG empty required suffix preserves main heap and exact new TOAST; inserted rows rejected");
        Check(BindEmptyRequiredAppendDraft(report,request with{ObjectIds=ids.RemoveAt(0)},src,dst,empty)is null&&
            BindEmptyRequiredAppendDraft(report,request with{ObjectIds=ids.Add(ids[0])},src,dst,empty)is null&&
            BindEmptyRequiredAppendDraft(report,request with{IncludeDependencies=true},src,dst,empty)is null,
            "PG required empty suffix rejects skipped/duplicate selection and extra dependency closure");
        var nullable=src with{Columns=src.Columns.SetItem(1,src.Columns[1] with{Nullable=true})};
        Check(BindEmptyRequiredAppendDraft(report,request,nullable,dst,empty)is null&&
            BindEmptyRequiredAppendDraft(report,request,src with{Columns=src.Columns.SetItem(0,oldLeft with{Nullable=true})},dst,empty)is null,
            "PG required empty suffix cannot change prefix or mix nullable columns");
        var marker="PostgreSQL independent DEFAULT column: "+old.Key.Id;
        var integerTail=Col("tail_small",2,false,cases[0],true);var integerTail2=Col("tail_big",3,false,cases[2],true);
        var intSrc=src with{Toast=null,Columns=[oldLeft,integerTail,integerTail2]};
        var intLeft=CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(intSrc.Columns.Select(CatalogCol)),env.Concat(intSrc.Columns.Select(c=>"PostgreSQL independent DEFAULT column: "+c.Key.Id)));
        var intReport=Compare(intLeft,right) with{SourceEndpoint=se,TargetEndpoint=te};
        var intReq=new SelectionRequest(intLeft.Fingerprint,right.Fingerprint,[integerTail.Key.Id,integerTail2.Key.Id],false,false,se,te);
        var ints=BindEmptyRequiredAppendDraft(intReport,intReq,intSrc,dst,empty);
        Check(ints is not null&&!ints.CreatesToast&&ints.ExpectedTarget.Fingerprint==intLeft.Fingerprint&&ints.Commands.Length==2,
            "PG integer-only required empty suffix independent coverage exact without TOAST");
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
