using System.Collections.Immutable;
using DbCompare.Core;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using B=DbCompare.PostgreSql.PostgreSqlBroadDirectNullability;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgBroadDirectNullOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool yes,string label){if(!yes)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG broad direct nullability: "+label);}
        string H(string s)=>ModelJson.Hash(s);
        var coll=new W.EffectiveCollation(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C","C",null,null,null,null);
        W.NativeType Native(uint oid,string name,int mod,string format,short len,bool by,string storage,bool textual=false)=>new(oid,"pg_catalog",name,mod,format,len,by,storage,textual?100U:0U,textual?100U:0U,textual?coll:null);
        var cases=new (W.NativeType Type,string Send,NativeScalarKind Kind,bool Toast)[]{
            (Native(2950,"uuid",-1,"uuid",16,false,"p"),"uuid_send",NativeScalarKind.Uuid,false),
            (Native(17,"bytea",-1,"bytea",-1,false,"x"),"byteasend",NativeScalarKind.Bytea,true),
            (Native(1700,"numeric",(8<<16)+2046+4,"numeric(8,-2)",-1,false,"m"),"numeric_send",NativeScalarKind.Numeric,true),
            (Native(1700,"numeric",-1,"numeric",-1,false,"m"),"numeric_send",NativeScalarKind.Numeric,true),
            (Native(1082,"date",-1,"date",4,true,"p"),"date_send",NativeScalarKind.Date,false),
            (Native(1083,"time",6,"time(6) without time zone",8,true,"p"),"time_send",NativeScalarKind.Time,false),
            (Native(1114,"timestamp",6,"timestamp(6) without time zone",8,true,"p"),"timestamp_send",NativeScalarKind.Timestamp,false),
            (Native(1184,"timestamptz",3,"timestamp(3) with time zone",8,true,"p"),"timestamptz_send",NativeScalarKind.TimestampTz,false),
            (Native(1043,"varchar",16,"character varying(12)",-1,false,"x",true),"varcharsend",NativeScalarKind.VarChar,false),
            (Native(21,"int2",-1,"smallint",2,true,"p"),"int2send",NativeScalarKind.SmallInt,false),
            (Native(1042,"bpchar",16,"character(12)",-1,false,"x",true),"bpcharsend",NativeScalarKind.Char,true),
            (Native(1043,"varchar",-1,"character varying",-1,false,"x",true),"varcharsend",NativeScalarKind.VarChar,true),
            (Native(1083,"time",-1,"time without time zone",8,true,"p"),"time_send",NativeScalarKind.Time,false),
            (Native(1114,"timestamp",-1,"timestamp without time zone",8,true,"p"),"timestamp_send",NativeScalarKind.Timestamp,false),
            (Native(1184,"timestamptz",-1,"timestamp with time zone",8,true,"p"),"timestamptz_send",NativeScalarKind.TimestampTz,false)
        };
        T.Observation O(W.NativeType n,string send)=>new(n,100,"pg_catalog",send,n.Oid,17,true,true,true,0,0);
        var table=new ObjectKey(ObjectKind.Table,"lab","t");var k=new ObjectKey(ObjectKind.Column,"lab","n","t");var sibling=new ObjectKey(ObjectKind.Column,"lab","a","t");
        A.BroadAppendColumn Column(ObjectKey key,int ordinal,bool nullable,T.Observation native,ulong ver,string hash)=>new(key,ordinal,nullable,native,T.Describe(native)!,ver,H(hash));
        var oldSibling=Column(sibling,1,true,O(Native(23,"int4",-1,"integer",4,true,"p"),"int4send"),10,"sibling");
        N.Acl Acl(N.AclScope scope,uint oid,int ordinal)=>new(scope,oid,ordinal,true,[],H(scope+":"+ordinal));
        var p=new N.Privileges(1,20,200,1,1,1,1,1,[new(1,"owner",true,false,false,false,false,false)],[],
            [Acl(N.AclScope.Database,1,0),Acl(N.AclScope.Schema,20,0),Acl(N.AclScope.Table,200,0),Acl(N.AclScope.Column,200,1),Acl(N.AclScope.Column,200,2)],
            true,true,true,true,true,true,H("roles"),H("defaults"),H("acl"));
        var leftEnv=new A.IdentityEnvironment(new("dbcmp",1,"1234","127.0.0.1",5432),10,"owner");
        var rightEnv=new A.IdentityEnvironment(new("dbcmp",1,"5678","127.0.0.1",5433),20,"owner");
        NativeScalarValue Bytes(params byte[] bytes)=>NativeScalarValue.NativeBytes(bytes.ToImmutableArray());
        ImmutableArray<ImmutableArray<NativeScalarValue>> data=[[NativeScalarValue.Null,Bytes(0,255,2)],[Bytes(0,0,0,1),Bytes(0,255,2)]];
        B.Rows Rows(B.Scope scope,ImmutableArray<ImmutableArray<NativeScalarValue>> cells,int nulls=0)
        {
            var w=NativeScalarWitness.Capture(A.BroadAppendColumns(scope.Native,scope.Native.Columns.Length),cells,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
            return new(B.ScopeDigest(scope),w,nulls,H("native captured rows"));
        }
        foreach(var c in cases)
        foreach(var tighten in new[]{true,false})
        {
            var native=O(c.Type,c.Send);var old=Column(k,2,tighten,native,10,"old raw");var desired=Column(k,2,!tighten,native,20,"source raw");
            var left=new A.BroadAppendScope(leftEnv,new("127.0.0.1:5432","dbcmp"),table,100,101,102,103,c.Toast?new(104,105,106,107,H("source toast")):null,[oldSibling,desired]);
            var right=new A.BroadAppendScope(rightEnv,new("127.0.0.1:5433","dbcmp"),table,200,201,202,203,c.Toast?new(204,205,206,207,H("target toast")):null,[oldSibling,old]);
            var s=new B.Scope(left,k,H("logical"),H("source raw"),H("source permission"),[new(10,0,1),new(20,0,2)]);var t=new B.Scope(right,k,H("logical"),H("target raw"),H("target permission"),[new(10,0,1),new(10,0,2)]);
            var r=B.Describe(s,t,p,Rows(t,data));
            Check(r is {CanApply:false}&&r.Tightens==tighten,"native binary direct "+c.Type.FormatType+" tighten="+tighten);
            var after=t with{Native=right with{Columns=[oldSibling,old with{Nullable=!tighten,NativeSha256=H("new raw")}]},AttributeRevisions=t.AttributeRevisions.SetItem(1,new(11,0,3))};
            Check(B.MatchesAfter(r!,s,after,p,Rows(after,data)),"full raw binary row preservation "+c.Type.FormatType);
            var stale=after with{AttributeRevisions=t.AttributeRevisions};var siblingChanged=after with{AttributeRevisions=after.AttributeRevisions.SetItem(0,new(12,0,4))};
            var tokenChanged=after with{Native=after.Native with{Columns=[oldSibling,after.Native.Columns[1] with{AttributeVersion=11}]}};
            Check(!B.MatchesAfter(r!,s,stale,p,Rows(stale,data))&&!B.MatchesAfter(r!,s,siblingChanged,p,Rows(siblingChanged,data))&&
                !B.MatchesAfter(r!,s,tokenChanged,p,Rows(tokenChanged,data)),"stable attver, changed selected xmin/ctid, unchanged sibling revisions required");
            Check(!B.MatchesAfter(r!,s,after,p,Rows(after,data.SetItem(0,data[0].SetItem(1,Bytes(0,255,3)))))&&
                !B.MatchesAfter(r!,s,after,p,Rows(after,data.RemoveAt(1))),"changed bytes or removed row rejected "+c.Type.FormatType);
            Check(B.Describe(s,t,p with{OwnerUsage=false},Rows(t,data)) is null&&
                B.Describe(s,t,p,Rows(t,data,1)) is null,"legitimate owner and no-fill count required");
            if(c.Toast)Check(!B.MatchesAfter(r!,s,after with{Native=after.Native with{Toast=after.Native.Toast! with{IndexFile=999}}},p,
                Rows(after with{Native=after.Native with{Toast=after.Native.Toast! with{IndexFile=999}}},data)),"TOAST physical identity preservation required");
            var wrongSource=s with{Native=left with{Columns=[oldSibling,desired with{Native=native with{SendName="unknown"}}]}};
            Check(B.Describe(wrongSource,t,p,Rows(t,data)) is null,"pinned native send identity required");
        }
        Console.WriteLine("PG broad direct nullability checks: "+passed);return 0;
    }
}
