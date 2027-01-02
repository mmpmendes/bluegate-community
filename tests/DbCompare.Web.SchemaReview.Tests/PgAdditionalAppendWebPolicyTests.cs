using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgAdditionalAppendWebPolicyTests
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
        foreach(var (type,storage) in new[]{("real","p"),("double precision","p"),("time(3) with time zone","p"),("interval day to second(3)","p")})
        {
            var x=Col("tail_int",2,"integer","p",true);var y=Col("tail_other",3,type,storage,true);
            var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,x,y],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id],[]);
            Difference Diff(CatalogObject c)=>new(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[Diff(x),Diff(y)],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id,y.Id],false,false,se,te);
            var p=Planning.CreatePlan(r,req,[x.Id,y.Id],"-- unreviewed",[]);
            Check(PostgreSqlAdapter.RecognizedAdditionalAppendSelection(p,r)&&Prepare(p,r) is null,"Web refuses generic additional nullable append "+type);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL additional nullable append (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsAdditionalAppendWebReview(detached)&&Prepare(detached,r) is null,"Web refuses detached additional nullable append "+type);
        }
        var prefix=new[]{("real","p"),("double precision","p"),("time with time zone","p"),("interval","p"),("integer","p")};
        var tail=new[]{("real","p"),("double precision","p"),("time(3) with time zone","p"),("interval day to second(3)","p"),("interval year to month","p")};
        Check(PostgreSqlAdapter.AdditionalAppendWebQualified,"Web additional nullable append narrow gate prepared");
        foreach(var shape in new[]{tail,tail.Append(("text","x")).ToArray()})
        {
            var retained=prefix.Select((c,i)=>Col("old_"+i,i+1,c.Item1,c.Item2,true)).ToArray();
            var extra=shape.Select((c,i)=>Col("new_"+i,retained.Length+i+1,c.Item1,c.Item2,true)).ToArray();
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t}.Concat(retained).Concat(extra),[]);
            var b=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t}.Concat(retained),[]);
            var diffs=extra.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            var r=new ComparisonReport(Engine.PostgreSql,a,b,diffs,[],SourceEndpoint:se,TargetEndpoint:te);
            var ids=extra.Select(c=>c.Id).ToImmutableArray();
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,ids,false,false,se,te);
            var p=Planning.CreatePlan(r,req,ids,"-- unreviewed native-qualified shape",[]);
            Check(PostgreSqlAdapter.RecognizedAdditionalAppendSelection(p,r)&&Prepare(p,r) is null,"Web refuses generic additional append even for qualified shape "+shape.Length);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL additional nullable append (typed review)"}).ToImmutableArray()};
            Check(PostgreSqlAdapter.IsAdditionalAppendWebReview(detached)&&Prepare(detached,r) is null,"Web refuses detached additional append even for qualified shape "+shape.Length);
            var required=shape.Select((c,i)=>Col("new_"+i,retained.Length+i+1,c.Item1,c.Item2,false)).ToArray();
            var requiredSource=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t}.Concat(retained).Concat(required),[]);
            var requiredDiffs=required.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            var requiredReport=new ComparisonReport(Engine.PostgreSql,requiredSource,b,requiredDiffs,[],SourceEndpoint:se,TargetEndpoint:te);
            var requiredIds=required.Select(c=>c.Id).ToImmutableArray();var requiredRequest=new SelectionRequest(requiredSource.Fingerprint,b.Fingerprint,requiredIds,false,false,se,te);
            var unreviewed=Planning.CreatePlan(requiredReport,requiredRequest,requiredIds,"-- unreviewed empty required suffix",[]);
            Check(PostgreSqlAdapter.AdditionalEmptyRequiredAppendWebQualified&&PostgreSqlAdapter.RecognizedAdditionalAppendSelection(unreviewed,requiredReport)&&Prepare(unreviewed,requiredReport) is null,"Qualified Web required additional scope still denies generic fallback independently");
            foreach(var label in new[]{"Independent ordered PostgreSQL additional empty required append (typed review)","Independent ordered PostgreSQL additional nullable append (typed review)"})
            {
                var forged=unreviewed with{Changes=unreviewed.Changes.Select(c=>c with{SelectionGranularity=label}).ToImmutableArray()};
                Check(PostgreSqlAdapter.IsAdditionalAppendWebReview(forged)&&Prepare(forged,requiredReport) is null,"Web detached required additional/nullable label cannot dispatch");
            }
        }
    }
}
