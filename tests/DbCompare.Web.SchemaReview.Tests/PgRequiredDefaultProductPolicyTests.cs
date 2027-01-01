using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgRequiredDefaultProductPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
        var method=Assembly.Load("DbCompare.Web").GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan plan,ComparisonReport report)=>method.Invoke(null,[plan,report,true,null,null,null]);
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,bool required,string? literal)=>new(new(ObjectKind.Column,table.Schema,name,table.Name),
            ModelJson.Serialize(new{Position=pos,Type="integer",TypeSchema="pg_catalog",NotNull=required,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var t=new CatalogObject(table,ModelJson.Serialize(new{Kind="r"}),true,null,[]);var id=Col("id",1,true,null);var neg=Col("neg",2,true,"'-7'::integer");var zero=Col("zero",3,true,"0");
        var left=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,neg,zero],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[t,id],[]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        var report=new ComparisonReport(Engine.PostgreSql,left,right,new[]{neg,zero}.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray(),[],SourceEndpoint:se,TargetEndpoint:te);
        var ids=new[]{neg.Id,zero.Id}.Order(StringComparer.Ordinal).ToImmutableArray();
        var plan=Planning.CreatePlan(report,new(left.Fingerprint,right.Fingerprint,ids,false,false,se,te),ids,"-- detached",[]);
        Check(PostgreSqlAdapter.RequiredDefaultProductWebQualified&&PostgreSqlAdapter.RecognizedRequiredDefaultProductSelection(plan,report)&&Prepare(plan,report) is null,"admitted Web family still blocks generic signed DEFAULT path");
        var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL signed required DEFAULT (typed review)"}).ToImmutableArray()};
        Check(PostgreSqlAdapter.IsRequiredDefaultProductReview(forged)&&Prepare(forged,report) is null,"admitted Web DdlApply rejects detached signed DEFAULT proof");
    }
}
