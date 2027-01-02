using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgPreserveHistoryDefaultWebOffline
{
    internal static void Run()
    {
        void Check(bool success,string label){if(!success)throw new Exception(label);Console.WriteLine("PASS "+label);}
        var table=new ObjectKey(ObjectKind.Table,"bg","preserve");
        CatalogObject Col(string name,int ordinal,string type,bool nullable,string? literal=null)=>new(new(ObjectKind.Column,table.Schema,name,table.Name),
            ModelJson.Serialize(new{Position=ordinal,Type=type,TypeSchema="pg_catalog",NotNull=!nullable,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,
                OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer",false);var retained=Col("old_real",2,"real",true);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        ComparisonReport Report(CatalogObject[] added)
        {
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t,id,retained}.Concat(added),[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,retained],[]);
            var ds=added.Select(o=>new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,false,"other ordinary path closed",[table.Id],[Risk.Unsupported])).ToImmutableArray();
            return new(Engine.PostgreSql,a,b,ds,[],SourceEndpoint:se,TargetEndpoint:te);
        }
        foreach(var suffix in new[]{new[]{Col("new_int",3,"integer",true,"7")},new[]{Col("new_int",3,"integer",true,"7"),Col("new_real",4,"real",true,"'2.5'::real"),Col("new_big",5,"bigint",true,"'8'::bigint"),Col("new_bool",6,"boolean",true,"true")}})
        {
            var r=Report(suffix);var ids=r.Differences.Select(d=>d.Id).Reverse().ToImmutableArray();var req=new SelectionRequest(r.SourceFingerprint,r.TargetFingerprint,ids,false,false,se,te){HistoricalDefaultIntent=HistoricalDefaultIntents.PreserveNewNullableRowsAsNull};
            Planning.ValidateFingerprints(r,req);
            Check(!A.PreserveHistoryDefaultWebQualified&&ids.All(x=>A.CanChoosePreserveHistoryDefault(r,x))&&A.CanChoosePreserveHistoryDefaultSelection(r,ids),"complete explicit PG preserve-history selectable for review independently of ordinary closed route");
            Check(!A.CanChoosePreserveHistoryDefaultSelection(r,ids.RemoveAt(0))&&!A.CanChoosePreserveHistoryDefaultSelection(r,ids.Add(ids[0])),"partial/duplicate suffix never qualifies");
            try{A.Plan(r,req);throw new Exception("explicit generic plan accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_preserve_history_default_review","explicit preserve cannot escape to generic path");}
            try{Planning.ValidateFingerprints(r,req with{HistoricalDefaultIntent=HistoricalDefaultIntents.FillNewNullableRowsWithDefault});throw new Exception("opposite provider intent accepted");}catch(PlanBlockedException e){Check(e.Code=="historical_default_intent","SQL WITH VALUES intent rejected on PG");}
            var plan=Planning.CreatePlan(r,req,ids.Order(StringComparer.Ordinal).ToImmutableArray(),"-- unreviewed preserve",[]);
            foreach(var label in new[]{"Catalog-verified PostgreSQL preserve historical NULL (application-only review)","Independently reviewed PostgreSQL preserve historical NULL","Independent PostgreSQL additional literal DEFAULT (typed review)"})
            {
                var forged=plan with{HistoricalDefaultRows=3,HistoricalDefaultEffectSha256=new string('a',64),Changes=plan.Changes.Select(c=>c with{SelectionGranularity=label}).ToImmutableArray()};
                Check(A.IsPreserveHistoryDefaultWebScope(forged)&&A.IsPgAdditionalDefaultWebReview(forged)&&A.PreparePgAdditionalDefaultWebExecution(forged,r) is null&&A.CapturedPreserveHistoryDefaultEffect(forged) is null,"detached row digest or borrowed default label never executable or captured");
            }
            var ordinary=plan with{HistoricalDefaultIntent=null};Check(plan.PlanSha256!=ordinary.PlanSha256&&!A.IsPreserveHistoryDefaultWebScope(ordinary),"ordinary default plan distinct; no silent preserve change");
        }
        var required=Report([Col("n",3,"integer",false,"7")]);var absent=Report([Col("n",3,"integer",true)]);var date=Report([Col("n",3,"date",true,"'2027-01-01'::date")]);
        Check(!A.CanChoosePreserveHistoryDefault(required,required.Differences[0].Id)&&!A.CanChoosePreserveHistoryDefault(absent,absent.Differences[0].Id)&&!A.CanChoosePreserveHistoryDefault(date,date.Differences[0].Id),"required/no-default/unproved special type never exposed by explicit PG choice");
    }
}
