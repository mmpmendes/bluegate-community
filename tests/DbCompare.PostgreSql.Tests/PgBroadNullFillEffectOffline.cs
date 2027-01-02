using System.Buffers.Binary;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using F=DbCompare.PostgreSql.PostgreSqlBroadNullFillEffect;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgBroadNullFillEffectOffline
{
    private static string H(string x)=>ModelJson.Hash(x);
    private static int passed;private static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS PG broad fill: "+name);}
    private static readonly W.EffectiveCollation Coll=new(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C","C",null,null,null,null);
    private static T.Observation Type(uint oid,string name,int mod,string format,short len,bool by,string storage,string send,bool text=false)=>
        new(new(oid,"pg_catalog",name,mod,format,len,by,storage,text?100U:0U,text?100U:0U,text?Coll:null),
            100,"pg_catalog",send,oid,17,true,true,true,0,0);
    private static string Raw(T.Observation t,byte[] datum,bool pad=true)
    {
        var n=t.Native;int size=datum.Length;var bytes=n.ByValue&&pad?datum.Concat(Enumerable.Repeat((byte)0,8-size)).ToArray():datum;
        return "{CONST :consttype "+n.Oid+" :consttypmod -1 :constcollid "+n.AttributeCollationOid+" :constlen "+n.Length+" :constbyval "+(n.ByValue?"true":"false")+
            " :constisnull false :location 17 :constvalue "+size+" [ "+string.Join(" ",bytes.Select(b=>unchecked((sbyte)b).ToString(System.Globalization.CultureInfo.InvariantCulture)))+" ]}";
    }
    private static byte[] Var(byte[] value)
    {
        var b=new byte[value.Length+4];BinaryPrimitives.WriteUInt32LittleEndian(b,checked((uint)b.Length<<2));value.CopyTo(b,4);return b;
    }
    private static byte[] NumericShort(int scale,int weight,bool negative,params ushort[] digits)
    {
        var b=new byte[2+digits.Length*2];ushort h=(ushort)(0x8000|(negative?0x2000:0)|(scale<<7)|(weight&0x7F));BinaryPrimitives.WriteUInt16LittleEndian(b,h);
        for(int i=0;i<digits.Length;i++)BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2+i*2),digits[i]);return Var(b);
    }
    private static L.NativeMissing Missing(T.Observation type,string hex,string tag)
    {
        var value=Convert.FromHexString(hex);var a=new byte[24+value.Length];
        BinaryPrimitives.WriteInt32BigEndian(a,1);BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(8),type.Native.Oid);
        BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(12),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(16),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(20),value.Length);
        value.CopyTo(a,24);return new(true,a.ToImmutableArray(),H(tag));
    }
    private static L.NativeMissing Absent(string tag)=>new(false,[],H(tag));
    private static L.BoundDefault Bound(T.Observation type,string raw,string expected,long oid=1)
    {
        var bound=L.Bind(type,new(oid,raw,"observed native deparse",expected,H("native default"+oid)));
        Check(bound is not null&&!bound.CanApply,"bound exact native send "+type.Native.FormatType);return bound!;
    }
    internal static int Run()
    {
        var boolean=Type(16,"bool",-1,"boolean",1,true,"p","boolsend");
        var uuid=Type(2950,"uuid",-1,"uuid",16,false,"p","uuid_send");
        var text=Type(25,"text",-1,"text",-1,false,"x","textsend",true);
        var bytes=Type(17,"bytea",-1,"bytea",-1,false,"x","byteasend");
        var numeric=Type(1700,"numeric",-1,"numeric",-1,false,"m","numeric_send");
        var date=Type(1082,"date",-1,"date",4,true,"p","date_send");
        var time=Type(1083,"time",-1,"time without time zone",8,true,"p","time_send");
        var stamp=Type(1114,"timestamp",-1,"timestamp without time zone",8,true,"p","timestamp_send");
        var tz=Type(1184,"timestamptz",-1,"timestamp with time zone",8,true,"p","timestamptz_send");
        var integer=Type(23,"int4",-1,"integer",4,true,"p","int4send");
        var small=Type(21,"int2",-1,"smallint",2,true,"p","int2send");
        var bigint=Type(20,"int8",-1,"bigint",8,true,"p","int8send");
        var fixedChar=Type(1042,"bpchar",8,"character(4)",-1,false,"x","bpcharsend",true);
        var boundedVarchar=Type(1043,"varchar",16,"character varying(12)",-1,false,"x","varcharsend",true);
        var unboundedVarchar=Type(1043,"varchar",-1,"character varying",-1,false,"x","varcharsend",true);
        var cases=new(T.Observation Type,byte[] Datum,string Wire,string History,bool Toast)[]{
            (boolean,[1],"01","00",false),
            (uuid,Convert.FromHexString("00112233445566778899aabbccddeeff"),"00112233445566778899aabbccddeeff","00000000000000000000000000000000",false),
            (text,Var(System.Text.Encoding.UTF8.GetBytes("é '")),"c3a92027","6f6c64",true),
            (bytes,Var([255,0,255]),"ff00ff","00ff",true),
            (numeric,NumericShort(4,0,false,12,3400),"0002000000000004000c0d48","00010000000000000008",true),
            (date,BitConverter.GetBytes(59),"0000003b","00000000",false),
            (time,BitConverter.GetBytes(1234567L),"000000000012d687","0000000000000000",false),
            (stamp,BitConverter.GetBytes(-1L),"ffffffffffffffff","0000000000000000",false),
            (tz,BitConverter.GetBytes(1000L),"00000000000003e8","0000000000000000",false),
            (small,BitConverter.GetBytes(short.MaxValue),"7fff","8000",false),
            (bigint,BitConverter.GetBytes(long.MaxValue),"7fffffffffffffff","8000000000000000",false),
            (fixedChar,Var(System.Text.Encoding.UTF8.GetBytes("é   ")),"c3a9202020","61202020",true),
            (boundedVarchar,Var(System.Text.Encoding.UTF8.GetBytes("Å'漢  ")),"c38527e6bca22020","6f6c6420",true),
            (unboundedVarchar,Var(System.Text.Encoding.UTF8.GetBytes("Ω尾 ")),"cea9e5b0be20","6f6c64207461696c20",true)
        };
        var table=new ObjectKey(ObjectKind.Table,"lab","t");ObjectKey K(string n)=>new(ObjectKind.Column,"lab",n,"t");var selected=K("n");
        E.Column Col(ObjectKey key,int pos,T.Observation t,bool nullable,L.BoundDefault? d,L.NativeMissing missing,string raw,ulong version=10)
            =>new(new(key,pos,T.Describe(t)!.Type,nullable,H(key.Id+(d?.Value.Digest??"none"))),t,d,missing,version,H(raw),true,false,false,false,false);
        N.Acl Acl(N.AclScope s,uint oid,int pos)=>new(s,oid,pos,true,[],H(s+":"+pos));
        var p=new N.Privileges(1,20,200,1,1,1,1,1,[new(1,"owner",true,false,false,false,false,false)],[],
            [Acl(N.AclScope.Database,1,0),Acl(N.AclScope.Schema,20,0),Acl(N.AclScope.Table,200,0),Acl(N.AclScope.Column,200,1),Acl(N.AclScope.Column,200,2)],
            true,true,true,true,true,true,H("roles"),H("defaults"),H("acl"));
        var perm=N.PermissionDigest(p,2)!;
        E.Table Table(bool source,params E.Column[] columns)=>new(table,source?"1234":"5678",1,source?10:20,source?100:200,source?101:201,source?102:202,source?103:203,
            "owner",columns.ToImmutableArray(),true,false,170012,H("logical"),H(source?"source raw":"target raw"),source?H("source perm"):perm,H(source?"source meta":"target meta"));
        NativeScalarValue Cell(string hex)=>NativeScalarValue.NativeBytes(Convert.FromHexString(hex).ToImmutableArray());
        foreach(var c in cases)
        {
            var d=Bound(c.Type,Raw(c.Type,c.Datum),c.Wire);var targetDefault=Bound(c.Type,Raw(c.Type,c.Datum),c.Wire,2);
            var a=Col(K("a"),1,integer,true,null,Absent("old sibling"),"old sibling");
            var before=Col(selected,2,c.Type,true,targetDefault,Missing(c.Type,c.History,"target native history"),"old attr") with{TupleRevision=new(100,1,2),DefaultRevision=new(101,1,3)};
            var desired=Col(selected,2,c.Type,false,d,Absent("source history"),"source attr") with{TupleRevision=new(200,1,2),DefaultRevision=new(201,1,3)};
            var s=new F.Scope(Table(true,a,desired),c.Toast?new A.BroadAppendToast(104,105,106,107,H("source toast")):null);
            var t=new F.Scope(Table(false,a,before),c.Toast?new A.BroadAppendToast(204,205,206,207,H("target toast")):null);
            ImmutableArray<ImmutableArray<NativeScalarValue>> old=[[Cell("00000001"),NativeScalarValue.Null],[NativeScalarValue.Null,Cell(c.History)],[Cell("00000001"),NativeScalarValue.Null]];
            E.Rows Rows(F.Scope x,ImmutableArray<ImmutableArray<NativeScalarValue>> values)=>new(x.Table.RelationOid,x.Table.MetadataSha256,values,true,H("native rows"));
            var r=F.Describe(s,t,selected,p,Rows(t,old));
            Check(r is {CanApply:false,NullCount:2,RequiresExistingRowsConfirmation:true}&&r.ExistingDefault.Value.BinaryHex==c.Wire&&r.TargetHistory.BinaryHex==c.History,
                "exact broad typed literal replacement not historical missing "+c.Type.Native.FormatType);
            Check(r!.AcceptsConsent(r.Digest,true)&&!r.AcceptsConsent(r.Digest,false)&&!r.AcceptsConsent(H("wrong"),true),"explicit count/hash consent");
            var afterCol=before with{Scalar=before.Scalar with{Nullable=false},TupleRevision=new(102,1,4),AttributeRawSha256=H("new attr"),
                HistoricalMissing=Missing(c.Type,c.History,"target native history")};
            var after=t with{Table=t.Table with{Columns=[a,afterCol],MetadataSha256=H("after meta")}};
            var expected=old.SetItem(0,old[0].SetItem(1,Cell(c.Wire))).SetItem(2,old[2].SetItem(1,Cell(c.Wire)));
            Check(F.MatchesAfter(r,s,after,p,Rows(after,expected),2),"binary full tuple effect, independently re-read same history "+c.Type.Native.FormatType);
            Check(!F.MatchesAfter(r,s,after with{Table=after.Table with{Columns=[a,afterCol with{AttributeVersion=11}]}},p,Rows(after,expected),2)&&
                !F.MatchesAfter(r,s,after with{Table=after.Table with{Columns=[a,afterCol with{TupleRevision=before.TupleRevision}]}},p,Rows(after,expected),2)&&
                !F.MatchesAfter(r,s,after with{Table=after.Table with{Columns=[a,afterCol with{TupleRevision=new(100,1,4)}]}},p,Rows(after,expected),2)&&
                !F.MatchesAfter(r,s,after with{Table=after.Table with{Columns=[a,afterCol with{DefaultRevision=new(102,1,9)}]}},p,Rows(after,expected),2),
                "stable attver, actual changed xmin/ctid and retained default tuple required "+c.Type.Native.FormatType);
            Check(!F.MatchesAfter(r,s,after,p,Rows(after,expected),1)&&!F.MatchesAfter(r,s,after,p,Rows(after,expected.RemoveAt(0)),2),"exact update count and multiplicity required");
            Check(!F.MatchesAfter(r,s,after,p,Rows(after,expected.SetItem(1,expected[1].SetItem(1,Cell(c.Wire)))),2),"non-NULL history untouched");
            Check(!F.MatchesAfter(r,s,after with{Table=after.Table with{Columns=[a,afterCol with{HistoricalMissing=Missing(c.Type,c.Wire,"wrong history")}]}},p,Rows(after,expected),2),
                "cannot conflate existing future literal with missing history");
            Check(!F.MatchesAfter(r,s,after with{Table=after.Table with{Columns=[a,afterCol with{CurrentDefault=d}]}},p,Rows(after,expected),2),
                "actual attrdef association must remain exact");
            Check(F.Describe(s,t,selected,p,Rows(t,expected)) is null&&F.Describe(s,t,selected,p with{ColumnUpdate=false},Rows(t,old)) is null,"no fill on zero NULLs or absent UPDATE right");
            if(c.Toast)Check(!F.MatchesAfter(r,s,after with{Toast=after.Toast! with{IndexFile=999}},p,Rows(after,expected),2),"TOAST physical metadata exact");
        }
        Console.WriteLine("PG broad native NULL fill effect checks: "+passed);return 0;
    }
}
