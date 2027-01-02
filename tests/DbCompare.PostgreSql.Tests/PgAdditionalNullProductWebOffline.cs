using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalNullProductWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,bool required,string? literal=null,string schema="pg_catalog",string identity="")=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema=schema,NotNull=required,Default=literal,Identity=identity,Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        ComparisonReport Report(string type,bool tight,string? literal=null,string schema="pg_catalog",string identity="",string? oldLiteral=null)
        {
            var id=Col("id",1,"integer",true);var a=Col("payload",2,type,tight,literal,schema,identity);var b=Col("payload",2,type,!tight,oldLiteral??literal,schema,identity);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b],[]);
            var d=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            return new(Engine.PostgreSql,left,right,[d],[],SourceEndpoint:se,TargetEndpoint:te);
        }
        void Detached(ComparisonReport report,bool fill)
        {
            var d=report.Differences.Single();var req=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[d.Id],false,false,se,te);
            var p=Planning.CreatePlan(report,req,[d.Id],"-- unreviewed generic",[]);
            var label=fill?"Independent PostgreSQL existing DEFAULT NULL fill (typed review)":"Independent PostgreSQL direct nullability (typed review)";
            var forged=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=label}).ToImmutableArray()};
            Check(fill?A.RecognizedFillProductSelection(p,report)&&A.IsFillProductReview(forged)&&A.PrepareFillProductWebExecution(forged,report) is null:
                A.RecognizedDirectNullProductSelection(p,report)&&A.IsDirectNullProductReview(forged)&&A.PrepareDirectNullProductWebExecution(forged,report) is null,"detached typed additional review and generic selection refused");
            try{A.Plan(report,req);throw new Exception("generic additional fallback accepted");}
            catch(PlanBlockedException e){Check(e.Code==(fill?"pg_fill_product_review":"pg_direct_null_product_review"),"generic additional mutation refused");}
        }
        foreach(var type in new[]{"real","double precision","time with time zone","time(3) with time zone","interval","interval day to second(3)"})
        foreach(var tight in new[]{true,false})
        {
            var r=Report(type,tight);var d=r.Differences.Single();
            Check(A.AdditionalNullProductCandidate(r,d,false)&&!A.AdditionalNullProductRecognized(r,d,true)&&A.DirectNullProductCandidate(r,d) is null&&A.FillProductCandidate(r,d) is null,"independent additional direct shape "+type+" tighten="+tight);
            Detached(r,false);
        }
        foreach(var(type,literal) in new[]{("real","'-0'::real"),("double precision","'-0'::double precision"),("time with time zone","'24:00:00+05:30'::time with time zone"),("interval","'-2 mons 3 days'::interval")})
        {
            var r=Report(type,true,literal);var d=r.Differences.Single();
            Check(A.AdditionalNullProductCandidate(r,d,true)&&!A.AdditionalNullProductRecognized(r,d,false)&&A.DirectNullProductCandidate(r,d) is null&&A.FillProductCandidate(r,d) is null,"independent additional historical fill shape "+type);
            Detached(r,true);
            var relax=Report(type,false,literal);Check(A.AdditionalNullProductRecognized(relax,relax.Differences.Single(),false)&&!A.AdditionalNullProductCandidate(relax,relax.Differences.Single(),false),"direct DEFAULT-bearing relaxation remains outside this cohort");
        }
        var unproved=Report("time(5) with time zone",true);Check(A.AdditionalNullProductRecognized(unproved,unproved.Differences.Single(),false)&&!A.AdditionalNullProductCandidate(unproved,unproved.Differences.Single(),false),"unproved typmod remains closed and cannot fall back");Detached(unproved,false);
        var unprovedFill=Report("time(3) with time zone",true,"'00:00:00+00'");Check(A.AdditionalNullProductRecognized(unprovedFill,unprovedFill.Differences.Single(),true)&&!A.AdditionalNullProductCandidate(unprovedFill,unprovedFill.Differences.Single(),true),"additional fill typmod gate independently limited");Detached(unprovedFill,true);
        var expression=Report("real",true,"random()");Check(A.AdditionalNullProductRecognized(expression,expression.Differences.Single(),true)&&!A.AdditionalNullProductCandidate(expression,expression.Differences.Single(),true),"unknown DEFAULT expression stays closed");Detached(expression,true);
        var changed=Report("real",true,"'2.5'::real",oldLiteral:"'1.25'::real");Check(!A.AdditionalNullProductCandidate(changed,changed.Differences.Single(),true),"changed DEFAULT not historical fill");
        var alias=Report("real",true,schema:"other");Check(!A.AdditionalNullProductCandidate(alias,alias.Differences.Single(),false),"nonbuiltin type remains closed");
        var id=Report("real",true,identity:"a");Check(!A.AdditionalNullProductCandidate(id,id.Differences.Single(),false),"identity remains closed");
        var basic=Report("integer",true);Check(!A.AdditionalNullProductRecognized(basic,basic.Differences.Single(),false),"existing basic direct recognition unchanged");
        Check(A.AdditionalDirectNullProductWebQualified&&!A.AdditionalFillProductWebQualified,"only native-proven additional direct Web gate in isolated qualification");
    }
}
