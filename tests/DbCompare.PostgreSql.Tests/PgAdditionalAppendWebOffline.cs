using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalAppendWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool nullable)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=!nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),
            true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",false);var x=Col("tail_int",2,"smallint","p",true);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var(type,storage) in new[]{("real","p"),("double precision","p"),("time with time zone","p"),("time(3) with time zone","p"),("interval","p"),("interval(6)","p"),
            ("interval day to second(3)","p"),("interval year to month","p"),("interval hour to minute","p"),("interval minute to second(6)","p")})
        {
            var y=Col("tail_other",3,type,storage,true);var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,x,y],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id],[]);
            Difference Diff(CatalogObject c)=>new(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[Diff(x),Diff(y)],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id,y.Id],false,false,se,te);
            Check(A.AdditionalAppendWebSuffix(r,table).SequenceEqual([x.Key,y.Key]),"exact additional nullable suffix "+type);
            var plan=Planning.CreatePlan(r,req,[x.Id,y.Id],"-- unreviewed",[]);
            var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL additional nullable append (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedAdditionalAppendSelection(plan,r)&&A.IsAdditionalAppendWebReview(forged)&&A.PrepareAdditionalAppendWebExecution(forged,r) is null,"detached additional append refused "+type);
            try{A.Plan(r,req);throw new Exception("generic additional append accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_additional_nullable_append_review","no generic fallback "+type);}
            Check(A.AdditionalAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,y],[])},table).IsEmpty,"gap not accepted "+type);
            Check(A.AdditionalAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,Col("tail_other",2,type,storage,true)],[])},table).IsEmpty,"legacy singleton unaffected "+type);
        }
        Check(new[]{"interval year(3)","interval potato","time(7) with time zone","float(24)","time(03) with time zone","interval day to second(7)"}.All(t=>!A.AdditionalAppendTypeCandidate(t)),
            "malformed or noncanonical additional type shape rejected");
        Check(!A.AdditionalAppendWebQualified&&A.BroadAppendWebQualified,"additional append Web admission closed independently of admitted broad route");
    }
}
