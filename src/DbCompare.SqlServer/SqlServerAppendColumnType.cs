using System.Text.Json.Nodes;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Scalar metadata mapping for independent ordinary append; does not broaden
// the legacy SafeColumnDefinition or admit any new writer.
internal static class SqlServerAppendColumnType
{
    internal sealed record Shape(NativeScalarSpec Spec,int SystemTypeId,int Bytes,int Precision,int Scale);
    static string? S(JsonNode n,string k)=>n[k] is JsonValue v&&v.TryGetValue<string>(out var x)?x:null;
    static int? I(JsonNode n,string k)=>n[k] is JsonValue v&&v.TryGetValue<int>(out var x)?x:null;
    static bool B(JsonNode n,string k,bool expected)=>n[k] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==expected;

    internal static Shape? FromCatalog(JsonObject j)
    {
        try
        {
            if(S(j,"typeSchema")!="sys"||S(j,"typeName") is not {} type||I(j,"max_length") is not int length||
                I(j,"precision") is not int precision||I(j,"scale") is not int scale||!j.ContainsKey("collation_name"))return null;
            NativeScalarKind kind;int id;int expectedLength;int expectedPrecision;int expectedScale=0;int? units=null,p=null,s=null;
            bool character=false;
            switch(type)
            {
                case "tinyint":kind=NativeScalarKind.TinyInt;id=48;expectedLength=1;expectedPrecision=3;break;
                case "smallint":kind=NativeScalarKind.SmallInt;id=52;expectedLength=2;expectedPrecision=5;break;
                case "int":kind=NativeScalarKind.Int;id=56;expectedLength=4;expectedPrecision=10;break;
                case "bigint":kind=NativeScalarKind.BigInt;id=127;expectedLength=8;expectedPrecision=19;break;
                case "bit":kind=NativeScalarKind.Bit;id=104;expectedLength=1;expectedPrecision=1;break;
                case "uniqueidentifier":kind=NativeScalarKind.UniqueIdentifier;id=36;expectedLength=16;expectedPrecision=0;break;
                case "char":case "varchar":case "nchar":case "nvarchar":case "binary":case "varbinary":
                    bool unicode=type is "nchar" or "nvarchar";
                    character=type is "char" or "varchar" or "nchar" or "nvarchar";
                    if(length is <1 or >8000||unicode&&length%2!=0||!B(j,"is_ansi_padded",true))return null;
                    (kind,id)=type switch
                    {
                        "char"=>(NativeScalarKind.Char,175),"varchar"=>(NativeScalarKind.VarChar,167),
                        "nchar"=>(NativeScalarKind.NChar,239),"nvarchar"=>(NativeScalarKind.NVarChar,231),
                        "binary"=>(NativeScalarKind.Binary,173),_=>(NativeScalarKind.VarBinary,165)
                    };
                    units=unicode?length/2:length;expectedLength=length;expectedPrecision=0;break;
                case "decimal":case "numeric":
                    if(precision is <1 or >38||scale<0||scale>precision)return null;
                    kind=type=="decimal"?NativeScalarKind.Decimal:NativeScalarKind.Numeric;id=type=="decimal"?106:108;
                    p=precision;s=scale;expectedPrecision=precision;expectedScale=scale;
                    expectedLength=precision<=9?5:precision<=19?9:precision<=28?13:17;break;
                case "date":kind=NativeScalarKind.Date;id=40;expectedLength=3;expectedPrecision=10;break;
                case "time":case "datetime2":case "datetimeoffset":
                    if(scale is <0 or >7)return null;
                    (kind,id)=type switch {"time"=>(NativeScalarKind.Time,41),"datetime2"=>(NativeScalarKind.DateTime2,42),_=>(NativeScalarKind.DateTimeOffset,43)};
                    s=scale;expectedScale=scale;expectedPrecision=(type switch{"time"=>8,"datetime2"=>19,_=>26})+(scale==0?0:scale+1);
                    expectedLength=(type switch{"time"=>0,"datetime2"=>3,_=>5})+(scale<=2?3:scale<=4?4:5);break;
                default:return null;
            }
            if(length!=expectedLength||precision!=expectedPrecision||scale!=expectedScale)return null;
            NativeScalarCollation? collation=null;
            if(character)
            {
                if(S(j,"collation_name") is not {Length:>0} name||name.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c=='_')))return null;
                collation=new("",name);
            }
            else if(j["collation_name"] is not null)return null;
            var spec=NativeScalarContract.Validate(new(Engine.SqlServer,kind,Length:units,Precision:p,Scale:s,Collation:collation));
            return new(spec,id,length,precision,scale);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or FormatException){return null;}
    }
}
