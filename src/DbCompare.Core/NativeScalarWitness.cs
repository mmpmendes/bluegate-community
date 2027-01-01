using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DbCompare.Core;

public enum NativeScalarValueKind { Null,Integer,Boolean,ExactNumeric,NativeBytes,Guid,Temporal }
public enum NativeScalarWitnessMode { TypedValue,NativeStorageExact }

// Provider-generated cells only. Exact numeric uses canonical unscaled signed
// decimal DIGITS and a scale, not a CLR decimal/double. NativeBytes preserves
// actual selected bytes (SQL varchar/native UTF-16LE/binary or PG UTF-8/text/
// bytea). Temporal tokens use canonical invariant formats below.
public sealed record NativeScalarValue(NativeScalarValueKind Kind,string? Text=null,int? Scale=null,ImmutableArray<byte> Bytes=default)
{
    public static NativeScalarValue Null=>new(NativeScalarValueKind.Null);
    public static NativeScalarValue Integer(long value)=>new(NativeScalarValueKind.Integer,value.ToString(CultureInfo.InvariantCulture));
    public static NativeScalarValue Boolean(bool value)=>new(NativeScalarValueKind.Boolean,value?"1":"0");
    public static NativeScalarValue ExactNumeric(string unscaled,int scale)=>new(NativeScalarValueKind.ExactNumeric,unscaled,scale);
    public static NativeScalarValue NativeBytes(ImmutableArray<byte> bytes)=>new(NativeScalarValueKind.NativeBytes,Bytes:bytes);
}
public sealed record NativeScalarWitnessLimits(int MaxRows=10000,long MaxBytes=16L*1024*1024);
public sealed record NativeScalarRowWitness(string ShapeSha256,string ColumnSemanticsSha256,string ValueSha256,int RowCount,long ByteCount)
{
    // Does not attest that the input row enumeration was complete, acquired
    // under appropriate locks, or from a particular physical database.
    public bool CanApply=>false;
}

