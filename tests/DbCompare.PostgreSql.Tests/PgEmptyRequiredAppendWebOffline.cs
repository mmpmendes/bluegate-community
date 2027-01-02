using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgEmptyRequiredAppendWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool nullable)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=!nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),
            true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",false);var x=Col("tail_int",2,"smallint","p",false);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var(type,storage) in new[]{("bigint","p"),("boolean","p"),("uuid","p"),("text","x"),("bytea","x"),("character varying(12)","x"),("character(4)","x"),
            ("numeric(18,4)","m"),("date","p"),("time(3) without time zone","p"),("timestamp(3) without time zone","p"),("timestamp(3) with time zone","p")})
        {
            var y=Col("tail_other",3,type,storage,false);var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,x,y],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id],[]);
            Difference Diff(CatalogObject c)=>new(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[Diff(x),Diff(y)],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id,y.Id],false,false,se,te);
            Check(A.EmptyRequiredAppendWebSuffix(r,table).SequenceEqual([x.Key,y.Key]),"exact empty required suffix "+type);
            var plan=Planning.CreatePlan(r,req,[x.Id,y.Id],"-- unreviewed",[]);
            var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL empty-table NOT NULL append (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedEmptyRequiredAppendSelection(plan,r)&&A.IsEmptyRequiredAppendWebReview(forged)&&A.PrepareEmptyRequiredAppendWebExecution(forged,r) is null,"detached empty required append refused "+type);
            try{A.Plan(r,req);throw new Exception("generic empty required append accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_empty_required_append_web_review","no generic fallback "+type);}
            Check(A.EmptyRequiredAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,y],[])},table).IsEmpty,"gap not accepted "+type);
            Check(A.EmptyRequiredAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,Col("tail_other",2,type,storage,true)],[])},table).IsEmpty,"nullable singleton unaffected "+type);
            Check(A.EmptyRequiredAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,Col("tail_other",2,type,storage,false)],[])},table).Length==1,"required singleton recognized "+type);
            Check(A.CanonicalEmptyRequiredAppendSelection(req with{ObjectIds=req.ObjectIds.Reverse().ToImmutableArray()}).ObjectIds.SequenceEqual(req.ObjectIds.Order(StringComparer.Ordinal)),"canonical selection independent of request order "+type);
        }
        Check(A.EmptyRequiredAppendWebQualified,"empty required normal Web admitted; detached and generic plans remain blocked");
    }
}
