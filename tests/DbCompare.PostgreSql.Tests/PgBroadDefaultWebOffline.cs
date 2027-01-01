using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
internal static class PgBroadDefaultWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull,string? literal=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",true);var old=Col("old_value",2,"integer","p",false);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        var orderedIds=new[]{"d","a","c","b"}.ToImmutableArray();
        var request=new SelectionRequest(ModelJson.Hash("source"),ModelJson.Hash("target"),orderedIds,false,false,se,te);
        var canonical=A.CanonicalBroadDefaultWebSelection(request);
        var reversed=A.CanonicalBroadDefaultWebSelection(request with{ObjectIds=orderedIds.Reverse().ToImmutableArray()});
        Check(canonical.ObjectIds.SequenceEqual(orderedIds.Order(StringComparer.Ordinal))&&
            ModelJson.Serialize(canonical)==ModelJson.Serialize(reversed),"reversed client order and Apply plan ID order bind same complete review");
        Check(ModelJson.Serialize(canonical)!=ModelJson.Serialize(A.CanonicalBroadDefaultWebSelection(request with{ObjectIds=orderedIds.RemoveAt(0)}))&&
            ModelJson.Serialize(canonical)!=ModelJson.Serialize(A.CanonicalBroadDefaultWebSelection(request with{TargetEndpoint=se}))&&
            ModelJson.Serialize(canonical)!=ModelJson.Serialize(A.CanonicalBroadDefaultWebSelection(request with{AllowDestructive=true})),
            "canonical review still binds exact selection, endpoint and policy");
        try{A.CanonicalBroadDefaultWebSelection(request with{ObjectIds=orderedIds.Add(orderedIds[0])});throw new Exception("duplicate accepted");}
        catch(PlanBlockedException e){Check(e.Code=="pg_broad_default_web_selection","duplicate canonical selection refused");}
        foreach(var(type,storage,literal) in new[]{("boolean","p","true"),("uuid","p","'00112233-4455-6677-8899-aabbccddeeff'::uuid"),("text","x","'value'::text"),
            ("bytea","x","'\\x00ff'::bytea"),("numeric","m","12.3400"),("date","p","'2000-02-29'::date"),("time without time zone","p","'00:00:01.234567'::time without time zone"),
            ("timestamp without time zone","p","'1999-12-31 23:59:59.999999'::timestamp without time zone"),("timestamp with time zone","p","'2000-01-01 00:00:00.001+00'::timestamp with time zone")})
        foreach(var op in new[]{E.Operation.AddRequiredDefault,E.Operation.AddNullableDefault,E.Operation.SetFutureDefault})
        {
            var x=Col("tail",3,type,storage,op==E.Operation.AddRequiredDefault,literal);var y=Col("tail",3,type,storage,false);
            var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,old,x],[]);
            var b=CatalogSnapshot.Create(Engine.PostgreSql,op==E.Operation.SetFutureDefault?[t,id,old,y]:[t,id,old],[]);
            var diff=new Difference(x.Id,x.Key,op==E.Operation.SetFutureDefault?ChangeAction.Change:ChangeAction.Add,x.Definition,
                op==E.Operation.SetFutureDefault?y.Definition:null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[diff],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id],false,false,se,te);
            Check(A.BroadDefaultWebCandidate(r,diff)==op,"broad DEFAULT candidate "+type+" "+op);
            if(op==E.Operation.SetFutureDefault)
            {
                Check(!A.QualifiedFutureDefaultShape(r,x.Key),"absent old default not admitted "+type);
                var priorColumn=Col("tail",3,type,storage,false,type=="boolean"?"false":"'old'::text");
                // Exact actual selected object with prior literal; the helper
                // admits only text and same type/nullability, not AST claims.
                var prior=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,Col("old_value",2,"integer","p",false),priorColumn],[]);
                var priorReport=r with{Target=prior};
                Check(A.QualifiedFutureDefaultShape(priorReport,x.Key)==(type=="text"),"existing literal future family narrowly text "+type);
            }
            var p=Planning.CreatePlan(r,req,[x.Id],"-- unreviewed",[]);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL broad literal DEFAULT (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedBroadDefaultWebSelection(p,r)&&A.IsBroadDefaultWebReview(detached)&&A.PrepareBroadDefaultWebExecution(detached,r) is null,"detached typed broad DEFAULT refused "+type+" "+op);
            try{A.Plan(r,req);throw new Exception("generic broad DEFAULT accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_broad_default_web_review","no generic broad DEFAULT fallback "+type+" "+op);}
        }
        Check(A.BroadRequiredDefaultWebQualified&&A.BroadNullableDefaultWebQualified&&A.BroadFutureDefaultWebQualified,"required/nullable ADD native qualified; existing text future SET independently qualified");
    }
}
