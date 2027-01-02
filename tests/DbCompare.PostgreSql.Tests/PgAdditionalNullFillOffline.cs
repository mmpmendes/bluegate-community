using System.Buffers.Binary;
using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;
using F=DbCompare.PostgreSql.PostgreSqlAdditionalNullFillEffect;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;

internal static class PgAdditionalNullFillOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);passed++;}
        string H(string s)=>ModelJson.Hash(s);
        T.Observation Type(uint oid,string name,int mod,string canonical,short len,bool by,string send)=>new(new(oid,"pg_catalog",name,mod,canonical,len,by,"p",0,0,null),100,"pg_catalog",send,oid,17,true,true,true,0,0);
        string Raw(T.Observation t,byte[] datum)
        {
            var n=t.Native;var bytes=n.ByValue?datum.Concat(Enumerable.Repeat((byte)0,8-datum.Length)).ToArray():datum;
            return "{CONST :consttype "+n.Oid+" :consttypmod -1 :constcollid 0 :constlen "+n.Length+" :constbyval "+(n.ByValue?"true":"false")+
                " :constisnull false :location 17 :constvalue "+datum.Length+" [ "+string.Join(" ",bytes.Select(b=>unchecked((sbyte)b)))+" ]}";
        }
        L.NativeMissing Missing(T.Observation t,string hex)
        {
            var v=Convert.FromHexString(hex);var a=new byte[24+v.Length];BinaryPrimitives.WriteInt32BigEndian(a,1);BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(8),t.Native.Oid);
            BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(12),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(16),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(20),v.Length);v.CopyTo(a,24);
            return new(true,a.ToImmutableArray(),H("observed historical missing"));
        }
        var cases=new[]{(Type(700,"float4",-1,"real",4,true,"float4send"),"00000080","80000000","3fa00000","7fc00001"),
            (Type(701,"float8",-1,"double precision",8,true,"float8send"),"0000000000000080","8000000000000000","3ff4000000000000","7ff8000000000001"),
            (Type(1266,"timetz",-1,"time with time zone",12,false,"timetz_send"),"0060d71d14000000a8b2ffff","000000141dd76000ffffb2a8","000000000000000000000000","000000000000000000003f48"),
            (Type(1186,"interval",-1,"interval",16,false,"interval_send"),"7929edffffffffff03000000feffffff","ffffffffffed297900000003fffffffe","00000000000000000000000000000001","7fffffffffffffff7fffffff7fffffff")};
        var table=new ObjectKey(ObjectKind.Table,"lab","t");var key=new ObjectKey(ObjectKind.Column,"lab","n","t");var sibling=new ObjectKey(ObjectKind.Column,"lab","id","t");
        A.AdditionalAppendColumn Col(ObjectKey k,int o,bool nullable,T.Observation native,string hash)=>new(k,o,nullable,native,T.Describe(native),S.Describe(native),10,H(hash));
        var integer=Type(23,"int4",-1,"integer",4,true,"int4send");var oldSibling=Col(sibling,1,true,integer,"sibling");
        N.Acl Acl(N.AclScope scope,uint oid,int ordinal)=>new(scope,oid,ordinal,true,[],H(scope+":"+ordinal));
        var p=new N.Privileges(1,20,200,1,1,1,1,1,[new(1,"owner",true,false,false,false,false,false)],[],
            [Acl(N.AclScope.Database,1,0),Acl(N.AclScope.Schema,20,0),Acl(N.AclScope.Table,200,0),Acl(N.AclScope.Column,200,1),Acl(N.AclScope.Column,200,2)],
            true,true,true,true,true,true,H("roles"),H("defaults"),H("acl"));
        var leftEnv=new A.IdentityEnvironment(new("dbcmp",1,"1234","127.0.0.1",5432),10,"owner");
        var rightEnv=new A.IdentityEnvironment(new("dbcmp",1,"5678","127.0.0.1",5433),20,"owner");
        NativeScalarValue Bytes(string hex)=>NativeScalarValue.NativeBytes(Convert.FromHexString(hex).ToImmutableArray());
        var absent=new L.NativeMissing(false,ImmutableArray<byte>.Empty,H("absent"));var noDefault=new F.DefaultColumn(sibling,null,null,null,absent,L.DecodeMissing(integer,absent)!,null);
        foreach(var (native,datum,current,historical,other) in cases)
        {
            var old=Col(key,2,true,native,"old");var desired=Col(key,2,false,native,"source");
            var l=new A.AdditionalAppendScope(leftEnv,new("127.0.0.1:5432","dbcmp"),table,100,101,102,103,null,[oldSibling,desired]);
            var r=new A.AdditionalAppendScope(rightEnv,new("127.0.0.1:5433","dbcmp"),table,200,201,202,203,null,[oldSibling,old]);
            var srcShape=new E.Scope(l,key,H("logical"),H("source raw"),H("source permissions"),[new(10,0,1),new(20,0,2)],[H("source sibling invariant"),H("source selected invariant")]);
            var dstShape=new E.Scope(r,key,H("logical"),H("target raw"),H("target permissions"),[new(10,0,1),new(10,0,2)],[H("target sibling invariant"),H("target selected invariant")]);
            var raw=Raw(native,Convert.FromHexString(datum));var literal=X.Normalize(native,raw)!;
            var sourceCurrent=new L.NativeDefault(11,raw,"same observed current",current,H("source default"));var targetCurrent=sourceCurrent with{Oid=22,NativeEvidenceSha256=H("target default")};
            var history=Missing(native,historical);
            var sourceDefault=new F.DefaultColumn(key,sourceCurrent,literal.Sql,current,absent,X.DecodeMissing(native,absent)!,new(20,0,5));
            var targetDefault=new F.DefaultColumn(key,targetCurrent,literal.Sql,current,history,X.DecodeMissing(native,history)!,new(10,0,5));
            var source=new F.Scope(srcShape,[noDefault,sourceDefault]);var target=new F.Scope(dstShape,[noDefault,targetDefault]);
            ImmutableArray<ImmutableArray<NativeScalarValue>> oldValues=[[Bytes("00000001"),Bytes(historical)],[Bytes("00000001"),Bytes(historical)],
                [NativeScalarValue.Null,Bytes(other)],[Bytes("00000003"),NativeScalarValue.Null],[NativeScalarValue.Null,NativeScalarValue.Null]];
            E.Rows Rows(F.Scope scope,ImmutableArray<ImmutableArray<NativeScalarValue>> values)=>E.Capture(scope.Shape,values)!;
            var oldRows=Rows(target,oldValues);var rule=F.Describe(source,target,p,oldRows);
            Check(rule is {CanApply:false,NullCount:2},"exact additional historical fill closed "+native.Native.FormatType);
            var afShape=dstShape with{Native=r with{Columns=[oldSibling,old with{Nullable=false,NativeSha256=H("new raw")}]},AttributeRevisions=dstShape.AttributeRevisions.SetItem(1,new(11,0,3))};
            var after=target with{Shape=afShape};var filled=oldValues.Select(row=>row[1].Kind==NativeScalarValueKind.Null?row.SetItem(1,Bytes(current)):row).ToImmutableArray();
            var exact=Rows(after,filled);
            Check(F.MatchesAfter(rule!,source,after,p,exact,2),"current literal fills only NULL, old duplicates and remaining bytes retained");
            var copied=Rows(after,filled.SetItem(3,filled[3].SetItem(1,Bytes(historical))));var changed=Rows(after,filled.SetItem(2,filled[2].SetItem(1,Bytes(current))));
            Check(!F.MatchesAfter(rule!,source,after,p,copied,2)&&!F.MatchesAfter(rule!,source,after,p,changed,2)&&!F.MatchesAfter(rule!,source,after,p,exact,1),"no copied old history, changed preexisting bytes or wrong affected count");
            var copiedMissing=Missing(native,current);var wrongHistory=after with{Defaults=after.Defaults.SetItem(1,targetDefault with{Historical=copiedMissing,Missing=X.DecodeMissing(native,copiedMissing)!})};
            var wrongDef=after with{Defaults=after.Defaults.SetItem(1,targetDefault with{DefaultRevision=new(12,1,5)})};
            var wrongOid=after with{Defaults=after.Defaults.SetItem(1,targetDefault with{Current=targetCurrent with{Oid=99}})};
            Check(!F.MatchesAfter(rule!,source,wrongHistory,p,Rows(wrongHistory,filled),2)&&!F.MatchesAfter(rule!,source,wrongDef,p,Rows(wrongDef,filled),2)&&!F.MatchesAfter(rule!,source,wrongOid,p,Rows(wrongOid,filled),2),"historical array and exact existing attrdef identity/revision protected");
            var stale=after with{Shape=afShape with{AttributeRevisions=dstShape.AttributeRevisions}};
            Check(!F.MatchesAfter(rule!,source,stale,p,Rows(stale,filled),2)&&!F.MatchesAfter(rule!,source,after,p with{OwnerUsage=false},exact,2),"selected tuple revision and owner authority protected");
            var noNull=Rows(target,filled);var mismatch=target with{Defaults=target.Defaults.SetItem(1,targetDefault with{Current=targetCurrent with{IndependentBinaryHex=historical}})};
            Check(F.Describe(source,target,p,noNull) is null&&F.Describe(source,mismatch,p,oldRows) is null&&F.Describe(source,target,p,oldRows with{SelectedNullCount=3}) is null,"no NULL or mismatched literal/count refused");
        }
        Check(!A.AdditionalNullFillNativeGatePassed,"additional historical fill remains closed");
        Console.WriteLine("PG additional fill checks: "+passed);return 0;
    }
}
