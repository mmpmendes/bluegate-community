using System.Collections.Immutable;
using System.Text;
using DbCompare.Core;

internal static class NativeScalarContractTests
{
    internal static void Run(Action<bool,string> check)
    {
        var sql=Engine.SqlServer;var pg=Engine.PostgreSql;
        var sc=new NativeScalarCollation("","Latin1_General_100_CI_AS");
        var pc=new NativeScalarCollation("pg_catalog","default","libc","C.UTF-8","1",true);
        NativeScalarSpec T(Engine e,NativeScalarKind k,int? n=null,bool max=false,int? p=null,int? s=null,NativeScalarCollation? c=null)=>new(e,k,n,max,p,s,c);
        void Good(NativeScalarSpec x,string label)=>check(NativeScalarContract.Validate(x)==x&&NativeScalarContract.Digest(x).Length==64,label);
        void Bad(string code,Action a,string label)
        {
            try{a();check(false,label);}catch(PlanBlockedException e){check(e.Code==code,label);}
        }
        void No(NativeScalarSpec x,string code,string label)=>Bad(code,()=>NativeScalarContract.Validate(x),label);
        foreach(var kind in new[]{NativeScalarKind.TinyInt,NativeScalarKind.SmallInt,NativeScalarKind.Int,NativeScalarKind.BigInt,
            NativeScalarKind.Bit,NativeScalarKind.Date,NativeScalarKind.UniqueIdentifier})Good(T(sql,kind),"SQL scalar "+kind);
        foreach(var kind in new[]{NativeScalarKind.SmallInt,NativeScalarKind.Int,NativeScalarKind.BigInt,NativeScalarKind.Boolean,NativeScalarKind.Date,NativeScalarKind.Uuid})
            Good(T(pg,kind),"PG scalar "+kind);
        No(T(pg,NativeScalarKind.TinyInt),"native_scalar_family","PG tinyint rejected");
        No(T(pg,NativeScalarKind.Bit),"native_scalar_family","PG bit-string not coerced to boolean");
        No(T(sql,NativeScalarKind.Boolean),"native_scalar_family","SQL bool not coerced to native bit");
        No(T(sql,NativeScalarKind.Timestamp),"native_scalar_family","SQL rowversion not treated as temporal timestamp");
        No(T(pg,NativeScalarKind.Decimal,p:8,s:2),"native_scalar_family","PG alias normalizes to native numeric, not SQL decimal");
        No(T(pg,NativeScalarKind.NVarChar,10,c:pc),"native_scalar_family","PG Unicode engine does not invent nvarchar");
        No(T(sql,NativeScalarKind.Uuid),"native_scalar_family","GUID not silently replaced with PG UUID");
        check(NativeScalarContract.IntegerRange(T(sql,NativeScalarKind.TinyInt))==(0L,255L)&&NativeScalarContract.IntegerRange(T(pg,NativeScalarKind.BigInt))==(long.MinValue,long.MaxValue),"exact integer native bounds");
        foreach(var (e,k,c,n) in new[]{(sql,NativeScalarKind.VarChar,sc,8000),(sql,NativeScalarKind.Char,sc,8000),(sql,NativeScalarKind.NVarChar,sc,4000),(sql,NativeScalarKind.NChar,sc,4000),
            (sql,NativeScalarKind.Binary,(NativeScalarCollation?)null,8000),(sql,NativeScalarKind.VarBinary,null,8000),(pg,NativeScalarKind.Char,pc,10485760),(pg,NativeScalarKind.VarChar,pc,10485760)})
        {
            Good(T(e,k,1,c:c),e+" minimum declared length "+k);Good(T(e,k,n,c:c),e+" maximum declared length "+k);
            No(T(e,k,n+1,c:c),"native_scalar_length",e+" declared length overflow "+k);
            No(T(e,k,0,c:c),"native_scalar_length",e+" zero declared length "+k);
        }
        foreach(var k in new[]{NativeScalarKind.VarChar,NativeScalarKind.NVarChar,NativeScalarKind.VarBinary})
            Good(T(sql,k,max:true,c:k==NativeScalarKind.VarBinary?null:sc),"SQL MAX explicit shape "+k);
        Good(T(pg,NativeScalarKind.VarChar,max:true,c:pc),"PG unconstrained varchar explicit shape");
        Good(T(pg,NativeScalarKind.Text,max:true,c:pc),"PG text intrinsic unbounded");
        Good(T(pg,NativeScalarKind.Bytea,max:true),"PG bytea intrinsic unbounded");
        No(T(sql,NativeScalarKind.Char,max:true,c:sc),"native_scalar_length","SQL fixed CHAR MAX rejected");
        No(T(sql,NativeScalarKind.NVarChar,4000,true,c:sc),"native_scalar_length","Finite/MAX ambiguity rejected");
        No(T(pg,NativeScalarKind.Text,8,c:pc),"native_scalar_length","PG text does not accept finite declaration");
        No(T(pg,NativeScalarKind.Bytea),"native_scalar_length","PG bytea requires explicit intrinsic unbounded");
        No(T(sql,NativeScalarKind.VarChar,10),"native_scalar_collation","Unobserved textual collation rejected");
        No(T(pg,NativeScalarKind.VarChar,10,c:pc with{Schema=""}),"native_scalar_collation","PG collation schema required");
        No(T(sql,NativeScalarKind.VarChar,10,c:sc with{Schema="dbo"}),"native_scalar_collation","SQL collation not schema-qualified");
        No(T(sql,NativeScalarKind.Int,c:sc),"native_scalar_collation","Nontext collation rejected");
        No(T(pg,NativeScalarKind.Char,10,c:pc with{Name=new string('é',32)}),"native_scalar_collation","PG collation native UTF8 name capacity");
        No(T(sql,NativeScalarKind.VarChar,10,c:sc with{Name="bad\uD800"}),"native_scalar_collation","Malformed collation Unicode refused");
        foreach(var k in new[]{NativeScalarKind.Decimal,NativeScalarKind.Numeric})
        {
            Good(T(sql,k,p:38,s:38),"SQL maximum precision/scale "+k);
            Good(T(sql,k,p:1,s:0),"SQL minimum precision "+k);
            No(T(sql,k,p:39,s:0),"native_scalar_precision","SQL precision >38 rejected");
            No(T(sql,k,p:5,s:6),"native_scalar_precision","SQL scale greater than precision rejected");
            No(T(sql,k,p:5,s:-1),"native_scalar_precision","SQL negative scale rejected");
        }
        Good(T(pg,NativeScalarKind.Numeric,p:1000,s:-1000),"PG independent negative scale limit");
        Good(T(pg,NativeScalarKind.Numeric,p:1,s:1000),"PG independent greater-than-precision scale limit");
        Good(T(pg,NativeScalarKind.Numeric,max:true),"PG unconstrained numeric shape separate");
        No(T(pg,NativeScalarKind.Numeric,p:1001,s:0),"native_scalar_precision","PG precision overflow rejected");
        No(T(pg,NativeScalarKind.Numeric,p:1,s:-1001),"native_scalar_precision","PG scale underflow rejected");
        No(T(pg,NativeScalarKind.Numeric,p:1,s:1001),"native_scalar_precision","PG scale overflow rejected");
        No(T(pg,NativeScalarKind.Numeric,p:1,s:0,max:true),"native_scalar_precision","PG mixed constrained/unconstrained rejected");
        foreach(var (e,k,max) in new[]{(sql,NativeScalarKind.Time,7),(sql,NativeScalarKind.DateTime2,7),(sql,NativeScalarKind.DateTimeOffset,7),(pg,NativeScalarKind.Time,6),(pg,NativeScalarKind.Timestamp,6),(pg,NativeScalarKind.TimestampTz,6)})
        {
            Good(T(e,k,s:0),e+" minimum temporal precision "+k);Good(T(e,k,s:max),e+" maximum temporal precision "+k);
            No(T(e,k,s:max+1),"native_scalar_precision",e+" temporal precision overflow "+k);
            No(T(e,k),"native_scalar_precision",e+" unobserved temporal precision rejected "+k);
        }
        check(!NativeScalarContract.IsWidening(T(sql,NativeScalarKind.Int),T(pg,NativeScalarKind.BigInt)),"No cross-engine widening");
        check(NativeScalarContract.IsWidening(T(sql,NativeScalarKind.TinyInt),T(sql,NativeScalarKind.SmallInt))&&
            NativeScalarContract.IsWidening(T(pg,NativeScalarKind.SmallInt),T(pg,NativeScalarKind.BigInt))&&
            !NativeScalarContract.IsWidening(T(sql,NativeScalarKind.SmallInt),T(sql,NativeScalarKind.TinyInt)),"Nested integer ranges only");
        check(NativeScalarContract.IsWidening(T(sql,NativeScalarKind.NVarChar,8,c:sc),T(sql,NativeScalarKind.NVarChar,16,c:sc))&&
            NativeScalarContract.IsWidening(T(sql,NativeScalarKind.VarBinary,8),T(sql,NativeScalarKind.VarBinary,16)),"Finite native variable text/bin widening");
        check(!NativeScalarContract.IsWidening(T(sql,NativeScalarKind.Char,8,c:sc),T(sql,NativeScalarKind.Char,16,c:sc))&&
            !NativeScalarContract.IsWidening(T(sql,NativeScalarKind.VarChar,8,c:sc),T(sql,NativeScalarKind.VarChar,max:true,c:sc))&&
            !NativeScalarContract.IsWidening(T(sql,NativeScalarKind.VarChar,8,c:sc),T(sql,NativeScalarKind.NVarChar,16,c:sc)),"Fixed padding/MAX/encoding changes not widening candidates");
        check(!NativeScalarContract.IsWidening(T(pg,NativeScalarKind.VarChar,8,c:pc),T(pg,NativeScalarKind.VarChar,16,c:pc with{Version="2"})),"Collation observation change blocked");
        check(NativeScalarContract.IsWidening(T(sql,NativeScalarKind.Decimal,p:12,s:2),T(sql,NativeScalarKind.Decimal,p:16,s:4))&&
            !NativeScalarContract.IsWidening(T(sql,NativeScalarKind.Decimal,p:12,s:2),T(sql,NativeScalarKind.Decimal,p:12,s:4)),"Exact numeric requires both fractional and integral capacity");
        check(NativeScalarContract.IsWidening(T(pg,NativeScalarKind.Numeric,p:4,s:-2),T(pg,NativeScalarKind.Numeric,p:8,s:1))&&
            !NativeScalarContract.IsWidening(T(pg,NativeScalarKind.Numeric,p:4,s:-2),T(pg,NativeScalarKind.Numeric,p:7,s:2))&&
            NativeScalarContract.IsWidening(T(pg,NativeScalarKind.Numeric,p:3,s:5),T(pg,NativeScalarKind.Numeric,p:4,s:6)),"PG exotic numeric shape containment remains exact");
        check(NativeScalarContract.IsWidening(T(pg,NativeScalarKind.Timestamp,s:2),T(pg,NativeScalarKind.Timestamp,s:6))&&
            !NativeScalarContract.IsWidening(T(pg,NativeScalarKind.Timestamp,s:2),T(pg,NativeScalarKind.TimestampTz,s:6)),"Temporal precision, not zone conversion");
        var capability=new NativeScalarCapability(T(sql,NativeScalarKind.Int),NativeScalarOperation.Create,NativeScalarCapabilityState.NotQualified,"native proof required");
        check(!NativeScalarContract.ValidateCapability(capability).CanApply,"Typed capability does not authorize write");
        Bad("native_scalar_capability",()=>NativeScalarContract.ValidateCapability(capability with{State=NativeScalarCapabilityState.QualifiedRecorte}),"Qualified operation without evidence refused");
        check(!NativeScalarContract.ValidateCapability(capability with{State=NativeScalarCapabilityState.QualifiedRecorte,EvidenceSha256=new string('a',64)}).CanApply,
            "Qualified evidence record still cannot confer write");
        Witness(check,sc,pc);
    }

