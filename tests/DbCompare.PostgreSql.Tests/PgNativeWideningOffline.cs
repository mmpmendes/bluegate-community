using System.Globalization;
using DbCompare.Core;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;

internal static class PgNativeWideningOffline
{
    internal static int Run()
    {
        var passes=0;void Check(bool yes,string label){if(!yes)throw new InvalidOperationException(label);passes++;Console.WriteLine("PASS PG native widening: "+label);}
        var col=new ObjectKey(ObjectKind.Column,"lab","n","t");
        var locale=new W.EffectiveCollation(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,
            "UTF8","c","C.UTF-8","C.UTF-8",null,null,null,null);
        W.NativeType Var(int n)=>new(1043,"pg_catalog","varchar",n+4,"character varying("+n+")",-1,false,"x",100,100,locale);
        W.NativeType Num(int p,int s)=>new(1700,"pg_catalog","numeric",((p<<16)|(s&2047))+4,"numeric("+p+","+s+")",-1,false,"m",0,0,null);
        W.NativeType Time(uint oid,string name,string canonical,int p)=>new(oid,"pg_catalog",name,p,canonical.Replace("P",p.ToString(CultureInfo.InvariantCulture)),8,true,"p",0,0,null);
        W.NativeType Small()=>new(21,"pg_catalog","int2",-1,"smallint",2,true,"p",0,0,null);
        W.NativeType Int()=>new(23,"pg_catalog","int4",-1,"integer",4,true,"p",0,0,null);
        W.NativeType Big()=>new(20,"pg_catalog","int8",-1,"bigint",8,true,"p",0,0,null);
        W.Observation Obs(W.NativeType t,bool source)=>new(col,t,1,true,t.Storage,"",-1,null,true,0,false,false,false,false,false,
            170012,source?101UL:102UL,20,30,40,50,60,ModelJson.Hash(source?"source":"target"));
        W.Rule? Rule(W.NativeType old,W.NativeType newer)=>W.Describe(Obs(newer,true),Obs(old,false));
        Check(Rule(Var(1),Var(10485760)) is {CanApply:false,RequiresNativeTrial:true,Physical:W.PhysicalExpectation.SameRepresentationTrialRequired},"finite varchar complete legal length domain");
        Check(Rule(Var(300),Var(301)) is {OldType.Length:300,NewType.Length:301},"length beyond older route still descriptor-only");
        Check(Rule(Var(12),Var(12)) is null&&Rule(Var(12),Var(8)) is null,"equal and shrink blocked");
        Check(W.Decode(Var(0)) is null&&W.Decode(Var(10485761)) is null&&W.Decode(Var(5) with{Typmod=-1,FormatType="character varying"}) is null,"invalid and unlimited varchar excluded");
        Check(W.Decode(Var(5) with{FormatType="varchar(5)"}) is null&&W.Decode(Var(5) with{Schema="custom"}) is null&&W.Decode(Var(5) with{Name="bpchar"}) is null,"alias, domain and native type mismatch blocked");
        Check(Rule(Var(4),Var(8) with{Collation=locale with{DatabaseCollate="C"}}) is null,"database default collation mismatch");
        Check(Rule(Var(4),Var(8) with{Collation=locale with{DatabaseEncoding="LATIN1"}}) is null,"encoding mismatch");
        Check(Rule(Var(4),Var(8) with{Collation=locale with{DatabaseCatalogVersion="x",DatabaseActualVersion="y"}}) is null,"stale database collation version rejected");
        Check(W.Decode(Var(8) with{AttributeCollationOid=951,Collation=locale with{Oid=951,Name="C",Provider="c"}}) is null,"explicit collation requires separate native proof");
        Check(W.Decode(Var(8) with{Storage="p"}) is null&&W.Decode(Var(8) with{TypeCollationOid=0}) is null,"native storage/type collation mismatch");
        Check(Rule(Num(5,2),Num(9,2)) is {Physical:W.PhysicalExpectation.SameRepresentationTrialRequired},"numeric precision grow while scale same");
        Check(Rule(Num(5,2),Num(8,4)) is {Physical:W.PhysicalExpectation.RewriteMayBeRequired},"numeric grows integral and fractional capacity");
        Check(Rule(Num(5,2),Num(5,3)) is null&&Rule(Num(8,4),Num(9,2)) is null,"numeric integral loss or fractional loss blocked");
        Check(Rule(Num(3,-2),Num(5,-1)) is not null&&Rule(Num(3,-2),Num(6,0)) is not null,"negative scale containment");
        Check(Rule(Num(3,-2),Num(3,-1)) is null&&Rule(Num(3,-2),Num(7,-3)) is null,"negative-scale capacity or granularity loss blocked");
        Check(Rule(Num(3,5),Num(4,6)) is not null&&Rule(Num(3,5),Num(3,6)) is null,"scale larger than precision is not clamped");
        Check(W.Decode(Num(1000,-1000)) is {Precision:1000,Scale:-1000}&&W.Decode(Num(1,1000)) is {Precision:1,Scale:1000},"native precision/scale extremes decoded");
        Check(W.Decode(Num(1001,0)) is null&&W.Decode(Num(1,-1001)) is null&&W.Decode(Num(1,1001)) is null,"out-of-domain numeric typmods rejected");
        Check(W.Decode(Num(5,2) with{Typmod=Num(5,2).Typmod|4096}) is null&&W.Decode(Num(5,2) with{FormatType="numeric(5, 2)"}) is null,"reserved numeric typmod bits and noncanonical format rejected");
        foreach(var (oid,name,canonical) in new[]{(1083U,"time","time(P) without time zone"),(1114U,"timestamp","timestamp(P) without time zone"),(1184U,"timestamptz","timestamp(P) with time zone")})
        {
            Check(Rule(Time(oid,name,canonical,0),Time(oid,name,canonical,6)) is {Physical:W.PhysicalExpectation.SameRepresentationTrialRequired},"same native temporal kind widens explicit fractional precision: "+name);
            Check(Rule(Time(oid,name,canonical,6),Time(oid,name,canonical,4)) is null&&W.Decode(Time(oid,name,canonical,7)) is null&&
                W.Decode(Time(oid,name,canonical,6) with{Typmod=-1}) is null,"temporal shrink/invalid/unbounded blocked: "+name);
        }
        Check(Rule(Time(1114,"timestamp","timestamp(P) without time zone",2),Time(1184,"timestamptz","timestamp(P) with time zone",6)) is null,"timestamp cannot silently change timezone semantics");
        Check(Rule(Small(),Int()) is {Physical:W.PhysicalExpectation.IntegerRewriteRequired}&&Rule(Int(),Big()) is {Physical:W.PhysicalExpectation.IntegerRewriteRequired}&&
            Rule(Small(),Big()) is {Physical:W.PhysicalExpectation.IntegerRewriteRequired},"all directed native integer widening widths distinct rewrite route");
        Check(Rule(Big(),Int()) is null&&Rule(Int(),Num(30,0)) is null&&Rule(Var(5),Num(30,0)) is null,"narrowing and unrelated casts not admitted");
        Check(W.Decode(Big() with{Length=4}) is null&&W.Decode(Small() with{ByValue=false}) is null,"native physical integer layout exact");
        var old=Obs(Small(),false);var desired=Obs(Int(),true);
        Check(W.Describe(desired with{Nullable=false},old) is null&&W.Describe(desired with{Position=2},old) is null,"nullability/ordinal changes unrelated");
        Check(W.Describe(desired with{HasDefault=true},old) is null&&W.Describe(desired with{HasMissingValue=true},old) is null&&
            W.Describe(desired with{Generated=true},old) is null&&W.Describe(desired with{Identity=true},old) is null&&W.Describe(desired with{OwnedSequence=true},old) is null,
            "dependent default/identity/generated/sequence metadata excluded");
        Check(W.Describe(desired with{Compression="p"},old) is null&&W.Describe(desired with{StatisticsTarget=0},old) is null&&
            W.Describe(desired with{AttributeOptions="custom"},old) is null&&W.Describe(desired with{Local=false},old) is null,"storage policy or inheritance unsupported");
        Check(W.Describe(desired with{SystemIdentifier=old.SystemIdentifier},old) is null&&W.Describe(desired with{NativeEvidenceSha256="x"},old) is null&&
            W.Describe(desired with{ServerVersionNumber=170011},old) is null,"distinct physical endpoints, version and evidence digest mandatory");
        Check(W.Describe(desired,old)?.Digest!=W.Describe(desired with{NativeEvidenceSha256=ModelJson.Hash("changed")},old)?.Digest,"raw native evidence bound");
        Check(W.Describe(desired,old)?.Digest!=W.Describe(desired,old with{AttributeVersion=61})?.Digest,"physical attribute generation bound");
        Console.WriteLine("PG native widening descriptor checks: "+passes);return 0;
    }
}
