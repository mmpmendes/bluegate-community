using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;

namespace DbCompare.PostgreSql;

// Closed normalized default literal contract. PostgreSQL 17 little-endian
// CONST representation only. No expression SQL is evaluated or replayed.
// Native observation must independently verify the exact binary-send token.
internal static class PostgreSqlBroadDefaultLiteral
{
    internal sealed record Literal(NativeScalarSpec Type,string Sql,string BinaryHex,string Digest)
    {internal bool CanApply=>false;}
    internal sealed record NativeDefault(long Oid,string RawTree,string DeparsedExpression,string IndependentBinaryHex,string NativeEvidenceSha256,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? BoundedCharacterCoercionEvidenceSha256=null);
    internal sealed record BoundDefault(NativeDefault Native,Literal Value,string Digest)
    {internal bool CanApply=>false;}
    internal sealed record NativeMissing(bool Present,ImmutableArray<byte> ArraySend,string NativeEvidenceSha256);
    internal sealed record Missing(bool Present,string? BinaryHex,string RawSha256);
    private static readonly UTF8Encoding Utf8=new(false,true);
    private static readonly Regex ConstTree=new(@"\A\{CONST :consttype ([0-9]+) :consttypmod (-?[0-9]+) :constcollid ([0-9]+) :constlen (-?[0-9]+) :constbyval (true|false) :constisnull false :location (-?[0-9]+) :constvalue ([0-9]+) \[ ((?:-?[0-9]+ )+)\]\}\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static string H(object v)=>ModelJson.Hash(ModelJson.Serialize(v));
    private static string Hex(ReadOnlySpan<byte> value)=>Convert.ToHexString(value).ToLowerInvariant();
    private static bool I(string text,out int value)=>int.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out value)&&value.ToString(CultureInfo.InvariantCulture)==text;
    private static string N(long n)=>n.ToString(CultureInfo.InvariantCulture);
    private static string Quote(string value)
    {
        var b=new StringBuilder("E'");
        foreach(var ch in value)
        {
            if(ch=='\0')throw new ArgumentException("NUL is not a PostgreSQL text value");
            if(ch=='\'')b.Append("''");else if(ch=='\\')b.Append("\\\\");
            else if(ch=='\n')b.Append("\\n");else if(ch=='\r')b.Append("\\r");else if(ch=='\t')b.Append("\\t");
            else if(ch is <' ' or '\x7f')b.Append("\\x").Append(((int)ch).ToString("x2",CultureInfo.InvariantCulture));
            else b.Append(ch);
        }
        return b.Append('\'').ToString();
    }
    internal static byte[]? Datum(T.Observation type,string raw)
    {
        if(raw is null||raw.Length is <1 or >65536)return null;
        var m=ConstTree.Match(raw);if(!m.Success)return null;
        var g=m.Groups;var n=type.Native;
        if(!I(g[1].Value,out int oid)||oid!=n.Oid||!I(g[2].Value,out int typmod)||(typmod!=-1&&typmod!=n.Typmod)||
            !I(g[3].Value,out int coll)||coll!=n.AttributeCollationOid||!I(g[4].Value,out int len)||len!=n.Length||
            (g[5].Value=="true")!=n.ByValue||!I(g[6].Value,out _)||!I(g[7].Value,out int declared)||declared is <1 or >8192)return null;
        var parts=g[8].Value.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(n.ByValue?(declared!=len||parts.Length!=declared&&parts.Length!=8):(parts.Length!=declared||len>0&&declared!=len))return null;
        var datum=new byte[parts.Length];for(int i=0;i<parts.Length;i++)
        {if(!I(parts[i],out int value)||value is <-128 or >255)return null;datum[i]=unchecked((byte)value);}
        if(n.ByValue)
        {
            if(len is not(1 or 2 or 4 or 8))return null;
            var pad=datum.AsSpan(len);
            bool zero=true,ones=true;foreach(byte b in pad){zero&=b==0;ones&=b==255;}
            if(!zero&&!(ones&&(datum[len-1]&128)!=0))return null;
            return datum[..len];
        }
        return datum;
    }
    private static byte[]? Varlena(byte[] datum)
    {
        if(datum.Length<1)return null;
        // 1-byte short header (not external) or 4-byte uncompressed native
        // little-endian header. Compressed/external/unknown representations
        // cannot be treated as a literal by guessing.
        if((datum[0]&1)!=0)
            return datum[0]!=1&&(datum[0]>>1)==datum.Length?datum[1..]:null;
        if(datum.Length<4)return null;
        uint header=BinaryPrimitives.ReadUInt32LittleEndian(datum);
        return (header&3)==0&&(header>>2)==datum.Length?datum[4..]:null;
    }
    private static (string Decimal,byte[] Wire,string Unscaled,int Scale)? Numeric(byte[] bytes)
    {
        if(bytes.Length<2)return null;
        var header=BinaryPrimitives.ReadUInt16LittleEndian(bytes);int sign,weight,scale,offset;
        if((header&0xC000)==0x8000)
        {sign=(header&0x2000)!=0?0x4000:0;scale=(header&0x1F80)>>7;weight=header&0x3F;if((header&0x40)!=0)weight-=64;offset=2;}
        else if((header&0xC000) is 0 or 0x4000)
        {
            if(bytes.Length<4)return null;sign=header&0xC000;scale=header&0x3FFF;weight=BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(2));offset=4;
        }
        else return null; // NaN and infinity separate native recortes.
        if(scale>1000||weight is <-1000 or >1000||(bytes.Length-offset)%2!=0)return null;
        int count=(bytes.Length-offset)/2;if(count>1000)return null;
        var digits=new ushort[count];for(int i=0;i<count;i++){digits[i]=BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset+i*2));if(digits[i]>9999)return null;}
        if(count>0&&(digits[0]==0||digits[^1]==0)||count==0&&(sign!=0||weight!=0))return null;
        int At(int exp){int i=weight-exp;return i>=0&&i<count?digits[i]:0;}
        var whole=new StringBuilder();
        for(int i=Math.Max(weight,0);i>=0;i--)whole.Append(At(i).ToString(i==Math.Max(weight,0)?"0":"D4",CultureInfo.InvariantCulture));
        var fraction=new StringBuilder();
        int groups=(scale+3)/4;for(int i=1;i<=Math.Max(groups,count-weight-1);i++)fraction.Append(At(-i).ToString("D4",CultureInfo.InvariantCulture));
        while(fraction.Length<scale)fraction.Append('0');
        if(fraction.ToString().Skip(scale).Any(c=>c!='0'))return null;
        var frac=fraction.ToString(0,scale);var decimalText=(sign!=0?"-":"")+whole+(scale==0?"":"."+frac);
        var unscaled=(whole.ToString()+frac).TrimStart('0');if(unscaled=="")unscaled="0";else if(sign!=0)unscaled="-"+unscaled;
        var wire=new byte[8+count*2];BinaryPrimitives.WriteInt16BigEndian(wire,checked((short)count));BinaryPrimitives.WriteInt16BigEndian(wire.AsSpan(2),checked((short)weight));
        BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(4),(ushort)sign);BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(6),(ushort)scale);
        for(int i=0;i<count;i++)BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(8+i*2),digits[i]);
        return(decimalText,wire,unscaled,scale);
    }
    private static bool TypedValueFits(NativeScalarSpec spec,NativeScalarValue value)
    {
        var c=new NativeScalarColumn(new(ObjectKind.Column,"public","value","native_literal"),1,spec,false,new string('a',64));
        try{_=NativeScalarWitness.Capture([c],new[]{ImmutableArray.Create(value)});return true;}catch(PlanBlockedException){return false;}
    }

    // A candidate is derived from raw bytes, not from a pretty-printed
    // expression. The caller still must independently bind native send bytes.
    internal static Literal? Normalize(T.Observation type,string raw)
    {
        try
        {
            var decl=T.Describe(type);var datum=Datum(type,raw);if(decl is null||datum is null)return null;
            var spec=decl.Type;byte[] wire;string text;
            if(NativeScalarContract.IsInteger(spec.Kind))
            {
                long value=datum.Length switch{2=>BinaryPrimitives.ReadInt16LittleEndian(datum),4=>BinaryPrimitives.ReadInt32LittleEndian(datum),8=>BinaryPrimitives.ReadInt64LittleEndian(datum),_=>throw new ArgumentException()};
                if(!TypedValueFits(spec,NativeScalarValue.Integer(value)))return null;
                wire=datum.Reverse().ToArray();text=N(value);
            }
            else if(spec.Kind==NativeScalarKind.Boolean)
            {
                if(datum.Length!=1||datum[0]>1)return null;wire=datum;text=datum[0]==1?"true":"false";
            }
            else if(spec.Kind==NativeScalarKind.Uuid)
            {
                if(datum.Length!=16)return null;wire=datum;text=Quote(new Guid(datum,bigEndian:true).ToString("D"));
            }
            else if(spec.Kind==NativeScalarKind.Bytea)
            {
                if(Varlena(datum) is not {} bytes)return null;wire=bytes;text=Quote("\\x"+Hex(bytes));
            }
            else if(NativeScalarContract.IsText(spec.Kind))
            {
                if(Varlena(datum) is not {} bytes)return null;var decoded=Utf8.GetString(bytes);
                if(decoded.Contains('\0')||!TypedValueFits(spec,NativeScalarValue.NativeBytes(bytes.ToImmutableArray()))||
                    spec.Kind==NativeScalarKind.Char&&decoded.EnumerateRunes().Count()!=spec.Length)return null;
                wire=bytes;text=Quote(decoded);
            }
            else if(spec.Kind==NativeScalarKind.Numeric)
            {
                if(Varlena(datum) is not {} bytes||Numeric(bytes) is not {} number||
                    !spec.Unbounded&&!TypedValueFits(spec,NativeScalarValue.ExactNumeric(number.Unscaled,number.Scale)))return null;
                wire=number.Wire;text=Quote(number.Decimal);
            }
            else if(spec.Kind==NativeScalarKind.Date)
            {
                if(datum.Length!=4)return null;var days=BinaryPrimitives.ReadInt32LittleEndian(datum);
                var date=new DateOnly(2000,1,1).AddDays(days).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                wire=datum.Reverse().ToArray();text=Quote(date);
            }
            else if(spec.Kind is NativeScalarKind.Time or NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz)
            {
                if(datum.Length!=8)return null;var micros=BinaryPrimitives.ReadInt64LittleEndian(datum);var ticks=checked(micros*10);string canonical;
                if(spec.Kind==NativeScalarKind.Time)
                {
                    if(micros is <0 or >=86400000000L)return null;
                    canonical=new TimeOnly(ticks).ToString("HH:mm:ss.fffffff",CultureInfo.InvariantCulture);text=Quote(canonical[..^1]);
                }
                else
                {
                    canonical=new DateTime(2000,1,1).AddTicks(ticks).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff",CultureInfo.InvariantCulture)+(spec.Kind==NativeScalarKind.TimestampTz?"Z":"");
                    text=Quote(spec.Kind==NativeScalarKind.TimestampTz?canonical[..^2]+"+00":canonical[..^1]);
                }
                if(!TypedValueFits(spec,new NativeScalarValue(NativeScalarValueKind.Temporal,canonical)))return null;
                wire=datum.Reverse().ToArray();
            }
            else return null;
            var sql=text+"::"+decl.Sql;var binary=Hex(wire);
            return new(spec,sql,binary,H(new{Scope="pg_broad_default_literal_v1",decl.Digest,Sql=sql,Binary=binary}));
        }
        catch(Exception e) when(e is ArgumentException or OverflowException or InvalidOperationException or PlanBlockedException){return null;}
    }

    internal sealed record BoundedCharacterIdentity(uint FunctionOid,string Name);
    internal static BoundedCharacterIdentity? BoundedCharacterCoercionIdentity(T.Observation type)=>T.Describe(type) is {Type.Kind:NativeScalarKind.Char,Type.Length:>0}&&type.Native.Oid==1042?new(668,"bpchar"):
        T.Describe(type) is {Type.Kind:NativeScalarKind.VarChar,Type.Length:>0,Type.Unbounded:false}&&type.Native.Oid==1043?new(669,"varchar"):null;
    // Exact 17.12 native FUNCEXPR envelope, three direct immutable CONSTs.
    // Fixed-width text must already be fully padded, and varchar must fit as
    // is; normalize the first raw datum through the unchanged scalar contract.
    // No alternative node, function, location, nested coercion or typmod.
    private static readonly Regex BoundedCharacterTree=new(@"\A\{FUNCEXPR :funcid (668|669) :funcresulttype (1042|1043) :funcretset false :funcvariadic false :funcformat 1 :funccollid 100 :inputcollid 100 :args \((\{CONST [^{}]+\}) (\{CONST [^{}]+\}) (\{CONST [^{}]+\})\) :location -1\}\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    internal static Literal? NormalizeBoundedCharacterCoercion(T.Observation type,string raw)
    {
        if(raw is null||raw.Length is <1 or >65536||BoundedCharacterCoercionIdentity(type) is not {} identity)return null;
        var m=BoundedCharacterTree.Match(raw);if(!m.Success||m.Groups[1].Value!=N(identity.FunctionOid)||m.Groups[2].Value!=N(type.Native.Oid))return null;
        // PostgreSQL native typmod and explicit-cast bool must be direct
        // int4/bool constants in little endian, 8-byte Datum padded with zero.
        var mod=type.Native.Typmod;var bytes=BitConverter.GetBytes(mod);if(!BitConverter.IsLittleEndian)return null;
        var expectedMod="{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ "+
            string.Join(" ",bytes.Select(b=>N(unchecked((sbyte)b))))+" 0 0 0 0 ]}";
        const string expectedExplicit="{CONST :consttype 16 :consttypmod -1 :constcollid 0 :constlen 1 :constbyval true :constisnull false :location -1 :constvalue 1 [ 1 0 0 0 0 0 0 0 ]}";
        var literal=m.Groups[3].Value;
        if(m.Groups[4].Value!=expectedMod||m.Groups[5].Value!=expectedExplicit||!literal.StartsWith("{CONST :consttype "+N(type.Native.Oid)+" :consttypmod -1 :constcollid 100 :constlen -1 :constbyval false :constisnull false :location -1 :constvalue ",StringComparison.Ordinal)||
            Normalize(type,literal) is not {} value)return null;
        return value with{Digest=H(new{Scope="pg17_12_bounded_character_coercion_literal_v1",Identity=identity,Raw=raw,Literal=value.Digest})};
    }

    internal static BoundDefault? Bind(T.Observation type,NativeDefault value)
    {
        if(value is null||value.Oid<=0||!NativeScalarContract.IsDigest(value.NativeEvidenceSha256)||string.IsNullOrWhiteSpace(value.DeparsedExpression)||
            value.DeparsedExpression.Length>65536)return null;
        var literal=value.BoundedCharacterCoercionEvidenceSha256 is null?Normalize(type,value.RawTree):
            NativeScalarContract.IsDigest(value.BoundedCharacterCoercionEvidenceSha256)?NormalizeBoundedCharacterCoercion(type,value.RawTree):null;
        if(literal is null||literal.BinaryHex!=value.IndependentBinaryHex)return null;
        return new(value,literal,H(new{Scope="pg_broad_default_bound_v1",Native=value,Literal=literal.Digest}));
    }

    private static bool ValidMissingBinary(NativeScalarSpec spec,ReadOnlySpan<byte> value)
    {
        try
        {
            if(NativeScalarContract.IsInteger(spec.Kind))return value.Length==(spec.Kind==NativeScalarKind.SmallInt?2:spec.Kind==NativeScalarKind.Int?4:8);
            if(spec.Kind==NativeScalarKind.Boolean)return value.Length==1&&value[0]<=1;
            if(spec.Kind==NativeScalarKind.Uuid)return value.Length==16;
            if(spec.Kind==NativeScalarKind.Bytea)return true;
            if(NativeScalarContract.IsText(spec.Kind))
            {
                var decoded=Utf8.GetString(value);
                return !decoded.Contains('\0')&&(spec.Unbounded||decoded.EnumerateRunes().Count()<=spec.Length)&&
                    (spec.Kind!=NativeScalarKind.Char||decoded.EnumerateRunes().Count()==spec.Length);
            }
            if(spec.Kind==NativeScalarKind.Date)return value.Length==4;
            if(spec.Kind is NativeScalarKind.Time or NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz)return value.Length==8;
            if(spec.Kind==NativeScalarKind.Numeric)
            {
                if(value.Length<8)return false;var n=BinaryPrimitives.ReadInt16BigEndian(value);var sign=BinaryPrimitives.ReadUInt16BigEndian(value[4..]);
                if(n<0||value.Length!=8+n*2)return false;
                if(sign is 0xC000 or 0xD000 or 0xF000)return n==0; // Preserve historical native NaN/infinity; never emit them here.
                if(sign is not(0 or 0x4000)||BinaryPrimitives.ReadUInt16BigEndian(value[6..])>0x3FFF)return false;
                for(int i=0;i<n;i++)if(BinaryPrimitives.ReadUInt16BigEndian(value[(8+2*i)..])>9999)return false;
                return true;
            }
            return false;
        }
        catch(DecoderFallbackException){return false;}
    }

    // PostgreSQL array_send: one-dimensional, lower bound 1, one non-NULL
    // element with the exact type OID and complete binary-send bytes.
    // Historical value is deliberately independent of today's default.
    internal static Missing? DecodeMissing(T.Observation type,NativeMissing raw)
    {
        if(raw is null||T.Describe(type) is not {} declaration||!NativeScalarContract.IsDigest(raw.NativeEvidenceSha256))return null;
        if(!raw.Present)return !raw.ArraySend.IsDefault&&raw.ArraySend.IsEmpty?new(false,null,H(new{raw.Present,raw.NativeEvidenceSha256})):null;
        if(raw.ArraySend.IsDefault||raw.ArraySend.Length<24||raw.ArraySend.Length>8192)return null;
        var b=raw.ArraySend.AsSpan();
        if(BinaryPrimitives.ReadInt32BigEndian(b)!=1||BinaryPrimitives.ReadInt32BigEndian(b[4..])!=0||
            BinaryPrimitives.ReadUInt32BigEndian(b[8..])!=type.Native.Oid||BinaryPrimitives.ReadInt32BigEndian(b[12..])!=1||BinaryPrimitives.ReadInt32BigEndian(b[16..])!=1||
            BinaryPrimitives.ReadInt32BigEndian(b[20..])!=b.Length-24||!ValidMissingBinary(declaration.Type,b[24..]))return null;
        return new(true,Hex(b[24..]),H(new{raw.Present,raw.ArraySend,raw.NativeEvidenceSha256}));
    }
}
