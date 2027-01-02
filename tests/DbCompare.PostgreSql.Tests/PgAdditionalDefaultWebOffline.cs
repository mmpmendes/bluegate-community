using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalDefaultWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull,string? literal=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",true);var old=Col("old_value",2,"real","p",false);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var required in new[]{true,false})
        {
            var suffix=new[]{Col("r",3,"real","p",required,"'2.5'::real"),Col("d",4,"double precision","p",required,"'-0'::double precision"),
                Col("tz",5,"time with time zone","p",required,"'24:00:00+05:30'::time with time zone"),Col("iv",6,"interval","p",required,"'1 mon -2 days'::interval")};
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old}.Concat(suffix),[]);
            var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old],[]);
            var ds=suffix.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            var report=new ComparisonReport(Engine.PostgreSql,a,b,ds,[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,ds.Select(d=>d.Id).Reverse().ToImmutableArray(),false,false,se,te);
            foreach(var d in ds)Check(A.AdditionalDefaultWebCandidate(report,d)==required,"complete additional literal candidate "+d.Key.Name+" required="+required);
            var p=Planning.CreatePlan(report,req,Planning.CloseSelection(report,req),"-- unreviewed",[]);
            Check(A.RecognizedPgAdditionalDefaultWebSelection(p,report),"generic additional default recognized as blocked");
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL additional literal DEFAULT (typed review)"}).ToImmutableArray()};
            Check(A.IsPgAdditionalDefaultWebReview(detached)&&A.PreparePgAdditionalDefaultWebExecution(detached,report) is null,"detached typed additional DEFAULT refused");
            try{A.Plan(report,req);throw new Exception("generic default accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_additional_default_web_review","no generic additional DEFAULT fallback");}
            // Malformed/ineligible AST text is recognized but does not get
            // a candidate; exact native singleton proof remains necessary.
            var changed=Col("r",3,"real","p",required,"random()");
            var altered=report with{Source=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old,changed}.Concat(suffix.Skip(1)),[]),
                Differences=ds.SetItem(0,ds[0] with{SourceDefinition=changed.Definition})};
            Check(A.AdditionalDefaultWebCandidate(altered,altered.Differences[0]) is null&&A.RecognizedPgAdditionalDefaultWebSelection(p,altered),"unknown expression still blocked from general route");
        }
        foreach(var needsEmpty in new[]{false,true})
        {
            var suffix=new[]{Col("new_int",3,"integer","p",false,"7"),Col("new_real",4,"real","p",true,"'2.5'::real"),
                Col("new_bigint",5,"bigint","p",true,"'8'::bigint"),Col("new_flag",6,"boolean","p",needsEmpty)};
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old}.Concat(suffix),[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old],[]);
            var ds=suffix.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            var report=new ComparisonReport(Engine.PostgreSql,a,b,ds,[],SourceEndpoint:se,TargetEndpoint:te);var ids=ds.Select(d=>d.Id).Reverse().ToImmutableArray();
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,ids,false,false,se,te);
            Check(A.MixedAdditionalDefaultWebQualified&&ds.All(d=>A.MixedAdditionalDefaultRecognized(report,d)&&A.MixedAdditionalDefaultWebCandidate(report,d)&&A.AdditionalDefaultWebCandidate(report,d) is null),"complete mixed group separately qualified, zero-only member="+needsEmpty);
            var generic=Planning.CreatePlan(report,req,ids,"-- unreviewed mixed",[]);
            foreach(var label in new[]{"Independent PostgreSQL mixed literal DEFAULT suffix (typed review)","Independent PostgreSQL additional literal DEFAULT (typed review)"})
            {
                var detached=generic with{Changes=generic.Changes.Select(d=>d with{SelectionGranularity=label}).ToImmutableArray()};
                Check(A.IsPgAdditionalDefaultWebReview(detached)&&A.PreparePgAdditionalDefaultWebExecution(detached,report) is null,"detached mixed/borrowed uniform review label refused");
            }
            try{A.Plan(report,req with{ObjectIds=ids.RemoveAt(0)});throw new Exception("mixed partial generic accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_additional_default_web_review","mixed partial selection cannot escape generic route");}
            var extraNoDefault=Col("new_real",4,"real","p",false);var commonOnlyDefault=report with{Source=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old,suffix[0],extraNoDefault,suffix[2],suffix[3]},[]),Differences=ds.SetItem(1,ds[1] with{SourceDefinition=extraNoDefault.Definition})};
            Check(A.MixedAdditionalDefaultRecognized(commonOnlyDefault,commonOnlyDefault.Differences[0])&&A.MixedAdditionalDefaultWebCandidate(commonOnlyDefault,commonOnlyDefault.Differences[1]),"mixed extra no-default and common default still recognized as one whole suffix");
            var date=Col("new_flag",6,"date","p",false);var unsupported=report with{Source=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,old,suffix[0],suffix[1],suffix[2],date},[]),Differences=ds.SetItem(3,ds[3] with{SourceDefinition=date.Definition})};
            Check(A.MixedAdditionalDefaultRecognized(unsupported,unsupported.Differences[3])&&!A.MixedAdditionalDefaultWebCandidate(unsupported,unsupported.Differences[3]),"unproved date context recognized but not admitted");
        }
        Check(A.AdditionalRequiredDefaultWebQualified&&A.AdditionalNullableDefaultWebQualified,"native-proven additional required and nullable DEFAULT gates in isolated Web trial");
    }
}
