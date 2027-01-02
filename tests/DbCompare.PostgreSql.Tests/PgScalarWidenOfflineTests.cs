using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgScalarWidenOfflineTests
{
    internal static void Run()
    {
        var owner="dbcmp_writer";var schema="bg_id_scope";var sk=Schema(schema);
        var leftEndpoint=new EndpointIdentity("127.0.0.1:5432","dbcmp");var rightEndpoint=new EndpointIdentity("127.0.0.1:5433","dbcmp");
        var leftEnv=new IdentityEnvironment(new("dbcmp",1,"1234","127.0.0.1",5432),10,owner);
        var rightEnv=new IdentityEnvironment(new("dbcmp",1,"5678","127.0.0.1",5433),20,owner);
        var coll=new W.EffectiveCollation(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C","C",null,null,null,null);
        var int2=new W.NativeType(21,"pg_catalog","int2",-1,"smallint",2,true,"p",0,0,null);
        var int4=new W.NativeType(23,"pg_catalog","int4",-1,"integer",4,true,"p",0,0,null);
        var int8=new W.NativeType(20,"pg_catalog","int8",-1,"bigint",8,true,"p",0,0,null);
        var varchar8=new W.NativeType(1043,"pg_catalog","varchar",12,"character varying(8)",-1,false,"x",100,100,coll);
        var varchar32=varchar8 with{Typmod=36,FormatType="character varying(32)"};
        W.NativeType Numeric(int p,int scale)=>new(1700,"pg_catalog","numeric",4+((p<<16)|(scale&2047)), $"numeric({p},{scale})",-1,false,"m",0,0,null);
        W.NativeType Temporal(uint oid,string label,int scale)=>new(oid,"pg_catalog",label,scale,
            label=="time"?$"time({scale}) without time zone":$"timestamp({scale}) "+(label=="timestamptz"?"with time zone":"without time zone"),8,true,"p",0,0,null);
        var wideningCases=new[]{
            (int2,int4,true,"pg_catalog.int4",NativeScalarValue.Integer(short.MinValue)),
            (int4,int8,true,"pg_catalog.int8",NativeScalarValue.Integer(int.MinValue)),
            (varchar8,varchar32,false,"pg_catalog.varchar(32)",NativeScalarValue.NativeBytes(System.Text.Encoding.UTF8.GetBytes("Å漢𝄞 ").ToImmutableArray())),
            (Numeric(10,2),Numeric(14,4),true,"pg_catalog.numeric(14,4)",NativeScalarValue.ExactNumeric("-9999999999",2)),
            (Numeric(4,-2),Numeric(8,1),true,"pg_catalog.numeric(8,1)",NativeScalarValue.ExactNumeric("-9999",-2)),
            (Numeric(3,5),Numeric(5,6),true,"pg_catalog.numeric(5,6)",NativeScalarValue.ExactNumeric("-999",5)),
            (Temporal(1083,"time",3),Temporal(1083,"time",6),false,"pg_catalog.time(6)",new NativeScalarValue(NativeScalarValueKind.Temporal,"23:59:59.9990000")),
            (Temporal(1114,"timestamp",3),Temporal(1114,"timestamp",6),false,"pg_catalog.timestamp(6)",new NativeScalarValue(NativeScalarValueKind.Temporal,"2024-02-29T12:34:56.1230000")),
            (Temporal(1184,"timestamptz",3),Temporal(1184,"timestamptz",6),false,"pg_catalog.timestamptz(6)",new NativeScalarValue(NativeScalarValueKind.Temporal,"2024-02-29T09:34:56.1230000Z"))};
        foreach(var (oldType,newType,rewrite,sqlType,value) in wideningCases)
        {
            var table=new ObjectKey(ObjectKind.Table,schema,rewrite?"bg_col_widen_int":"bg_col_widen_varchar");
            var id=new ObjectKey(ObjectKind.Column,schema,"id",table.Name);var payload=new ObjectKey(ObjectKind.Column,schema,"payload",table.Name);
            W.Observation Obs(ObjectKey key,W.NativeType type,int ordinal,bool nullable,bool left)=>new(key,type,ordinal,nullable,type.Storage,"",-1,null,true,0,false,false,false,false,false,170012,
                left?1234UL:5678UL,1,left?10U:20U,left?100U:200U,left?101U:201U,10,ModelJson.Hash(key.Id+type.FormatType+(left?"l":"r")));
            ScalarWidenScope Scope(bool left,W.NativeType type)=>new(left?leftEnv:rightEnv,left?leftEndpoint:rightEndpoint,table,left?100U:200U,left?101U:201U,left?102U:202U,left?103U:203U,
                [Obs(id,int4,1,false,left),Obs(payload,type,2,true,left)]);
            CatalogObject Col(W.Observation o)=>Obj(o.Column,new{Position=o.Position,Type=o.Native.FormatType,TypeSchema="pg_catalog",NotNull=!o.Nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage=o.Native.Storage,TypeStorage=o.Native.Storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id);
            var source=Scope(true,newType);var target=Scope(false,oldType);
            var common=new[]{Defaults(version:170012),Roles(),Obj(sk,new{Kind="schema"}),SchemaPermission(schema,owner),PgIndexTable(table),PgIndexPermission(table)};
            CatalogSnapshot Catalog(ScalarWidenScope scope)=>CatalogSnapshot.Create(Engine.PostgreSql,common.Concat(scope.Columns.Select(Col)),
                new[]{CheckEnvironmentEvidence,"PostgreSQL independent CHECK table: "+table.Id,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,"PostgreSQL direct view base type context: "+table.Id,UniqueEnvironmentEvidence,"PostgreSQL UNIQUE table outbound context: "+table.Id}.Concat(scope.Columns.Where(c=>c.Native.Oid is 20 or 21 or 23).Select(c=>"PostgreSQL independent DEFAULT column: "+c.Column.Id)));
            var left=Catalog(source);var right=Catalog(target);
            var report=Compare(left,right) with{SourceEndpoint=leftEndpoint,TargetEndpoint=rightEndpoint};
            var request=new SelectionRequest(left.Fingerprint,right.Fingerprint,[payload.Id],false,false,leftEndpoint,rightEndpoint);

            ImmutableArray<ImmutableArray<NativeScalarValue>> values=[[NativeScalarValue.Integer(9),value],[NativeScalarValue.Integer(9),value],[NativeScalarValue.Integer(10),NativeScalarValue.Null]];
            NativeScalarRowWitness Witness(ScalarWidenScope scope,ImmutableArray<ImmutableArray<NativeScalarValue>> r)=>NativeScalarWitness.Capture(ScalarWidenColumns(scope),r);
            var witness=Witness(target,values);
            var draft=BindScalarWidenDraft(report,request,source,target,witness);
            Check(draft is not null&&!draft.CanApply&&ScalarWidenNativeGatePassed&&draft.ExpectedRewrite==rewrite&&draft.ExpectedTarget.Fingerprint==left.Fingerprint,"scalar widen exact typed proposal still cannot apply without bound review "+newType.Name);
            Check(draft!.Sql.Contains("TYPE "+sqlType,StringComparison.Ordinal)&&draft.MatchesBefore(left,right,source,target,witness),"scalar widen SQL and exact precondition "+newType.Name);
            var file=rewrite?999U:target.FileNode;
            var after=target with{FileNode=file,Columns=target.Columns.Select(c=>c.Column==payload?c with{Native=newType,AttributeVersion=11,NativeEvidenceSha256=ModelJson.Hash("after"),RelationFileNode=file}:c with{RelationFileNode=file}).ToImmutableArray()};
            var afterWitness=Witness(after,values);
            Check(draft.MatchesAfter(left,left,source,after,afterWitness),"scalar widen exact physical distinction and value preservation "+newType.Name);
            var wrongFile=rewrite?target.FileNode:999U;
            var wrong=after with{FileNode=wrongFile,Columns=after.Columns.Select(c=>c with{RelationFileNode=wrongFile}).ToImmutableArray()};
            Check(!draft.MatchesAfter(left,left,source,wrong,Witness(wrong,values))&&!draft.MatchesAfter(left,left,source,after,Witness(after,values.RemoveAt(0)))&&
                !draft.MatchesAfter(left,left,source,after with{RelationOid=999},afterWitness),"scalar widen rewrite mismatch duplicate loss or relation replacement rejected "+newType.Name);
            Check(BindScalarWidenDraft(report,request with{ObjectIds=[id.Id,payload.Id]},source,target,witness) is null&&
                BindScalarWidenDraft(report,request,source with{Columns=source.Columns.SetItem(1,source.Columns[1] with{HasMissingValue=true})},target,witness) is null&&
                BindScalarWidenDraft(report,request,source,target with{Columns=target.Columns.Reverse().ToImmutableArray()},witness) is null,"scalar widen extra selection historical value and ordinal rejected "+newType.Name);
            {
                var difference=report.Differences.Single(x=>x.Id==payload.Id);
                Check(ScalarWidenLogicalCandidate(report,difference),"scalar widen normal comparison recognizes dedicated multi-column candidate "+newType.Name);
                var synthetic=Planning.CreatePlan(report,request,[payload.Id],"-- detached",[]);
                Check(RecognizedScalarWidenSelection(synthetic,report),"scalar widen generic selection explicitly belongs to typed route "+newType.Name);
                var forged=synthetic with{Changes=synthetic.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL native scalar widening (typed review)"}).ToImmutableArray()};
                Check(IsScalarWidenWebReview(forged)&&ScalarWidenCandidateQualified(report,difference)&&PrepareScalarWidenWebExecution(forged,report) is null,
                    "scalar widen recognized admitted family but detached proof refused "+newType.Name);
                var staticBlocked=false;try{_=PostgreSqlAdapter.Plan(report,request);}catch(PlanBlockedException){staticBlocked=true;}
                Check(staticBlocked,"scalar widen no generic type-change fallback "+newType.Name);
                var aa=new ScalarWidenRead(left,source,"reader",ModelJson.Hash("source raw"),null);
                var bb=new ScalarWidenRead(right,target,"reader",ModelJson.Hash("target raw"),null);
                var metadata=ScalarWidenWebExecution.MetadataDigest(draft,aa,bb);
                Check(metadata==ScalarWidenWebExecution.MetadataDigest(draft with{OriginalRows=afterWitness,Digest=ModelJson.Hash("other row proof")},aa,bb)&&
                    metadata!=ScalarWidenWebExecution.MetadataDigest(draft,aa,bb with{RawDigest=ModelJson.Hash("stale raw")}),
                    "scalar widen metadata-only preview excludes placeholder rows and binds actual raw observation "+newType.Name);
                if(newType.Oid==1043)
                {
                    // Preserve actual legacy source report selectability on the
                    // independently qualified one-column VARCHAR path.
                    var singleL=source with{Columns=[source.Columns[1] with{Position=1}]};
                    var singleR=target with{Columns=[target.Columns[1] with{Position=1}]};
                    var one=Compare(Catalog(singleL),Catalog(singleR)) with{SourceEndpoint=leftEndpoint,TargetEndpoint=rightEndpoint};
                    var oneDiff=one.Differences.Single(d=>d.Id==payload.Id);
                    Check(oneDiff.ExportSupported&&!ScalarWidenLogicalCandidate(one,oneDiff),"scalar widen leaves one-column legacy VARCHAR selectable");
                }
            }
        }
        Check(ScalarWidenWebTypes("numeric(10,2)","numeric(14,4)")==ScalarWidenWebFamily.NumericScale&&
            ScalarWidenWebTypes("numeric(4,-2)","numeric(8,1)")==ScalarWidenWebFamily.NumericScale&&
            ScalarWidenWebTypes("numeric(3,5)","numeric(5,6)")==ScalarWidenWebFamily.NumericScale,
            "numeric Web shape recognition exact signed/over-precision scale containment");
        Check(ScalarWidenWebTypes("numeric(10,2)","numeric(14,2)")==ScalarWidenWebFamily.NumericSameScale&&
            ScalarWidenFamilyQualified(ScalarWidenWebFamily.NumericSameScale),
            "numeric same-scale widening has independent native admission");
        Check(ScalarWidenWebTypes("numeric(10,2)","numeric(10,4)") is null&&ScalarWidenWebTypes("numeric(10,2)","numeric(20,1)") is null&&
            ScalarWidenWebTypes("numeric(10,2)","numeric(1001,4)") is null&&ScalarWidenWebTypes("numeric(10,2)","numeric") is null&&
            ScalarWidenWebTypes("numeric(10,2)","numeric(14,+4)") is null,
            "numeric Web rejects narrowing integer digits/scale, noncanonical and unbounded");
        Check(ScalarWidenWebTypes("time(3) without time zone","time(6) without time zone")==ScalarWidenWebFamily.TemporalPrecision&&
            ScalarWidenWebTypes("timestamp(3) with time zone","timestamp(6) with time zone")==ScalarWidenWebFamily.TemporalPrecision&&
            ScalarWidenWebTypes("timestamp(3) without time zone","timestamp(6) with time zone") is null&&
            ScalarWidenWebTypes("time(6) without time zone","time(3) without time zone") is null&&
            ScalarWidenWebTypes("timestamp(3) without time zone","timestamp(7) without time zone") is null,
            "temporal Web recognition preserves zone semantics and rejects precision narrowing");
        Check(ScalarWidenNumericTemporalWebQualified&&ScalarWidenNumericSameScaleWebQualified&&ScalarWidenSmallIntToBigIntWebQualified&&
            ScalarWidenWebTypes("integer","bigint")==ScalarWidenWebFamily.IntegerToBigInt&&ScalarWidenFamilyQualified(ScalarWidenWebFamily.IntegerToBigInt)&&
            ScalarWidenWebTypes("smallint","bigint")==ScalarWidenWebFamily.SmallIntToBigInt&&ScalarWidenFamilyQualified(ScalarWidenWebFamily.SmallIntToBigInt),
            "numeric/temporal and both independently witnessed integer widening families admitted");
        WireTests();
    }
    private static void WireTests()
    {
        byte[] Hex(string text)=>Convert.FromHexString(text);
        var numeric=new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Numeric,Precision:14,Scale:4);
        var neg=new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Numeric,Precision:4,Scale:-2);
        var tiny=new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Numeric,Precision:3,Scale:5);
        NativeScalarValue? Decode(NativeScalarSpec type,string hex)=>PostgreSqlWidenWireValue.Decode(type,Hex(hex));
        Check(Decode(numeric,"0002000000000004000104D2")==NativeScalarValue.ExactNumeric("11234",4),"numeric wire base10000 exact");
        Check(Decode(numeric,"0002000000000002000108FC")==Decode(numeric,"0002000000000004000108FC"),
            "numeric wire same value across declared display-scale widening");
        var wide=numeric with{Precision=40,Scale=0};
        Check(Decode(wide,"000A000900000000"+string.Concat(Enumerable.Repeat("270F",10)))==
            NativeScalarValue.ExactNumeric(new string('9',40),0),"numeric wire precision beyond CLR decimal");
        Check(Decode(neg,"0002000140000000006326AC")==NativeScalarValue.ExactNumeric("-9999",-2),"numeric wire signed negative declared scale");
        Check(Decode(tiny,"0002FFFF0000000500632328")==NativeScalarValue.ExactNumeric("999",5),"numeric wire scale exceeds precision");
        Check(Decode(numeric,"00000000C0000000") is null&&Decode(numeric,"00000000D0000000") is null&&
            Decode(numeric,"00010000000000002710") is null&&Decode(numeric,"00010000000000000000") is null,
            "numeric wire special or malformed values rejected");
        var time=new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Time,Scale:6);
        var stamp=new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Timestamp,Scale:6);
        var tz=stamp with{Kind=NativeScalarKind.TimestampTz};
        Check(Decode(time,"0000000000000001")==new NativeScalarValue(NativeScalarValueKind.Temporal,"00:00:00.0000010"),
            "time wire exact microseconds");
        Check(Decode(stamp,"FFFFFFFFFFFFFFFF")==new NativeScalarValue(NativeScalarValueKind.Temporal,"1999-12-31T23:59:59.9999990")&&
            Decode(tz,"0000000000000000")==new NativeScalarValue(NativeScalarValueKind.Temporal,"2000-01-01T00:00:00.0000000Z"),
            "timestamp wire native epoch and UTC instant");
        Check(Decode(stamp,"7FFFFFFFFFFFFFFF") is null&&Decode(stamp,"8000000000000000") is null&&
            Decode(time,"000000141DD76000") is null&&Decode(time,"0000") is null,
            "temporal infinity, 24h and malformed cells rejected");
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