public static class NativeScalarWitness
{
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    private const string DateFormat="yyyy-MM-dd";
    private const string TimeFormat="HH:mm:ss.fffffff";
    private const string LocalFormat="yyyy-MM-dd'T'HH:mm:ss.fffffff";
    private static PlanBlockedException Block(string code,string message)=>new(code,message);
    private static bool TextOnly(NativeScalarValue v)=>v.Text is not null&&v.Bytes.IsDefault&&v.Scale is null;
    private static bool CanonicalInteger(string? s)=>s is not null&&long.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long n)&&
        n.ToString(CultureInfo.InvariantCulture)==s;
    private static string Family(NativeScalarSpec s)
    {
        if(NativeScalarContract.IsInteger(s.Kind))return "integer";
        // Same kind required for aliases, temporal zone semantics, and
        // fixed/variable widths; no cross-kind value equivalence inference.
        return s.Kind.ToString();
    }
    // Verify representability by declared p/s exactly. Remove trailing zeroes
    // only from the unscaled coefficient for logical numeric equality; native
    // declaration and scale remain separately bound by ShapeSha256.
    private static string? Numeric(NativeScalarSpec s,NativeScalarValue v)
    {
        if(v.Kind!=NativeScalarValueKind.ExactNumeric||v.Text is not {Length:>0 and <=3001} value||!v.Bytes.IsDefault||
            v.Scale is not int scale||scale< -2000||scale>2000||s.Unbounded||s.Precision is not int p||s.Scale is not int declaredScale)return null;
        bool negative=value[0]=='-';var magnitude=negative?value[1..]:value;
        if(magnitude.Length==0||magnitude.Any(c=>c is <'0' or >'9')||magnitude.Length>1&&magnitude[0]=='0'||negative&&magnitude=="0")return null;
        if(magnitude=="0")return "0@0";
        int end=magnitude.Length;while(end>1&&magnitude[end-1]=='0'){end--;scale--;}
        if(scale>declaredScale||end+declaredScale-scale>p)return null;
        return (negative?"-":"")+magnitude[..end]+"@"+scale.ToString(CultureInfo.InvariantCulture);
    }
    private static bool Temporal(NativeScalarSpec s,string text)
    {
        // Finite Gregorian years 1–9999, no implicit timezone conversion,
        // PostgreSQL infinity/BC/24:00 not in this bounded witness. Use fixed
        // seven digits so equal values survive scale widening unchanged.
        if(s.Kind==NativeScalarKind.Date)
            return DateOnly.TryParseExact(text,DateFormat,CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)&&d.ToString(DateFormat,CultureInfo.InvariantCulture)==text;
        var scale=s.Scale!.Value;
        bool Precision(long ticks)
        {
            long unit=1;for(int i=scale;i<7;i++)unit*=10;return ticks%unit==0;
        }
        if(s.Kind==NativeScalarKind.Time)
            return TimeOnly.TryParseExact(text,TimeFormat,CultureInfo.InvariantCulture,DateTimeStyles.None,out var t)&&
                t.ToString(TimeFormat,CultureInfo.InvariantCulture)==text&&Precision(t.Ticks);
        if(s.Kind==NativeScalarKind.DateTimeOffset)
        {
            const string offsetFormat=LocalFormat+"zzz";
            return DateTimeOffset.TryParseExact(text,offsetFormat,CultureInfo.InvariantCulture,DateTimeStyles.None,out var o)&&
                o.ToString(offsetFormat,CultureInfo.InvariantCulture)==text&&Precision(o.Ticks);
        }
        var format=s.Kind==NativeScalarKind.TimestampTz?LocalFormat+"'Z'":LocalFormat;
        return DateTime.TryParseExact(text,format,CultureInfo.InvariantCulture,DateTimeStyles.None,out var value)&&
            value.ToString(format,CultureInfo.InvariantCulture)==text&&Precision(value.Ticks);
    }
    private static bool ValidNativeBytes(NativeScalarSpec s,ImmutableArray<byte> bytes)
    {
        if(bytes.IsDefault)return false;
        if(s.Engine==Engine.SqlServer)
        {
            if(s.Kind is NativeScalarKind.NChar or NativeScalarKind.NVarChar)
                return bytes.Length%2==0&&(s.Unbounded||bytes.Length/2<=s.Length);
            if(s.Kind==NativeScalarKind.Binary)return bytes.Length==s.Length;
            return s.Unbounded||bytes.Length<=s.Length;
        }
        if(s.Kind==NativeScalarKind.Bytea)return true;
        // PostgreSQL text witness is for the native UTF8 scope only. Use strict
        // byte-to-character validation without normalization. Provider must
        // prove encoding and that bytes include trailing spaces of bpchar.
        try
        {
            var text=StrictUtf8.GetString(bytes.AsSpan());
            if(text.Contains('\0'))return false;
            return s.Unbounded||text.EnumerateRunes().Count()<=s.Length;
        }
        catch(DecoderFallbackException){return false;}
    }

    private static void Encode(NativeScalarColumn c,NativeScalarValue cell,NativeScalarWitnessMode mode,IncrementalHash row,ref long budget,long limit)
    {
        if(cell is null)throw Block("native_scalar_value","Missing typed cell.");
        ReadOnlySpan<byte> payload;
        var s=c.Type;
        if(cell.Kind==NativeScalarValueKind.Null)
        {
            if(!c.Nullable||cell.Text is not null||cell.Scale is not null||!cell.Bytes.IsDefault)
                throw Block("native_scalar_value","NULL contradicts typed column or carries unexpected data.");
            payload=ReadOnlySpan<byte>.Empty;
        }
        else if(mode==NativeScalarWitnessMode.NativeStorageExact)
        {
            // Provider supplies exact raw bytes from one known projection,
            // e.g. SQL CONVERT(varbinary(max), col). Bind projection ID and
            // complete scalar shape separately; not valid for comparing raw
            // bytes across shape-changing casts.
            if(cell.Kind!=NativeScalarValueKind.NativeBytes||cell.Text is not null||cell.Scale is not null||cell.Bytes.IsDefault)
                throw Block("native_scalar_value","Storage-exact witness requires the provider's raw byte token.");
            payload=cell.Bytes.AsSpan();
        }
        else if(NativeScalarContract.IsText(s.Kind)||NativeScalarContract.IsBinary(s.Kind))
        {
            if(cell.Kind!=NativeScalarValueKind.NativeBytes||cell.Text is not null||cell.Scale is not null||!ValidNativeBytes(s,cell.Bytes))
                throw Block("native_scalar_value","Native text or binary bytes are outside the typed witness domain.");
            payload=cell.Bytes.AsSpan();
        }
        else
        {
            string? encoded=null;
            if(NativeScalarContract.IsInteger(s.Kind)&&cell.Kind==NativeScalarValueKind.Integer&&TextOnly(cell)&&CanonicalInteger(cell.Text))
            {
                var (min,max)=NativeScalarContract.IntegerRange(s);
                var n=long.Parse(cell.Text!,CultureInfo.InvariantCulture);if(n>=min&&n<=max)encoded=cell.Text;
            }
            else if(s.Kind is NativeScalarKind.Bit or NativeScalarKind.Boolean&&cell.Kind==NativeScalarValueKind.Boolean&&TextOnly(cell)&&cell.Text is "0" or "1")
                encoded=cell.Text;
            else if(NativeScalarContract.IsNumeric(s.Kind))encoded=Numeric(s,cell);
            else if(s.Kind is NativeScalarKind.Uuid or NativeScalarKind.UniqueIdentifier&&cell.Kind==NativeScalarValueKind.Guid&&TextOnly(cell)&&
                Guid.TryParseExact(cell.Text,"D",out var guid)&&guid.ToString("D")==cell.Text)encoded=cell.Text;
            else if(NativeScalarContract.IsTemporal(s.Kind)&&cell.Kind==NativeScalarValueKind.Temporal&&TextOnly(cell)&&Temporal(s,cell.Text!))encoded=cell.Text;
            if(encoded is null)throw Block("native_scalar_value","Typed cell is outside the declared native domain.");
            payload=StrictUtf8.GetBytes(encoded);
        }
        // Explicit null/type tag followed by length; distinct from empty
        // string/bytes, avoids concatenation ambiguity across columns.
        Span<byte> prefix=stackalloc byte[5];prefix[0]=(byte)cell.Kind;BinaryPrimitives.WriteInt32BigEndian(prefix[1..],payload.Length);
        if(payload.Length+5L>limit-budget)throw Block("native_scalar_witness_bound","Complete row witness exceeds the explicit byte bound; no sampling or truncation.");
        budget+=payload.Length+5L;row.AppendData(prefix);row.AppendData(payload);
    }

    public static NativeScalarRowWitness Capture(ImmutableArray<NativeScalarColumn> columns,IEnumerable<ImmutableArray<NativeScalarValue>> rows,
        NativeScalarWitnessLimits? limits=null,NativeScalarWitnessMode mode=NativeScalarWitnessMode.TypedValue,string projection="native_scalar_typed_v1")
    {
        limits??=new();
        if(columns.IsDefaultOrEmpty||columns.Length>1024||rows is null||limits.MaxRows<1||limits.MaxRows>100000||
            limits.MaxBytes<1||limits.MaxBytes>128L*1024*1024||!Enum.IsDefined(mode)||
            mode==NativeScalarWitnessMode.NativeStorageExact&&projection=="native_scalar_typed_v1"||
            string.IsNullOrWhiteSpace(projection)||projection.Length>128||projection.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '_' or '-')))
            throw Block("native_scalar_witness_bound","Invalid typed row witness bounds or projection.");
        foreach(var c in columns)_=NativeScalarContract.ValidateColumn(c);
        var first=columns[0];var ordinals=columns.Select(c=>c.Ordinal).ToArray();
        if(columns.Any(c=>c.Type.Engine!=first.Type.Engine||c.Key.Schema!=first.Key.Schema||c.Key.Parent!=first.Key.Parent)||
            columns.Select(c=>c.Key.Id).Distinct(StringComparer.Ordinal).Count()!=columns.Length||
            !ordinals.SequenceEqual(ordinals.Distinct().Order()))
            throw Block("native_scalar_witness_scope","Expected distinct selected columns from one native table in ordinal order.");
        var shape=ModelJson.Hash(ModelJson.Serialize(new{Scope="native_scalar_witness_shape_v1",mode,projection,columns}));
        var semantics=ModelJson.Hash(ModelJson.Serialize(new{Scope="native_scalar_witness_values_v1",first.Type.Engine,mode,projection,
            Columns=columns.Select(c=>new{c.Key,c.Ordinal,Family=Family(c.Type),c.Type.Collation,
                StorageShape=mode==NativeScalarWitnessMode.NativeStorageExact?NativeScalarContract.Digest(c.Type):null})}));
        var hashes=new List<string>();long bytes=0;
        foreach(var cells in rows)
        {
            if(hashes.Count>=limits.MaxRows)throw Block("native_scalar_witness_bound","Complete row witness exceeds the explicit row bound; no sampling or truncation.");
            if(cells.IsDefault||cells.Length!=columns.Length)throw Block("native_scalar_witness_scope","Row does not match the exact selected column tuple.");
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for(int i=0;i<cells.Length;i++)Encode(columns[i],cells[i],mode,hash,ref bytes,limits.MaxBytes);
            hashes.Add(Convert.ToHexString(hash.GetHashAndReset()));
        }
        hashes.Sort(StringComparer.Ordinal);
        var digest=ModelJson.Hash(ModelJson.Serialize(new{semantics,Rows=hashes}));
        return new(shape,semantics,digest,hashes.Count,bytes);
    }

    // Logical value equality under one known projection; native shape,
    // identity, permission, allocation, concurrency, complete observation
    // and legal widening/nullability are the provider's separate obligations.
    public static bool SameValues(NativeScalarRowWitness? before,NativeScalarRowWitness? after)=>
        before is not null&&after is not null&&NativeScalarContract.IsDigest(before.ValueSha256)&&NativeScalarContract.IsDigest(before.ColumnSemanticsSha256)&&
        before.ColumnSemanticsSha256==after.ColumnSemanticsSha256&&before.ValueSha256==after.ValueSha256&&before.RowCount==after.RowCount&&before.ByteCount==after.ByteCount;
}
