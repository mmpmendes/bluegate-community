using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;
internal static class PgBroadDefaultWebPolicyTests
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
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",true);var old=Col("old_value",2,"integer","p",false);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var (type,storage,literal) in new[]{("boolean","p","true"),("text","x","'v'::text"),("numeric","m","7.125")})
        foreach(var (future,required) in new[]{(false,true),(false,false),(true,false)})
        {
            var x=Col("tail",3,type,storage,required,literal);var y=Col("tail",3,type,storage,false);
            var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old,x],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,future?[t,id,old,y]:[t,id,old],[]);
            var delta=new Difference(x.Id,x.Key,future?ChangeAction.Change:ChangeAction.Add,x.Definition,future?y.Definition:null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[delta],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id],false,false,se,te);
            var p=Planning.CreatePlan(r,req,[x.Id],"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedBroadDefaultWebSelection(p,r)&&Prepare(p,r) is null,"Web refuses generic typed broad DEFAULT "+type+" future="+future+" required="+required);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL broad literal DEFAULT (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsBroadDefaultWebReview(detached)&&Prepare(detached,r) is null,"Web refuses detached typed broad DEFAULT "+type+" future="+future+" required="+required);
        }
    }
}
