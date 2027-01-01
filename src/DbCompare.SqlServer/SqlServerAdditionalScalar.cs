using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Data.SqlTypes;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Provider-local closed F1-03 scalar vocabulary, not a widening/conversion
// policy. Core intentionally does not equate SQL legacy/approximate types
// with other engines. MAX already has a Core shape; native codepage, type
// IDs, storage widths and exact complete witnesses remain provider-specific.
internal static class SqlServerAdditionalScalar
{
    internal enum Kind { Real,Float53,Money,SmallMoney,DateTime,SmallDateTime,VarCharMax,NVarCharMax,VarBinaryMax }
    internal enum Representation { NativeStorageBytes,Ieee754Bits,MoneyScaledInteger,LegacyNativeChronons,MaxCompleteBytes }
    internal sealed record Shape(ObjectKey Key,int Ordinal,Kind Kind,int SystemTypeId,int CatalogBytes,int Precision,int Scale,
        bool Nullable,string? Collation,NativeScalarSpec? MaxSpec,string NativeDefinitionSha256)
    {
        internal bool CanApply=>false;
        internal bool IsMax=>CatalogBytes==-1;
        // Native SQL length domain (not our bounded witness policy).
        internal long MaximumNativeBytes=>Kind switch
        {
            Kind.VarCharMax or Kind.VarBinaryMax=>int.MaxValue,
            Kind.NVarCharMax=>int.MaxValue-1L,
            _=>CatalogBytes
        };
        internal long? MaximumDeclaredUnicodeUnits=>Kind==Kind.NVarCharMax?(int.MaxValue-1L)/2:null;
    }
    // Independent native sys.columns and COLLATIONPROPERTY observation, not
    // values inferred from type names or authored FLOAT(n) syntax.
    internal sealed record NativeMetadata(int MajorVersion,int ColumnId,int SystemTypeId,int UserTypeId,int MaxLength,
        int Precision,int Scale,bool Nullable,string? Collation,int? CodePage);
    internal sealed record Bound(Shape Shape,NativeMetadata Native,Representation Representation,string ProjectionSha256)
    {
        internal bool CanApply=>false;
    }
    // NativeLength is the independently observed DATALENGTH of the *original*
    // cell. A short prefix with a larger DATALENGTH is not a complete witness.
    // Typed modes retain independent native units, not inferred conversions.
    internal sealed record Cell(bool IsNull,long? NativeLength=null,ImmutableArray<byte> Bytes=default,long? ScaledMoney=null,
        int? NativeDays=null,int? NativeUnits=null)
    {
        internal static Cell Null=>new(true);
        internal static Cell Raw(long length,ImmutableArray<byte> data)=>new(false,length,data);
        internal static Cell Money(long length,long unscaled)=>new(false,length,ScaledMoney:unscaled);
        internal static Cell Chronons(long length,int days,int units)=>new(false,length,NativeDays:days,NativeUnits:units);
    }
    internal sealed record Limits(int Rows=10000,long Bytes=8L*1024*1024);
    internal sealed record Witness(string ShapeSha256,string RowsSha256,int Rows,long Bytes)
    { internal bool CanApply=>false; }

    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Num(JsonObject n,string key,out int value){value=0;return n[key] is JsonValue v&&v.TryGetValue<int>(out value);}
    private static bool Bool(JsonObject n,string key,out bool value){value=false;return n[key] is JsonValue v&&v.TryGetValue<bool>(out value);}
    private static bool Name(string? s)
    {
        if(string.IsNullOrWhiteSpace(s)||s.Length>128||s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029'))return false;
        try{_=new UTF8Encoding(false,true).GetByteCount(s);return true;}
        catch(EncoderFallbackException){return false;}
    }
    private static bool TextMax(Kind k)=>k is Kind.VarCharMax or Kind.NVarCharMax;
    private static bool IsMax(Kind k)=>TextMax(k)||k==Kind.VarBinaryMax;
    private static bool Mode(Kind k,Representation m)=>m switch
    {
        Representation.NativeStorageBytes=>!IsMax(k),
        Representation.Ieee754Bits=>k is Kind.Real or Kind.Float53,
        Representation.MoneyScaledInteger=>k is Kind.Money or Kind.SmallMoney,
        Representation.LegacyNativeChronons=>k is Kind.DateTime or Kind.SmallDateTime,
        Representation.MaxCompleteBytes=>IsMax(k),
        _=>false
    };

    internal static Shape? Describe(CatalogObject column)
    {
        try
        {
            if(column.Key.Kind!=ObjectKind.Column||column.Key.Parent is not {} table||!Name(table)||!Name(column.Key.Schema)||!Name(column.Key.Name)||
                !column.Supported||!column.Dependencies.SequenceEqual([new ObjectKey(ObjectKind.Table,column.Key.Schema,table).Id])||
                JsonNode.Parse(column.Definition) is not JsonObject c||!SqlServerNullabilityExport.OrdinaryColumn(c)||
                S(c,"name")!=column.Key.Name||S(c,"typeSchema")!="sys"||!Num(c,"ordinal",out int ordinal)||ordinal<1||
                !Num(c,"max_length",out int length)||!Num(c,"precision",out int precision)||!Num(c,"scale",out int scale)||
                !Bool(c,"is_nullable",out bool nullable)||!c.ContainsKey("collation_name"))return null;
            // SQL Server normalizes the FLOAT(n) groups to native storage
            // precision. No inference of original n or authored REAL alias.
            var metadata=S(c,"typeName") switch
            {
                "real"=>(Kind.Real,59,4,24,0),
                "float"=>(Kind.Float53,62,8,53,0),
                "money"=>(Kind.Money,60,8,19,4),
                "smallmoney"=>(Kind.SmallMoney,122,4,10,4),
                "datetime"=>(Kind.DateTime,61,8,23,3),
                "smalldatetime"=>(Kind.SmallDateTime,58,4,16,0),
                "varchar"=>(Kind.VarCharMax,167,-1,0,0),
                "nvarchar"=>(Kind.NVarCharMax,231,-1,0,0),
                "varbinary"=>(Kind.VarBinaryMax,165,-1,0,0),
                _=>((Kind)(-1),0,0,0,0)
            };
            var (kind,id,expectedLength,expectedPrecision,expectedScale)=metadata;
            if(id==0||length!=expectedLength||precision!=expectedPrecision||scale!=expectedScale)return null;
            var collation=S(c,"collation_name");
            if(TextMax(kind))
            {
                if(!Name(collation)||!Regex.IsMatch(collation!,@"\A[A-Za-z0-9_]+\z",RegexOptions.CultureInvariant))return null;
            }
            else if(c["collation_name"] is not null)return null;
            NativeScalarSpec? max=null;
            if(IsMax(kind))
            {
                if(!Bool(c,"is_ansi_padded",out var padded)||!padded)return null;
                var maxKind=kind switch{Kind.VarCharMax=>NativeScalarKind.VarChar,Kind.NVarCharMax=>NativeScalarKind.NVarChar,_=>NativeScalarKind.VarBinary};
                max=NativeScalarContract.Validate(new(Engine.SqlServer,maxKind,Unbounded:true,Collation:collation is null?null:new("",collation)));
            }
            return new(column.Key,ordinal,kind,id,length,precision,scale,nullable,collation,max,ModelJson.Hash(column.Definition));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return null;}
    }

    private static bool ValidShape(Shape s)
    {
        if(s.Key is not {Kind:ObjectKind.Column,Parent:not null}||!Name(s.Key.Schema)||!Name(s.Key.Parent)||!Name(s.Key.Name)||s.Ordinal<1||
            !NativeScalarContract.IsDigest(s.NativeDefinitionSha256))return false;
        var expected=s.Kind switch
        {
            Kind.Real=>(59,4,24,0),Kind.Float53=>(62,8,53,0),Kind.Money=>(60,8,19,4),Kind.SmallMoney=>(122,4,10,4),
            Kind.DateTime=>(61,8,23,3),Kind.SmallDateTime=>(58,4,16,0),Kind.VarCharMax=>(167,-1,0,0),
            Kind.NVarCharMax=>(231,-1,0,0),Kind.VarBinaryMax=>(165,-1,0,0),_=>(0,0,0,0)
        };
        if(expected.Item1==0||(s.SystemTypeId,s.CatalogBytes,s.Precision,s.Scale)!=expected||
            (TextMax(s.Kind)?!Name(s.Collation)||!Regex.IsMatch(s.Collation!,@"\A[A-Za-z0-9_]+\z",RegexOptions.CultureInvariant):s.Collation is not null))return false;
        if(!IsMax(s.Kind))return s.MaxSpec is null;
        var native=s.Kind switch{Kind.VarCharMax=>NativeScalarKind.VarChar,Kind.NVarCharMax=>NativeScalarKind.NVarChar,_=>NativeScalarKind.VarBinary};
        return s.MaxSpec==new NativeScalarSpec(Engine.SqlServer,native,Unbounded:true,Collation:s.Collation is null?null:new("",s.Collation));
    }

    internal static Bound? Bind(Shape s,NativeMetadata actual,Representation mode,string projectionSha256)
    {
        if(s is null||actual is null||!ValidShape(s)||!Enum.IsDefined(mode)||!Mode(s.Kind,mode)||
            !NativeScalarContract.IsDigest(s.NativeDefinitionSha256)||!NativeScalarContract.IsDigest(projectionSha256)||
            actual.MajorVersion!=16||actual.ColumnId!=s.Ordinal||actual.SystemTypeId!=s.SystemTypeId||actual.UserTypeId!=s.SystemTypeId||
            actual.MaxLength!=s.CatalogBytes||actual.Precision!=s.Precision||actual.Scale!=s.Scale||actual.Nullable!=s.Nullable||actual.Collation!=s.Collation)return null;
        // Non-national MAX requires an actual observed positive native
        // codepage, never infer from collation spelling. Unicode remains
        // native UTF-16LE, including Unicode-only collations with codepage 0.
        if(s.Kind==Kind.VarCharMax?actual.CodePage is not (>0 and <=65535):
            s.Kind==Kind.NVarCharMax?actual.CodePage is null or <0 or >65535:actual.CodePage is not null)return null;
        return new(s,actual,mode,projectionSha256);
    }

    // Canonical type declaration for this observed scope. Never used by a
    // product exporter here. No implicit conversion or widening rule.
    internal static string? Declaration(Shape s)
    {
        if(s is null||!ValidShape(s))return null;
        return s.Kind switch
        {
            Kind.Real=>"real",Kind.Float53=>"float(53)",Kind.Money=>"money",Kind.SmallMoney=>"smallmoney",
            Kind.DateTime=>"datetime",Kind.SmallDateTime=>"smalldatetime",
            Kind.VarCharMax=>"varchar(max) COLLATE "+s.Collation,Kind.NVarCharMax=>"nvarchar(max) COLLATE "+s.Collation,
            Kind.VarBinaryMax=>"varbinary(max)",_=>null
        };
    }

    // Independent typed native getter witness for actual IEEE bits; this is
    // not an interpretation of CONVERT(varbinary, ...) storage ordering.
    internal static Cell Ieee(float native)
    {
        var bytes=new byte[4];BinaryPrimitives.WriteInt32BigEndian(bytes,BitConverter.SingleToInt32Bits(native));return Cell.Raw(4,bytes.ToImmutableArray());
    }
    internal static Cell Ieee(double native)
    {
        var bytes=new byte[8];BinaryPrimitives.WriteInt64BigEndian(bytes,BitConverter.DoubleToInt64Bits(native));return Cell.Raw(8,bytes.ToImmutableArray());
    }
    internal static Cell? Money(SqlMoney native,Kind kind)
    {
        if(native.IsNull)return Cell.Null;
        if(kind is not(Kind.Money or Kind.SmallMoney))return null;
        // CLR decimal can exactly hold the native 19-digit fixed-money domain.
        // No rounding/implicit conversion from arbitrary approximate numeric.
        var value=native.Value*10000m;
        if(decimal.Truncate(value)!=value||value<long.MinValue||value>long.MaxValue||
            kind==Kind.SmallMoney&&(value<int.MinValue||value>int.MaxValue))return null;
        return Cell.Money(kind==Kind.Money?8:4,(long)value);
    }
    internal static bool LegacyRange(Kind kind,int days,int units)=>kind switch
    {
        // Native datetime chronons = signed days from 1900-01-01 and 1/300
        // second ticks. smalldatetime = unsigned days and whole minutes.
        // These are *observed stored units*. Input date string rounding,
        // CLR DateTime millisecond reconstruction, UTC conversion and
        // native binary byte order are not inferred.
        Kind.DateTime=>days>=new DateOnly(1753,1,1).DayNumber-new DateOnly(1900,1,1).DayNumber&&
            days<=new DateOnly(9999,12,31).DayNumber-new DateOnly(1900,1,1).DayNumber&&units is >=0 and <25920000,
        Kind.SmallDateTime=>days is >=0 and <=65535&&units is >=0 and <1440,
        _=>false
    };

    private static PlanBlockedException Block(string code)=>new(code,"Exact complete SQL native scalar witness unavailable.");
    private static bool Bare(Cell cell)=>cell.ScaledMoney is null&&cell.NativeDays is null&&cell.NativeUnits is null;
    private static ReadOnlySpan<byte> Bytes(Bound column,Cell cell)
    {
        var s=column.Shape;
        if(!Bare(cell)||cell.Bytes.IsDefault||cell.NativeLength!=cell.Bytes.Length||cell.NativeLength>s.MaximumNativeBytes||
            (column.Representation!=Representation.MaxCompleteBytes&&cell.NativeLength!=s.CatalogBytes)||
            s.Kind==Kind.NVarCharMax&&cell.Bytes.Length%2!=0)throw Block("sql_native_complete_bytes");
        // Exact raw UTF-16 units include unpaired ones if the native value has
        // them. No string decode/re-encode or codepage transformation here.
        return cell.Bytes.AsSpan();
    }

    private static void Encode(Bound column,Cell cell,IncrementalHash hash,ref long budget,long limit)
    {
        if(cell is null)throw Block("sql_native_cell");
        // Fixed per-cell representation, explicit null marker and length
        // prevent collisions between null/empty, adjacent tuple members and
        // two projections of a scalar. Hash only complete payload bytes.
        Span<byte> prefix=stackalloc byte[10];
        prefix[0]=(byte)column.Representation;prefix[1]=cell.IsNull?(byte)0:(byte)1;
        if(cell.IsNull)
        {
            if(!column.Shape.Nullable||cell.NativeLength is not null||!cell.Bytes.IsDefault||!Bare(cell))throw Block("sql_native_null");
            if(10L>limit-budget)throw Block("sql_native_witness_bound");
            BinaryPrimitives.WriteInt64BigEndian(prefix[2..],0);budget+=10;hash.AppendData(prefix);return;
        }
        // Check actual native DATALENGTH before processing/allocating any
        // payload; an over-budget MAX is rejected, not sampled/truncated.
        if(cell.NativeLength is not long length||length<0||length>column.Shape.MaximumNativeBytes||length>limit-budget-10)
            throw Block("sql_native_witness_bound");
        Span<byte> typed=stackalloc byte[8];
        scoped ReadOnlySpan<byte> payload;
        switch(column.Representation)
        {
            case Representation.NativeStorageBytes:
            case Representation.MaxCompleteBytes:
                payload=Bytes(column,cell);break;
            case Representation.Ieee754Bits:
                payload=Bytes(column,cell);
                // SQL Server's first ordinary finite domain. Preserve the
                // exact sign-of-zero and subnormal bits that were observed;
                // never infer that an engine accepted user NaN/infinity.
                bool finite=column.Shape.Kind==Kind.Real?
                    float.IsFinite(BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(payload))):
                    double.IsFinite(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(payload)));
                if(!finite)throw Block("sql_native_ieee_nonfinite");
                break;
            case Representation.MoneyScaledInteger:
                if(length!=column.Shape.CatalogBytes||!cell.Bytes.IsDefault||cell.NativeDays is not null||cell.NativeUnits is not null||
                    cell.ScaledMoney is not long money||column.Shape.Kind==Kind.SmallMoney&&(money<int.MinValue||money>int.MaxValue))
                    throw Block("sql_native_money");
                if(column.Shape.Kind==Kind.SmallMoney){BinaryPrimitives.WriteInt32BigEndian(typed,(int)money);payload=typed[..4];}
                else{BinaryPrimitives.WriteInt64BigEndian(typed,money);payload=typed;}
                break;
            case Representation.LegacyNativeChronons:
                if(length!=column.Shape.CatalogBytes||!cell.Bytes.IsDefault||cell.ScaledMoney is not null||
                    cell.NativeDays is not int days||cell.NativeUnits is not int units||!LegacyRange(column.Shape.Kind,days,units))
                    throw Block("sql_native_legacy_time");
                if(column.Shape.Kind==Kind.SmallDateTime)
                {BinaryPrimitives.WriteUInt16BigEndian(typed,(ushort)days);BinaryPrimitives.WriteUInt16BigEndian(typed[2..],(ushort)units);payload=typed[..4];}
                else{BinaryPrimitives.WriteInt32BigEndian(typed,days);BinaryPrimitives.WriteInt32BigEndian(typed[4..],units);payload=typed;}
                break;
            default:throw Block("sql_native_projection");
        }
        if(payload.Length!=length||payload.Length+10L>limit-budget)throw Block("sql_native_witness_bound");
        BinaryPrimitives.WriteInt64BigEndian(prefix[2..],length);
        budget+=payload.Length+10L;hash.AppendData(prefix);hash.AppendData(payload);
    }

    internal static Witness? Capture(ImmutableArray<Bound> columns,IEnumerable<ImmutableArray<Cell>> rows,Limits? limits=null)
    {
        try
        {
            limits??=new();
            if(columns.IsDefaultOrEmpty||columns.Length>1024||rows is null||limits.Rows is <1 or >10000||limits.Bytes is <1 or >8L*1024*1024||
                columns.Any(c=>c is null||Bind(c.Shape,c.Native,c.Representation,c.ProjectionSha256)is null)||
                columns.Select(c=>c.Shape.Key.Id).Distinct(StringComparer.Ordinal).Count()!=columns.Length||
                !columns.Select(c=>c.Shape.Ordinal).SequenceEqual(columns.Select(c=>c.Shape.Ordinal).Distinct().Order())||
                columns.Any(c=>c.Shape.Key.Schema!=columns[0].Shape.Key.Schema||c.Shape.Key.Parent!=columns[0].Shape.Key.Parent))return null;
            // Same exact observed native shape/projection only. No equivalence
            // of SQL float with PG float, REAL with FLOAT(53), money with
            // decimal, or legacy datetime with datetime2 by accident.
            var shape=ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_additional_native_shape_v1",columns}));
            var hashes=new List<string>();long bytes=0;
            foreach(var row in rows)
            {
                if(hashes.Count>=limits.Rows||row.IsDefault||row.Length!=columns.Length)return null;
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for(int i=0;i<row.Length;i++)Encode(columns[i],row[i],hash,ref bytes,limits.Bytes);
                hashes.Add(Convert.ToHexString(hash.GetHashAndReset()));
            }
            hashes.Sort(StringComparer.Ordinal);
            return new(shape,ModelJson.Hash(ModelJson.Serialize(new{shape,rows=hashes})),hashes.Count,bytes);
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or OverflowException){return null;}
    }
    internal static bool SameExact(Witness? a,Witness? b)=>a is not null&&b is not null&&NativeScalarContract.IsDigest(a.ShapeSha256)&&
        NativeScalarContract.IsDigest(a.RowsSha256)&&a.ShapeSha256==b.ShapeSha256&&a.RowsSha256==b.RowsSha256&&a.Rows==b.Rows&&a.Bytes==b.Bytes;
}
