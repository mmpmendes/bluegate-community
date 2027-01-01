using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgFillProductWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull,string? literal=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var(type,storage,literal,broad) in new[]{("integer","p","0",false),("integer","p","'-7'::integer",false),("boolean","p","true",true),
            ("text","x","'current'::text",true),("numeric","m","7.125",true),("bytea","x","'\\x1234'::bytea",true),("date","p","'2024-01-01'::date",true)})
        {
            var id=Col("id",1,"integer","p",true);var a=Col("payload",2,type,storage,true,literal);var b=Col("payload",2,type,storage,false,literal);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b],[]);
            var d=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,left,right,[d],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(left.Fingerprint,right.Fingerprint,[a.Id],false,false,se,te);
            Check(A.FillProductCandidate(r,d)==broad,"new typed fill family "+type+" "+literal);
            var p=Planning.CreatePlan(r,req,[a.Id],"-- generic",[]);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL existing DEFAULT NULL fill (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedFillProductSelection(p,r)&&A.IsFillProductReview(detached)&&A.PrepareFillProductWebExecution(detached,r) is null,"detached fill refused "+type);
            try{A.Plan(r,req);throw new Exception("generic fill accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_fill_product_review","generic fill refused "+type);}
            Check(A.FillProductCandidate(r,d with{TargetDefinition=Col("payload",2,type,storage,false,null).Definition}) is null,"missing/different DEFAULT refused "+type);
        }
        Check(!A.NativeFillProductWebQualified&&!A.BroadFillProductWebQualified,"both new typed NULL fill Web gates closed");
    }
}
