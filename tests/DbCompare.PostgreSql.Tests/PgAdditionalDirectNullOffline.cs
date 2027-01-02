using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;

internal static class PgAdditionalDirectNullOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);passed++;}
        string H(string s)=>ModelJson.Hash(s);
        T.Observation Type(uint oid,string name,int mod,string canonical,short len,bool by,string send)=>new(new(oid,"pg_catalog",name,mod,canonical,len,by,"p",0,0,null),100,"pg_catalog",send,oid,17,true,true,true,0,0);
        var cases=new[]{(Type(700,"float4",-1,"real",4,true,"float4send"),"80000000","00000000","7fc00001"),
            (Type(701,"float8",-1,"double precision",8,true,"float8send"),"8000000000000000","0000000000000000","7ff8000000000001"),
            (Type(1266,"timetz",-1,"time with time zone",12,false,"timetz_send"),"000000141dd76000ffffb2a8","0000000000000000ffffb2a8","000000000000000000003f48"),
            (Type(1266,"timetz",3,"time(3) with time zone",12,false,"timetz_send"),"000000141dd76000ffffb2a8","0000000000000000ffffb2a8","000000000000000000003f48"),
            (Type(1186,"interval",-1,"interval",16,false,"interval_send"),"ffffffffffed297900000003fffffffe","00000000000000000000000000000000","7fffffffffffffff7fffffff7fffffff"),
            (Type(1186,"interval",(7176<<16)|3,"interval day to second(3)",16,false,"interval_send"),"000000000012d4500000000300000000","00000000000000000000000000000000","00000000000000000000000300000000")};
        var table=new ObjectKey(ObjectKind.Table,"lab","t");var key=new ObjectKey(ObjectKind.Column,"lab","n","t");var sibling=new ObjectKey(ObjectKind.Column,"lab","id","t");
        A.AdditionalAppendColumn Col(ObjectKey k,int o,bool nullable,T.Observation native,string hash)=>new(k,o,nullable,native,T.Describe(native),S.Describe(native),10,H(hash));
        var oldSibling=Col(sibling,1,true,Type(23,"int4",-1,"integer",4,true,"int4send"),"sibling");
        N.Acl Acl(N.AclScope scope,uint oid,int ordinal)=>new(scope,oid,ordinal,true,[],H(scope+":"+ordinal));
        var p=new N.Privileges(1,20,200,1,1,1,1,1,[new(1,"owner",true,false,false,false,false,false)],[],
            [Acl(N.AclScope.Database,1,0),Acl(N.AclScope.Schema,20,0),Acl(N.AclScope.Table,200,0),Acl(N.AclScope.Column,200,1),Acl(N.AclScope.Column,200,2)],
            true,true,true,true,true,true,H("roles"),H("defaults"),H("acl"));
        var leftEnv=new A.IdentityEnvironment(new("dbcmp",1,"1234","127.0.0.1",5432),10,"owner");
        var rightEnv=new A.IdentityEnvironment(new("dbcmp",1,"5678","127.0.0.1",5433),20,"owner");
        NativeScalarValue Bytes(string hex)=>NativeScalarValue.NativeBytes(Convert.FromHexString(hex).ToImmutableArray());
        foreach(var (native,first,second,third) in cases)
        foreach(var tight in new[]{true,false})
        {
            var old=Col(key,2,tight,native,"old");var desired=Col(key,2,!tight,native,"source");
            var l=new A.AdditionalAppendScope(leftEnv,new("127.0.0.1:5432","dbcmp"),table,100,101,102,103,null,[oldSibling,desired]);
            var r=new A.AdditionalAppendScope(rightEnv,new("127.0.0.1:5433","dbcmp"),table,200,201,202,203,null,[oldSibling,old]);
            var source=new E.Scope(l,key,H("logical"),H("source raw"),H("source permissions"),[new(10,0,1),new(20,0,2)],[H("source sibling invariant"),H("source selected invariant")]);
            var target=new E.Scope(r,key,H("logical"),H("target raw"),H("target permissions"),[new(10,0,1),new(10,0,2)],[H("target sibling invariant"),H("target selected invariant")]);
            ImmutableArray<ImmutableArray<NativeScalarValue>> data=[[Bytes("00000001"),Bytes(first)],[Bytes("00000001"),Bytes(first)],[NativeScalarValue.Null,Bytes(second)],[Bytes("00000003"),Bytes(third)]];
            E.Rows Rows(E.Scope scope,ImmutableArray<ImmutableArray<NativeScalarValue>> values)=>E.Capture(scope,values)!;
            var before=Rows(target,data);var rule=E.Describe(source,target,p,before);
            Check(rule is {CanApply:false}&&rule.Tightens==tight,"exact closed direct "+native.Native.FormatType+" tighten="+tight);
            var after=target with{Native=r with{Columns=[oldSibling,old with{Nullable=!tight,NativeSha256=H("new raw")}]},AttributeRevisions=target.AttributeRevisions.SetItem(1,new(11,0,3))};
            Check(E.MatchesAfter(rule!,source,after,p,Rows(after,data)),"complete old duplicate and precise binary tokens retained");
            var stale=after with{AttributeRevisions=target.AttributeRevisions};var siblingChanged=after with{AttributeRevisions=after.AttributeRevisions.SetItem(0,new(12,0,4))};
            var token=after with{Native=after.Native with{Columns=[oldSibling,after.Native.Columns[1] with{AttributeVersion=11}]}};
            var invariant=after with{AttributeInvariants=after.AttributeInvariants.SetItem(1,H("other raw attribute"))};
            Check(!E.MatchesAfter(rule!,source,stale,p,Rows(stale,data))&&!E.MatchesAfter(rule!,source,siblingChanged,p,Rows(siblingChanged,data))&&
                !E.MatchesAfter(rule!,source,token,p,Rows(token,data))&&!E.MatchesAfter(rule!,source,invariant,p,Rows(invariant,data)),"selected revision, stable attver, unchanged selected raw/sibling revisions enforced");
            Check(!E.MatchesAfter(rule!,source,after,p,Rows(after,data.RemoveAt(0)))&&!E.MatchesAfter(rule!,source,after,p,Rows(after,data.SetItem(0,data[0].SetItem(1,Bytes(second))))),"lost duplicate or changed bits refused");
            Check(E.Describe(source,target,p with{OwnerUsage=false},before) is null&&E.Describe(source,target,p,before with{SelectedNullCount=1}) is null,"privilege or claimed row count drift cannot enter direct ALTER");
            if(tight)Check(E.Describe(source,target,p,Rows(target,data.SetItem(0,data[0].SetItem(1,NativeScalarValue.Null)))) is null,"incompatible historical NULL never filled silently");
            var drift=after with{Native=after.Native with{FileNode=999}};
            Check(!E.MatchesAfter(rule!,source,drift,p,Rows(drift,data))&&!E.MatchesAfter(rule!,source,after,p with{DefaultAclNativeSha256=H("changed ACL")},Rows(after,data)),"physical heap and ACL drift rejected");
        }
        Check(!A.AdditionalDirectNullNativeGatePassed,"additional direct gate remains closed");
        Console.WriteLine("PG additional direct nullability checks: "+passed);return 0;
    }
}
