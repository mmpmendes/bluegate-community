using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;
internal static class PgAdditionalDefaultWebPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var assembly=Assembly.Load("DbCompare.Web");var method=assembly.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan p,ComparisonReport r)=>method.Invoke(null,[p,r,true,null,null,null]);
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,bool notNull,string? literal=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer",true);var old=Col("old_value",2,"real",false);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var required in new[]{true,false})
        {
            var suffix=new[]{Col("iv",3,"interval",required,"'1 mon'::interval"),Col("tz",4,"time with time zone",required,"'12:00:00+05:30'::time with time zone")};
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old}.Concat(suffix),[]);
            var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old],[]);
            var ds=suffix.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            var report=new ComparisonReport(Engine.PostgreSql,a,b,ds,[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,ds.Select(d=>d.Id).ToImmutableArray(),false,false,se,te);
            var p=Planning.CreatePlan(report,req,Planning.CloseSelection(report,req),"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedPgAdditionalDefaultWebSelection(p,report)&&Prepare(p,report) is null,"Web refuses generic additional DEFAULT required="+required);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL additional literal DEFAULT (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsPgAdditionalDefaultWebReview(detached)&&Prepare(detached,report) is null,"Web refuses detached typed additional DEFAULT required="+required);
        }
        foreach(var needsEmpty in new[]{true,false})
        {
            var suffix=new[]{Col("new_int",3,"integer",false,"7"),Col("new_real",4,"real",true,"'2.5'::real"),Col("new_bigint",5,"bigint",true,"'8'::bigint"),Col("new_flag",6,"boolean",needsEmpty)};
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old}.Concat(suffix),[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old],[]);
            var ds=suffix.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            var r=new ComparisonReport(Engine.PostgreSql,a,b,ds,[],SourceEndpoint:se,TargetEndpoint:te);var ids=ds.Select(d=>d.Id).ToImmutableArray();
            var p=Planning.CreatePlan(r,new SelectionRequest(a.Fingerprint,b.Fingerprint,ids,false,false,se,te),ids,"-- unreviewed mixed",[]);
            Check(PostgreSqlAdapter.MixedAdditionalDefaultWebQualified&&PostgreSqlAdapter.RecognizedPgAdditionalDefaultWebSelection(p,r)&&Prepare(p,r) is null,"Web refuses unreviewed qualified mixed suffix");
            foreach(var label in new[]{"Independent PostgreSQL mixed literal DEFAULT suffix (typed review)","Independent PostgreSQL additional literal DEFAULT (typed review)"})
            {
                var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity=label}).ToImmutableArray()};
                Check(PostgreSqlAdapter.IsPgAdditionalDefaultWebReview(detached)&&Prepare(detached,r) is null,"Web refuses detached mixed/borrowed uniform label");
            }
        }
        var preserveSuffix=new[]{Col("p_int",3,"integer",false,"7"),Col("p_real",4,"real",false,"'2.5'::real")};
        var preserveSource=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old}.Concat(preserveSuffix),[]);var preserveTarget=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old],[]);
        var preserveDiffs=preserveSuffix.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,false,"ordinary closed",[table.Id],[Risk.Unsupported])).ToImmutableArray();
        var preserveReport=new ComparisonReport(Engine.PostgreSql,preserveSource,preserveTarget,preserveDiffs,[],SourceEndpoint:se,TargetEndpoint:te);
        var preserveIds=preserveDiffs.Select(d=>d.Id).Order(StringComparer.Ordinal).ToImmutableArray();
        var preserveRequest=new SelectionRequest(preserveSource.Fingerprint,preserveTarget.Fingerprint,preserveIds,false,false,se,te){HistoricalDefaultIntent=HistoricalDefaultIntents.PreserveNewNullableRowsAsNull};
        var preservePlan=Planning.CreatePlan(preserveReport,preserveRequest,preserveIds,"-- forged preserve history",[]) with{HistoricalDefaultRows=0,HistoricalDefaultEffectSha256=new string('a',64)};
        Check(!PostgreSqlAdapter.PreserveHistoryDefaultWebQualified&&PostgreSqlAdapter.IsPreserveHistoryDefaultWebScope(preservePlan)&&Prepare(preservePlan,preserveReport) is null,"actual DdlApply refuses detached explicit PostgreSQL preserve plan");
        var consent=assembly.GetType("DdlApply",true)!.GetMethod("PreserveHistoryDefaultConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(string? intent,string? effect,int? rows,bool yes)=>(bool)consent.Invoke(null,[null,intent,effect,rows,yes])!;
        Check(Accept(null,null,null,false)&&Accept(null,null,null,true)&&!Accept(HistoricalDefaultIntents.PreserveNewNullableRowsAsNull,new string('a',64),0,true)&&!Accept(null,null,0,true),"ordinary default consent unchanged, explicit PostgreSQL intent/count/digest cannot reach unrelated spec");
    }
}
