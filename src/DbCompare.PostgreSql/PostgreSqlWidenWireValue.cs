using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

// Finite native PostgreSQL send cells, not a generic expression evaluator.
// Numeric uses base-10000 wire words, not CLR decimal, and temporal uses
// integer microseconds relative to the native epoch. The typed Core witness
// independently checks the exact declared precision and finite value domain.
internal static class PostgreSqlWidenWireValue
{
    internal static NativeScalarValue? Decode(NativeScalarSpec type,ReadOnlySpan<byte> bytes)
    {
        if(type.Engine!=Engine.PostgreSql)return null;
        if(type.Kind==NativeScalarKind.Numeric)return Numeric(bytes);
        if(type.Kind is not(NativeScalarKind.Time or NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz)||bytes.Length!=8)return null;
        var micros=BinaryPrimitives.ReadInt64BigEndian(bytes);
        try
        {
            if(type.Kind==NativeScalarKind.Time)
            {
                // 24:00 is valid in PostgreSQL but outside current bounded
                // Core witness domain; reject without sending SQL.
                if(micros<0||micros>=86400000000L)return null;
                var time=TimeOnly.FromTimeSpan(TimeSpan.FromTicks(checked(micros*10)));
                return new(NativeScalarValueKind.Temporal,time.ToString("HH:mm:ss.fffffff",CultureInfo.InvariantCulture));
            }
            // Excludes infinity and years outside Core finite Gregorian
            // scope by checked tick conversion, never local-zone conversion.
            var stamp=new DateTime(2000,1,1,0,0,0,DateTimeKind.Unspecified).AddTicks(checked(micros*10));
            var text=stamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff",CultureInfo.InvariantCulture);
            return new(NativeScalarValueKind.Temporal,text+(type.Kind==NativeScalarKind.TimestampTz?"Z":""));
        }
        catch(Exception ex) when(ex is ArgumentOutOfRangeException or OverflowException){return null;}
    }

    private static NativeScalarValue? Numeric(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<8)return null;
        int count=BinaryPrimitives.ReadInt16BigEndian(bytes);
        int weight=BinaryPrimitives.ReadInt16BigEndian(bytes[2..]);
        var sign=BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);
        int displayScale=BinaryPrimitives.ReadUInt16BigEndian(bytes[6..]);
        if(count<0||count>1000||bytes.Length!=8+2*count||sign is not(0 or 0x4000)||displayScale>1000||
           weight is <-500 or >500)return null; // NaN and infinities excluded.
        if(count==0)return weight==0&&sign==0?NativeScalarValue.ExactNumeric("0",0):null;
        BigInteger magnitude=0;
        for(int i=0;i<count;i++)
        {
            var digit=BinaryPrimitives.ReadUInt16BigEndian(bytes[(8+2*i)..]);
            if(digit>=10000||(i==0||i==count-1)&&digit==0)return null;
            magnitude=magnitude*10000+digit;
        }
        int scale=checked(4*(count-1-weight));
        while(magnitude%10==0){magnitude/=10;scale--;}
        if(scale>displayScale||scale is <-2000 or >2000)return null;
        var coefficient=(sign==0x4000?-magnitude:magnitude).ToString(CultureInfo.InvariantCulture);
        if(coefficient.Length>3001)return null;
        return NativeScalarValue.ExactNumeric(coefficient,scale);
    }
}
