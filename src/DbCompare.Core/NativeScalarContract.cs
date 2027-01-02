using System.Text;

namespace DbCompare.Core;

// Shape vocabulary only. No cross-engine conversion, SQL, execution admission
// or assertion of native catalog completeness. Keep provider raw metadata,
// physical IDs, observed collation attributes and qualification independently.
public enum NativeScalarKind
{
    TinyInt, SmallInt, Int, BigInt, Bit, Boolean, Decimal, Numeric,
    Char, VarChar, NChar, NVarChar, Binary, VarBinary, Text, Bytea,
    Date, Time, DateTime2, DateTimeOffset, Timestamp, TimestampTz,
    UniqueIdentifier, Uuid
}
public sealed record NativeScalarCollation(string Schema,string Name,string? Provider=null,string? Locale=null,
    string? Version=null,bool? Deterministic=null);

// Length means native DECLARED units, never storage bytes for Unicode SQL
// types or PostgreSQL characters. Scale also carries temporal fractional
// precision. Unbounded is a distinct form, not a synthetic numeric length.
public sealed record NativeScalarSpec(Engine Engine,NativeScalarKind Kind,int? Length=null,bool Unbounded=false,
    int? Precision=null,int? Scale=null,NativeScalarCollation? Collation=null);
public sealed record NativeScalarColumn(ObjectKey Key,int Ordinal,NativeScalarSpec Type,bool Nullable,string NativeDefinitionSha256);
public enum NativeScalarOperation { Create,AddNullable,AddRequiredDefault,Widen,RelaxNull,TightenNull,FillNull }
public enum NativeScalarCapabilityState { NotQualified,QualifiedRecorte }
public sealed record NativeScalarCapability(NativeScalarSpec Type,NativeScalarOperation Operation,NativeScalarCapabilityState State,
    string Restriction,string? EvidenceSha256=null)
{
    // Descriptive evidence only, never execution authority.
    public bool CanApply=>false;
}

