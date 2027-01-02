using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgDirectNullProductWebPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var assembly=Assembly.Load("DbCompare.Web");var method=assembly.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan p,ComparisonReport r)=>method.Invoke(null,[p,r,true,null,null,null]);
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),
            true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var (type,storage) in new[]{("integer","p"),("boolean","p"),("text","x"),("numeric(12,4)","m"),("timestamp(3) with time zone","p")})
        {
            var id=Col("id",1,"integer","p",true);var a=Col("payload",2,type,storage,true);var b=Col("payload",2,type,storage,false);
            var acl=new CatalogObject(new(ObjectKind.Permission,"bg","Column:payload","t"),"explicit",false,null,[a.Id]);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a,acl],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b,acl],[]);
            var d=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,left,right,[d],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(left.Fingerprint,right.Fingerprint,[a.Id],false,false,se,te);
            var p=Planning.CreatePlan(r,req,[a.Id],"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedDirectNullProductSelection(p,r)&&Prepare(p,r) is null,"Web refuses generic direct nullability "+type);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL direct nullability (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsDirectNullProductReview(detached)&&Prepare(detached,r) is null,"Web refuses detached direct nullability "+type);
        }
    }
}
