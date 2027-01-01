using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

namespace DbCompare.SqlServer;

// Separate native literal domain for types outside Core's finite scalar
// vocabulary. Never evaluate an expression or infer the result of rounding.
internal static class SqlServerAdditionalLiteralDefault
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Literal(A.Shape Shape,A.Cell Value,A.Representation Representation,string Sql,string ObservedDefinitionSha256,string ValueSha256)
    { internal bool CanApply=>false; }
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static readonly Encoding Utf16=new UnicodeEncoding(false,false,true);
    static string StringSql(string value,bool national=false)=>(national?"N":"")+"'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
    static ScalarExpression Unwrap(ScalarExpression e){while(e is ParenthesisExpression p)e=p.Expression;return e;}
    static ScalarExpression? Ast(string text)
    {
        using var r=new StringReader("ALTER TABLE [probe].[probe] ADD CONSTRAINT [probe] DEFAULT "+text+" FOR [probe];");
        var fragment=new TSql160Parser(true).Parse(r,out var errors);
        if(errors.Count!=0||fragment is not TSqlScript{Batches:[var batch]}||
            fragment.ScriptTokenStream.Any(t=>t.TokenType is TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment)||
            batch.Statements is not [AlterTableAddTableElementStatement add]||add.Definition.ColumnDefinitions.Count!=0||
            add.Definition.TableConstraints is not [DefaultConstraintDefinition{WithValues:false,Column.Value:"probe"} d]||
            d.ConstraintIdentifier?.Value!="probe")return null;
        return Unwrap(d.Expression);
    }
    static (BigInteger Numerator,int Scale,string Sql)? Number(ScalarExpression e)
    {
        int sign=1;
        if(e is UnaryExpression u&&u.UnaryExpressionType is UnaryExpressionType.Positive or UnaryExpressionType.Negative)
        {sign=u.UnaryExpressionType==UnaryExpressionType.Negative?-1:1;e=Unwrap(u.Expression);}
        string? text=e switch{IntegerLiteral i=>i.Value,NumericLiteral n=>n.Value,_=>null};
        // Decimal fixed-point tokens only (no approximate exponent, no
        // implicit float literal parser, currency symbols or expression).
        if(text is null||!Regex.IsMatch(text,@"\A(?:0|[1-9][0-9]{0,37})(?:\.[0-9]{0,38})?\z",RegexOptions.CultureInvariant))return null;
        int dot=text.IndexOf('.');int scale=dot<0?0:text.Length-dot-1;
        string digits=text.Replace(".","",StringComparison.Ordinal);
        if(digits.Length>38||!BigInteger.TryParse(digits,NumberStyles.None,Invariant,out var numerator))return null;
        if(sign<0&&numerator==0)return null; // do not infer sign-of-zero.
        string canonical=(sign<0?"-":"")+text;
        return (sign*numerator,scale,canonical);
    }
    // IEEE finite rational exactness: compare the mathematical input with
    // actual represented IEEE mantissa/exponent, not a decimal roundtrip.
    static bool ExactBinary(BigInteger numerator,int scale,ulong fraction,int exponent,int fractionBits,int bias,bool negative)
    {
        if(exponent==((1<<(fractionBits==23?8:11))-1))return false;
        var mantissa=new BigInteger(fraction)+(exponent==0?0:BigInteger.One<<fractionBits);
        if(negative)mantissa=-mantissa;
        int shift=(exponent==0?1-bias:exponent-bias)-fractionBits;
        var denominator=BigInteger.Pow(10,scale);
        return shift>=0?numerator==(mantissa<<shift)*denominator:(numerator<<-shift)==mantissa*denominator;
    }
    static (A.Cell Value,string Sql)? Approximate(A.Kind kind,ScalarExpression ast)
    {
        if(Number(ast) is not {} n)return null;
        if(kind==A.Kind.Real)
        {
            if(!float.TryParse(n.Sql,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Invariant,out var f)||!float.IsFinite(f))return null;
            uint bits=(uint)BitConverter.SingleToInt32Bits(f);
            if(!ExactBinary(n.Numerator,n.Scale,bits&0x7fffff,(int)((bits>>23)&255),23,127,(bits>>31)!=0))return null;
            return (A.Ieee(f),n.Sql);
        }
        if(!double.TryParse(n.Sql,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Invariant,out var d)||!double.IsFinite(d))return null;
        ulong b=(ulong)BitConverter.DoubleToInt64Bits(d);
        return ExactBinary(n.Numerator,n.Scale,b&0xfffffffffffff,(int)((b>>52)&2047),52,1023,(b>>63)!=0)?(A.Ieee(d),n.Sql):null;
    }
    static (A.Cell Value,string Sql)? Money(A.Kind kind,ScalarExpression ast)
    {
        if(Number(ast) is not {} n||n.Scale>4)return null;
        var scaled=n.Numerator*BigInteger.Pow(10,4-n.Scale);
        if(scaled<long.MinValue||scaled>long.MaxValue||kind==A.Kind.SmallMoney&&(scaled<int.MinValue||scaled>int.MaxValue))return null;
        return (A.Cell.Money(kind==A.Kind.Money?8:4,(long)scaled),n.Sql);
    }
    static (A.Cell Value,string Sql)? Temporal(A.Kind kind,ScalarExpression ast)
    {
        if(ast is not StringLiteral{IsNational:false} token||
            !Regex.IsMatch(token.Value,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,3})?\z",RegexOptions.CultureInvariant)||
            !DateTime.TryParseExact(token.Value,["yyyy-MM-dd'T'HH:mm:ss","yyyy-MM-dd'T'HH:mm:ss.f","yyyy-MM-dd'T'HH:mm:ss.ff","yyyy-MM-dd'T'HH:mm:ss.fff"],Invariant,DateTimeStyles.None,out var value))return null;
        int days=DateOnly.FromDateTime(value).DayNumber-new DateOnly(1900,1,1).DayNumber;
        long ticks=value.TimeOfDay.Ticks;
        if(kind==A.Kind.SmallDateTime)
        {
            if(ticks%TimeSpan.TicksPerMinute!=0)return null;
            int minutes=(int)(ticks/TimeSpan.TicksPerMinute);
            return A.LegacyRange(kind,days,minutes)?(A.Cell.Chronons(4,days,minutes),StringSql(value.ToString("yyyy-MM-dd'T'HH:mm:ss",Invariant))):null;
        }
        long scaled=ticks*300;
        if(scaled%TimeSpan.TicksPerSecond!=0)return null;
        int units=(int)(scaled/TimeSpan.TicksPerSecond);
        return A.LegacyRange(kind,days,units)?(A.Cell.Chronons(8,days,units),StringSql(value.ToString("yyyy-MM-dd'T'HH:mm:ss.fff",Invariant))):null;
    }
    static (A.Cell Value,string Sql)? Max(A.Shape shape,ScalarExpression ast)
    {
        byte[] bytes;string sql;
        if(shape.Kind==A.Kind.VarBinaryMax)
        {
            if(ast is not BinaryLiteral b||!Regex.IsMatch(b.Value,@"\A0[xX](?:[0-9a-fA-F]{2})*\z",RegexOptions.CultureInvariant))return null;
            bytes=Convert.FromHexString(b.Value[2..]);sql="0x"+Convert.ToHexString(bytes);
        }
        else
        {
            bool national=shape.Kind==A.Kind.NVarCharMax;
            if(ast is not StringLiteral token||token.IsNational!=national||!national&&token.Value.Any(c=>c>127))return null;
            bytes=national?Utf16.GetBytes(token.Value):Encoding.ASCII.GetBytes(token.Value);
            sql=StringSql(token.Value,national);
        }
        if(bytes.LongLength>shape.MaximumNativeBytes)return null;
        return (A.Cell.Raw(bytes.LongLength,bytes.ToImmutableArray()),sql);
    }
    internal static Literal? Parse(CatalogObject column,string? observedDefinition)
    {
        try
        {
            if(observedDefinition is not {Length:>0 and <=40000} text||JsonNode.Parse(column.Definition) is not JsonObject raw||
                raw["defaultDefinition"]?.GetValue<string>()!=text||Ast(text) is not {} ast)return null;
            // Remove only the explicitly associated literal to classify the
            // underlying native storage; retain the original definition hash.
            raw["defaultDefinition"]=null;
            var shape=A.Describe(column with{Definition=raw.ToJsonString()}) is {} normalized?
                normalized with{NativeDefinitionSha256=ModelJson.Hash(column.Definition)}:null;
            if(shape is null)return null;
            var mode=shape.Kind switch
            {
                A.Kind.Real or A.Kind.Float53=>A.Representation.Ieee754Bits,
                A.Kind.Money or A.Kind.SmallMoney=>A.Representation.MoneyScaledInteger,
                A.Kind.DateTime or A.Kind.SmallDateTime=>A.Representation.LegacyNativeChronons,
                _=>A.Representation.MaxCompleteBytes
            };
            (A.Cell Value,string Sql)? result=ast is NullLiteral?shape.Nullable?(A.Cell.Null,"NULL"):null:mode switch
            {
                A.Representation.Ieee754Bits=>Approximate(shape.Kind,ast),
                A.Representation.MoneyScaledInteger=>Money(shape.Kind,ast),
                A.Representation.LegacyNativeChronons=>Temporal(shape.Kind,ast),
                _=>Max(shape,ast)
            };
            if(result is not {} value)return null;
            // No fabricated native metadata; this digest only binds the typed
            // literal meaning. Actual source/target metadata must bind later.
            var digest=ModelJson.Hash(ModelJson.Serialize(new{shape.Kind,shape.Collation,mode,value.Value.IsNull,value.Value.NativeLength,Bytes=value.Value.Bytes.IsDefault?null:Convert.ToHexString(value.Value.Bytes.AsSpan()),value.Value.ScaledMoney,value.Value.NativeDays,value.Value.NativeUnits}));
            return new(shape,value.Value,mode,"("+value.Sql+")",ModelJson.Hash(text),digest);
        }
        catch(Exception e) when(e is ArgumentException or FormatException or InvalidOperationException or OverflowException or System.Text.Json.JsonException or PlanBlockedException){return null;}
    }
    internal static bool MatchNative(Literal literal,A.NativeMetadata actual,A.Cell observed)
    {
        var projection=ModelJson.Hash("sql_additional_default_native_literal_v1");
        if(A.Bind(literal.Shape,actual,literal.Representation,projection) is not {} bound)return false;
        var expected=A.Capture([bound],[[literal.Value]]);
        var native=A.Capture([bound],[[observed]]);
        return A.SameExact(expected,native);
    }
}