    private static void Witness(Action<bool,string> check,NativeScalarCollation sc,NativeScalarCollation pc)
    {
        var sql=Engine.SqlServer;var pg=Engine.PostgreSql;var h=new string('a',64);
        NativeScalarColumn C(NativeScalarSpec s,int ordinal=1,bool nullable=true)=>new(new(ObjectKind.Column,"lab","c"+ordinal,"table"),ordinal,s,nullable,h);
        NativeScalarRowWitness W(NativeScalarSpec s,params NativeScalarValue[] cells)=>NativeScalarWitness.Capture([C(s)],cells.Select(v=>ImmutableArray.Create(v)));
        void Reject(NativeScalarSpec s,NativeScalarValue v,string label)
        {
            try{W(s,v);check(false,label);}catch(PlanBlockedException e){check(e.Code=="native_scalar_value",label);}
        }
        var i=new NativeScalarSpec(sql,NativeScalarKind.Int);var b=new NativeScalarSpec(sql,NativeScalarKind.BigInt);
        var rows=new[]{NativeScalarValue.Integer(int.MinValue),NativeScalarValue.Integer(0),NativeScalarValue.Null,NativeScalarValue.Integer(0),NativeScalarValue.Integer(int.MaxValue)};
        var a=W(i,rows);var widened=W(b,rows.Reverse().ToArray());
        check(NativeScalarWitness.SameValues(a,widened)&&a.ShapeSha256!=widened.ShapeSha256&&!a.CanApply,"Typed integers preserve exact multiset across shape widening");
        check(!NativeScalarWitness.SameValues(a,W(b,rows.Take(4).ToArray())),"Duplicate/row count not normalized away");
        check(!NativeScalarWitness.SameValues(a,W(i with{Engine=pg},rows)),"Witness cannot compare cross-engine");
        Reject(i,NativeScalarValue.Integer((long)int.MaxValue+1),"Integer overflow rejected");
        Reject(i,new(NativeScalarValueKind.Integer,"+1"),"Integer canonical sign required");
        check(W(b,NativeScalarValue.Integer(long.MinValue),NativeScalarValue.Integer(long.MaxValue)).RowCount==2,"Bigint extrema exact");
        var bit=new NativeScalarSpec(sql,NativeScalarKind.Bit);
        check(W(bit,NativeScalarValue.Boolean(false),NativeScalarValue.Boolean(true)).RowCount==2,"Native bit exact tokens");
        Reject(bit,new(NativeScalarValueKind.Boolean,"2"),"Bit nonboolean rejected");
        var dec=new NativeScalarSpec(sql,NativeScalarKind.Decimal,Precision:38,Scale:4);
        var dec2=dec with{Scale=6};
        var exact=NativeScalarValue.ExactNumeric("999999999999999999999999999999",4);
        check(NativeScalarWitness.SameValues(W(dec,exact),W(dec2,NativeScalarValue.ExactNumeric(exact.Text+"00",6))),"38 precision decimal outside CLR decimal capacity preserved exactly");
        Reject(dec,NativeScalarValue.ExactNumeric(new string('9',39),4),"Decimal precision overflow rejected");
        Reject(dec,NativeScalarValue.ExactNumeric("11",5),"Fractional rounding not hidden");
        Reject(dec,NativeScalarValue.ExactNumeric("-0",4),"Noncanonical numeric minus zero rejected");
        var exotic=new NativeScalarSpec(pg,NativeScalarKind.Numeric,Precision:3,Scale:-2);
        check(NativeScalarWitness.SameValues(W(exotic,NativeScalarValue.ExactNumeric("123",-2)),W(exotic with{Precision=6,Scale=1},NativeScalarValue.ExactNumeric("123000",1))),"Negative scale exact value retained");
        Reject(exotic,NativeScalarValue.ExactNumeric("12301",0),"Negative scale rounding not hidden");
        check(W(new NativeScalarSpec(pg,NativeScalarKind.Numeric,Precision:3,Scale:5),NativeScalarValue.ExactNumeric("123",5)).RowCount==1,"Greater-than-precision scale exact value");
        Reject(new NativeScalarSpec(pg,NativeScalarKind.Numeric,Precision:3,Scale:5),NativeScalarValue.ExactNumeric("1234",5),"Greater-than-precision overflow rejected");
        var sqlText=new NativeScalarSpec(sql,NativeScalarKind.NVarChar,Length:4,Collation:sc);
        NativeScalarValue Bytes(params byte[] bytes)=>NativeScalarValue.NativeBytes(bytes.ToImmutableArray());
        var u=Bytes(0x3d,0xd8,0x00,0xde,0x20,0x00); // UTF-16 surrogate pair + trailing space
        check(NativeScalarWitness.SameValues(W(sqlText,u),W(sqlText with{Length=8},u)),"SQL UTF16 declared units/trailing bytes preserved");
        check(!NativeScalarWitness.SameValues(W(sqlText,u),W(sqlText,Bytes(0x3d,0xd8,0x00,0xde))),"SQL trailing space not trimmed");
        Reject(sqlText,Bytes(1),"Odd UTF16 byte length rejected");
        Reject(sqlText,Bytes(1,2,3,4,5,6,7,8,9,0),"SQL UTF16 length bound checked by units");
        var pgText=new NativeScalarSpec(pg,NativeScalarKind.VarChar,Length:1,Collation:pc);
        var emoji=Bytes(Encoding.UTF8.GetBytes("😀"));
        check(W(pgText,emoji).RowCount==1,"PG VARCHAR character length not confused with UTF8 bytes");
        Reject(pgText,Bytes(Encoding.UTF8.GetBytes("éé")),"PG character capacity rejected");
        Reject(pgText,Bytes(0xff),"Invalid PG UTF8 rejected");
        Reject(pgText,Bytes(0),"PG text NUL rejected");
        check(!NativeScalarWitness.SameValues(W(pgText,NativeScalarValue.Null),W(pgText,Bytes())),"NULL distinct from empty text");
        var binary=new NativeScalarSpec(sql,NativeScalarKind.VarBinary,Length:4);
        check(NativeScalarWitness.SameValues(W(binary,Bytes(0,255,0)),W(binary with{Length=8},Bytes(0,255,0))),"Binary bytes including zeros exact");
        Reject(binary with{Kind=NativeScalarKind.Binary},Bytes(1,2),"Fixed binary padding not silently invented");
        var guid=new NativeScalarSpec(pg,NativeScalarKind.Uuid);
        check(W(guid,new NativeScalarValue(NativeScalarValueKind.Guid,"12345678-1234-1234-1234-abcd12345678")).RowCount==1,"Canonical UUID exact");
        Reject(guid,new(NativeScalarValueKind.Guid,"12345678-1234-1234-1234-ABCD12345678"),"UUID requires canonical form from provider");
        NativeScalarValue Time(string t)=>new(NativeScalarValueKind.Temporal,t);
        var date=new NativeScalarSpec(sql,NativeScalarKind.Date);
        check(W(date,Time("2024-02-29"),Time("0001-01-01"),Time("9999-12-31")).RowCount==3,"Finite Gregorian dates exact");
        Reject(date,Time("2023-02-29"),"Invalid leap day rejected");
        var timestamp=new NativeScalarSpec(pg,NativeScalarKind.Timestamp,Scale:3);
        check(NativeScalarWitness.SameValues(W(timestamp,Time("2000-01-01T12:00:00.1230000")),W(timestamp with{Scale=6},Time("2000-01-01T12:00:00.1230000"))),"Temporal precision widening exact no rounding");
        Reject(timestamp,Time("2000-01-01T12:00:00.1234560"),"Unrepresentable fractional precision rejected");
        Reject(timestamp with{Scale=6},Time("2000-01-01T12:00:00.1234567"),"PG seventh fractional digit rejected");
        Reject(timestamp,Time("infinity"),"Special PG timestamp outside bounded witness");
        var zoned=new NativeScalarSpec(pg,NativeScalarKind.TimestampTz,Scale:6);
        check(W(zoned,Time("2000-01-01T12:00:00.1234560Z")).RowCount==1,"PG timestamptz canonical UTC token");
        Reject(zoned,Time("2000-01-01T12:00:00.1234560+01:00"),"PG zoned witness requires canonical UTC not session offset");
        var dto=new NativeScalarSpec(sql,NativeScalarKind.DateTimeOffset,Scale:7);
        check(!NativeScalarWitness.SameValues(W(dto,Time("2000-01-01T13:00:00.1234567+01:00")),W(dto,Time("2000-01-01T12:00:00.1234567+00:00"))),"SQL datetimeoffset retains declared offset, not only instant");
        Reject(dto,Time("2000-01-01T12:00:00.1234567+15:00"),"Invalid SQL offset rejected");
        var col=C(i);
        var raw1=NativeScalarWitness.Capture([col],[[Bytes(0,0,0,42)]],mode:NativeScalarWitnessMode.NativeStorageExact,projection:"sql_varbinary_v1");
        var raw2=NativeScalarWitness.Capture([col with{Type=b}],[[Bytes(0,0,0,42)]],mode:NativeScalarWitnessMode.NativeStorageExact,projection:"sql_varbinary_v1");
        check(!NativeScalarWitness.SameValues(raw1,raw2),"Raw storage bytes cannot claim type-changing equality");
        var raw3=NativeScalarWitness.Capture([col with{Nullable=false}],[[Bytes(0,0,0,42)]],mode:NativeScalarWitnessMode.NativeStorageExact,projection:"sql_varbinary_v1");
        check(NativeScalarWitness.SameValues(raw1,raw3)&&raw1.ShapeSha256!=raw3.ShapeSha256,"Same-type exact raw witness across nullability change");
        void Block(string code,Action action,string label)
        {
            try{action();check(false,label);}catch(PlanBlockedException e){check(e.Code==code,label);}
        }
        Block("native_scalar_witness_bound",()=>NativeScalarWitness.Capture([col],[[Bytes(1)]],mode:NativeScalarWitnessMode.NativeStorageExact),"Raw witness requires explicitly named storage projection");
        Block("native_scalar_value",()=>NativeScalarWitness.Capture([col with{Nullable=false}],[[NativeScalarValue.Null]]),"NULL contradicts NOT NULL");
        Block("native_scalar_witness_scope",()=>NativeScalarWitness.Capture([col,C(i,2)],[[NativeScalarValue.Integer(1)]]),"Incomplete tuple rejected");
        Block("native_scalar_witness_scope",()=>NativeScalarWitness.Capture([C(i,2),col],[]),"Ordinal inversion rejected");
        Block("native_scalar_witness_bound",()=>NativeScalarWitness.Capture([col],[[NativeScalarValue.Integer(1)],[NativeScalarValue.Integer(2)]],new(1,100)),"Bounded complete row count no truncation");
        Block("native_scalar_witness_bound",()=>NativeScalarWitness.Capture([C(binary)],[[Bytes(1,2,3)]],new(2,7)),"Bounded framed bytes no truncation");
        var tupleA=NativeScalarWitness.Capture([C(binary),C(binary,2)],[[Bytes(1),Bytes(2,3)]]);
        var tupleB=NativeScalarWitness.Capture([C(binary),C(binary,2)],[[Bytes(1,2),Bytes(3)]]);
        check(!NativeScalarWitness.SameValues(tupleA,tupleB),"Framed bytes prevent ambiguous tuple concatenation");
        check(!ModelJson.Serialize(tupleA).Contains("AQID"),"Witness contains digest/count, no raw value payload");
    }
}
