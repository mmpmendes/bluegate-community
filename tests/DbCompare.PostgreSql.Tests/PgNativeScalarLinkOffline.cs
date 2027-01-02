using System.Collections.Immutable;
using DbCompare.Core;
using B=DbCompare.PostgreSql.PostgreSqlNativeScalarLink;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;

internal static class PgNativeScalarLinkOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG native scalar link: "+label);}
        string H(string s)=>ModelJson.Hash(s);
        var k=new ObjectKey(ObjectKind.Column,"lab","n","t");
        var loc=new W.EffectiveCollation(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C.UTF-8","C.UTF-8",null,null,null,null);
        W.NativeType Var(int n)=>new(1043,"pg_catalog","varchar",n+4,"character varying("+n+")",-1,false,"x",100,100,loc);
        W.NativeType Num(int p,int s)=>new(1700,"pg_catalog","numeric",((p<<16)|(s&2047))+4,"numeric("+p+","+s+")",-1,false,"m",0,0,null);
        W.NativeType Small()=>new(21,"pg_catalog","int2",-1,"smallint",2,true,"p",0,0,null);
        W.NativeType Int()=>new(23,"pg_catalog","int4",-1,"integer",4,true,"p",0,0,null);
        W.NativeType Ts(int p)=>new(1184,"pg_catalog","timestamptz",p,"timestamp("+p+") with time zone",8,true,"p",0,0,null);
        W.Observation O(W.NativeType t,bool source)=>new(k,t,1,true,t.Storage,"",-1,null,true,0,false,false,false,false,false,170012,
            source?101UL:102UL,20,30,40,50,60,H(source?"source":"target"));
        B.WideningLink Link(W.NativeType old,W.NativeType desired)=>B.Describe(O(desired,true),O(old,false))!;
        NativeScalarValue I(int n)=>NativeScalarValue.Integer(n);
        var integers=Link(Small(),Int());
        Check(integers is {CanApply:false,Old.Type.Kind:NativeScalarKind.SmallInt,Desired.Type.Kind:NativeScalarKind.Int}&&
            integers.Native.Physical==W.PhysicalExpectation.IntegerRewriteRequired,"common integer shape remains distinct from native rewrite evidence");
        Check(B.MatchValues(integers,[I(-32768),I(32767),I(7),I(7),NativeScalarValue.Null],[I(7),NativeScalarValue.Null,I(32767),I(7),I(-32768)]) is {CanApply:false},
            "logical integer widening preserves complete duplicate/NULL value witness");
        Check(B.MatchValues(integers,[I(8),I(8)],[I(8)]) is null&&B.MatchValues(integers,[I(32768)],[I(32768)]) is null,
            "lost duplicate and old integer-domain overflow blocked");
        var numeric=Link(Num(3,-2),Num(6,0));
        Check(numeric.Old.Type is {Kind:NativeScalarKind.Numeric,Precision:3,Scale:-2}&&numeric.Desired.Type is {Precision:6,Scale:0},
            "negative numeric scale maps exactly");
        Check(B.MatchValues(numeric,[NativeScalarValue.ExactNumeric("123",-2)],[NativeScalarValue.ExactNumeric("12300",0)]) is not null&&
            B.MatchValues(numeric,[NativeScalarValue.ExactNumeric("123",-2)],[NativeScalarValue.ExactNumeric("12301",0)]) is null,
            "numeric coefficient normalization is exact, not float coercion");
        Check(B.MatchValues(numeric,[NativeScalarValue.ExactNumeric("NaN",0)],[NativeScalarValue.ExactNumeric("NaN",0)]) is null,
            "native numeric NaN remains outside bounded common witness");
        var varchar=Link(Var(2),Var(4));var multibyte=NativeScalarValue.NativeBytes([0xc3,0xa9,0x20]);var trimmed=NativeScalarValue.NativeBytes([0xc3,0xa9]);
        Check(varchar.Old.Type is {Length:2,Collation.Name:"default"}&&B.MatchValues(varchar,[multibyte],[multibyte]) is not null&&
            B.MatchValues(varchar,[multibyte],[trimmed]) is null,"native UTF8 and trailing space preserved in common witness");
        Check(B.Describe(O(Var(4) with{Collation=loc with{DatabaseCType="C"}},true),O(Var(2),false)) is null,
            "partial common collation identity cannot bypass complete native collation mismatch");
        Check(B.Type(Var(4) with{Collation=loc with{DatabaseEncoding="LATIN1"}}) is null,
            "common native-byte text witness limited to independently observed UTF8 encoding");
        var time=Link(Ts(3),Ts(6));var instant=new NativeScalarValue(NativeScalarValueKind.Temporal,"2027-01-01T00:00:00.1230000Z");
        Check(time.Old.Type is {Kind:NativeScalarKind.TimestampTz,Scale:3}&&B.MatchValues(time,[instant],[instant]) is not null,
            "same native timestamptz maps precision and canonical UTC value");
        Check(B.MatchValues(time,[new(NativeScalarValueKind.Temporal,"infinity")],[new(NativeScalarValueKind.Temporal,"infinity")]) is null,
            "infinite temporal values require separate native witness");
        Check(B.Describe(O(Num(5,3),true),O(Num(5,2),false)) is null&&B.Describe(O(Small(),true),O(Int(),false)) is null,
            "common link cannot admit native shrink");
        var nl=new N.Collation(100,"pg_catalog","default","d",-1,true,"UTF8","c","C.UTF-8","C.UTF-8",null,null,null,null,H("collation"));
        N.NativeType Bool()=>new(16,"pg_catalog","bool",-1,"boolean",1,true,"p",0,0,null);
        N.NativeType Uuid()=>new(2950,"pg_catalog","uuid",-1,"uuid",16,false,"p",0,0,null);
        N.NativeType Text()=>new(25,"pg_catalog","text",-1,"text",-1,false,"x",100,100,nl);
        N.NativeType Varchar()=>new(1043,"pg_catalog","varchar",-1,"character varying",-1,false,"x",100,100,nl);
        N.NativeType Char()=>new(1042,"pg_catalog","bpchar",9,"character(5)",-1,false,"x",100,100,nl);
        Check(B.Type(Bool())?.Kind==NativeScalarKind.Boolean&&B.Type(Uuid())?.Kind==NativeScalarKind.Uuid&&B.Type(Text()) is {Kind:NativeScalarKind.Text,Unbounded:true}&&
            B.Type(Varchar()) is {Kind:NativeScalarKind.VarChar,Unbounded:true}&&B.Type(Char()) is {Kind:NativeScalarKind.Char,Length:5},"native bool/uuid/text/varchar/bpchar exact shared shapes");
        N.Acl A(N.AclScope scope,uint oid,int pos)=>new(scope,oid,pos,true,[],H(scope.ToString()));
        var p=new N.Privileges(20,30,40,1,1,1,1,1,[new(1,"owner",true,false,false,false,false,false)],[],
            [A(N.AclScope.Database,20,0),A(N.AclScope.Schema,30,0),A(N.AclScope.Table,40,0),A(N.AclScope.Column,40,1)],true,true,true,true,true,true,
            H("roles"),H("defaults"),H("acl"));
        N.Observation No(N.NativeType t,bool source,bool nullable)=>new(k,t,1,1,nullable,t.Storage,"",-1,null,true,0,false,"",false,false,false,null,true,true,false,false,false,false,
            H("table"),H("column"),H("raw"),source?H("source permissions"):N.PermissionDigest(p,1)!,170012,source?101UL:102UL,20,30,40,50,60,H(source?"source":"target"),new DbCompare.PostgreSql.PostgreSqlCatalogTupleRevision(100,1,2));
        N.Rows R(long count,long nulls)=>new(40,60,count,nulls,H("rows"),true,H("native row observation"));
        var target=No(Bool(),false,true);var desired=No(Bool(),true,false);
        var tight=B.Describe(desired,target,p,R(2,0));
        Check(tight is {CanApply:false,Old.Nullable:true,Desired.Nullable:false,Native.Operation:N.Operation.TightenDirect}&&
            B.MatchDirectValues(tight,[NativeScalarValue.Boolean(true),NativeScalarValue.Boolean(false)],[NativeScalarValue.Boolean(false),NativeScalarValue.Boolean(true)]) is not null,
            "direct bool tightening maps exact common shape and preserves native typed values");
        Check(B.MatchDirectValues(tight!,[NativeScalarValue.Boolean(true)],[NativeScalarValue.Null]) is null,"nullable source witness cannot introduce null under tightening");
        Check(B.MatchDirectValues(tight!,[NativeScalarValue.Boolean(true)],[NativeScalarValue.Boolean(true)]) is null,
            "common direct witness cannot omit rows from independently observed count");
        var fill=B.Describe(desired,target,p,R(2,1));
        Check(fill is {Native.Operation:N.Operation.RequiresSeparateFill,CanApply:false}&&B.MatchDirectValues(fill,[NativeScalarValue.Boolean(true)],[NativeScalarValue.Boolean(true)]) is null,
            "separate fill cannot use direct common value link");
        Check(B.Describe(desired,target,p with{OwnerUsage=false},R(2,0)) is null,"common shape cannot bypass native ownership");
        Console.WriteLine("PG native scalar link checks: "+passed);return 0;
    }
}
