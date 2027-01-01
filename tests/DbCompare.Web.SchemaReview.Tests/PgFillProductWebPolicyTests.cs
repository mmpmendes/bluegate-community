using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgFillProductWebPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var assembly=Assembly.Load("DbCompare.Web");var method=assembly.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan p,ComparisonReport r)=>method.Invoke(null,[p,r,true,null,null,null]);
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull,string? literal=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var (type,storage,literal) in new[]{("integer","p","0"),("integer","p","'-7'::integer"),("boolean","p","true"),("text","x","'v'::text"),("numeric","m","7.125")})
        {
            var id=Col("id",1,"integer","p",true);var a=Col("payload",2,type,storage,true,literal);var b=Col("payload",2,type,storage,false,literal);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b],[]);
            var d=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,left,right,[d],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(left.Fingerprint,right.Fingerprint,[a.Id],false,false,se,te);
            var p=Planning.CreatePlan(r,req,[a.Id],"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedFillProductSelection(p,r)&&Prepare(p,r) is null,"Web refuses generic typed NULL fill "+type);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL existing DEFAULT NULL fill (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsFillProductReview(detached)&&Prepare(detached,r) is null,"Web refuses detached typed NULL fill "+type);
        }
    }
}
