using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Configuration for a new ordinary identity column, never a live allocator.
// Native sys.types IDs and exact integer shapes are independent evidence;
// parsing does not admit writes or carry a current value.
internal sealed record SqlServerCompoundIdentity(string Type,long Seed,long Increment)
{
    internal sealed record IntegerShape(string Type,SqlDataTypeOption AstType,int SystemTypeId,int Length,int Precision,long Minimum,long Maximum);
    internal static IntegerShape? Shape(string? type)=>type switch
    {
        "tinyint"=>new("tinyint",SqlDataTypeOption.TinyInt,48,1,3,byte.MinValue,byte.MaxValue),
        "smallint"=>new("smallint",SqlDataTypeOption.SmallInt,52,2,5,short.MinValue,short.MaxValue),
        "int"=>new("int",SqlDataTypeOption.Int,56,4,10,int.MinValue,int.MaxValue),
        "bigint"=>new("bigint",SqlDataTypeOption.BigInt,127,8,19,long.MinValue,long.MaxValue),
        _=>null
    };
    internal bool Valid=>Shape(Type) is {} s&&Seed>=s.Minimum&&Seed<=s.Maximum&&Increment>=s.Minimum&&Increment<=s.Maximum&&Increment!=0;
    internal bool Legacy=>Type=="int"&&Seed is >=1 and <=1_000_000&&Increment is >=1 and <=1_000_000;
    internal static long? Canonical(string? text)=>long.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long value)&&
        value.ToString(CultureInfo.InvariantCulture)==text?value:null;

    // ScriptDom classifies large integer magnitudes as NumericLiteral. Only
    // canonical decimal digit strings are accepted, not fractional/exponential
    // or arbitrary arithmetic expressions. Negative long.MinValue is parsed
    // directly as signed text, avoiding positive-magnitude overflow.
    private static long? AstInteger(ScalarExpression expression)
    {
        bool negative=false;
        if(expression is UnaryExpression {UnaryExpressionType:UnaryExpressionType.Negative,Expression:var operand})
        {negative=true;expression=operand;}
        string? digits=expression switch {IntegerLiteral l=>l.Value,NumericLiteral l=>l.Value,_=>null};
        if(digits is null||digits.Length==0||digits.Any(c=>c is <'0' or >'9'))return null;
        return Canonical((negative?"-":"")+digits);
    }
    internal static SqlServerCompoundIdentity? FromAst(ColumnDefinition column)
    {
        if(column.DataType is not SqlDataTypeReference{Parameters.Count:0} type||
            column.IdentityOptions is not {IdentitySeed:var seed,IdentityIncrement:var increment,IsIdentityNotForReplication:false}||seed is null||increment is null)return null;
        string? name=type.SqlDataTypeOption switch {SqlDataTypeOption.TinyInt=>"tinyint",SqlDataTypeOption.SmallInt=>"smallint",SqlDataTypeOption.Int=>"int",SqlDataTypeOption.BigInt=>"bigint",_=>null};
        if(name is null||AstInteger(seed) is not long first||AstInteger(increment) is not long step)return null;
        var result=new SqlServerCompoundIdentity(name,first,step);return result.Valid?result:null;
    }
    internal static SqlServerCompoundIdentity? FromCatalog(JsonObject c)
    {
        string? S(string k)=>c[k] is JsonValue v&&v.TryGetValue<string>(out var x)?x:null;
        bool Flag(string k,bool expected)=>c[k] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==expected;
        bool Int(string k,int expected)=>c[k] is JsonValue v&&v.TryGetValue<int>(out var x)&&x==expected;
        bool Null(string k)=>c.ContainsKey(k)&&c[k] is null;
        if(Shape(S("typeName")) is not {} shape||S("typeSchema")!="sys"||!Int("ordinal",1)||!Int("max_length",shape.Length)||
            !Int("precision",shape.Precision)||!Int("scale",0)||!Flag("is_nullable",false)||!Null("collation_name")||
            !Flag("is_identity",true)||!Flag("identityNotForReplication",false)||!Null("defaultDefinition")||
            Canonical(S("identitySeed")) is not long seed||Canonical(S("identityIncrement")) is not long step)return null;
        var result=new SqlServerCompoundIdentity(shape.Type,seed,step);return result.Valid?result:null;
    }
}
