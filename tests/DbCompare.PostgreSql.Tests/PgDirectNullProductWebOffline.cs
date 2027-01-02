using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgDirectNullProductWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull,string? def=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=def,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),
            true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var (type,storage,broad) in new[]{("smallint","p",true),("integer","p",false),("bigint","p",false),("boolean","p",false),("uuid","p",true),
            ("text","x",false),("character varying(12)","x",true),("character(12)","x",true),("character varying","x",true),("numeric(12,4)","m",true),("bytea","x",true),
            ("date","p",true),("time without time zone","p",true),("timestamp without time zone","p",true),("timestamp with time zone","p",true),("time(3) without time zone","p",true),("timestamp(3) with time zone","p",true)})
        foreach(var tightening in new[]{true,false})
        {
            var id=Col("id",1,"integer","p",true);var a=Col("payload",2,type,storage,tightening);var b=Col("payload",2,type,storage,!tightening);
            var acl=new CatalogObject(new(ObjectKind.Permission,"bg","Column:payload","t"),"explicit",true,null,[table.Id]);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a,acl],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b,acl],[]);
            var diff=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            var report=new ComparisonReport(Engine.PostgreSql,left,right,[diff],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(left.Fingerprint,right.Fingerprint,[a.Id],false,false,se,te);
            Check(A.DirectNullProductCandidate(report,diff)==broad,"direct native family "+type+" tighten="+tightening);
            Check(A.BasicDirectNullAdmittedFamily(type)==(type is "integer" or "bigint" or "boolean" or "text"),"logical selected family admission independently bounded "+type);
            var generic=Planning.CreatePlan(report,req,[a.Id],"-- generic",[]);
            var forged=generic with{Changes=generic.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL direct nullability (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedDirectNullProductSelection(generic,report)&&A.IsDirectNullProductReview(forged)&&A.PrepareDirectNullProductWebExecution(forged,report) is null,"detached direct NULL proof refused "+type);
            try{A.Plan(report,req);throw new Exception("generic fallback accepted");}catch(PlanBlockedException ex){Check(ex.Code=="pg_direct_null_product_review","generic route refused "+type);}
            Check(A.DirectNullProductCandidate(report,diff with{SourceDefinition=Col("payload",2,type,storage,tightening,"7").Definition}) is null,
                "changed DEFAULT cannot be direct NULL "+type);
        }
        Check(A.DirectNullProductWebQualified&&A.BroadDirectNullProductWebQualified,"native basic and proved broad direct cohorts independently admitted");
        Check(A.DirectNullExtensionWebQualified&&new[]{"smallint","character(12)","character varying","time without time zone","timestamp without time zone","timestamp with time zone"}.All(t=>A.DirectNullExtensionFamily(t)&&A.BroadDirectNullAdmittedFamily(t)),"native-proven remaining direct scalar gate in isolated qualification");
        Check(A.BroadDirectNullAdmittedFamily("uuid")&&A.BroadDirectNullAdmittedFamily("numeric(8,-2)")&&A.BroadDirectNullAdmittedFamily("numeric")&&
            !A.BroadDirectNullAdmittedFamily("character(0)")&&!A.BroadDirectNullAdmittedFamily("jsonb")&&!A.BroadDirectNullAdmittedFamily("custom"),"broad gate restricted to independently proved selected type families");
    }
}
