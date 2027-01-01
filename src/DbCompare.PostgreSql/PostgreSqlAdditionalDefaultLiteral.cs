using System.Buffers.Binary;
using System.Globalization;
using DbCompare.Core;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

// Only native singleton CONST, with independent binary-send roundtrip.
// Additional literal families do not alter the admitted broad DEFAULT route.
internal static class PostgreSqlAdditionalDefaultLiteral
{
    internal sealed record Literal(S.Descriptor Type,string Sql,string BinaryHex,string Digest);
    internal sealed record Bound(L.NativeDefault Native,Literal Value,string Digest);
    private static string H(object o)=>ModelJson.Hash(ModelJson.Serialize(o));
    private static string Hex(ReadOnlySpan<byte> v)=>Convert.ToHexString(v).ToLowerInvariant();
    private static string N(long n)=>n.ToString(CultureInfo.InvariantCulture);
    private static string Q(string s)=>"'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
    private static bool Valid(S.Descriptor d,ReadOnlySpan<byte> wire)=>d.Kind switch
    {
        S.Kind.Real or S.Kind.DoublePrecision=>S.DecodeFloat(d,wire) is not null,
        S.Kind.TimeWithZone=>S.DecodeTimeWithZone(d,wire) is not null,
        S.Kind.Interval=>S.DecodeInterval(d,wire) is not null,_=>false
    };
    internal static Literal? Normalize(T.Observation type,string raw)
    {
        try
        {
            if(S.Describe(type) is not {} d||L.Datum(type,raw) is not {} datum||datum.Length!=d.WireWidth)return null;
            var wire=new byte[d.WireWidth];string text,cast;
            if(d.Kind is S.Kind.Real or S.Kind.DoublePrecision)
            {
                datum.Reverse().ToArray().CopyTo(wire,0);
                if(S.DecodeFloat(d,wire) is not {} f)return null;
                // Finite values only initially, with exact native send proof.
                // NaN payloads and infinities have separate expression proof.
                if(f.Class is S.FloatingClass.QuietNaN or S.FloatingClass.SignalingNaN or S.FloatingClass.PositiveInfinity or S.FloatingClass.NegativeInfinity)return null;
                text=f.Class==S.FloatingClass.NegativeZero?"-0":d.Kind==S.Kind.Real?
                    BitConverter.Int32BitsToSingle(unchecked((int)f.Bits)).ToString("R",CultureInfo.InvariantCulture):
                    BitConverter.Int64BitsToDouble(unchecked((long)f.Bits)).ToString("R",CultureInfo.InvariantCulture);
                cast=d.Kind==S.Kind.Real?"pg_catalog.float4":"pg_catalog.float8";
            }
            else if(d.Kind==S.Kind.TimeWithZone)
            {
                BinaryPrimitives.WriteInt64BigEndian(wire,BinaryPrimitives.ReadInt64LittleEndian(datum));
                BinaryPrimitives.WriteInt32BigEndian(wire.AsSpan(8),BinaryPrimitives.ReadInt32LittleEndian(datum.AsSpan(8)));
                if(S.DecodeTimeWithZone(d,wire) is not {} t)return null;
                var us=t.LocalMicroseconds;var zone=-(long)t.SecondsWestOfUtc;var z=Math.Abs(zone);
                text=string.Format(CultureInfo.InvariantCulture,"{0:D2}:{1:D2}:{2:D2}.{3:D6}{4}{5:D2}:{6:D2}:{7:D2}",
                    us/3600000000,us/60000000%60,us/1000000%60,us%1000000,zone<0?"-":"+",z/3600,z/60%60,z%60);
                cast="pg_catalog.timetz";
            }
            else if(d.Kind==S.Kind.Interval)
            {
                BinaryPrimitives.WriteInt64BigEndian(wire,BinaryPrimitives.ReadInt64LittleEndian(datum));
                BinaryPrimitives.WriteInt32BigEndian(wire.AsSpan(8),BinaryPrimitives.ReadInt32LittleEndian(datum.AsSpan(8)));
                BinaryPrimitives.WriteInt32BigEndian(wire.AsSpan(12),BinaryPrimitives.ReadInt32LittleEndian(datum.AsSpan(12)));
                if(S.DecodeInterval(d,wire) is not {Class:S.IntervalClass.Finite} i)return null;
                text=N(i.Months)+" mons "+N(i.Days)+" days "+N(i.Microseconds)+" microseconds";
                cast="pg_catalog.interval";
            }
            else return null;
            if(!Valid(d,wire))return null;
            var sql=Q(text)+"::"+cast;var binary=Hex(wire);
            return new(d,sql,binary,H(new{Scope="pg_additional_default_literal_v1",d.Digest,Sql=sql,Binary=binary}));
        }
        catch(Exception e) when(e is ArgumentException or OverflowException or InvalidOperationException or PlanBlockedException){return null;}
    }
    internal static Bound? Bind(T.Observation type,L.NativeDefault value)
    {
        if(value is null||value.Oid<=0||!NativeScalarContract.IsDigest(value.NativeEvidenceSha256)||string.IsNullOrWhiteSpace(value.DeparsedExpression)||
            value.DeparsedExpression.Length>65536||Normalize(type,value.RawTree) is not {} literal||literal.BinaryHex!=value.IndependentBinaryHex)return null;
        return new(value,literal,H(new{Scope="pg_additional_default_bound_v1",Native=value,Literal=literal.Digest}));
    }
    internal static L.Missing? DecodeMissing(T.Observation type,L.NativeMissing raw)
    {
        if(raw is null||S.Describe(type) is not {} d||!NativeScalarContract.IsDigest(raw.NativeEvidenceSha256))return null;
        if(!raw.Present)return !raw.ArraySend.IsDefault&&raw.ArraySend.IsEmpty?new(false,null,H(new{raw.Present,raw.NativeEvidenceSha256})):null;
        if(raw.ArraySend.IsDefault||raw.ArraySend.Length!=24+d.WireWidth)return null;
        var b=raw.ArraySend.AsSpan();
        if(BinaryPrimitives.ReadInt32BigEndian(b)!=1||BinaryPrimitives.ReadInt32BigEndian(b[4..])!=0||
            BinaryPrimitives.ReadUInt32BigEndian(b[8..])!=type.Native.Oid||BinaryPrimitives.ReadInt32BigEndian(b[12..])!=1||
            BinaryPrimitives.ReadInt32BigEndian(b[16..])!=1||BinaryPrimitives.ReadInt32BigEndian(b[20..])!=d.WireWidth||!Valid(d,b[24..]))return null;
        return new(true,Hex(b[24..]),H(new{raw.Present,raw.ArraySend,raw.NativeEvidenceSha256}));
    }
}
