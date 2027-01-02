using System.Buffers.Binary;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using R=DbCompare.PostgreSql.PostgreSqlCatalogTupleRevision;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;

internal static class PgBroadDefaultOfflineTests
{
    private static string H(string x)=>ModelJson.Hash(x);
    private static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
    private static readonly W.EffectiveCollation Coll=new(100,"pg_catalog","default","d",-1,true,null,null,null,null,null,null,"UTF8","c","C","C",null,null,null,null);
    private static T.Observation Type(uint oid,string name,int mod,string format,short len,bool by,string storage,string send,bool text=false)=>
        new(new(oid,"pg_catalog",name,mod,format,len,by,storage,text?100U:0U,text?100U:0U,text?Coll:null),
            100,"pg_catalog",send,oid,17,true,true,true,0,0);
    private static string Raw(T.Observation t,byte[] datum,bool pad=true)
    {
        var n=t.Native;int size=datum.Length;var bytes=n.ByValue&&pad?datum.Concat(Enumerable.Repeat((byte)0,8-size)).ToArray():datum;
        return "{CONST :consttype "+n.Oid+" :consttypmod -1 :constcollid "+n.AttributeCollationOid+" :constlen "+n.Length+" :constbyval "+(n.ByValue?"true":"false")+
            " :constisnull false :location 17 :constvalue "+size+" [ "+string.Join(" ",bytes.Select(b=>unchecked((sbyte)b).ToString(System.Globalization.CultureInfo.InvariantCulture)))+" ]}";
    }
    private static byte[] Var(byte[] value)
    {
        var b=new byte[value.Length+4];BinaryPrimitives.WriteUInt32LittleEndian(b,checked((uint)b.Length<<2));value.CopyTo(b,4);return b;
    }
    private static byte[] NumericShort(int scale,int weight,bool negative,params ushort[] digits)
    {
        var b=new byte[2+digits.Length*2];ushort h=(ushort)(0x8000|(negative?0x2000:0)|(scale<<7)|(weight&0x7F));BinaryPrimitives.WriteUInt16LittleEndian(b,h);
        for(int i=0;i<digits.Length;i++)BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2+i*2),digits[i]);return Var(b);
    }
    private static L.NativeMissing Missing(T.Observation type,string hex,string tag)
    {
        var value=Convert.FromHexString(hex);var a=new byte[24+value.Length];
        BinaryPrimitives.WriteInt32BigEndian(a,1);BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(8),type.Native.Oid);
        BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(12),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(16),1);BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(20),value.Length);
        value.CopyTo(a,24);return new(true,a.ToImmutableArray(),H(tag));
    }
    private static L.NativeMissing Absent(string tag)=>new(false,[],H(tag));
    private static L.BoundDefault Bound(T.Observation type,string raw,string expected,long oid=1)
    {
        var bound=L.Bind(type,new(oid,raw,"observed native deparse",expected,H("native default"+oid)));
        Check(bound is not null&&!bound.CanApply,"bound exact native send "+type.Native.FormatType);return bound!;
    }
    internal static void Run()
    {
        var boolean=Type(16,"bool",-1,"boolean",1,true,"p","boolsend");
        var uuid=Type(2950,"uuid",-1,"uuid",16,false,"p","uuid_send");
        var text=Type(25,"text",-1,"text",-1,false,"x","textsend",true);
        var bytes=Type(17,"bytea",-1,"bytea",-1,false,"x","byteasend");
        var numeric=Type(1700,"numeric",(18<<16)+8,"numeric(18,4)",-1,false,"m","numeric_send");
        var date=Type(1082,"date",-1,"date",4,true,"p","date_send");
        var time=Type(1083,"time",6,"time(6) without time zone",8,true,"p","time_send");
        var stamp=Type(1114,"timestamp",6,"timestamp(6) without time zone",8,true,"p","timestamp_send");
        var tz=Type(1184,"timestamptz",3,"timestamp(3) with time zone",8,true,"p","timestamptz_send");
        var integer=Type(23,"int4",-1,"integer",4,true,"p","int4send");
        var b=Bound(boolean,Raw(boolean,[1]),"01");Check(b.Value.Sql=="true::pg_catalog.bool","bool literal exact");
        var guid=Bound(uuid,Raw(uuid,Convert.FromHexString("00112233445566778899aabbccddeeff")),"00112233445566778899aabbccddeeff");
        Check(guid.Value.Sql.Contains("00112233-4455-6677-8899-aabbccddeeff",StringComparison.Ordinal),"UUID standard byte ordering");
        var escaped="Å漢𝄞 '\\\n";var encoded=System.Text.Encoding.UTF8.GetBytes(escaped);
        var txt=Bound(text,Raw(text,Var(encoded)),Convert.ToHexString(encoded).ToLowerInvariant());
        Check(txt.Value.Sql.Contains("''",StringComparison.Ordinal)&&txt.Value.Sql.Contains("\\\\",StringComparison.Ordinal)&&txt.Value.Sql.Contains("\\n",StringComparison.Ordinal),"text Unicode and escaped quote/backslash/newline derived, not replayed");
        var empty=Bound(bytes,Raw(bytes,Var([])),"");var binary=Bound(bytes,Raw(bytes,Var([255,0,255])),"ff00ff");
        Check(empty.Value.BinaryHex==""&&binary.Value.Sql.Contains("ff00ff",StringComparison.Ordinal),"bytea empty distinct and exact bytes");
        var number=Bound(numeric,Raw(numeric,NumericShort(4,0,false,12,3400)),"0002000000000004000c0d48");
        Check(number.Value.Sql.Contains("12.3400",StringComparison.Ordinal),"numeric exact retained scale");
        var bigType=Type(1700,"numeric",(38<<16)+8,"numeric(38,4)",-1,false,"m","numeric_send");
        var large=L.Normalize(bigType,Raw(bigType,NumericShort(4,7,true,9999,9999,9999,9999,9999,9999,9999,9999,1234)));
        Check(large is not null&&large.Sql.Contains("-99999999999999999999999999999999.1234",StringComparison.Ordinal),"numeric precision above CLR decimal exact");
        var leap=Bound(date,Raw(date,BitConverter.GetBytes(59)),"0000003b");
        Check(leap.Value.Sql.Contains("2000-02-29",StringComparison.Ordinal),"date native epoch leap day");
        var micros=1234567L;var timeValue=Bound(time,Raw(time,BitConverter.GetBytes(micros)),Convert.ToHexString(BitConverter.GetBytes(micros).Reverse().ToArray()).ToLowerInvariant());
        Check(timeValue.Value.Sql.Contains("00:00:01.234567",StringComparison.Ordinal),"time fractional native microseconds");
        var epoch=Bound(stamp,Raw(stamp,BitConverter.GetBytes(-1L)),"ffffffffffffffff");
        var utc=Bound(tz,Raw(tz,BitConverter.GetBytes(1000L)),"00000000000003e8");
        Check(epoch.Value.Sql.Contains("1999-12-31T23:59:59.999999",StringComparison.Ordinal)&&utc.Value.Sql.Contains("2000-01-01T00:00:00.001000+00",StringComparison.Ordinal),"timestamp pre-epoch and timezone instant canonical");
        Check(L.Normalize(date,Raw(date,BitConverter.GetBytes(int.MaxValue))) is null&&L.Normalize(tz,Raw(tz,BitConverter.GetBytes(1L))) is null&&
            L.Normalize(time,Raw(time,BitConverter.GetBytes(86400000000L))) is null,"infinite/out-of-precision/special temporal forms stay closed");
        Check(L.Normalize(boolean,Raw(boolean,[2])) is null&&L.Normalize(text,Raw(text,Var([0]))) is null&&
            L.Normalize(text,"{FUNCEXPR :foo "+Raw(text,Var(encoded))+"}") is null&&L.Bind(boolean,new(1,Raw(boolean,[1]),"true","00",H("wrong"))) is null,
            "malformed boolean/text/executable AST and wrong independent send rejected");
        var small=Type(21,"int2",-1,"smallint",2,true,"p","int2send");
        var bigint=Type(20,"int8",-1,"bigint",8,true,"p","int8send");
        var fixedChar=Type(1042,"bpchar",8,"character(4)",-1,false,"x","bpcharsend",true);
        var boundedVarchar=Type(1043,"varchar",16,"character varying(12)",-1,false,"x","varcharsend",true);
        var unboundedVarchar=Type(1043,"varchar",-1,"character varying",-1,false,"x","varcharsend",true);
        var extension=new(T.Observation Type,byte[] Datum,string Wire,string History)[]{
            (small,BitConverter.GetBytes(short.MaxValue),"7fff","8000"),(bigint,BitConverter.GetBytes(long.MaxValue),"7fffffffffffffff","8000000000000000"),
            (fixedChar,Var(System.Text.Encoding.UTF8.GetBytes("é   ")),"c3a9202020","61202020"),
            (boundedVarchar,Var(System.Text.Encoding.UTF8.GetBytes("Å'漢  ")),"c38527e6bca22020","6f6c6420"),
            (unboundedVarchar,Var(System.Text.Encoding.UTF8.GetBytes("Ω尾 ")),"cea9e5b0be20","6f6c64207461696c20")};
        foreach(var c in extension)
        {
            var value=Bound(c.Type,Raw(c.Type,c.Datum),c.Wire).Value;
            Check(L.DecodeMissing(c.Type,Missing(c.Type,c.History,"distinct old"))?.BinaryHex==c.History&&c.History!=value.BinaryHex,"extension exact retained historical binary "+c.Type.Native.FormatType);
            var command=PostgreSqlAdapter.BroadDefaultAppendLiteralSql(value);
            var expected=c.Type.Native.Oid switch{21=>"'32767'::pg_catalog.int2",20=>"'9223372036854775807'::pg_catalog.int8",_=>value.Sql};
            Check(command==expected,"extension exact typed ADD command literal, no integer coercion replay "+c.Type.Native.FormatType);
        }
        Check(L.Normalize(fixedChar,Raw(fixedChar,Var(System.Text.Encoding.UTF8.GetBytes("é")))) is null&&
            L.Normalize(fixedChar,Raw(fixedChar,Var(System.Text.Encoding.UTF8.GetBytes("é   "))).Replace(":constcollid 100",":constcollid 0",StringComparison.Ordinal)) is null&&
            L.Normalize(boundedVarchar,Raw(boundedVarchar,Var(System.Text.Encoding.UTF8.GetBytes("abcdefghijklmnop")))) is null,"short bpchar, changed collation and overlong varchar reject instead of truncating or padding");
        const string charTree="{FUNCEXPR :funcid 668 :funcresulttype 1042 :funcretset false :funcvariadic false :funcformat 1 :funccollid 100 :inputcollid 100 :args ({CONST :consttype 1042 :consttypmod -1 :constcollid 100 :constlen -1 :constbyval false :constisnull false :location -1 :constvalue 9 [ 36 0 0 0 -61 -87 32 32 32 ]} {CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ 8 0 0 0 0 0 0 0 ]} {CONST :consttype 16 :consttypmod -1 :constcollid 0 :constlen 1 :constbyval true :constisnull false :location -1 :constvalue 1 [ 1 0 0 0 0 0 0 0 ]}) :location -1}";
        const string varcharTree="{FUNCEXPR :funcid 669 :funcresulttype 1043 :funcretset false :funcvariadic false :funcformat 1 :funccollid 100 :inputcollid 100 :args ({CONST :consttype 1043 :consttypmod -1 :constcollid 100 :constlen -1 :constbyval false :constisnull false :location -1 :constvalue 12 [ 48 0 0 0 -61 -123 39 -26 -68 -94 32 32 ]} {CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ 16 0 0 0 0 0 0 0 ]} {CONST :consttype 16 :consttypmod -1 :constcollid 0 :constlen 1 :constbyval true :constisnull false :location -1 :constvalue 1 [ 1 0 0 0 0 0 0 0 ]}) :location -1}";
        var charBound=L.NormalizeBoundedCharacterCoercion(fixedChar,charTree);var varcharBound=L.NormalizeBoundedCharacterCoercion(boundedVarchar,varcharTree);
        Check(charBound is {BinaryHex:"c3a9202020"}&&varcharBound is {BinaryHex:"c38527e6bca22020"}&&
            !PostgreSqlAdapter.BoundedCharacterDefaultNativeGatePassed&&L.Normalize(fixedChar,charTree) is null&&L.Normalize(boundedVarchar,varcharTree) is null,
            "observed native bounded character typmod trees derive exact padded bytes; ordinary singleton route unchanged");
        var coerced=new L.NativeDefault(1,charTree,"'é   '::character(4)","c3a9202020",H("actual attrdef"));
        Check(L.Bind(fixedChar,coerced) is null&&L.Bind(fixedChar,coerced with{BoundedCharacterCoercionEvidenceSha256=H("pinned actual cast")}) is not null&&
            L.Bind(fixedChar,coerced with{BoundedCharacterCoercionEvidenceSha256=H("pinned actual cast"),IndependentBinaryHex="c3a9"}) is null&&
            L.Bind(fixedChar,coerced with{BoundedCharacterCoercionEvidenceSha256="fake"}) is null,"explicit pinned coercion identity and independent native send required");
        foreach(var changed in new[]{charTree.Replace("funcid 668","funcid 669"),charTree.Replace("funcformat 1","funcformat 2"),charTree.Replace("funcretset false","funcretset true"),charTree.Replace("funcvariadic false","funcvariadic true"),charTree.Replace("inputcollid 100","inputcollid 0"),charTree.Replace("[ 8 0 0 0 0 0 0 0 ]","[ 9 0 0 0 0 0 0 0 ]"),charTree.Replace("[ 1 0 0 0 0 0 0 0 ]","[ 0 0 0 0 0 0 0 0 ]"),charTree.Replace("9 [ 36 0 0 0 -61 -87 32 32 32 ]","6 [ 24 0 0 0 -61 -87 ]"),charTree.Replace(" :location -1}"," :location 2}"),charTree+" {CONST fake}"})
            Check(L.NormalizeBoundedCharacterCoercion(fixedChar,changed) is null,"reject changed observed native coercion envelope or unpadded datum");
        Check(L.NormalizeBoundedCharacterCoercion(unboundedVarchar,varcharTree) is null&&L.NormalizeBoundedCharacterCoercion(fixedChar,varcharTree) is null,"wrong type/typmod/unbounded native coercion remains closed");
        var oldMissing=Missing(boolean,"00","history");
        Check(L.DecodeMissing(boolean,oldMissing)?.BinaryHex=="00"&&L.DecodeMissing(boolean,Missing(boolean,"01","history"))?.BinaryHex=="01"&&
            L.DecodeMissing(boolean,oldMissing with{ArraySend=oldMissing.ArraySend.SetItem(11,23)}) is null&&L.DecodeMissing(boolean,Missing(boolean,"02","bad")) is null,
            "exact one-dimensional native historical array, type and bytes independent of current default");

        var table=new ObjectKey(ObjectKind.Table,"bg","t");var id=new ObjectKey(ObjectKind.Column,"bg","id","t");var payload=new ObjectKey(ObjectKind.Column,"bg","flag","t");
        E.Column Col(ObjectKey key,int pos,T.Observation native,bool nullable,L.BoundDefault? current,L.NativeMissing missing,string raw,ulong version=10)
            =>new(new(key,pos,T.Describe(native)!.Type,nullable,H(key.Id+(current?.Value.Digest??"none"))),native,current,missing,version,H(raw),true,false,false,false,false);
        E.Table Table(bool source,params E.Column[] cols)=>new(table,source?"1234":"5678",1,source?10:20,source?100:200,source?101:201,source?102:202,source?103:203,
            "owner",cols.ToImmutableArray(),true,false,170012,H("logical"),H(source?"source raw":"target raw"),H("permissions"),H(source?"source meta":"target meta"));
        var leftId=Col(id,1,integer,false,null,Absent("source id"),"source id");var rightId=Col(id,1,integer,false,null,Absent("target id"),"target id");
        var desired=Col(payload,2,boolean,false,b,oldMissing,"source flag");
        var source=Table(true,leftId,desired);var target=Table(false,rightId);
        ImmutableArray<ImmutableArray<NativeScalarValue>> values=[[NativeScalarValue.NativeBytes([0,0,0,9])],[NativeScalarValue.NativeBytes([0,0,0,9])]];
        E.Rows Rows(E.Table t,ImmutableArray<ImmutableArray<NativeScalarValue>> v)=>new(t.RelationOid,t.MetadataSha256,v,true,H("rows"));
        var rule=E.DescribeAppend(E.Operation.AddRequiredDefault,source,target,[payload],Rows(target,values));
        Check(rule is not null&&!rule.CanApply&&!E.NativeGatePassed&&rule.RequiresExistingRowsConfirmation&&rule.AddedColumns[0].SourceHistory.BinaryHex=="00"&&
            rule.AddedColumns[0].Value.BinaryHex=="01","required DEFAULT appends current literal rather than source historical missing");
        var actual=desired with{HistoricalMissing=Missing(boolean,"01","target history"),CurrentDefault=Bound(boolean,Raw(boolean,[1]),"01",2),AttributeVersion=11,AttributeRawSha256=H("new attr")};
        var after=target with{Columns=[rightId,actual],MetadataSha256=H("after")};
        var extended=values.Select(r=>r.Add(NativeScalarValue.NativeBytes([1]))).ToImmutableArray();
        Check(E.MatchesAfter(rule!,source,after,Rows(after,extended))&&!E.MatchesAfter(rule!,source,after with{Columns=[rightId,actual with{HistoricalMissing=oldMissing}]},Rows(after,extended))&&
            !E.MatchesAfter(rule!,source,after,Rows(after,extended.RemoveAt(0))),"required DEFAULT exact full tuples and new missing value; duplicate loss rejected");
        var nullableSource=source with{Columns=[leftId,desired with{Scalar=desired.Scalar with{Nullable=true}}]};
        Check(E.DescribeAppend(E.Operation.AddNullableDefault,nullableSource,target,[payload],Rows(target,values))?.RequiresExistingRowsConfirmation==true,
            "nullable ADD DEFAULT also fills historical values and needs confirmation");

        var tk=new ObjectKey(ObjectKind.Column,"bg","value","t");
        L.BoundDefault TextValue(string s,long oid){var v=System.Text.Encoding.UTF8.GetBytes(s);return Bound(text,Raw(text,Var(v)),Convert.ToHexString(v).ToLowerInvariant(),oid);}
        var oldDefault=TextValue("old future",3);var newDefault=TextValue("new future",4);var history=Missing(text,Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes("historical")).ToLowerInvariant(),"old history");
        var oldColumn=Col(tk,2,text,true,oldDefault,history,"old attr") with{TupleRevision=new R(100,1,2),DefaultRevision=new R(101,1,3)};
        var newColumn=Col(tk,2,text,true,newDefault,Absent("source history"),"source attr") with{TupleRevision=new R(200,1,2),DefaultRevision=new R(201,1,3)};
        var futureSource=Table(true,leftId,newColumn);var futureTarget=Table(false,rightId,oldColumn);
        var oldRows=values.Select(r=>r.Add(NativeScalarValue.NativeBytes(System.Text.Encoding.UTF8.GetBytes("historical").ToImmutableArray()))).ToImmutableArray();
        var future=E.DescribeFuture(futureSource,futureTarget,tk,Rows(futureTarget,oldRows));
        var futureAfter=futureTarget with{Columns=[rightId,newColumn with{HistoricalMissing=history,AttributeVersion=oldColumn.AttributeVersion,AttributeRawSha256=H("new raw"),TupleRevision=new R(102,1,4),DefaultRevision=new R(102,1,5)}],MetadataSha256=H("future meta")};
        Check(future is not null&&!future.CanApply&&!future.ChangesExistingRows&&E.FutureAfter(future,futureSource,futureAfter,Rows(futureAfter,oldRows)),
            "SET DEFAULT future only preserves previous independent historical missing and existing values");
        var corrupted=futureAfter with{Columns=[rightId,futureAfter.Columns[1] with{HistoricalMissing=Missing(text,newDefault.Value.BinaryHex,"wrong replacement")} ]};
        Check(!E.FutureAfter(future!,futureSource,corrupted,Rows(corrupted,oldRows)),"SET DEFAULT cannot rewrite historical missing even when new default is valid");
        Check(E.FutureAfterFailure(future!,futureSource,corrupted,Rows(corrupted,oldRows))=="historical_missing","future diagnostic classifies historical value drift");
        Check(E.FutureAfterFailure(future!,futureSource,futureAfter with{RawUnselectedSha256=H("raw drift")},Rows(futureAfter,oldRows))=="raw_ledger","future diagnostic classifies raw ledger drift");
        var changedToken=futureAfter with{Columns=[rightId,futureAfter.Columns[1] with{AttributeVersion=oldColumn.AttributeVersion+1}]};
        Check(E.FutureAfterFailure(future!,futureSource,changedToken,Rows(changedToken,oldRows))=="attribute_token","future rejects unexpected attver change");
        var unchangedTuple=futureAfter with{Columns=[rightId,futureAfter.Columns[1] with{TupleRevision=oldColumn.TupleRevision}]};
        Check(E.FutureAfterFailure(future!,futureSource,unchangedTuple,Rows(unchangedTuple,oldRows))=="attribute_tuple_revision","future requires revised actual attribute xmin and ctid");
        var unchangedDefault=futureAfter with{Columns=[rightId,futureAfter.Columns[1] with{DefaultRevision=oldColumn.DefaultRevision}]};
        Check(E.FutureAfterFailure(future!,futureSource,unchangedDefault,Rows(unchangedDefault,oldRows))=="default_tuple_revision","future requires revised actual attrdef tuple");
        Check(E.DescribeFuture(futureSource,futureTarget with{Columns=[rightId,oldColumn with{TupleRevision=null}]},tk,Rows(futureTarget,oldRows)) is null,"future missing original tuple proof rejected");
        Check(E.FutureAfterFailure(future!,futureSource,futureAfter,Rows(futureAfter,oldRows.RemoveAt(0)))=="rows","future diagnostic detects duplicate loss");
    }
}
