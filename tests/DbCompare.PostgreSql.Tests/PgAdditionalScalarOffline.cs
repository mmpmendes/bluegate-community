using System.Buffers.Binary;
using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;

internal static class PgAdditionalScalarOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool yes,string label){if(!yes)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG additional scalar: "+label);}
        string H(string s)=>ModelJson.Hash(s);
        T.Observation O(uint oid,string name,int mod,string format,short length,bool by,string send)
            =>new(new(oid,"pg_catalog",name,mod,format,length,by,"p",0,0,null),100,"pg_catalog",send,oid,17,true,true,true,0,0);
        var real=O(700,"float4",-1,"real",4,true,"float4send");var dbl=O(701,"float8",-1,"double precision",8,true,"float8send");
        T.Observation Timetz(int p)=>O(1266,"timetz",p,p<0?"time with time zone":"time("+p+") with time zone",12,false,"timetz_send");
        T.Observation Interval(int mask,int precision,string format)=>O(1186,"interval",(mask<<16)|precision,format,16,false,"interval_send");
        var unbounded=O(1186,"interval",-1,"interval",16,false,"interval_send");
        var f4=A.Describe(real)!;var f8=A.Describe(dbl)!;
        Check(f4 is {Kind:A.Kind.Real,CanApply:false,WireWidth:4}&&f8 is {Kind:A.Kind.DoublePrecision,WireWidth:8},"fixed actual native real/double metadata");
        Check(A.Describe(real with{SendName="float8send"}) is null&&A.Describe(real with{SendOid=18000}) is null&&
            A.Describe(real with{Native=real.Native with{FormatType="float(24)"}}) is null&&A.Describe(real with{Dimensions=1}) is null,"wrong send/type alias/modifier refused");
        var floatCases=new (A.Descriptor,string,A.FloatingClass,bool)[]{
            (f4,"00000000",A.FloatingClass.PositiveZero,false),(f4,"80000000",A.FloatingClass.NegativeZero,true),
            (f4,"00000001",A.FloatingClass.Subnormal,false),(f4,"807fffff",A.FloatingClass.Subnormal,true),
            (f4,"3f800000",A.FloatingClass.Normal,false),(f4,"7f800000",A.FloatingClass.PositiveInfinity,false),
            (f4,"ff800000",A.FloatingClass.NegativeInfinity,true),(f4,"7fc00001",A.FloatingClass.QuietNaN,false),
            (f4,"ff800001",A.FloatingClass.SignalingNaN,true),
            (f8,"0000000000000000",A.FloatingClass.PositiveZero,false),(f8,"8000000000000000",A.FloatingClass.NegativeZero,true),
            (f8,"0000000000000001",A.FloatingClass.Subnormal,false),(f8,"3ff0000000000000",A.FloatingClass.Normal,false),
            (f8,"7ff0000000000000",A.FloatingClass.PositiveInfinity,false),(f8,"fff0000000000000",A.FloatingClass.NegativeInfinity,true),
            (f8,"7ff8000000000001",A.FloatingClass.QuietNaN,false),(f8,"fff0000000000001",A.FloatingClass.SignalingNaN,true)
        };
        foreach(var (shape,hex,kind,neg) in floatCases)
        {
            var bytes=Convert.FromHexString(hex);var v=A.DecodeFloat(shape,bytes);
            Check(v is not null&&v.Class==kind&&v.Negative==neg&&v.Bits==Convert.ToUInt64(hex,16),"exact supplied native IEEE bits "+hex);
        }
        Check(A.DecodeFloat(f4,Convert.FromHexString("7fc00001"))?.Fraction!=A.DecodeFloat(f4,Convert.FromHexString("7fc00002"))?.Fraction,
            "distinct NaN payload not canonicalized");
        Check(A.DecodeFloat(f4,new byte[8]) is null&&A.DecodeFloat(f8,new byte[4]) is null&&
            A.DecodeFloat(f4 with{WireWidth=8},new byte[8]) is null,"wrong native float widths or forged descriptor rejected");

