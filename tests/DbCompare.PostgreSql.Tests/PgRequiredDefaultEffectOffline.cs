using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;
using DbCompare.PostgreSql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;

internal static class PgRequiredDefaultEffectOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG required default effect: "+label);}
        string H(string s)=>ModelJson.Hash(s);string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
        var t=new ObjectKey(ObjectKind.Table,"lab","t");
        ObjectKey K(string n)=>new(ObjectKind.Column,"lab",n,"t");
        E.NativeDefault Default(int n,uint oid,int loc=-1)
        {
            var bytes=BitConverter.GetBytes(n).Concat(Enumerable.Repeat((byte)(n<0?255:0),4)).Select(x=>unchecked((sbyte)x).ToString(CultureInfo.InvariantCulture));
            var raw="{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location "+loc+" :constvalue 4 [ "+string.Join(" ",bytes)+" ]}";
            return new(oid,n,n<0?"'"+N(n)+"'::integer":N(n),raw,H("default"+oid));
        }
        E.MissingValue Missing(int? n)=>new(n.HasValue,n,n is int v?"{"+N(v)+"}":null);
        E.Column Col(string name,int pos,bool nullable,int? literal=null,int? missing=null,uint oid=0,ulong version=10)
        {
            var scalar=new NativeScalarColumn(K(name),pos,new(Engine.PostgreSql,NativeScalarKind.Int),nullable,H("logical:"+name+":"+pos+":"+nullable+":"+literal));
            return new(scalar,23,-1,true,false,false,false,false,version,H("raw:"+name+":"+version+":"+missing),
                literal is int v?Default(v,oid):null,Missing(missing));
        }
        E.Table Table(bool source,params E.Column[] columns)=>new(t,source?101UL:102UL,20,30,40,50,60,61,"owner",columns.Length,columns.ToImmutableArray(),
            true,true,false,170012,H("logical heap"),H(source?"source raw ledger":"target raw ledger"),H(source?"source ACL":"target ACL"),H(source?"source native":"target native"));
        var a=Col("a",1,true);var b=Col("b",2,false,9,8,201);
        var sourceA=Col("a",1,true,version:11);var sourceB=Col("b",2,false,9,null,301,11);
        var suffix1=Col("c",3,false,0,null,302,11);var suffix2=Col("d",4,false,-7,-3,303,11);var suffix3=Col("e",5,false,int.MinValue,int.MinValue,304,11);
        var source=Table(true,sourceA,sourceB,suffix1,suffix2,suffix3);var target=Table(false,a,b);
        var env=new IdentityEnvironment(new("dbcmp",20,"102","127.0.0.1",5432),30,"owner");
        var endpoint=new EndpointIdentity("127.0.0.1:5432","dbcmp");
        var native=new RequiredDefaultNative(env,endpoint,target);
        var lockedRaw=new RequiredDefaultLockedRaw(env,endpoint,40,50,60,61,2,target.OtherRawMetadataSha256);
        Check(ReadOnlyCatalogJournal.KnownQueryDefinitions(),"existing fixed complete catalog replay query identities retained");
        Check(MatchesRequiredDefaultLockedRaw(native,lockedRaw),"fresh raw reader exact physical native scope and ledger");
        Check(!MatchesRequiredDefaultLockedRaw(native,lockedRaw with{RelationOid=41})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{FileNode=51})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{RowTypeOid=62})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{ArrayTypeOid=63}),
            "same-name replacement or changed native identities rejected under lock");
        Check(!MatchesRequiredDefaultLockedRaw(native,lockedRaw with{ColumnCount=3})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{FullRawDigest=H("changed raw default/ACL/attribute")})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{FullRawDigest="not a digest"})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{Endpoint=new("127.0.0.1:5433","dbcmp")})&&
            !MatchesRequiredDefaultLockedRaw(native,lockedRaw with{Environment=env with{Owner="different"}}),
            "changed column count, raw history or permission ledger, endpoint and owner rejected");


        NativeScalarValue V(int n)=>NativeScalarValue.Integer(n);
        ImmutableArray<ImmutableArray<NativeScalarValue>> values=[[NativeScalarValue.Null,V(8)],[V(1),V(2)],[V(1),V(2)],[V(-1),V(8)]];
        E.RowCapture Capture(E.Table tbl,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)=>new(tbl.RelationOid,tbl.NativeEvidenceSha256,rows,true,H("actual rows"));
        ImmutableArray<ObjectKey> selection=[K("c"),K("d"),K("e")];var before=Capture(target,values);
        var proof=E.Describe(source,target,selection,before);
        Check(proof is {CanApply:false,RequiresNativeTrial:true,RequiresExistingRowsConfirmation:true,Operation:E.Operation.AppendRequiredDefault}&&
            proof.BeforeRows.RowCount==4&&proof.ExpectedRows.RowCount==4&&proof.AddedColumns.Select(x=>x.ExistingRowsValue).SequenceEqual([0,-7,int.MinValue]),
            "multi-column signed/zero required suffix and exact existing destination row effect");
        Check(proof!.AddedColumns[1].SourceHistoricalMissing.Literal==-3&&proof.AddedColumns[1].ExistingRowsValue==-7,
            "source historical missing value is not copied into destination rows");
        Check(proof.BeforeRows.ByteCount<proof.ExpectedRows.ByteCount&&E.Describe(source,target,selection,Capture(target,values.Reverse().ToImmutableArray()))?.Digest==proof.Digest,
            "whole typed tuple witness preserves duplicates and ignores enumeration order");
        Check(E.Describe(source,target,selection.RemoveAt(0),before) is null&&E.Describe(source,target,selection.Reverse().ToImmutableArray(),before) is null,
            "exact complete ordinal suffix required");
        Check(E.Describe(source,target,[K("b"),K("c"),K("d")],before) is null,"cannot include existing column or omit suffix");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{CurrentDefault=suffix2.CurrentDefault! with{RawTree="{FUNCEXPR malicious}"}})},target,selection,before) is null,
            "nonliteral native AST rejected");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{CurrentDefault=suffix2.CurrentDefault! with{DeparsedExpression="-7"}})},target,selection,before) is null,
            "noncanonical signed native expression rejected");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{CurrentDefault=suffix2.CurrentDefault! with{Literal=-8}})},target,selection,before) is null,
            "typed default cannot contradict native raw/deparsed literal");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{Missing=new(true,-3,"{-03}")})},target,selection,before) is null,
            "noncanonical missing-value history rejected");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{Scalar=suffix2.Scalar with{Nullable=true}})},target,selection,before) is null,
            "nullable append is outside required ADD");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{CurrentDefault=null})},target,selection,before) is null,
            "required column missing default rejected");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(3,suffix2 with{CurrentDefault=suffix2.CurrentDefault! with{Oid=302}})},target,selection,before) is null,
            "duplicate native attrdef identity rejected");
        Check(E.Describe(source with{Columns=source.Columns.SetItem(1,sourceB with{CurrentDefault=Default(10,301)})},target,selection,before) is null,
            "pre-existing default drift cannot piggyback");
        Check(E.Describe(source,target,selection,before with{Complete=false}) is null&&E.Describe(source,target,selection,before with{RelationOid=41}) is null&&
            E.Describe(source,target,selection,before with{TableNativeEvidenceSha256=H("different")}) is null,"complete bound destination row observation mandatory");
        Check(E.Describe(source,target,selection,Capture(target,[[NativeScalarValue.Null,NativeScalarValue.Null]])) is null,
            "old typed NOT NULL column must not have NULL cell");
        Check(E.Describe(source,target,selection,Capture(target,[[V(1),NativeScalarValue.Integer(long.MaxValue)]])) is null,
            "actual int4 witness cannot contain wider integer");
        Check(E.Describe(source,target,selection,Capture(target,[])) is {RequiresExistingRowsConfirmation:false,ExpectedRows.RowCount:0},
            "empty proven destination effect differs from populated destination confirmation");
        var c=Col("c",3,false,0,0,401,12);var d=Col("d",4,false,-7,-7,402,12);var e=Col("e",5,false,int.MinValue,int.MinValue,403,12);
        var after=target with{ColumnCount=5,Columns=[a,b,c,d,e],NativeEvidenceSha256=H("target after")};
        var afterValues=values.Select(row=>row.AddRange(new[]{V(0),V(-7),V(int.MinValue)})).ToImmutableArray();
        var post=Capture(after,afterValues);
        Check(E.MatchesAfter(proof,source,after,post),"native postcondition exact old historical prefix and new fast default history+all destination values");
        Check(!E.MatchesAfter(proof,source,after with{RelationFileNode=51},Capture(after with{RelationFileNode=51},afterValues))&&
            !E.MatchesAfter(proof,source,after with{OtherRawMetadataSha256=H("changed")},post),"unexpected heap rewrite or unrelated native metadata change detected");
        Check(!E.MatchesAfter(proof,source,after with{PermissionStateSha256=H("changed")},post)&&
            !E.MatchesAfter(proof,source with{NativeEvidenceSha256=H("changed")},after,post),"source and target ACL metadata preserved");
        Check(!E.MatchesAfter(proof,source,after with{Columns=after.Columns.SetItem(1,b with{Missing=Missing(9)})},post)&&
            !E.MatchesAfter(proof,source,after with{Columns=after.Columns.SetItem(1,b with{AttributeVersion=11})},post),
            "old physical history and generation cannot change");
        Check(!E.MatchesAfter(proof,source,after with{Columns=after.Columns.SetItem(3,d with{Missing=Missing(-3)})},post),
            "new missing value must be exact reviewed destination effect, not source historical");
        Check(!E.MatchesAfter(proof,source,after,post with{Values=afterValues.SetItem(0,afterValues[0].SetItem(3,V(0)))})&&
            !E.MatchesAfter(proof,source,after,post with{Values=afterValues.RemoveAt(1)}),"wrong appended value and lost duplicate rejected");
        var shuffled=afterValues.SetItem(0,afterValues[0].SetItem(1,V(2))).SetItem(1,afterValues[1].SetItem(1,V(8)));
        Check(!E.MatchesAfter(proof,source,after,post with{Values=shuffled}),"per-column counts cannot conceal changed old row pairing");

        var replacement=Col("b",2,false,-7,5,301,11);var futureSource=Table(true,sourceA,replacement);
        var future=E.DescribeExistingFutureDefault(futureSource,target,K("b"));
        Check(future is {CanApply:false,Operation:E.Operation.ExistingDefaultFutureOnly,ChangesExistingRows:false,NewDefault:-7}&&future.TargetHistoricalMissing.Literal==8,
            "existing SET DEFAULT updates future value only, retains destination historical missing value");
        Check(E.Describe(futureSource,target,[K("b")],before) is null&&E.DescribeExistingFutureDefault(source,target,K("d")) is null,
            "existing SET DEFAULT and appended historical fill cannot substitute each other");
        Check(E.DescribeExistingFutureDefault(futureSource,target,K("a")) is null,"no new default for selected existing column");
        // This qualification candidate admits only the signed ordered family;
        // detached marker SQL still cannot obtain a writer.
        var se=new EndpointIdentity("127.0.0.1:5432","dbcmp");var te=new EndpointIdentity("127.0.0.1:5433","dbcmp");
        var tableObject=new CatalogObject(t,ModelJson.Serialize(new{Kind="r"}),true,null,[]);
        CatalogObject Obj(E.Column c)=>new(c.Scalar.Key,ModelJson.Serialize(new{Position=c.Scalar.Ordinal,Type="integer",TypeSchema="pg_catalog",NotNull=!c.Scalar.Nullable,
            Default=c.CurrentDefault?.DeparsedExpression,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",
            Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[t.Id]);
        CatalogSnapshot Catalog(E.Table tbl)=>CatalogSnapshot.Create(Engine.PostgreSql,new[]{tableObject}.Concat(tbl.Columns.Select(Obj)),[]);
        var left=Catalog(source);var right=Catalog(target);var report=Compare(left,right) with{SourceEndpoint=se,TargetEndpoint=te};
        var ids=selection.Select(k=>k.Id).Order(StringComparer.Ordinal).ToImmutableArray();
        var request=new SelectionRequest(left.Fingerprint,right.Fingerprint,ids,false,false,se,te);
        var detached=Planning.CreatePlan(report,request,ids,"-- detached",[]);
        Check(RequiredDefaultProductWebQualified&&RecognizedRequiredDefaultProductSelection(detached,report)&&
            report.Differences.Where(d=>ids.Contains(d.Id)).Count()==ids.Length&&
            report.Differences.Where(d=>ids.Contains(d.Id)).All(d=>d.ExportSupported&&d.SelectionGranularity=="Independent ordered PostgreSQL signed required DEFAULT (typed review)"),
            "normal Web admits exact signed required suffix independently of old positive path");
        var forged=detached with{Changes=detached.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL signed required DEFAULT (typed review)"}).ToImmutableArray()};
        Check(IsRequiredDefaultProductReview(forged)&&RequiredDefaultProductWebQualified&&PrepareRequiredDefaultProductWebExecution(forged,report) is null,
            "admitted normal Web still rejects detached signed DEFAULT marker");
        bool blocked=false;try{_=PostgreSqlAdapter.Plan(report,request);}catch(PlanBlockedException){blocked=true;}
        Check(blocked,"normal Web cannot fall through to generic required append");
        var simple=Col("single",3,false,7,null,500);var singleSource=source with{ColumnCount=3,Columns=[sourceA,sourceB,simple]};
        var simpleReport=Compare(Catalog(singleSource),right) with{SourceEndpoint=se,TargetEndpoint=te};
        var singleId=ImmutableArray.Create(simple.Scalar.Key.Id);
        var simplePlan=Planning.CreatePlan(simpleReport,new(simpleReport.SourceFingerprint,simpleReport.TargetFingerprint,singleId,false,false,se,te),singleId,"-- old positive",[]);
        Check(!RecognizedRequiredDefaultProductSelection(simplePlan,simpleReport),"single positive legacy DEFAULT route is not intercepted");

        var leftRead=new RequiredDefaultRead(left,new RequiredDefaultNative(new(new("dbcmp",20,"101","127.0.0.1",5432),30,"owner"),se,source),"reader",null);
        var rightRead=new RequiredDefaultRead(right,new RequiredDefaultNative(new(new("dbcmp",20,"102","127.0.0.1",5433),30,"owner"),te,target),"reader",null);
        Check(!RequiredDefaultProductTargetJournalBound(rightRead)&&!RequiredDefaultProductTargetJournalBound(leftRead),
            "normal Web metadata review cannot substitute a detached synthetic reader or absent native catalog journal");
        var shapeOnly=E.Describe(source,target,selection,Capture(target,[]))!;
        ImmutableArray<string> commands=["typed ordered command"];
        var metadata=RequiredDefaultProductWebExecution.MetadataDigest(proof!,commands,left,leftRead,rightRead);
        Check(metadata==RequiredDefaultProductWebExecution.MetadataDigest(shapeOnly,commands,left,leftRead,rightRead)&&
            metadata!=RequiredDefaultProductWebExecution.MetadataDigest(shapeOnly,commands,left,leftRead,rightRead with{Principal="different-reader"}),
            "metadata review excludes placeholder rows, binds independent real reader");
        Console.WriteLine("PG required default effect checks: "+passed);return 0;
    }
}
