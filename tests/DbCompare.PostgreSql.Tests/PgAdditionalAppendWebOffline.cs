using System.Collections.Immutable;
using DbCompare.Core;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalAppendWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool nullable)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=!nullable,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),
            true,null,[table.Id]);
        var t=new CatalogObject(table,"{}",true,null,[]);var id=Col("id",1,"integer","p",false);var x=Col("tail_int",2,"smallint","p",true);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var(type,storage) in new[]{("real","p"),("double precision","p"),("time with time zone","p"),("time(3) with time zone","p"),("interval","p"),("interval(6)","p"),
            ("interval day to second(3)","p"),("interval year to month","p"),("interval hour to minute","p"),("interval minute to second(6)","p")})
        {
            var y=Col("tail_other",3,type,storage,true);var a=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,x,y],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[t,id],[]);
            Difference Diff(CatalogObject c)=>new(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,a,b,[Diff(x),Diff(y)],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(a.Fingerprint,b.Fingerprint,[x.Id,y.Id],false,false,se,te);
            Check(A.AdditionalAppendWebSuffix(r,table).SequenceEqual([x.Key,y.Key]),"exact additional nullable suffix "+type);
            bool provedExtra=type is "real" or "double precision" or "time with time zone" or "time(3) with time zone" or "interval" or "interval day to second(3)" or "interval year to month";
            Check(A.QualifiedAdditionalAppendWebShape(r,table)==provedExtra,"qualified extra declaration only "+type);
            var plan=Planning.CreatePlan(r,req,[x.Id,y.Id],"-- unreviewed",[]);
            var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL additional nullable append (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedAdditionalAppendSelection(plan,r)&&A.IsAdditionalAppendWebReview(forged)&&A.PrepareAdditionalAppendWebExecution(forged,r) is null,"detached additional append refused "+type);
            try{A.Plan(r,req);throw new Exception("generic additional append accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_additional_nullable_append_review","no generic fallback "+type);}
            Check(A.AdditionalAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,y],[])},table).IsEmpty,"gap not accepted "+type);
            Check(A.AdditionalAppendWebSuffix(r with{Source=CatalogSnapshot.Create(Engine.PostgreSql,[t,id,Col("tail_other",2,type,storage,true)],[])},table).IsEmpty,"legacy singleton unaffected "+type);
        }
        Check(new[]{"interval year(3)","interval potato","time(7) with time zone","float(24)","time(03) with time zone","interval day to second(7)"}.All(t=>!A.AdditionalAppendTypeCandidate(t)),
            "malformed or noncanonical additional type shape rejected");
        var prefix=new[]{("real","p"),("double precision","p"),("time with time zone","p"),("interval","p"),("integer","p")};
        var tail=new[]{("real","p"),("double precision","p"),("time(3) with time zone","p"),("interval day to second(3)","p"),("interval year to month","p")};
        ComparisonReport Shape((string Type,string Storage)[] old,(string Type,string Storage)[] added,bool nullable=true)
        {
            var oldCols=old.Select((c,i)=>Col("kept_"+i,i+1,c.Type,c.Storage,true)).ToArray();
            var addedCols=added.Select((c,i)=>Col("fresh_"+i,old.Length+i+1,c.Type,c.Storage,nullable)).ToArray();
            var a=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t}.Concat(oldCols).Concat(addedCols),[]);
            var b=CatalogSnapshot.Create(Engine.PostgreSql,new[]{t}.Concat(oldCols),[]);
            var diffs=addedCols.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray();
            return new ComparisonReport(Engine.PostgreSql,a,b,diffs,[],SourceEndpoint:se,TargetEndpoint:te);
        }
        foreach(var shape in new[]{tail,tail.Append(("text","x")).ToArray()})
        {
            var r=Shape(prefix,shape);
            Check(A.QualifiedAdditionalAppendWebShape(r,table),"exact native-qualified ordered shape with "+shape.Length+" tail columns");
            var selection=r.Differences.Select(d=>d.Id).ToImmutableArray();
            var req=new SelectionRequest(r.SourceFingerprint,r.TargetFingerprint,selection,false,false,se,te);
            var unreviewed=Planning.CreatePlan(r,req,selection,"-- forged additional",[]);
            var detached=unreviewed with{Changes=unreviewed.Changes.Select(d=>d with{SelectionGranularity="Independent ordered PostgreSQL additional nullable append (typed review)"}).ToImmutableArray()};
            Check(A.PrepareAdditionalAppendWebExecution(detached,r) is null,"qualified shape without independently retained native plan cannot dispatch");
            var incomplete=req with{ObjectIds=selection.Skip(1).ToImmutableArray()};
            try{A.Plan(r,incomplete);throw new Exception("generic partial additional suffix accepted");}
            catch(PlanBlockedException e){Check(e.Code=="pg_additional_nullable_append_review","complete tail cannot be bypassed by selecting a partial generic suffix");}
        }
        var differentTail=tail.ToArray();differentTail[2]=("time(4) with time zone","p");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,differentTail),table),"unqualified timetz precision stays closed");
        differentTail=tail.ToArray();differentTail[3]=("interval day to second(6)","p");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,differentTail),table),"unqualified interval precision stays closed");
        differentTail=tail.ToArray();differentTail[4]=("interval month","p");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,differentTail),table),"unqualified interval field mask stays closed");
        Check(A.QualifiedAdditionalAppendWebShape(Shape(prefix,tail.Reverse().ToArray()),table),"actual complete additional suffix arbitrary native type placement");
        Check(A.QualifiedAdditionalAppendWebShape(Shape(prefix,tail.Skip(1).ToArray()),table),"smaller complete source suffix is independent of example dimensions");
        Check(A.QualifiedAdditionalAppendWebShape(Shape(prefix.Reverse().ToArray(),tail),table),"different valid ordinary retained prefix order");
        Check(A.QualifiedAdditionalAppendWebShape(Shape(prefix,tail.Append(("bytea","x")).ToArray()),table),"previously admitted common native type may participate in complete additional suffix");
        Check(A.QualifiedAdditionalAppendWebShape(Shape(new[]{("boolean","p"),("interval","p")},new[]{("interval year to month","p"),("real","p")}),table),"variable retained ordinary prefix and two-column additional suffix");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(new[]{("interval minute to second(6)","p")},new[]{("real","p"),("double precision","p")}),table),"unqualified retained extra declaration stays closed");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,tail,false),table),"required additional suffix stays closed");
        foreach(var requiredTail in new[]{tail,tail.Append(("text","x")).ToArray()})
        {
            var required=Shape(prefix,requiredTail,false);var selected=required.Differences.Select(d=>d.Id).ToImmutableArray();
            Check(A.AdditionalAppendWebSuffix(required,table,true).Length==requiredTail.Length&&A.QualifiedAdditionalAppendWebShape(required,table,true)&&
                !A.QualifiedAdditionalAppendWebShape(required,table)&&!A.AdditionalEmptyRequiredAppendWebQualified,"independent closed required additional native suffix recognition");
            var request=new SelectionRequest(required.SourceFingerprint,required.TargetFingerprint,selected,false,false,se,te);
            var forged=Planning.CreatePlan(required,request,selected,"-- forged required additional",[]);
            forged=forged with{Changes=forged.Changes.Select(d=>d with{SelectionGranularity="Independent ordered PostgreSQL additional empty required append (typed review)"}).ToImmutableArray()};
            Check(A.IsAdditionalAppendWebReview(forged)&&A.RecognizedAdditionalAppendSelection(forged,required)&&A.PrepareAdditionalAppendWebExecution(forged,required) is null,
                "detached required metadata cannot dispatch via admitted nullable flag");
            try{A.Plan(required,request with{ObjectIds=selected.RemoveAt(0)});throw new Exception("required partial generic suffix accepted");}
            catch(PlanBlockedException e){Check(e.Code=="pg_additional_nullable_append_review","required additional tail refuses partial generic fallback");}
        }
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,new[]{("integer","p"),("boolean","p")},false),table,true)&&
            !A.QualifiedAdditionalAppendWebShape(Shape(prefix,new[]{("time(6) with time zone","p"),("integer","p")},false),table,true),"common-only required and unproved extra typmods remain outside new Web scope");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,new[]{("real","p")}),table),"singleton extra route stays outside the new complete multi-selection");
        Check(!A.QualifiedAdditionalAppendWebShape(Shape(prefix,new[]{("integer","p"),("boolean","p")}),table),"finite/broad common-only suffix unchanged");
        var requiredOld=new[]{("integer",false),("real",true)};
        var complete=requiredOld.Concat(new[]{("interval",true),("time with time zone",true)}).ToArray();
        Check(A.QualifiedAdditionalAppendPattern(requiredOld,complete),"retained required and nullable ordinary columns with qualified variable tail");
        Check(!A.QualifiedAdditionalAppendPattern(requiredOld,complete.Reverse()),"retained prefix cannot be reordered across endpoints");
        Check(!A.QualifiedAdditionalAppendPattern(requiredOld,new[]{("integer",true),("real",true),("interval",true),("time with time zone",true)}),"retained nullability mismatch refused");
        Check(!A.QualifiedAdditionalAppendPattern(requiredOld,complete.Append(("time(6) with time zone",true))),"unproved extra precision in mixed tail refused");
        Check(A.QualifiedAdditionalToastTransition(false,false,false)&&A.QualifiedAdditionalToastTransition(false,true,true)&&
            !A.QualifiedAdditionalToastTransition(true,true,false)&&!A.QualifiedAdditionalToastTransition(false,true,false)&&
            !A.QualifiedAdditionalToastTransition(false,false,true),"only exact no-TOAST or new-TOAST transitions, existing TOAST closed");
        Check(A.AdditionalAppendWebQualified&&!A.AdditionalNullableAppendNativeGatePassed&&A.BroadAppendWebQualified,"only exact Web scope admitted, closed native qualifier and earlier broad route independent");
    }
}