        byte[] Time(long usecs,int zone){var b=new byte[12];BinaryPrimitives.WriteInt64BigEndian(b,usecs);BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(8),zone);return b;}
        var p3=A.Describe(Timetz(3))!;var tz=A.Describe(Timetz(-1))!;
        Check(p3 is {Kind:A.Kind.TimeWithZone,DeclaredPrecision:3,EffectivePrecision:3,WireWidth:12}&&tz.DeclaredPrecision is null&&tz.EffectivePrecision==6,
            "timetz explicit/default precision native identity");
        Check(A.Describe(Timetz(7)) is null&&A.Describe(Timetz(-2)) is null,"invalid timetz typmods rejected");
        Check(A.DecodeTimeWithZone(tz,Time(86400000000L,-57599)) is {LocalMicroseconds:86400000000L,SecondsWestOfUtc:-57599},
            "timetz 24:00 and east offset preserved precisely");
        Check(A.DecodeTimeWithZone(tz,Time(1,57599)) is {LocalMicroseconds:1,SecondsWestOfUtc:57599},"timetz west offset and microsecond");
        Check(A.DecodeTimeWithZone(tz,Time(86400000001L,0)) is null&&A.DecodeTimeWithZone(tz,Time(-1,0)) is null&&
            A.DecodeTimeWithZone(tz,Time(0,57600)) is null&&A.DecodeTimeWithZone(tz,Time(0,-57600)) is null,"timetz native time/offset bounds");
        Check(A.DecodeTimeWithZone(p3,Time(123000,-3600)) is not null&&A.DecodeTimeWithZone(p3,Time(123001,-3600)) is null,"timetz typmod representability");
        Check(A.DecodeTimeWithZone(tz,Time(3600000000,0))!=A.DecodeTimeWithZone(tz,Time(7200000000,-3600)),"no UTC-equivalent offset/time coercion");

        byte[] Iv(long us,int d,int m){var b=new byte[16];BinaryPrimitives.WriteInt64BigEndian(b,us);BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(8),d);BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(12),m);return b;}
        var all=A.Describe(unbounded)!;
        Check(all is {Kind:A.Kind.Interval,Range:A.IntervalRange.Full,DeclaredPrecision:null,EffectivePrecision:6,WireWidth:16},"unrestricted interval exact type shape");
        var rangeCases=new(int Mask,string Name,A.IntervalRange Range)[]{
            (4,"year",A.IntervalRange.Year),(2,"month",A.IntervalRange.Month),(8,"day",A.IntervalRange.Day),(1024,"hour",A.IntervalRange.Hour),
            (2048,"minute",A.IntervalRange.Minute),(4096,"second",A.IntervalRange.Second),(6,"year to month",A.IntervalRange.YearToMonth),
            (1032,"day to hour",A.IntervalRange.DayToHour),(3080,"day to minute",A.IntervalRange.DayToMinute),(7176,"day to second",A.IntervalRange.DayToSecond),
            (3072,"hour to minute",A.IntervalRange.HourToMinute),(7168,"hour to second",A.IntervalRange.HourToSecond),(6144,"minute to second",A.IntervalRange.MinuteToSecond)};
        foreach(var c in rangeCases)Check(A.Describe(Interval(c.Mask,65535,"interval "+c.Name))?.Range==c.Range,"all ordinary PG interval field masks "+c.Name);
        var year=A.Describe(Interval(4,65535,"interval year"))!;
        var day=A.Describe(Interval(8,65535,"interval day"))!;
        var hour=A.Describe(Interval(1032,65535,"interval day to hour"))!;
        var sec=A.Describe(Interval(7176,3,"interval day to second(3)"))!;
        Check(sec is {DeclaredPrecision:3,EffectivePrecision:3}&&A.Describe(Interval(32767,6,"interval(6)")) is not null,"explicit full/second precision preserved");
        Check(A.Describe(Interval(32767,65535,"interval")) is null&&A.Describe(Interval(3,65535,"interval")) is null&&
            A.Describe(Interval(4096,7,"interval second(7)")) is null&&A.Describe(Interval(4,3,"interval year(3)")) is null,
            "noncanonical/invalid interval declaration shapes closed");
        Check(A.DecodeInterval(all,Iv(-123456789,7,-2)) is {Class:A.IntervalClass.Finite,Months:-2,Days:7,Microseconds:-123456789},"interval mixed-sign components retained without conversion");
        Check(A.DecodeInterval(all,Iv(0,30,0))!=A.DecodeInterval(all,Iv(0,0,1)),"30 days and one month not equated by witness");
        Check(A.DecodeInterval(all,Iv(long.MaxValue,int.MaxValue,int.MaxValue)) is {Class:A.IntervalClass.PositiveInfinity}&&
            A.DecodeInterval(all,Iv(long.MinValue,int.MinValue,int.MinValue)) is {Class:A.IntervalClass.NegativeInfinity}&&
            A.DecodeInterval(all,Iv(long.MaxValue,1,2)) is {Class:A.IntervalClass.Finite},"only all native extrema sentinel represents interval infinity");
        Check(A.DecodeInterval(year,Iv(0,0,24)) is not null&&A.DecodeInterval(year,Iv(0,0,25)) is null&&A.DecodeInterval(year,Iv(0,1,24)) is null,
            "year granularity exact, not higher-order coercion");
        Check(A.DecodeInterval(day,Iv(0,9,7)) is {Months:7}&&A.DecodeInterval(day,Iv(1,9,7)) is null,"DAY may preserve higher month field but not time");
        Check(A.DecodeInterval(hour,Iv(-3600000000,5,7)) is not null&&A.DecodeInterval(hour,Iv(-3600000001,5,7)) is null,"hour truncation shape");
        Check(A.DecodeInterval(sec,Iv(-123000,5,7)) is not null&&A.DecodeInterval(sec,Iv(-123001,5,7)) is null&&
            A.DecodeInterval(sec,Iv(long.MaxValue,int.MaxValue,int.MaxValue)) is {Class:A.IntervalClass.PositiveInfinity},"interval fractional precision and special sentinel");
        Check(A.DecodeInterval(all,new byte[12]) is null&&A.DecodeTimeWithZone(tz,new byte[16]) is null,"binary token widths cannot transpose interval/timetz");

        var table=new ObjectKey(ObjectKind.Table,"lab","t");
        A.Column Col(string name,int ordinal,T.Observation n,bool nullable=true)=>new(new(ObjectKind.Column,table.Schema,name,table.Name),ordinal,n,nullable,H(name));
        var integer=O(23,"int4",-1,"integer",4,true,"int4send");
        ImmutableArray<A.Column> cols=[Col("a",1,integer),Col("f",2,real),Col("z",3,Timetz(-1)),Col("i",4,unbounded)];
        NativeScalarValue Cell(byte[] b)=>NativeScalarValue.NativeBytes(b.ToImmutableArray());
        ImmutableArray<ImmutableArray<NativeScalarValue>> rows=[[NativeScalarValue.Null,Cell(Convert.FromHexString("80000000")),Cell(Time(0,0)),Cell(Iv(0,0,1))],
            [Cell([0,0,0,1]),Cell(Convert.FromHexString("7fc00001")),Cell(Time(1,3600)),Cell(Iv(0,30,0))],
            [Cell([0,0,0,1]),Cell(Convert.FromHexString("7fc00001")),Cell(Time(1,3600)),Cell(Iv(0,30,0))]];
        var first=A.Capture(cols,rows);var again=A.Capture(cols,rows.Reverse());
        Check(first.RowCount==3&&!first.CanApply&&A.SameValues(first,again),"mixed pinned ordinary plus additional tuple, duplicates and NULL, order-independent");
        Check(!A.SameValues(first,A.Capture(cols,rows.RemoveAt(2)))&&!A.SameValues(first,A.Capture(cols,rows.SetItem(0,rows[0].SetItem(1,Cell([0,0,0,0]))))),
            "loss of duplicate or negative-zero bit detected");
        Check(!A.SameValues(first,A.Capture(cols,rows.SetItem(1,rows[1].SetItem(1,Cell(Convert.FromHexString("7fc00002")))))),"NaN payload bit drift detected");
        Check(!A.SameValues(first,A.Capture(cols,rows.SetItem(0,rows[0].SetItem(3,Cell(Iv(0,30,0)))))),"interval component drift detected despite approximate equality");
        Check(A.SameValues(first,A.Capture(cols.SetItem(1,cols[1] with{Nullable=false,NativeDefinitionSha256=H("new att")}),rows)),"same native type exact binary values across legal nullability metadata change");
        Check(!A.SameValues(first,A.Capture(cols.SetItem(2,cols[2] with{Native=Timetz(6)}),rows)),"implicit and explicit typmod not coerced");
        void Reject(Action action,string label){try{action();Check(false,label);}catch(PlanBlockedException){Check(true,label);}}
        Reject(()=>A.Capture(cols,rows.SetItem(0,rows[0].SetItem(2,Cell(Time(0,57600))))),"malformed native token rejected");
        Reject(()=>A.Capture(cols,rows.SetItem(0,rows[0].SetItem(1,NativeScalarValue.Integer(0)))),"no CLR/text value coercion");
        Reject(()=>A.Capture(cols,rows,new NativeScalarWitnessLimits(2,1000)),"strict row budget no sampling");
        Reject(()=>A.Capture(cols,rows,new NativeScalarWitnessLimits(100,5)),"strict byte budget no truncation");
        Reject(()=>A.Capture(cols.SetItem(0,cols[0] with{Nullable=false}),rows),"NULL incompatible with declared column");
        Console.WriteLine("PG additional scalar native descriptor checks: "+passed);return 0;
    }
}
