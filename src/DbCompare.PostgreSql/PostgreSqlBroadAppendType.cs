using System.Globalization;
using DbCompare.Core;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;

namespace DbCompare.PostgreSql;

// Native append has no conversion of old values: the exact type and binary
// send representation of each retained column is bound separately. New
// declarations come from a closed native vocabulary, never SQL fragments.
internal static class PostgreSqlBroadAppendType
{
    internal sealed record Observation(W.NativeType Native,uint SendOid,string SendSchema,string SendName,uint SendArgumentOid,uint SendResultOid,bool SendPinnedOrdinary,
        bool DefinedBaseType,bool Local,int InheritanceCount,int Dimensions);
    internal sealed record Declaration(NativeScalarSpec Type,string Canonical,string Sql,string SendSql,string Digest)
    {internal bool CanApply=>false;}
    private static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private static bool DefaultCollation(W.NativeType t)
    {
        var c=t.Collation;
        return t.TypeCollationOid==100&&t.AttributeCollationOid==100&&c is {Oid:100,Schema:"pg_catalog",Name:"default",Provider:"d",Encoding:-1,Deterministic:true,
            Locale:null,Collate:null,CType:null,IcuRules:null,CatalogVersion:null,ActualVersion:null,DatabaseEncoding:"UTF8",DatabaseProvider:"c",DatabaseLocale:null,DatabaseIcuRules:null}&&
            !string.IsNullOrWhiteSpace(c.DatabaseCollate)&&!string.IsNullOrWhiteSpace(c.DatabaseCType)&&c.DatabaseCatalogVersion==c.DatabaseActualVersion;
    }
    private static NativeScalarCollation? Collation(W.NativeType t)=>DefaultCollation(t)?new(t.Collation!.Schema,t.Collation.Name,t.Collation.DatabaseProvider,
        t.Collation.DatabaseCollate+"|"+t.Collation.DatabaseCType,t.Collation.DatabaseCatalogVersion,t.Collation.Deterministic):null;
    private static bool NonCollatable(W.NativeType t)=>t.TypeCollationOid==0&&t.AttributeCollationOid==0&&t.Collation is null;
    internal static Declaration? Describe(Observation o)
    {
        if(o is null||!o.DefinedBaseType||!o.Local||o.InheritanceCount!=0||o.Dimensions!=0||!o.SendPinnedOrdinary||
            o.SendOid is 0 or >=16384||o.SendSchema!="pg_catalog"||o.SendArgumentOid!=o.Native.Oid||o.SendResultOid!=17||o.Native.Schema!="pg_catalog")return null;
        var t=o.Native;NativeScalarSpec? spec=null;string? canonical=null,sql=null,send=null;
        var coll=Collation(t);bool plain=NonCollatable(t);var type=t.Name;
        void Fixed(uint oid,string internalName,string display,NativeScalarKind kind,short length,bool byValue,string sendName)
        {
            if(t.Oid==oid&&type==internalName&&t.Typmod==-1&&t.Length==length&&t.ByValue==byValue&&t.Storage=="p"&&plain)
            {spec=new(Engine.PostgreSql,kind);canonical=display;sql="pg_catalog."+internalName;send=sendName;}
        }
        Fixed(21,"int2","smallint",NativeScalarKind.SmallInt,2,true,"int2send");
        Fixed(23,"int4","integer",NativeScalarKind.Int,4,true,"int4send");
        Fixed(20,"int8","bigint",NativeScalarKind.BigInt,8,true,"int8send");
        Fixed(16,"bool","boolean",NativeScalarKind.Boolean,1,true,"boolsend");
        Fixed(2950,"uuid","uuid",NativeScalarKind.Uuid,16,false,"uuid_send");
        Fixed(1082,"date","date",NativeScalarKind.Date,4,true,"date_send");
        if(t.Length==-1&&!t.ByValue)
        {
            if(t is {Oid:17,Name:"bytea",Typmod:-1,Storage:"x"}&&plain)
            {spec=new(Engine.PostgreSql,NativeScalarKind.Bytea,Unbounded:true);canonical="bytea";sql="pg_catalog.bytea";send="byteasend";}
            if(t is {Oid:25,Name:"text",Typmod:-1,Storage:"x"}&&coll is not null)
            {spec=new(Engine.PostgreSql,NativeScalarKind.Text,Unbounded:true,Collation:coll);canonical="text";sql="pg_catalog.text";send="textsend";}
            if(t is {Oid:1043,Name:"varchar",Storage:"x"}&&coll is not null&&(t.Typmod==-1||t.Typmod is >=5 and <=10485764))
            {
                var length=t.Typmod==-1?(int?)null:t.Typmod-4;
                spec=new(Engine.PostgreSql,NativeScalarKind.VarChar,Length:length,Unbounded:length is null,Collation:coll);
                canonical="character varying"+(length is null?"":"("+N(length.Value)+")");sql="pg_catalog.varchar"+(length is null?"":"("+N(length.Value)+")");send="varcharsend";
            }
            if(t is {Oid:1042,Name:"bpchar",Storage:"x"}&&coll is not null&&t.Typmod is >=5 and <=10485764)
            {spec=new(Engine.PostgreSql,NativeScalarKind.Char,Length:t.Typmod-4,Collation:coll);canonical="character("+N(t.Typmod-4)+")";sql="pg_catalog.bpchar("+N(t.Typmod-4)+")";send="bpcharsend";}
            if(t is {Oid:1700,Name:"numeric",Storage:"m"}&&plain)
            {
                if(t.Typmod==-1){spec=new(Engine.PostgreSql,NativeScalarKind.Numeric,Unbounded:true);canonical="numeric";sql="pg_catalog.numeric";send="numeric_send";}
                else if(W.Decode(t) is {Kind:W.Kind.Numeric,Precision:int p,Scale:int s})
                {spec=new(Engine.PostgreSql,NativeScalarKind.Numeric,Precision:p,Scale:s);canonical="numeric("+N(p)+","+N(s)+")";sql="pg_catalog."+canonical;send="numeric_send";}
            }
        }
        void Temporal(uint oid,string internalName,string display,string suffix,NativeScalarKind kind,string sendName)
        {
            if(t.Oid!=oid||type!=internalName||t.Length!=8||!t.ByValue||t.Storage!="p"||!plain||t.Typmod is < -1 or >6)return;
            var scale=t.Typmod==-1?6:t.Typmod;spec=new(Engine.PostgreSql,kind,Scale:scale);
            var precision=t.Typmod==-1?"":"("+N(scale)+")";canonical=display+precision+" "+suffix;sql="pg_catalog."+internalName+precision;send=sendName;
        }
        Temporal(1083,"time","time","without time zone",NativeScalarKind.Time,"time_send");
        Temporal(1114,"timestamp","timestamp","without time zone",NativeScalarKind.Timestamp,"timestamp_send");
        Temporal(1184,"timestamptz","timestamp","with time zone",NativeScalarKind.TimestampTz,"timestamptz_send");
        if(spec is null||sql is null||send is null||canonical!=t.FormatType||o.SendName!=send)return null;
        try{_=NativeScalarContract.Validate(spec);}catch(PlanBlockedException){return null;}
        return new(spec,canonical!,sql,"pg_catalog."+send,ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_native_broad_append_type_v1",Observation=o,Type=spec,Sql=sql,Send=send})));
    }
}
