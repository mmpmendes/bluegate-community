using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;

namespace DbCompare.PostgreSql;

// PG17 additional ordinary scalar shape and storage-exact witness.
// Deliberately separate from common scalar kind enum and existing routes.
// All value classification is interpreted from actual pinned native send
// bytes, not from CLR arithmetic, text coercion or proposed SQL.
internal static class PostgreSqlAdditionalScalar
{
    internal enum Kind { Real, DoublePrecision, TimeWithZone, Interval }
    internal enum FloatingClass { Normal, Subnormal, PositiveZero, NegativeZero, PositiveInfinity, NegativeInfinity, QuietNaN, SignalingNaN }
    internal enum IntervalClass { Finite, PositiveInfinity, NegativeInfinity }
    internal enum IntervalRange { Full, Year, Month, Day, Hour, Minute, Second, YearToMonth, DayToHour, DayToMinute, DayToSecond, HourToMinute, HourToSecond, MinuteToSecond }
    internal sealed record Descriptor(Kind Kind,T.Observation Native,string Canonical,string SendFunction,int WireWidth,
        int? DeclaredPrecision=null,int? EffectivePrecision=null,IntervalRange? Range=null,int? RangeMask=null,string Digest="")
    {internal bool CanApply=>false;}
    internal sealed record FloatValue(Kind Kind,FloatingClass Class,bool Negative,ulong Bits,uint Exponent,ulong Fraction);
    internal sealed record TimeWithZoneValue(long LocalMicroseconds,int SecondsWestOfUtc);
    internal sealed record IntervalValue(long Microseconds,int Days,int Months,IntervalClass Class);
    internal sealed record Column(ObjectKey Key,int Ordinal,T.Observation Native,bool Nullable,string NativeDefinitionSha256);
    internal sealed record RowWitness(string ShapeSha256,string SemanticsSha256,string ValueSha256,int RowCount,long ByteCount)
    {
        internal bool CanApply=>false;
        // Does not establish native read completeness or transaction provenance.
        internal bool RequiresIndependentNativeObservation=>true;
    }
    private static string H(object o)=>ModelJson.Hash(ModelJson.Serialize(o));
    private static string Number(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private const int YearMask=4,MonthMask=2,DayMask=8,HourMask=1024,MinuteMask=2048,SecondMask=4096,FullMask=32767,FullPrecision=65535;
    private const long MicrosPerSecond=1000000L,MicrosPerMinute=60000000L,MicrosPerHour=3600000000L,MicrosPerDay=86400000000L;
    private static bool Hash(string? s)=>NativeScalarContract.IsDigest(s);
    private static bool NativeValid(T.Observation o)=>o is not null&&o.Native is not null&&o.DefinedBaseType&&o.Local&&
        o.InheritanceCount==0&&o.Dimensions==0&&o.SendPinnedOrdinary&&o.SendOid is >0 and <16384&&o.SendSchema=="pg_catalog"&&
        o.SendArgumentOid==o.Native.Oid&&o.SendResultOid==17&&o.Native.Schema=="pg_catalog"&&o.Native.Storage=="p"&&
        o.Native.TypeCollationOid==0&&o.Native.AttributeCollationOid==0&&o.Native.Collation is null;
    private static (IntervalRange Range,string Suffix)? Range(int mask)=>mask switch
    {
        FullMask=>(IntervalRange.Full,""),YearMask=>(IntervalRange.Year," year"),MonthMask=>(IntervalRange.Month," month"),
        DayMask=>(IntervalRange.Day," day"),HourMask=>(IntervalRange.Hour," hour"),MinuteMask=>(IntervalRange.Minute," minute"),
        SecondMask=>(IntervalRange.Second," second"),YearMask|MonthMask=>(IntervalRange.YearToMonth," year to month"),
        DayMask|HourMask=>(IntervalRange.DayToHour," day to hour"),DayMask|HourMask|MinuteMask=>(IntervalRange.DayToMinute," day to minute"),
        DayMask|HourMask|MinuteMask|SecondMask=>(IntervalRange.DayToSecond," day to second"),
        HourMask|MinuteMask=>(IntervalRange.HourToMinute," hour to minute"),HourMask|MinuteMask|SecondMask=>(IntervalRange.HourToSecond," hour to second"),
        MinuteMask|SecondMask=>(IntervalRange.MinuteToSecond," minute to second"),_=>null
    };
    internal static Descriptor? Describe(T.Observation o)
    {
        if(!NativeValid(o))return null;
        var n=o.Native;Descriptor? d=null;
        if(n is {Oid:700,Name:"float4",Typmod:-1,Length:4,ByValue:true}&&o.SendName=="float4send")
            d=new(Kind.Real,o,"real","pg_catalog.float4send",4);
        else if(n is {Oid:701,Name:"float8",Typmod:-1,Length:8,ByValue:true}&&o.SendName=="float8send")
            d=new(Kind.DoublePrecision,o,"double precision","pg_catalog.float8send",8);
        else if(n is {Oid:1266,Name:"timetz",Length:12,ByValue:false}&&n.Typmod is >=-1 and <=6&&o.SendName=="timetz_send")
        {
            int? p=n.Typmod<0?null:n.Typmod;
            d=new(Kind.TimeWithZone,o,"time"+(p is int precision?"("+Number(precision)+")":"")+" with time zone","pg_catalog.timetz_send",12,p,p??6);
        }
        else if(n is {Oid:1186,Name:"interval",Length:16,ByValue:false}&&o.SendName=="interval_send")
        {
            if(n.Typmod==-1)d=new(Kind.Interval,o,"interval","pg_catalog.interval_send",16,null,6,IntervalRange.Full,FullMask);
            else if(n.Typmod>=0)
            {
                int mask=n.Typmod>>16,precision=n.Typmod&65535;
                if(Range(mask) is not {} fields||precision>6&&precision!=FullPrecision||
                    // No-field/no-precision declaration has native typmod -1,
                    // and fields plus fractional precision are ordinary only
                    // with SECOND (the full range includes it).
                    mask==FullMask&&precision==FullPrecision||precision!=FullPrecision&&(mask&SecondMask)==0)return null;
                int? declared=precision==FullPrecision?null:precision;
                d=new(Kind.Interval,o,"interval"+fields.Suffix+(declared is int p?"("+Number(p)+")":""),"pg_catalog.interval_send",16,declared,declared??6,fields.Range,mask);
            }
        }
        if(d is null||d.Canonical!=n.FormatType)return null;
        return d with{Digest=H(new{Scope="pg17_additional_native_scalar_v1",d.Kind,d.Native,d.Canonical,d.SendFunction,d.WireWidth,d.DeclaredPrecision,d.EffectivePrecision,d.Range,d.RangeMask})};
    }
    private static bool Exact(Descriptor d)=>d is not null&&Describe(d.Native)==d;
    internal static FloatValue? DecodeFloat(Descriptor d,ReadOnlySpan<byte> bytes)=>Exact(d)?ReadFloat(d,bytes):null;
    private static FloatValue? ReadFloat(Descriptor d,ReadOnlySpan<byte> bytes)
    {
        if(d.Kind is not (Kind.Real or Kind.DoublePrecision)||bytes.Length!=d.WireWidth)return null;
        bool real=d.Kind==Kind.Real;ulong bits=real?BinaryPrimitives.ReadUInt32BigEndian(bytes):BinaryPrimitives.ReadUInt64BigEndian(bytes);
        int fractionBits=real?23:52,exponentBits=real?8:11;uint exponentMask=(uint)((1<<exponentBits)-1);
        bool negative=(bits&(1UL<<(fractionBits+exponentBits)))!=0;
        uint exponent=(uint)(bits>>fractionBits)&exponentMask;ulong fraction=bits&((1UL<<fractionBits)-1);
        var valueClass=exponent==exponentMask?
            fraction==0?(negative?FloatingClass.NegativeInfinity:FloatingClass.PositiveInfinity):
                (fraction&(1UL<<(fractionBits-1)))!=0?FloatingClass.QuietNaN:FloatingClass.SignalingNaN:
            exponent==0?fraction==0?(negative?FloatingClass.NegativeZero:FloatingClass.PositiveZero):FloatingClass.Subnormal:
            FloatingClass.Normal;
        // Do not construct float/double: this classification preserves the
        // exact sign/payload bits of the observed send token, including NaNs.
        return new(d.Kind,valueClass,negative,bits,exponent,fraction);
    }
    private static long PrecisionUnit(int precision)
    {long value=1;for(int i=precision;i<6;i++)value*=10;return value;}
    internal static TimeWithZoneValue? DecodeTimeWithZone(Descriptor d,ReadOnlySpan<byte> bytes)=>Exact(d)?ReadTimeWithZone(d,bytes):null;
    private static TimeWithZoneValue? ReadTimeWithZone(Descriptor d,ReadOnlySpan<byte> bytes)
    {
        if(d.Kind!=Kind.TimeWithZone||bytes.Length!=12)return null;
        long micros=BinaryPrimitives.ReadInt64BigEndian(bytes);int zone=BinaryPrimitives.ReadInt32BigEndian(bytes[8..]);
        // Native zone is seconds west of Greenwich, not ISO sign or named
        // zone. 24:00 is legal. Do not merge equal UTC-equivalent offsets.
        if(micros<0||micros>MicrosPerDay||zone<=-57600||zone>=57600||micros%PrecisionUnit(d.EffectivePrecision!.Value)!=0)return null;
        return new(micros,zone);
    }
    internal static IntervalValue? DecodeInterval(Descriptor d,ReadOnlySpan<byte> bytes)=>Exact(d)?ReadInterval(d,bytes):null;
    private static IntervalValue? ReadInterval(Descriptor d,ReadOnlySpan<byte> bytes)
    {
        if(d.Kind!=Kind.Interval||bytes.Length!=16)return null;
        long micros=BinaryPrimitives.ReadInt64BigEndian(bytes);int day=BinaryPrimitives.ReadInt32BigEndian(bytes[8..]);int months=BinaryPrimitives.ReadInt32BigEndian(bytes[12..]);
        var kind=micros==long.MaxValue&&day==int.MaxValue&&months==int.MaxValue?IntervalClass.PositiveInfinity:
            micros==long.MinValue&&day==int.MinValue&&months==int.MinValue?IntervalClass.NegativeInfinity:IntervalClass.Finite;
        if(kind!=IntervalClass.Finite)return new(micros,day,months,kind);
        // PG17 truncates fields below the least significant permitted field;
        // higher-order components can remain nonzero (DAY may retain months).
        // Check only exact representability, never convert months to 30 days.
        var range=d.Range!.Value;
        bool rangeFits=range switch
        {
            IntervalRange.Year=>months%12==0&&day==0&&micros==0,
            IntervalRange.Month or IntervalRange.YearToMonth=>day==0&&micros==0,
            IntervalRange.Day=>micros==0,
            IntervalRange.Hour or IntervalRange.DayToHour=>micros%MicrosPerHour==0,
            IntervalRange.Minute or IntervalRange.DayToMinute or IntervalRange.HourToMinute=>micros%MicrosPerMinute==0,
            _=>true
        };
        return rangeFits&&micros%PrecisionUnit(d.EffectivePrecision!.Value)==0?new(micros,day,months,kind):null;
    }

    private sealed record Shape(Column Column,Descriptor? Extra,T.Declaration? Common,string TypeDigest);
    private static Shape ShapeOf(Column c)
    {
        if(c is null||c.Key is not {Kind:ObjectKind.Column,Parent:not null}||c.Ordinal<1||!Hash(c.NativeDefinitionSha256)||
            string.IsNullOrWhiteSpace(c.Key.Schema)||string.IsNullOrWhiteSpace(c.Key.Parent)||string.IsNullOrWhiteSpace(c.Key.Name))
            throw new PlanBlockedException("pg_additional_scalar_column","Exact native column identity required.");
        var extra=Describe(c.Native);var common=extra is null?T.Describe(c.Native):null;
        if(extra is null&&common is null)throw new PlanBlockedException("pg_additional_scalar_type","Unknown or unpinned native type/send representation.");
        return new(c,extra,common,extra?.Digest??common!.Digest);
    }
    private static void Append(Shape shape,NativeScalarValue? value,IncrementalHash hash,ref long bytes,long limit)
    {
        if(value is null||value.Scale is not null||value.Text is not null)throw new PlanBlockedException("pg_additional_scalar_value","Exact native bytes or NULL required.");
        ReadOnlySpan<byte> data;bool isNull=value.Kind==NativeScalarValueKind.Null;
        if(isNull)
        {
            if(!shape.Column.Nullable||!value.Bytes.IsDefault)throw new PlanBlockedException("pg_additional_scalar_value","NULL contradicts native column.");
            data=ReadOnlySpan<byte>.Empty;
        }
        else
        {
            if(value.Kind!=NativeScalarValueKind.NativeBytes||value.Bytes.IsDefault)throw new PlanBlockedException("pg_additional_scalar_value","Native binary send token required.");
            data=value.Bytes.AsSpan();var d=shape.Extra;
            if(d is not null)
            {
                bool valid=d.Kind switch
                {
                    Kind.Real or Kind.DoublePrecision=>ReadFloat(d,data) is not null,
                    Kind.TimeWithZone=>ReadTimeWithZone(d,data) is not null,
                    Kind.Interval=>ReadInterval(d,data) is not null,
                    _=>false
                };
                if(!valid)throw new PlanBlockedException("pg_additional_scalar_value","Malformed or out-of-domain additional native type token.");
            }
            // Already supported pinned broad scalars use the existing storage-
            // exact byte contract. No extra interpretation/coercion inferred.
        }
        Span<byte> header=stackalloc byte[5];header[0]=isNull?(byte)0:(byte)1;
        BinaryPrimitives.WriteInt32BigEndian(header[1..],data.Length);
        if(data.Length+5L>limit-bytes)throw new PlanBlockedException("pg_additional_scalar_bound","Complete native row witness exceeds explicit byte bound.");
        bytes+=data.Length+5L;hash.AppendData(header);hash.AppendData(data);
    }
    internal static RowWitness Capture(ImmutableArray<Column> columns,IEnumerable<ImmutableArray<NativeScalarValue>> rows,
        NativeScalarWitnessLimits? limits=null)
    {
        limits??=new();
        if(columns.IsDefaultOrEmpty||columns.Length>1024||rows is null||limits.MaxRows is <1 or >100000||limits.MaxBytes is <1 or >128L*1024*1024)
            throw new PlanBlockedException("pg_additional_scalar_bound","Explicit complete bounded native tuple required.");
        var shapes=columns.Select(ShapeOf).ToArray();var first=columns[0];var ordinals=columns.Select(c=>c.Ordinal).ToArray();
        if(columns.Any(c=>c.Key.Schema!=first.Key.Schema||c.Key.Parent!=first.Key.Parent)||columns.Select(c=>c.Key.Id).Distinct(StringComparer.Ordinal).Count()!=columns.Length||
            !ordinals.SequenceEqual(ordinals.Distinct().Order())||shapes.All(x=>x.Extra is null))
            throw new PlanBlockedException("pg_additional_scalar_scope","One ordered table tuple including an additional native type is required.");
        var semantic=H(new{Scope="pg_additional_binary_semantics_v1",Columns=shapes.Select(x=>new{x.Column.Key,x.Column.Ordinal,x.TypeDigest})});
        var shape=H(new{Scope="pg_additional_binary_shape_v1",semantic,Columns=shapes.Select(x=>x.Column)});
        var hashes=new List<string>();long bytes=0;
        foreach(var row in rows)
        {
            if(hashes.Count>=limits.MaxRows||row.IsDefault||row.Length!=columns.Length)
                throw new PlanBlockedException("pg_additional_scalar_bound","Incomplete, oversized or mismatched native row tuple.");
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for(int i=0;i<row.Length;i++)Append(shapes[i],row[i],hash,ref bytes,limits.MaxBytes);
            hashes.Add(Convert.ToHexString(hash.GetHashAndReset()));
        }
        hashes.Sort(StringComparer.Ordinal);
        return new(shape,semantic,H(new{semantic,Rows=hashes}),hashes.Count,bytes);
    }
    internal static bool SameValues(RowWitness? a,RowWitness? b)=>a is not null&&b is not null&&Hash(a.ShapeSha256)&&Hash(b.ShapeSha256)&&
        Hash(a.SemanticsSha256)&&Hash(a.ValueSha256)&&a.SemanticsSha256==b.SemanticsSha256&&a.ValueSha256==b.ValueSha256&&a.RowCount==b.RowCount&&a.ByteCount==b.ByteCount;
}