public static class NativeScalarContract
{
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    private static PlanBlockedException Block(string code,string message)=>new(code,message);
    private static bool StringValid(string? s,bool allowEmpty=false)
    {
        if(s is null||!allowEmpty&&string.IsNullOrWhiteSpace(s)||s.Length>1024||s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029'))return false;
        try{_=StrictUtf8.GetByteCount(s);return true;}catch(EncoderFallbackException){return false;}
    }
    private static bool NativeIdentifier(Engine engine,string? value,bool allowEmpty=false)=>
        StringValid(value,allowEmpty)&&(engine==Engine.SqlServer?value!.Length<=128:StrictUtf8.GetByteCount(value!)<=63);
    public static bool IsDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static bool IsInteger(NativeScalarKind kind)=>kind is NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt;
    public static bool IsNumeric(NativeScalarKind kind)=>kind is NativeScalarKind.Decimal or NativeScalarKind.Numeric;
    public static bool IsText(NativeScalarKind kind)=>kind is NativeScalarKind.Char or NativeScalarKind.VarChar or NativeScalarKind.NChar or NativeScalarKind.NVarChar or NativeScalarKind.Text;
    public static bool IsBinary(NativeScalarKind kind)=>kind is NativeScalarKind.Binary or NativeScalarKind.VarBinary or NativeScalarKind.Bytea;
    public static bool IsTemporal(NativeScalarKind kind)=>kind is NativeScalarKind.Date or NativeScalarKind.Time or NativeScalarKind.DateTime2 or NativeScalarKind.DateTimeOffset or NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz;
    public static (long Min,long Max) IntegerRange(NativeScalarSpec input)
    {
        var s=Validate(input);
        return s.Kind switch
        {
            NativeScalarKind.TinyInt=>(byte.MinValue,byte.MaxValue),
            NativeScalarKind.SmallInt=>(short.MinValue,short.MaxValue),
            NativeScalarKind.Int=>(int.MinValue,int.MaxValue),
            NativeScalarKind.BigInt=>(long.MinValue,long.MaxValue),
            _=>throw Block("native_scalar_family","The native scalar is not an integer.")
        };
    }
    private static bool EngineKind(Engine e,NativeScalarKind k)=>e switch
    {
        Engine.SqlServer=>k is NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt or NativeScalarKind.Bit or
            NativeScalarKind.Decimal or NativeScalarKind.Numeric or NativeScalarKind.Char or NativeScalarKind.VarChar or NativeScalarKind.NChar or NativeScalarKind.NVarChar or
            NativeScalarKind.Binary or NativeScalarKind.VarBinary or NativeScalarKind.Date or NativeScalarKind.Time or NativeScalarKind.DateTime2 or NativeScalarKind.DateTimeOffset or NativeScalarKind.UniqueIdentifier,
        Engine.PostgreSql=>k is NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt or NativeScalarKind.Boolean or NativeScalarKind.Numeric or
            NativeScalarKind.Char or NativeScalarKind.VarChar or NativeScalarKind.Text or NativeScalarKind.Bytea or NativeScalarKind.Date or NativeScalarKind.Time or
            NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz or NativeScalarKind.Uuid,
        _=>false
    };
    public static NativeScalarSpec Validate(NativeScalarSpec spec)
    {
        if(spec is null||!EngineKind(spec.Engine,spec.Kind))throw Block("native_scalar_family","The scalar is not modelled for this engine.");
        var pg=spec.Engine==Engine.PostgreSql;var k=spec.Kind;
        if(IsText(k))
        {
            // Native names are data, not arbitrary SQL fragments. Values of
            // provider/locale/version may be absent in inventory: this model
            // is not proof of a native compatible collation.
            if(spec.Collation is not {} c||!NativeIdentifier(spec.Engine,c.Name)||!NativeIdentifier(spec.Engine,c.Schema,!pg)||
                !pg&&c.Schema!=""||
                new[]{c.Provider,c.Locale,c.Version}.Any(v=>v is not null&&!StringValid(v)))
                throw Block("native_scalar_collation","Text requires explicit observed native collation identity.");
        }
        else if(spec.Collation is not null)throw Block("native_scalar_collation","A non-text scalar cannot carry collation.");
        if(k is NativeScalarKind.Char or NativeScalarKind.VarChar or NativeScalarKind.NChar or NativeScalarKind.NVarChar or NativeScalarKind.Binary or NativeScalarKind.VarBinary)
        {
            int limit=pg?10485760:k is NativeScalarKind.NChar or NativeScalarKind.NVarChar?4000:8000;
            if(spec.Precision is not null||spec.Scale is not null||
                (spec.Unbounded?(spec.Length is not null||k is not(NativeScalarKind.VarChar or NativeScalarKind.NVarChar or NativeScalarKind.VarBinary)):
                    spec.Length is not int length||length<1||length>limit))
                throw Block("native_scalar_length","Invalid native character or binary length declaration.");
        }
        else if(k is NativeScalarKind.Text or NativeScalarKind.Bytea)
        {
            if(!spec.Unbounded||spec.Length is not null||spec.Precision is not null||spec.Scale is not null)
                throw Block("native_scalar_length","Intrinsic PostgreSQL variable-length type requires unbounded declaration.");
        }
        else if(IsNumeric(k))
        {
            // PostgreSQL numeric(p,s) permits negative scale and scale greater
            // than precision. Record those native forms exactly; do not silently
            // clamp/round to SQL Server's decimal domain.
            if(spec.Length is not null||
                (spec.Unbounded?(!pg||spec.Precision is not null||spec.Scale is not null):
                    spec.Precision is not int p||spec.Scale is not int s||p<1||p>(pg?1000:38)||
                    (pg?s< -1000||s>1000:s<0||s>p)))
                throw Block("native_scalar_precision","Invalid native exact numeric declaration.");
        }
        else if(k is NativeScalarKind.Time or NativeScalarKind.DateTime2 or NativeScalarKind.DateTimeOffset or NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz)
        {
            if(spec.Length is not null||spec.Unbounded||spec.Precision is not null||spec.Scale is not int scale||scale<0||scale>(pg?6:7))
                throw Block("native_scalar_precision","Invalid native temporal fractional precision.");
        }
        else if(spec.Length is not null||spec.Unbounded||spec.Precision is not null||spec.Scale is not null)
            throw Block("native_scalar_parameters","This native scalar does not accept length, precision or scale.");
        return spec;
    }
    public static string Digest(NativeScalarSpec input)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="native_scalar_spec_v1",Spec=Validate(input)}));
    public static NativeScalarColumn ValidateColumn(NativeScalarColumn c)
    {
        if(c is null||c.Key is not {Kind:ObjectKind.Column,Parent:not null}||c.Ordinal<1||
            !IsDigest(c.NativeDefinitionSha256))
            throw Block("native_scalar_column","A typed column must bind to a native observed catalog definition.");
        var type=Validate(c.Type);
        if(!NativeIdentifier(type.Engine,c.Key.Schema)||!NativeIdentifier(type.Engine,c.Key.Parent)||!NativeIdentifier(type.Engine,c.Key.Name))
            throw Block("native_scalar_column","Column identifiers exceed the native identifier vocabulary.");
        return c;
    }
    public static NativeScalarCapability ValidateCapability(NativeScalarCapability c)
    {
        if(c is null||!Enum.IsDefined(c.Operation)||!Enum.IsDefined(c.State)||string.IsNullOrWhiteSpace(c.Restriction)||
            c.Restriction.Length>8192||
            c.State==NativeScalarCapabilityState.QualifiedRecorte&&!IsDigest(c.EvidenceSha256)||
            c.EvidenceSha256 is not null&&!IsDigest(c.EvidenceSha256))
            throw Block("native_scalar_capability","An operation claim requires explicit scoped evidence and restrictions.");
        _=Validate(c.Type);return c;
    }

    // Catalog-shape candidate only. Native rewrite/lock/cost, storage, indexes,
    // collation, value preservation and DDL authority require independent proof.
    // Deliberately no MAX promotion, fixed-width padding or zone/type coercion.
    public static bool IsWidening(NativeScalarSpec from,NativeScalarSpec to)
    {
        var a=Validate(from);var b=Validate(to);
        if(a.Engine!=b.Engine||a.Collation!=b.Collation||a==b||a.Unbounded||b.Unbounded)return false;
        if(IsInteger(a.Kind)&&IsInteger(b.Kind))
        {
            var x=IntegerRange(a);var y=IntegerRange(b);return y.Min<=x.Min&&y.Max>=x.Max&&(x!=y);
        }
        if(a.Kind!=b.Kind)return false;
        if(a.Kind is NativeScalarKind.VarChar or NativeScalarKind.NVarChar or NativeScalarKind.VarBinary)return b.Length>a.Length;
        if(IsNumeric(a.Kind))return b.Scale>=a.Scale&&b.Precision-b.Scale>=a.Precision-a.Scale;
        if(a.Kind is NativeScalarKind.Time or NativeScalarKind.DateTime2 or NativeScalarKind.DateTimeOffset or NativeScalarKind.Timestamp or NativeScalarKind.TimestampTz)
            return b.Scale>a.Scale;
        return false;
    }
}
