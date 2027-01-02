using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using F=DbCompare.PostgreSql.PostgreSqlNativeNullFillEffect;

internal static class PgNativeNullFillEffectOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool yes,string label){if(!yes)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG native fill effect: "+label);}
        string H(string s)=>ModelJson.Hash(s);string Num(int n)=>n.ToString(CultureInfo.InvariantCulture);
        var table=new ObjectKey(ObjectKind.Table,"lab","t");ObjectKey K(string n)=>new(ObjectKind.Column,"lab",n,"t");var selected=K("n");
        E.NativeDefault Def(int n,uint oid)
        {
            var bytes=BitConverter.GetBytes(n).Concat(Enumerable.Repeat((byte)(n<0?255:0),4)).Select(x=>unchecked((sbyte)x).ToString(CultureInfo.InvariantCulture));
            return new(oid,n,n<0?"'"+Num(n)+"'::integer":Num(n),"{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ "+string.Join(" ",bytes)+" ]}",H("attrdef"+oid));
        }
        E.Column Col(string name,int pos,bool nullable,ulong version,E.NativeDefault? d=null,int? missing=null)
            =>new(new(K(name),pos,new(Engine.PostgreSql,NativeScalarKind.Int),nullable,H("normalized logical:"+name+":"+d?.Literal)),23,-1,true,false,false,false,false,version,
                H("raw:"+name+":"+version),d,new(missing.HasValue,missing,missing is int m?"{"+Num(m)+"}":null));
        N.Acl A(N.AclScope s,uint oid,int pos)=>new(s,oid,pos,true,[],H(s+":"+pos));
        var p=new N.Privileges(20,30,40,1,1,1,1,1,[new(1,"owner",true,false,false,false,false,false)],[],
            [A(N.AclScope.Database,20,0),A(N.AclScope.Schema,30,0),A(N.AclScope.Table,40,0),A(N.AclScope.Column,40,1),A(N.AclScope.Column,40,2),A(N.AclScope.Column,40,3)],
            true,true,true,true,true,true,H("roles"),H("defaults"),H("acl"));
        var perm=N.PermissionDigest(p,3)!;
        E.Table T(bool source,params E.Column[] cols)=>new(table,source?101UL:102UL,20,30,40,50,60,70,"owner",cols.Length,cols.ToImmutableArray(),
            true,true,false,170012,H("logical"),H(source?"source other":"target other"),source?H("source permissions"):perm,H(source?"source native":"target native"));
        NativeScalarValue V(int n)=>NativeScalarValue.Integer(n);
        var prefix=Col("a",1,true,101);var suffix=Col("q",3,true,102);
        foreach(var literal in new[]{0,-7,int.MinValue,int.MaxValue})
        {
            var old=Col("n",2,true,103,Def(literal,201),8) with{TupleRevision=new(100,1,2),DefaultRevision=new(101,1,3)};
            var desired=Col("n",2,false,99,Def(literal,301),null) with{TupleRevision=new(200,1,2),DefaultRevision=new(201,1,3)};
            var s=T(true,prefix,desired,suffix);var t=T(false,prefix,old,suffix);
            ImmutableArray<ImmutableArray<NativeScalarValue>> cells=[[V(1),NativeScalarValue.Null,V(3)],[V(1),NativeScalarValue.Null,V(3)],
                [V(1),V(8),NativeScalarValue.Null],[V(2),V(-4),V(7)]];
            E.RowCapture Rows(E.Table x,ImmutableArray<ImmutableArray<NativeScalarValue>> r)=>new(x.RelationOid,x.NativeEvidenceSha256,r,true,H("actual values"));
            var before=Rows(t,cells);var effect=F.Describe(s,t,selected,p,before);
            Check(effect is {CanApply:false,NullCount:2,RequiresExistingRowsConfirmation:true}&&effect.Literal==literal&&effect.Before.RowCount==4,
                "existing signed/zero default exact NULL effect "+literal);
            Check(effect!.AcceptsConsent(effect.Digest,true)&&!effect.AcceptsConsent(effect.Digest,false)&&!effect.AcceptsConsent(H("wrong"),true),"explicit reviewed effect consent "+literal);
            var after=t with{Columns=t.Columns.SetItem(1,old with{Scalar=old.Scalar with{Nullable=false},TupleRevision=new(102,1,4),RawAttributeSha256=H("new attr")}),NativeEvidenceSha256=H("native after")};
            var expected=cells.Select(r=>r[1].Kind==NativeScalarValueKind.Null?r.SetItem(1,V(literal)):r).ToImmutableArray();
            var actual=Rows(after,expected);
            Check(F.MatchesAfter(effect,s,after,p,actual,2),"only NULL replacement with exact count preserves whole tuple and prior missing history "+literal);
            Check(!F.MatchesAfter(effect,s,after with{Columns=after.Columns.SetItem(1,after.Columns[1] with{AttributeVersion=104})},p,actual,2)&&
                !F.MatchesAfter(effect,s,after with{Columns=after.Columns.SetItem(1,after.Columns[1] with{TupleRevision=old.TupleRevision})},p,actual,2)&&
                !F.MatchesAfter(effect,s,after with{Columns=after.Columns.SetItem(1,after.Columns[1] with{TupleRevision=new(102,1,2)})},p,actual,2)&&
                !F.MatchesAfter(effect,s,after with{Columns=after.Columns.SetItem(1,after.Columns[1] with{DefaultRevision=new(102,1,9)})},p,actual,2),"stable attver, actual changed xmin/ctid and retained default tuple required "+literal);
            Check(!F.MatchesAfter(effect,s,after,p,actual,3)&&!F.MatchesAfter(effect,s,after,p,actual with{Values=expected.RemoveAt(0)},2),
                "wrong affected count or lost duplicate rejected "+literal);
            Check(!F.MatchesAfter(effect,s,after,p,actual with{Values=expected.SetItem(2,expected[2].SetItem(1,V(literal)))},2),
                "nonnull historical value cannot be overwritten "+literal);
            Check(!F.MatchesAfter(effect,s,after with{Columns=after.Columns.SetItem(1,after.Columns[1] with{Missing=new(true,literal,"{"+Num(literal)+"}")})},p,actual,2),
                "old missing-value state cannot be altered "+literal);
            Check(!F.MatchesAfter(effect,s,after with{Columns=after.Columns.SetItem(1,after.Columns[1] with{CurrentDefault=Def(literal,202)})},p,actual,2),
                "existing attrdef association cannot be replaced "+literal);
            Check(!F.MatchesAfter(effect,s,after,p,actual with{Values=expected.SetItem(2,expected[2].SetItem(2,V(99)))},2),
                "other cell cannot be overwritten "+literal);
            Check(F.Describe(s,t,selected,p,before with{Values=expected}) is null,"zero NULLs use direct tightening not fill "+literal);
            Check(F.Describe(s,t,selected,p with{ColumnUpdate=false},before) is null,"actual update right must be observed "+literal);
            Check(F.Describe(s,t with{Columns=t.Columns.SetItem(1,old with{CurrentDefault=null})},selected,p,before) is null,
                "no invented missing default "+literal);
            Check(F.Describe(s,t with{Columns=t.Columns.SetItem(1,old with{CurrentDefault=Def(literal==int.MaxValue?0:literal+1,201)})},selected,p,before) is null,
                "source/target default mismatch blocked "+literal);
        }
        Console.WriteLine("PG native null fill effect checks: "+passed);return 0;
    }
}
