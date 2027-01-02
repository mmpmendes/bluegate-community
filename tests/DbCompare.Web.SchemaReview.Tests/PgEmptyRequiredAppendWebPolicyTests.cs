using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgEmptyRequiredAppendWebPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var assembly=Assembly.Load("DbCompare.Web");var method=assembly.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan p,ComparisonReport r)=>method.Invoke(null,[p,r,true,null,null,null]);
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool nullable)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=!nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),
            true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",false);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var (type,storage) in new[]{("bigint","p"),("boolean","p"),("text","x"),("numeric(12,4)","m"),("timestamp(3) with time zone","p")})
        {
            var x=Col("tail_int",2,"integer","p",false);var y=Col("tail_other",3,type,storage,false);
            var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,x,y],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id],[]);
            Difference Diff(CatalogObject c)=>new(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[Diff(x),Diff(y)],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id,y.Id],false,false,se,te);
            var p=Planning.CreatePlan(r,req,[x.Id,y.Id],"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedEmptyRequiredAppendSelection(p,r)&&Prepare(p,r) is null,"Web refuses generic empty required append "+type);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL empty-table NOT NULL append (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsEmptyRequiredAppendWebReview(detached)&&Prepare(detached,r) is null,"Web refuses detached empty required append "+type);
            Check(PostgreSqlAdapter.EmptyRequiredAppendWebQualified,"Web requires the specific bound review for qualified empty required operations");
        }
    }
}
