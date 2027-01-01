using System.Collections.Immutable;
using System.Data.SqlTypes;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerAdditionalScalar;

internal static class SqlServerAdditionalScalarTests
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);n++;}
        const string coll="Latin1_General_100_CI_AS_SC";
        var table=new ObjectKey(ObjectKind.Table,"dbo","items");var column=new ObjectKey(ObjectKind.Column,"dbo","n",table.Name);
        CatalogObject Column(string type,int len,int precision,int scale,bool nullable=true,string? collation=null,int ordinal=1,ObjectKey? key=null)
        {
            key??=column;
            var j=new JsonObject{["name"]=key.Name,["ordinal"]=ordinal,["typeSchema"]="sys",["typeName"]=type,["max_length"]=len,
                ["precision"]=precision,["scale"]=scale,["is_nullable"]=nullable,["is_ansi_padded"]=true,["collation_name"]=collation,
                ["generated_always_type"]=0,["xml_collection_id"]=0};
            foreach(var f in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"})j[f]=false;
            foreach(var f in new[]{"encryption_type","defaultDefinition","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[f]=null;
            return new(key,j.ToJsonString(),true,null,[table.Id]);
        }
        var shapes=new (string Type,int Length,int Precision,int Scale,Kind Kind,int Id,string? Collation,string Sql)[]
        {
            ("real",4,24,0,Kind.Real,59,null,"real"),("float",8,53,0,Kind.Float53,62,null,"float(53)"),
            ("money",8,19,4,Kind.Money,60,null,"money"),("smallmoney",4,10,4,Kind.SmallMoney,122,null,"smallmoney"),
            ("datetime",8,23,3,Kind.DateTime,61,null,"datetime"),("smalldatetime",4,16,0,Kind.SmallDateTime,58,null,"smalldatetime"),
            ("varchar",-1,0,0,Kind.VarCharMax,167,coll,"varchar(max) COLLATE "+coll),
            ("nvarchar",-1,0,0,Kind.NVarCharMax,231,coll,"nvarchar(max) COLLATE "+coll),
            ("varbinary",-1,0,0,Kind.VarBinaryMax,165,null,"varbinary(max)")
        };
        var descriptions=new Dictionary<Kind,Shape>();
        foreach(var s in shapes)
        {
            var shape=Describe(Column(s.Type,s.Length,s.Precision,s.Scale,collation:s.Collation));
            Check(shape is {CanApply:false}&&shape.Kind==s.Kind&&shape.SystemTypeId==s.Id&&Declaration(shape)==s.Sql,
                "closed exact observed native shape "+s.Type);
            descriptions.Add(s.Kind,shape!);
        }
        Check(Describe(Column("float",4,24,0))is null&&Describe(Column("real",8,53,0))is null&&Describe(Column("float",8,25,0))is null,
            "do not infer authored FLOAT(n) or REAL alias from invalid native metadata");
        Check(Describe(Column("money",8,19,3))is null&&Describe(Column("smallmoney",8,10,4))is null&&
            Describe(Column("datetime",8,27,7))is null&&Describe(Column("smalldatetime",4,16,3))is null,"legacy exact native width/precision/scale shape required");
        Check(Describe(Column("varchar",8000,0,0,collation:coll))is null&&Describe(Column("nvarchar",-1,0,0))is null&&
            Describe(Column("varbinary",-1,0,0,collation:coll))is null,"MAX distinct from finite, proper native collation required");
        var bad=Column("real",4,24,0);var json=JsonNode.Parse(bad.Definition)!.AsObject();json["typeSchema"]="custom";
        Check(Describe(bad with{Definition=json.ToJsonString()})is null,"alias schema excluded");
        json["typeSchema"]="sys";json["is_computed"]=true;
        Check(Describe(bad with{Definition=json.ToJsonString()})is null,"special feature not ordinary descriptor");
        var real=descriptions[Kind.Real];
        var max=descriptions[Kind.VarCharMax];var unicode=descriptions[Kind.NVarCharMax];var bin=descriptions[Kind.VarBinaryMax];
        Check(max is {MaxSpec.Unbounded:true,MaximumNativeBytes:int.MaxValue}&&bin.MaximumNativeBytes==int.MaxValue&&
            unicode.MaximumNativeBytes==2147483646L&&unicode.MaximumDeclaredUnicodeUnits==1073741823L&&
            max.MaxSpec!.Length is null,"native MAX finite physical capacity separate from declared unbounded type");
        NativeMetadata Meta(Shape s,int? cp=null)=>new(16,s.Ordinal,s.SystemTypeId,s.SystemTypeId,s.CatalogBytes,s.Precision,s.Scale,s.Nullable,s.Collation,cp);
        string Projection(string id)=>ModelJson.Hash(id);
        Bound B(Shape s,Representation m,int? cp=null,string projection="native_v1")=>Bind(s,Meta(s,cp),m,Projection(projection))!;
        Check(Bind(real,Meta(real) with{UserTypeId=62},Representation.Ieee754Bits,Projection("native"))is null&&
            Bind(real,Meta(real) with{MajorVersion=15},Representation.Ieee754Bits,Projection("native"))is null&&
            Bind(real,Meta(real),Representation.MoneyScaledInteger,Projection("native"))is null,
            "actual native IDs/version and representation must agree");
        var forged=real with{SystemTypeId=62,CatalogBytes=8,Precision=53};
        Check(Bind(forged,Meta(forged),Representation.Ieee754Bits,Projection("native"))is null,"forged REAL metadata cannot be rebound as float");
        Check(Bind(max,Meta(max),Representation.MaxCompleteBytes,Projection("native"))is null&&
            Bind(max,Meta(max,0),Representation.MaxCompleteBytes,Projection("native"))is null&&
            Bind(unicode,Meta(unicode,0),Representation.MaxCompleteBytes,Projection("native"))is not null&&
            Bind(bin,Meta(bin,1252),Representation.MaxCompleteBytes,Projection("native"))is null,
            "actual codepage mandatory nonnational, unicode-only collation recorded, no binary codepage");
        Witness? W(Bound b,params Cell[] values)=>Capture([b],values.Select(v=>ImmutableArray.Create(v)));
        var rb=B(real,Representation.Ieee754Bits);
        var fb=B(descriptions[Kind.Float53],Representation.Ieee754Bits);
        var plus=Ieee(0f);var minus=Ieee(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)));
        var subnormal=Ieee(BitConverter.Int32BitsToSingle(1));
        Check(W(rb,plus,minus,subnormal) is {CanApply:false} r&&SameExact(r,W(rb,subnormal,minus,plus))&&
            !SameExact(W(rb,plus),W(rb,minus))&&!SameExact(W(rb,plus),W(rb,subnormal)),
            "native IEEE sign of zero and adjacent subnormal bits not normalized");
        Check(W(rb,Ieee(float.NaN))is null&&W(rb,Ieee(float.PositiveInfinity))is null&&W(fb,Ieee(double.NegativeInfinity))is null,
            "ordinary native typed finite IEEE domain, no nonfinite coercion");
        Check(W(fb,Ieee(double.MaxValue),Ieee(double.Epsilon))is not null&&W(rb,Ieee(1.0d))is null,
            "native float53 exact 64 bits, no width coercion");
        var raw=B(real,Representation.NativeStorageBytes);
        Check(W(raw,plus)is not null&&!SameExact(W(raw,plus),W(rb,plus))&&!SameExact(W(rb,plus),W(B(real,Representation.Ieee754Bits,projection:"different"),plus)),
            "opaque native storage and IEEE projections never interchangeable");
        var money=B(descriptions[Kind.Money],Representation.MoneyScaledInteger);
        var small=B(descriptions[Kind.SmallMoney],Representation.MoneyScaledInteger);
        var min=Money(new SqlMoney(-922337203685477.5808m),Kind.Money);
        var maxMoney=Money(new SqlMoney(922337203685477.5807m),Kind.Money);
        Check(min?.ScaledMoney==long.MinValue&&maxMoney?.ScaledMoney==long.MaxValue&&W(money,min!,maxMoney!)is not null,
            "money exact 4-digit scaled signed native extremes");
        Check(W(small,Cell.Money(4,int.MinValue),Cell.Money(4,int.MaxValue))is not null&&W(small,Cell.Money(4,(long)int.MaxValue+1))is null&&
            Money(new SqlMoney(214748.3648m),Kind.SmallMoney)is null,"smallmoney scaled int32 bounds without rounding");
        Check(!SameExact(W(money,Cell.Money(8,1)),W(money,Cell.Money(8,2)))&&W(money,Cell.Money(4,1))is null,
            "one native 0.0001 unit change observed, wrong native storage refused");
        var date=B(descriptions[Kind.DateTime],Representation.LegacyNativeChronons);
        var smallDate=B(descriptions[Kind.SmallDateTime],Representation.LegacyNativeChronons);
        int earliest=new DateOnly(1753,1,1).DayNumber-new DateOnly(1900,1,1).DayNumber;
        int latest=new DateOnly(9999,12,31).DayNumber-new DateOnly(1900,1,1).DayNumber;
        Check(W(date,Cell.Chronons(8,earliest,0),Cell.Chronons(8,latest,25919999))is not null&&
            W(date,Cell.Chronons(8,earliest-1,0))is null&&W(date,Cell.Chronons(8,latest,25920000))is null,
            "legacy datetime day and 1/300-second stored chronon bounds");
        Check(W(smallDate,Cell.Chronons(4,0,0),Cell.Chronons(4,65535,1439))is not null&&
            W(smallDate,Cell.Chronons(4,65536,0))is null&&W(smallDate,Cell.Chronons(4,0,1440))is null,
            "smalldatetime unsigned day and minute units, no inferred input rounding");
        Check(!SameExact(W(date,Cell.Chronons(8,0,1)),W(date,Cell.Chronons(8,0,2)))&&
            !SameExact(W(date,Cell.Chronons(8,0,1)),W(B(descriptions[Kind.DateTime],Representation.NativeStorageBytes),Cell.Raw(8,[0,0,0,0,0,0,0,1]))),
            "adjacent datetime native chronons differ; opaque storage separate");
        var m=B(max,Representation.MaxCompleteBytes,1252);
        var u=B(unicode,Representation.MaxCompleteBytes,1252);
        var vb=B(bin,Representation.MaxCompleteBytes);
        var data=Enumerable.Repeat((byte)0x41,9001).ToImmutableArray();
        var complete=Cell.Raw(data.Length,data);
        Check(W(m,complete)is {Rows:1,Bytes:9011}&&W(vb,complete)is not null,"MAX witness retains >8000 complete native bytes");
        Check(W(m,Cell.Raw(data.Length,data.Take(8000).ToImmutableArray()))is null&&
            !SameExact(W(m,complete),W(m,Cell.Raw(data.Length,data.SetItem(9000,0x42)))),"MAX prefix truncation and tail drift refused");
        Check(W(m,Cell.Raw(int.MaxValue,[]))is null&&W(m,Cell.Raw((long)int.MaxValue+1,[]))is null,
            "huge within-native-domain exceeds bounded witness; >native max independently invalid");
        Check(W(u,Cell.Raw(4,[0x3d,0xd8,0,0xde]))is not null&&W(u,Cell.Raw(2,[0,0xd8]))is not null&&
            W(u,Cell.Raw(3,[0x3d,0xd8,0]))is null,"MAX exact UTF16 native units incl observed raw unpaired unit, no decoding");
        Check(!SameExact(W(m,complete),W(B(max,Representation.MaxCompleteBytes,65001),complete)),"observed codepage distinct even for identical ASCII bytes");
        Check(W(m,Cell.Null)is not null&&W(m,Cell.Raw(0,[]))is not null&&!SameExact(W(m,Cell.Null),W(m,Cell.Raw(0,[]))),
            "NULL and empty MAX distinct");
        var nn=Describe(Column("varbinary",-1,0,0,false))!;
        Check(W(B(nn,Representation.MaxCompleteBytes),Cell.Null)is null,"nonnullable raw witness rejects NULL");
        Check(Capture([m],[[complete]],new Limits(1,8000))is null&&Capture([m],Enumerable.Repeat(ImmutableArray.Create(Cell.Null),10001))is null,
            "complete byte/row bounds fail closed, no sampling");
        var secondKey=new ObjectKey(ObjectKind.Column,"dbo","other",table.Name);
        var second=Describe(Column("money",8,19,4,ordinal:2,key:secondKey))!;
        var secondBound=B(second,Representation.MoneyScaledInteger);
        var row1=ImmutableArray.Create(complete,Cell.Money(8,1));var row2=ImmutableArray.Create(Cell.Raw(0,[]),Cell.Money(8,2));
        var tuple=Capture([m,secondBound],[row1,row2,row1]);
        Check(SameExact(tuple,Capture([m,secondBound],[row2,row1,row1]))&&!SameExact(tuple,Capture([m,secondBound],[row1,row2]))&&
            !SameExact(tuple,Capture([m,secondBound],[row1.SetItem(1,Cell.Money(8,2)),row2.SetItem(1,Cell.Money(8,1)),row1])),
            "whole ordered tuple multiset preserves duplicates and rejects across-row swaps");
        Console.WriteLine("Total: "+n);return 0;
    }
}
