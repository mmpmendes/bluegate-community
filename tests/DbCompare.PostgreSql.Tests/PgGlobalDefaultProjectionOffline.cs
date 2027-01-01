using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using C=DbCompare.PostgreSql.PostgreSqlAdapter.GlobalDefaultProjectionContract;
using Cell=DbCompare.PostgreSql.PostgreSqlAddDefaultCatalogWitness.Cell;

internal static class PgGlobalDefaultProjectionOffline
{
    private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS global default projection: "+label);}
    private static CatalogObject Obj(ObjectKey key,int position,string? literal)=>new(key,ModelJson.Serialize(new{
        Position=position,Type="integer",TypeSchema="pg_catalog",NotNull=false,Default=literal,Identity="",Generated="",
        CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,
        Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,ImmutableArray<string>.Empty);
    private static C.Pair Projection(int pos,string name,string? text,string? raw,long? oid)
    {
        var cells=Enumerable.Repeat(new Cell("text","x"),23).ToArray();cells[0]=new("bigint","101");cells[1]=new("integer",pos.ToString());
        cells[2]=new("text",name);cells[6]=new("text",text);cells[12]=new("bigint",oid?.ToString());
        var native=cells.ToArray();native[6]=new("text",raw);return new(cells.ToImmutableArray(),native.ToImmutableArray());
    }
    private static C.Pair Proof(C.Pair c)=>new([c.Normal[0],c.Normal[1],c.Normal[6]],[c.Raw[0],c.Raw[1],c.Raw[6]]);
    internal static int Run()
    {
        var a=new ObjectKey(ObjectKind.Column,"public","n","things");var b=new ObjectKey(ObjectKind.Column,"public","flag","things");
        var c=new ObjectKey(ObjectKind.Column,"public","seq","things");var d=new ObjectKey(ObjectKind.Column,"public","empty","things");
        var p=Projection(1,"n","7","{CONST int4 7}",201);var q=Projection(2,"flag","false","{CONST bool false}",202);
        var r=Projection(3,"seq","nextval('s'::regclass)","{FUNCEXPR nextval}",203);var z=Projection(4,"empty",null,null,null);
        var catalog=CatalogSnapshot.Create(Engine.PostgreSql,[Obj(a,1,"7"),Obj(b,2,"false"),Obj(c,3,"nextval('s'::regclass)"),Obj(d,4,null)],[]);
        var left=new C.Input(new("db",1,"123","127.0.0.1",5432),new("source","db"),catalog,[new(a,p),new(b,q),new(c,r),new(d,z)],[Proof(p)],true,true,true);
        var right=left with{Physical=new("db",2,"124","127.0.0.1",5433),Endpoint=new("target","db")};
        var report=PostgreSqlAdapter.Compare(catalog,catalog) with{SourceEndpoint=left.Endpoint,TargetEndpoint=right.Endpoint};
        var pair=C.BindSynthetic(report,left,right);
        var direct=C.MatchObserved(left.Physical,left.Endpoint,left.Catalog,left.Columns,left.LiteralProofRows);
        Check(direct is not null&&direct.Fingerprint==catalog.Fingerprint,"common pure matcher verifies the observed projection without authority flags");
        Check(pair is not null,"integer, boolean and unrelated expression defaults coexist");
        Check(C.BindSynthetic(report,left,right)?.Digest==pair!.Digest,"repeat yields stable pair digest");
        var changedRaw=Projection(3,"seq","nextval('s'::regclass)","{FUNCEXPR other raw bytes}",203);
        var other=right with{Columns=[new(a,p),new(b,q),new(c,changedRaw),new(d,z)]};
        Check(C.BindSynthetic(report,left,other)?.Digest!=pair!.Digest,"raw observation bound to digest");
        var changedIdentity=right with{Physical=right.Physical with{Oid=5}};
        Check(C.BindSynthetic(report,left,changedIdentity)?.Digest!=pair!.Digest,"physical identity bound to digest");
        var altered=CatalogSnapshot.Create(Engine.PostgreSql,catalog.Objects, ["extra"]);
        Check(C.BindSynthetic(report,left,right with{Catalog=altered}) is null,"catalog fingerprint must match report");
        var mismatch=Projection(1,"n","8","{CONST int4 8}",201);
        Check(C.ObserveSynthetic(left with{Columns=[new(a,mismatch),new(b,q),new(c,r),new(d,z)]}) is null,"normal value must match catalog");
        var badRaw=p with{Raw=p.Raw.SetItem(0,new("bigint","102"))};
        Check(C.ObserveSynthetic(left with{Columns=[new(a,badRaw),new(b,q),new(c,r),new(d,z)]}) is null,"non-expression raw metadata must match");
        var badNull=p with{Raw=p.Raw.SetItem(6,new("text",null))};
        Check(C.ObserveSynthetic(left with{Columns=[new(a,badNull),new(b,q),new(c,r),new(d,z)]}) is null,"raw and deparsed presence must match");
        Check(C.ObserveSynthetic(left with{LiteralProofRows=[Proof(q)]}) is not null,"independent literal subset need not contain other defaults");
        Check(C.ObserveSynthetic(left with{LiteralProofRows=[Proof(p),Proof(p)]}) is null,"duplicate proof identity rejected");
        var wrongProof=Proof(p) with{Raw=Proof(p).Raw.SetItem(2,new("text","other"))};
        Check(C.ObserveSynthetic(left with{LiteralProofRows=[wrongProof]}) is null,"proof projection must match corresponding global raw row");
        Check(C.ObserveSynthetic(left with{Columns=[new(a,p),new(b,q),new(c,r)]}) is null,"missing catalog column rejected");
        Check(C.ObserveSynthetic(left with{SameSnapshot=false}) is null&&C.ObserveSynthetic(left with{ColumnProjectionComplete=false}) is null&&
            C.ObserveSynthetic(left with{LiteralProjectionComplete=false}) is null,"incomplete or separate snapshot assumptions rejected");
        Check(C.BindSynthetic(report,left,right with{Physical=left.Physical}) is null,"physical databases must differ");
        Check(!PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed,"existing global gate remains closed");
        var mandatory=PostgreSqlAdapter.ReadOnlyCatalogJournal.RequiredIds;
        var filler=Enumerable.Range(0,18).Select(i=>"ordinary-"+i).ToArray();
        var manifest=mandatory.Concat(filler).ToArray();
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.KnownQueryDefinitions(),"four direct query bodies match pinned classified identities");
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.ManifestValidIds(manifest),"journal requires six identities in actual order");
        foreach(var id in mandatory)
        {
            Check(!PostgreSqlAdapter.ReadOnlyCatalogJournal.ManifestValidIds(manifest.Where(x=>x!=id)),"journal rejects a missing required identity");
            Check(!PostgreSqlAdapter.ReadOnlyCatalogJournal.ManifestValidIds(manifest.Concat([id])),"journal rejects a repeated required identity");
        }
        var swapped=manifest.ToArray();(swapped[1],swapped[2])=(swapped[2],swapped[1]);
        Check(!PostgreSqlAdapter.ReadOnlyCatalogJournal.ManifestValidIds(swapped),"journal rejects reordered required query identities");
        Check(!PostgreSqlAdapter.ReadOnlyCatalogJournal.ManifestValidIds(mandatory),"journal refuses incomplete ordinary query path");
        var rowA=new[]{new Cell("integer","1")};var rowB=new[]{new Cell("integer","2")};
        Cell[][] ab=[rowA,rowB],ba=[rowB,rowA],aab=[rowA,rowA,rowB];
        var exact=PostgreSqlAdapter.ReadOnlyCatalogJournal.RowOrder.Exact;
        var multiset=PostgreSqlAdapter.ReadOnlyCatalogJournal.RowOrder.Multiset;
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(exact,ab)!=PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(exact,ba),"ordered journal detects row reordering");
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(multiset,ab)==PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(multiset,ba),"multiset journal ignores only row order");
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(multiset,aab)!=PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(multiset,ab),"multiset journal preserves duplicate count");
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(exact,aab)!=PostgreSqlAdapter.ReadOnlyCatalogJournal.HashRows(exact,ab),"ordered journal preserves duplicate count");
        Check(PostgreSqlAdapter.ReadOnlyCatalogJournal.Ordering("SELECT unclassified") == exact &&
            PostgreSqlAdapter.ReadOnlyCatalogJournal.Ordering(PostgreSqlCheckComparisonObservation.CatalogObservationSql)==multiset&&
            PostgreSqlAdapter.ReadOnlyCatalogJournal.Ordering(PostgreSqlStrictCheckComparisonObservation.CatalogObservationSql)==multiset&&
            PostgreSqlAdapter.ReadOnlyCatalogJournal.Ordering(PostgreSqlSignedCheckComparisonObservation.CatalogObservationSql)==multiset&&
            PostgreSqlAdapter.ReadOnlyCatalogJournal.Ordering(PostgreSqlAdapter.DateFunctionDefaultObservationSql)==multiset,
            "unknown queries fail conservatively and only classified results ignore order");
        return 0;
    }
}
