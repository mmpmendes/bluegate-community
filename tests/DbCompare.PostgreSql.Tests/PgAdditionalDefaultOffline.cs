using System.Buffers.Binary;
using System.Collections.Immutable;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalDefaultOffline
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static string H(string x)=>ModelJson.Hash(x);
    static T.Observation Type(uint oid,string name,int mod,string format,short len,bool by,string send)=>
        new(new(oid,"pg_catalog",name,mod,format,len,by,"p",0,0,null),100,"pg_catalog",send,oid,17,true,true,true,0,0);
    static string Raw(T.Observation t,byte[] datum)
    {
        var n=t.Native;var bytes=n.ByValue?datum.Concat(Enumerable.Repeat((byte)0,8-datum.Length)).ToArray():datum;
        return "{CONST :consttype "+n.Oid+" :consttypmod -1 :constcollid 0 :constlen "+n.Length+" :constbyval "+(n.ByValue?"true":"false")+
            " :constisnull false :location 17 :constvalue "+datum.Length+" [ "+string.Join(" ",bytes.Select(b=>unchecked((sbyte)b)))+" ]}";
    }
    static L.NativeMissing Missing(T.Observation t,string hex)
    {
        var v=Convert.FromHexString(hex);var a=new byte[24+v.Length];
        BinaryPrimitives.WriteInt32BigEndian(a,1);BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(8),t.Native.Oid);
        BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(12),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(16),1);
        BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(20),v.Length);v.CopyTo(a,24);return new(true,a.ToImmutableArray(),H("observed missing"));
    }
    internal static void Run()
    {
        var real=Type(700,"float4",-1,"real",4,true,"float4send");var dbl=Type(701,"float8",-1,"double precision",8,true,"float8send");
        var timetz=Type(1266,"timetz",-1,"time with time zone",12,false,"timetz_send");
        var interval=Type(1186,"interval",-1,"interval",16,false,"interval_send");
        var t=new byte[12];BinaryPrimitives.WriteInt64LittleEndian(t,86400000000L);BinaryPrimitives.WriteInt32LittleEndian(t.AsSpan(8),-19800);
        var i=new byte[16];BinaryPrimitives.WriteInt64LittleEndian(i,-1234567);BinaryPrimitives.WriteInt32LittleEndian(i.AsSpan(8),3);BinaryPrimitives.WriteInt32LittleEndian(i.AsSpan(12),-2);
        var cohort=new[]{(real,Convert.FromHexString("00002040"),"40200000","'2.5'::pg_catalog.float4"),
            (dbl,Convert.FromHexString("0000000000000080"),"8000000000000000","'-0'::pg_catalog.float8"),
            (timetz,t,"000000141dd76000ffffb2a8","'24:00:00.000000+05:30:00'::pg_catalog.timetz"),
            (interval,i,"ffffffffffed297900000003fffffffe","'-2 mons 3 days -1234567 microseconds'::pg_catalog.interval")};
        foreach(var (type,bytes,wire,sql) in cohort)
        {
            var raw=Raw(type,bytes);var decoded=X.Normalize(type,raw);
            Check(decoded is not null&&decoded.BinaryHex==wire&&decoded.Sql==sql,"exact generated typed binary literal "+type.Native.Name);
            var n=new L.NativeDefault(12,raw,"independent observed deparse",wire,H("native"));
            Check(X.Bind(type,n)?.Value==decoded&&X.Bind(type,n with{IndependentBinaryHex="00"}) is null,"independent send equality "+type.Native.Name);
            Check(X.DecodeMissing(type,Missing(type,wire)) is {Present:true} m&&m.BinaryHex==wire,"historical array exact "+type.Native.Name);
            var bad=Missing(type,wire);var malformed=bad.ArraySend.ToArray();malformed[15]=2;
            Check(X.DecodeMissing(type,bad with{ArraySend=malformed.ToImmutableArray()}) is null&&X.DecodeMissing(type,bad with{NativeEvidenceSha256="no"}) is null,"malformed historic array rejected "+type.Native.Name);
            Check(X.Normalize(type,"{FUNCEXPR "+raw+"}") is null&&X.Normalize(type,raw.Replace(":constisnull false",":constisnull true")) is null,"non singleton/nonvalue rejected "+type.Native.Name);
        }
        Check(X.Normalize(real,Raw(real,Convert.FromHexString("0000807f"))) is null&&X.Normalize(real,Raw(real,Convert.FromHexString("0100c07f"))) is null,"unqualified special floating defaults fail closed");
        Check(X.Normalize(timetz with{Native=timetz.Native with{Typmod=3,FormatType="time(3) with time zone"}},Raw(timetz,t)) is not null,"exact precision-valid temporal descriptor");
        Check(X.Normalize(timetz with{SendOid=20000},Raw(timetz,t)) is null&&X.Normalize(interval,Raw(interval,i[..12])) is null,"wrong native send or datum width refused");
        Check(!A.AdditionalDefaultNativeQualified,"additional literal route remains closed");
    }
}
