using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgScalarWidenWebPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
        var assembly=Assembly.Load("DbCompare.Web");var method=assembly.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan plan,ComparisonReport report)=>method.Invoke(null,[plan,report,true,null,null,null]);
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Column(string name,int position,string type,string storage)=>new(new(ObjectKind.Column,table.Schema,name,table.Name),
            ModelJson.Serialize(new{Position=position,Type=type,TypeSchema="pg_catalog",NotNull=false,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var (oldType,newType,storage) in new[]{("smallint","integer","p"),("integer","bigint","p"),("smallint","bigint","p"),("character varying(8)","character varying(32)","x"),("numeric(10,2)","numeric(14,4)","m"),("numeric(10,2)","numeric(14,2)","m"),("numeric(4,-2)","numeric(8,1)","m"),("timestamp(3) with time zone","timestamp(6) with time zone","p"),("time(3) without time zone","time(6) without time zone","p")})
        {
            var id=Column("id",1,"integer","p");var a=Column("payload",2,newType,storage);var b=Column("payload",2,oldType,storage);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b],[]);
            var delta=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            var report=new ComparisonReport(Engine.PostgreSql,left,right,[delta],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(left.Fingerprint,right.Fingerprint,[a.Id],false,false,se,te);
            var plan=Planning.CreatePlan(report,req,[a.Id],"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedScalarWidenSelection(plan,report)&&Prepare(plan,report) is null,
                "Web DdlApply refuses generic recognized PostgreSQL scalar widening "+newType);
            var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL native scalar widening (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsScalarWidenWebReview(forged)&&Prepare(forged,report) is null,
                "Web DdlApply refuses detached typed scalar widen review "+newType);
        }
    }
}
