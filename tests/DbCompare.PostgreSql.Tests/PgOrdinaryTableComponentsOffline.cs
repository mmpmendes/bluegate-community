using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;
using C=DbCompare.PostgreSql.PostgreSqlAdapter.OrdinaryTableComponents;
using G=DbCompare.PostgreSql.PostgreSqlAdapter.GlobalDefaultProjectionContract;
using Cell=DbCompare.PostgreSql.PostgreSqlAddDefaultCatalogWitness.Cell;

internal static class PgOrdinaryTableComponentsOffline
{
    internal static int Run()
    {
        var passes=0;void Check(bool v,string label){if(!v)throw new InvalidOperationException(label);passes++;Console.WriteLine("PASS PG table components: "+label);}
        var table=new ObjectKey(ObjectKind.Table,"lab","t");var n=new ObjectKey(ObjectKind.Column,"lab","n","t");var x=new ObjectKey(ObjectKind.Column,"lab","x","t");
        var ck=new ObjectKey(ObjectKind.Constraint,"lab","ck_n","t");var pk=new ObjectKey(ObjectKind.Constraint,"lab","pk_n","t");
        var uq=new ObjectKey(ObjectKind.Constraint,"lab","uq_n","t");var ix=new ObjectKey(ObjectKind.Index,"lab","ix_x","t");
        CatalogObject Column(ObjectKey key,int position,string? literal,bool required=true)=>new(key,ModelJson.Serialize(new{
            Position=position,Type="integer",TypeSchema="pg_catalog",NotNull=required,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
            Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        CatalogObject Constraint(ObjectKey key,string kind,string sql)=>new(key,ModelJson.Serialize(new{Type=kind,Sql=sql,Valid=true}),true,null,[table.Id,n.Id]);
        var indexSql="CREATE INDEX ix_x ON lab.t USING btree (x)";
        var objects=new[]{Column(n,1,"7"),Column(x,2,null),Constraint(ck,"c","CHECK (n >= 3)"),Constraint(pk,"p","PRIMARY KEY (n)"),Constraint(uq,"u","UNIQUE (n)"),
            new CatalogObject(ix,ModelJson.Serialize(new{Sql=indexSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false}),true,null,[table.Id,x.Id])};
        var defProof="PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=n.Id,Literal=7});
        var checkProof="PostgreSQL independent CHECK proof: "+ModelJson.Serialize(new{Id=ck.Id,Column="n",CanonicalColumn="n",Literal=3});
        var snapshot=CatalogSnapshot.Create(Engine.PostgreSql,objects,[defProof,checkProof]);
        const string rawDefault="{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location 17 :constvalue 4 [ 7 0 0 0 0 0 0 0 ]}";
        G.Pair Projection(int pos,string name,string? sql,string? raw,long? oid)
        {
            var cells=Enumerable.Repeat(new Cell("text","x"),23).ToArray();cells[0]=new("bigint","101");cells[1]=new("integer",pos.ToString());
            cells[2]=new("text",name);cells[6]=new("text",sql);cells[12]=new("bigint",oid?.ToString());
            var native=cells.ToArray();native[6]=new("text",raw);return new(cells.ToImmutableArray(),native.ToImmutableArray());
        }
        var pn=Projection(1,"n","7",rawDefault,201);var px=Projection(2,"x",null,null,null);
        var proof=new G.Pair([pn.Normal[0],pn.Normal[1],pn.Normal[6]],[pn.Raw[0],pn.Raw[1],pn.Raw[6]]);
        var observed=G.MatchObserved(new("db",1,"123","127.0.0.1",5432),new("source","db"),snapshot,[new(n,pn),new(x,px)],[proof]);
        var part=C.Default(snapshot,table,n,observed);
        Check(part is {Position:1,Literal:7,RelationOid:101,DefaultOid:201,CanApply:false}&&part.RawTree==rawDefault,"literal binds position, physical IDs, raw AST and remains closed");
        Check(C.Default(snapshot,table,x,observed) is null&&C.Default(snapshot,table,n,null) is null,"missing literal or projection rejected");
        Check(C.Default(snapshot,table,n,observed! with{Digest=ModelJson.Hash("wrong")}) is null,"wrong observation digest rejected");
        var badTree=Projection(1,"n","7","{FUNCEXPR unsafe}",201);var badProof=new G.Pair([badTree.Normal[0],badTree.Normal[1],badTree.Normal[6]],[badTree.Raw[0],badTree.Raw[1],badTree.Raw[6]]);
        var changed=G.MatchObserved(observed!.Physical,observed.Endpoint,snapshot,[new(n,badTree),new(x,px)],[badProof]);
        Check(C.Default(snapshot,table,n,changed) is null,"nonliteral native tree rejected");
        const string rawCheck="{OPEXPR :opno 525 :opfuncid 150 :opresulttype 16 :opretset false :opcollid 0 :inputcollid 0 :args ({VAR :varno 1 :varattno 1 :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varnosyn 1 :varattnosyn 1 :location 8} {CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location 13 :constvalue 4 [ 3 0 0 0 0 0 0 0 ]}) :location 10}";
        var obs=new PostgreSqlCheckComparisonObservation.Observation("lab","t","ck_n","n","n",">=","n >= 3","CHECK (n >= 3)",true,true,true,true,true,true);
        var cap=new C.CheckCapture(obs,101,300,new(525,150,525,150,">=","int4ge","pg_catalog",23,23,16),rawCheck);var check=C.Check(snapshot,table,n,ck,cap);
        Check(check is {Position:1,Operator:">=",Literal:3,CanApply:false}&&check.RawTree==rawCheck,"qualified simple CHECK and native tree retained");
        Check(C.Check(snapshot,table,n,ck,cap with{Native=cap.Native with{Oid=526}}) is null,"operator identity must match captured AST bytes");
        Check(C.Check(snapshot,table,n,ck,cap with{Observation=obs with{Dependencies=false}}) is null&&
            C.Check(snapshot,table,n,ck,cap with{RawTree=rawCheck.Replace(":varattno 1",":varattno 2")}) is null,"unknown dependencies and changed AST ordinal rejected");
        Check(C.Check(snapshot,table,n,ck,cap with{Observation=obs with{Operator="<>"}}) is null&&
            C.Check(snapshot,table,n,ck,cap with{Observation=obs with{Expression="n >= -1"}}) is null,"unadmitted inequality and signed form rejected");
        var key=new A.RelatedConstraint(301,101,"pk_n","p","n",401,0,null,"PRIMARY KEY (n)");
        var keyIx=new A.RelatedIndex(401,101,501,"pk_n","n",true,true,301,"CREATE UNIQUE INDEX pk_n ON lab.t USING btree (n)");
        Check(C.Key(snapshot,table,n,pk,key,keyIx) is {Position:1,CanApply:false},"PK single-column owned btree identity bound");
        var unique=key with{Oid=302,Name="uq_n",Kind="u",BackingIndexOid=402,NativeSql="UNIQUE (n)"};
        var uniqueIx=keyIx with{Oid=402,Name="uq_n",Primary=false,OwnerConstraintOid=302,NativeSql="CREATE UNIQUE INDEX uq_n ON lab.t USING btree (n)"};
        Check(C.Key(snapshot,table,n,uq,unique,uniqueIx) is {Kind:"u",CanApply:false},"UNIQUE owned btree identity bound");
        Check(C.Key(snapshot,table,n,pk,key,keyIx with{OwnerConstraintOid=999}) is null&&C.Key(snapshot,table,n,pk,key,keyIx with{NativeSql=keyIx.NativeSql+" DESC"}) is null,"key ownership and index expression exact");
        var index=new A.RelatedIndex(403,101,503,"ix_x","x",false,false,0,indexSql);
        Check(C.Index(snapshot,table,x,ix,index) is {Position:2,CanApply:false},"standalone nonunique btree bound to second ordinal");
        Check(C.Index(snapshot,table,x,ix,index with{Unique=true}) is null&&C.Index(snapshot,table,n,ix,index) is null,"other index semantics or wrong column rejected");
        var drift=CatalogSnapshot.Create(Engine.PostgreSql,objects.Where(o=>o.Key!=n).Append(objects[0] with{Dependencies=[]}),snapshot.CoverageLimits);
        Check(C.Key(drift,table,n,pk,key,keyIx) is null&&C.Check(drift,table,n,ck,cap) is null,"changed column dependency rejected");
        Check(C.Check(snapshot,table,n,ck,cap with{RawTree=rawCheck+" "}) is null,"noncanonical raw tree rejected");
        Check(C.Check(snapshot,table,n,ck,cap with{Native=cap.Native with{CanonicalFunctionOid=149}}) is null,
            "operator function must match canonical native identity");
        Check(C.Check(snapshot,table,n,ck,cap with{Native=cap.Native with{Function="int4le"}}) is null,
            "operator function name must match typed semantic");
        Check(C.Check(snapshot,table,n,ck,cap with{RawTree=rawCheck.Replace("[ 3 ","[ 4 ")}) is null,
            "raw CHECK datum must equal observed typed literal");
        var wrongDefault=Projection(1,"n","7",rawDefault.Replace("[ 7 ","[ 8 "),201);
        var wrongProof=new G.Pair([wrongDefault.Normal[0],wrongDefault.Normal[1],wrongDefault.Normal[6]],[wrongDefault.Raw[0],wrongDefault.Raw[1],wrongDefault.Raw[6]]);
        var mismatched=G.MatchObserved(observed.Physical,observed.Endpoint,snapshot,[new(n,wrongDefault),new(x,px)],[wrongProof]);
        Check(C.Default(snapshot,table,n,mismatched) is null,"raw DEFAULT datum must equal catalog literal");
        var negativeObs=obs with{Operator="<>",Expression="n <> '-1'::integer",Definition="CHECK (n <> '-1'::integer)"};
        var signedProof=A.SignedCheckEvidence(ck,negativeObs)!;
        var signedSnapshot=CatalogSnapshot.Create(Engine.PostgreSql,objects.Where(o=>o.Key!=ck).Append(Constraint(ck,"c",negativeObs.Definition)),[defProof,signedProof]);
        var signedCap=cap with{Observation=negativeObs,Native=new(518,144,518,144,"<>","int4ne","pg_catalog",23,23,16),
            RawTree=rawCheck.Replace(":opno 525 :opfuncid 150",":opno 518 :opfuncid 144").Replace("[ 3 0 0 0 0 0 0 0 ]","[ -1 -1 -1 -1 -1 -1 -1 -1 ]")};
        Check(C.Check(signedSnapshot,table,n,ck,signedCap) is {Literal:-1,Operator:"<>",CanApply:false},
            "signed inequality uses separate qualified evidence and native int4 bytes");

        var tableRow=new CatalogObject(table,"{}",true,null,[]);
        var scoped=CatalogSnapshot.Create(Engine.PostgreSql,objects.Append(tableRow),[defProof,checkProof]);
        var global=G.MatchObserved(observed.Physical,observed.Endpoint,scoped,[new(n,pn),new(x,px)],[proof]);
        var spec=new OrdinaryTableSpec(Engine.PostgreSql,table,
            [new(n,1,OrdinaryIntegerType.Int,false,Default:new(null,7)),new(x,2,OrdinaryIntegerType.Int,false)],
            [new(pk,true,[n.Id]),new(uq,false,[n.Id])],[new(ix,[x.Id])],[new(ck,n.Id,OrdinaryIntegerComparison.GreaterOrEqual,3)]);
        ImmutableArray<C.CheckInput> cs=[new(ck,n,cap)];
        ImmutableArray<C.KeyInput> ks=[new(pk,n,key,keyIx),new(uq,n,unique,uniqueIx)];
        ImmutableArray<C.IndexInput> ins=[new(ix,x,index)];
        var binding=C.Bind(spec,scoped,101,global,cs,ks,ins);
        Check(binding is {CanApply:false,RelationOid:101}&&binding.SpecSha256==OrdinaryTableContract.Digest(spec)&&
            binding.Defaults.Length==1&&binding.Checks.Length==1&&binding.Keys.Length==2&&binding.Indexes.Length==1,
            "typed common table component digest covers complete captured local components");
        Check(C.Bind(spec,scoped,101,global,cs.Reverse().ToImmutableArray(),ks.Reverse().ToImmutableArray(),ins)?.Digest==binding!.Digest,
            "component input order does not alter digest");
        Check(C.Bind(spec,scoped,999,global,cs,ks,ins) is null&&C.Bind(spec,scoped,101,global,[new(ck,n,cap with{RelationOid=999})],ks,ins) is null,
            "all component relation identities must match");
        Check(C.Bind(spec,scoped,101,global,cs,ks.RemoveAt(0),ins) is null&&C.Bind(spec,scoped,101,global,cs,[ks[0],ks[0]],ins) is null,
            "omitted and duplicate captures rejected");
        Check(C.Bind(spec with{Checks=[new(ck,n.Id,OrdinaryIntegerComparison.Less,3)]},scoped,101,global,cs,ks,ins) is null,
            "typed comparison disagreement rejected");
        Check(C.Bind(spec with{Columns=[spec.Columns[0] with{Default=new(null,8)},spec.Columns[1]]},scoped,101,global,cs,ks,ins) is null,
            "typed default disagreement rejected");
        Check(C.Bind(spec with{Columns=[spec.Columns[0],spec.Columns[1] with{Nullable=true}]},scoped,101,global,cs,ks,ins) is null,
            "typed column nullability disagreement rejected");
        Check(C.Bind(spec,scoped,101,global,cs,ks,[new(ix,x,index with{Oid=keyIx.Oid})]) is null,
            "duplicate physical relation identity rejected");
        var extra=new ObjectKey(ObjectKind.Column,"lab","extra","t");
        var extraScope=CatalogSnapshot.Create(Engine.PostgreSql,scoped.Objects.Append(Column(extra,3,null)),scoped.CoverageLimits);
        Check(C.Bind(spec,extraScope,101,global,cs,ks,ins) is null,"unmodeled owned component rejected");
        // PostgreSQL identity catalogue column is inventory-only in the
        // current generic graph. Only the key role is projected here; the
        // independent identity/owned sequence must still be proved natively.
        var identityColumn=objects[0] with{Definition=ModelJson.Serialize(new{
            Position=1,Type="integer",TypeSchema="pg_catalog",NotNull=true,Default=(string?)null,Identity="a",Generated="",
            CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",
            Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),Supported=false};
        var identityScope=CatalogSnapshot.Create(Engine.PostgreSql,[tableRow,identityColumn,objects[1],objects[3],objects[4],objects[5]],[]);
        var identitySpec=spec with{Columns=[spec.Columns[0] with{Default=null,Identity=new(OrdinaryIdentityMode.PostgreSqlAlways,4,2,1,100,1,false,
            new(ObjectKind.Sequence,"lab","t_n_seq"))},spec.Columns[1]],Checks=[]};
        Check(C.Bind(identitySpec,identityScope,101,null,[],ks,ins) is {CanApply:false},
            "identity PK/UNIQUE role retained in closed composition without claiming identity sequence qualification");
        Check(C.Check(identityScope,table,n,ck,cap) is null&&C.Default(identityScope,table,n,null) is null,
            "identity column does not inherit ordinary CHECK/default capture");
        Console.WriteLine($"PG ordinary table component offline: {passes} checks");return 0;
    }
}
