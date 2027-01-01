using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;

internal static class SchemaCompositionObservationOffline
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    private static CatalogObject[] Rebuild(CatalogObject table,JsonObject root,ObjectKey schema)
    {
        table=table with{Definition=root.ToJsonString()};var result=new List<CatalogObject>{table};
        foreach(var (name,kind) in new[]{("columns",ObjectKind.Column),("children",ObjectKind.Constraint),("indexes",ObjectKind.Index)})
            foreach(var value in root[name]!.AsArray())
                result.Add(new(new(kind,schema.Name,value!["name"]!.GetValue<string>(),table.Key.Name),value.ToJsonString(),true,null,[table.Id]));
        return result.ToArray();
    }
    internal static int Run()
    {
        var schema=SchemaCompositionGraphOffline.Schema;
        var schemaObj=new CatalogObject(schema,"{\"owner\":\"dbo\"}",true,null,[]);
        var parent0=SchemaCompositionGraphOffline.Table("parent",true)[0];var pr=JsonNode.Parse(parent0.Definition)!.AsObject();
        var code=SchemaCompositionGraphOffline.Column("code",false);code["ordinal"]=2;pr["columns"]!.AsArray().Add(code);
        pr["indexes"]![1]!["columns"]![0]!["name"]="code";
        var index=pr["indexes"]![2]!.DeepClone();pr["indexes"]!.AsArray().RemoveAt(2);
        var child0=SchemaCompositionGraphOffline.Table("child",false)[0];var cr=JsonNode.Parse(child0.Definition)!.AsObject();
        var old=cr["columns"]![0]!.AsObject();old["name"]="parent_id";old["ordinal"]=2;
        var childId=SchemaCompositionGraphOffline.Column("id",false);cr["columns"]!.AsArray().Insert(0,childId);
        cr["children"]![0]!["fkColumns"]![0]!["parentColumn"]="parent_id";
        index["name"]="IX_child_parent";index["columns"]![0]!["name"]="parent_id";cr["indexes"]!.AsArray().Add(index);
        var parent=Rebuild(parent0,pr,schema);var child=Rebuild(child0,cr,schema);
        var source=SchemaCompositionGraphOffline.Snap([schemaObj,..parent,..child]);var target=SchemaCompositionGraphOffline.Snap([]);
        var sdb=new ObservedSqlDatabase("source","synthetic",7,"127.0.0.2",1433);
        var tdb=new ObservedSqlDatabase("target","synthetic",8,"127.0.0.3",1433);
        var physical=ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(schema.Id,new(schema,5,0,"SCHEMA",null));
        foreach(var (table,id) in new[]{(parent[0],100),(child[0],200)})physical=physical.Add(table.Id,new(table.Key,5,id,"U","timestamp"));
        var sd=new DropObservation(sdb,true,physical);var td=new DropObservation(tdb,true,ImmutableDictionary<string,DropPhysicalObject>.Empty);
        var obs=new[]{new SqlServerSchemaCompositionObservation.NativeObject("parent","U",100,0),new("child","U",200,0),
            new("PK_parent","PK",101,100),new("UQ_parent","UQ",102,100),new("FK_child","F",201,200)}.ToImmutableArray();
        var columns=new[]{new SqlServerSchemaCompositionObservation.NativeColumn("parent",100,"id",1),new("parent",100,"code",2),
            new("child",200,"id",1),new("child",200,"parent_id",2)}.ToImmutableArray();
        var indexes=new[]{new SqlServerSchemaCompositionObservation.NativeIndex("parent",100,"PK_parent",2),new("parent",100,"UQ_parent",3),
            new("child",200,"IX_child_parent",2)}.ToImmutableArray();
        var a=new SqlServerSchemaCompositionObservation.Side(source,sd,5,"010203",obs,columns,indexes,"010203");
        var b=new SqlServerSchemaCompositionObservation.Side(target,td,null,null,[],[],[],"040506");
        var draft=SqlServerSchemaCompositionObservation.Bind(schema,a,b);
        Check(draft is not null&&!draft.NativeQualified&&!draft.CompleteScope&&!a.CompleteScope&&!b.CompleteScope,"linked observation remains unqualified and visibility incomplete");
        Check(draft!.HypotheticalTarget.Objects.Length==source.Objects.Length&&draft.Graph.Closure.Length==source.Objects.Length,"hypothetical target includes exact selected logical closure");
        Check(draft.ReviewSha256==SqlServerSchemaCompositionObservation.Bind(schema,a,b)!.ReviewSha256,"stable observation review hash");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{OwnerSid=null},b) is null,"missing owner identity rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a,b with{Physical=td with{Identity=sdb}}) is null,"same physical database rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a,b with{SchemaId=9}) is null,"observed target namespace collision rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{Columns=columns.RemoveAt(0)},b) is null,"missing native column rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{Indexes=indexes.SetItem(0,indexes[0] with{ObjectId=200})},b) is null,"index table identity mismatch rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{Objects=obs.RemoveAt(0)},b) is null,"partial object inventory rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{Physical=sd with{DdlSafe=false}},b) is null,"missing DDL observation rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a,b with{Objects=[new("hidden","U",77,0)]}) is null,"target observed objects rejected");
        var changed=a with{Indexes=indexes.SetItem(0,indexes[0] with{IndexId=9})};
        var changedDraft=SqlServerSchemaCompositionObservation.Bind(schema,changed,b);
        Check(changedDraft is not null&&changedDraft.ReviewSha256!=draft.ReviewSha256,"physical index identity bound to hash");
        var unrelated=new CatalogObject(new(ObjectKind.Schema,"other","other"),"{\"owner\":\"dbo\"}",true,null,[]);
        var bOther=b with{Catalog=SchemaCompositionGraphOffline.Snap([unrelated])};
        var retained=SqlServerSchemaCompositionObservation.Bind(schema,a,bOther);
        Check(retained is not null&&retained.HypotheticalTarget.Objects.Single(o=>o.Id==unrelated.Id).Definition==unrelated.Definition,"hypothetical target preserves unrelated catalog object");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{Columns=columns.SetItem(0,columns[0] with{ColumnId=9})},b) is null,"column ordinal mismatch rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a with{Objects=obs.Add(new("extra","U",300,0))},b) is null,"extra native object rejected");
        // Preserve the actual target identity while mapping new native IDs.
        var remap=obs.ToDictionary(o=>o.ObjectId,o=>o.ObjectId+500);
        var afterPhysical=physical.ToImmutableDictionary(kv=>kv.Key,kv=>kv.Value with{SchemaId=22,ObjectId=kv.Value.Type=="U"?remap[kv.Value.ObjectId]:kv.Value.ObjectId});
        var actual=a with{Physical=new(tdb,true,afterPhysical),SchemaId=22,OwnerSid="040506",DboSid="040506",
            Objects=obs.Select(x=>x with{ObjectId=remap[x.ObjectId],ParentObjectId=x.ParentObjectId==0?0:remap[x.ParentObjectId]}).ToImmutableArray(),
            Columns=columns.Select(x=>x with{ObjectId=remap[x.ObjectId]}).ToImmutableArray(),
            Indexes=indexes.Select(x=>x with{ObjectId=remap[x.ObjectId]}).ToImmutableArray()};
        Check(SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft,actual),"exact hypothetical target with new physical IDs");
        Check(!SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft,actual with{OwnerSid="deadbeef"}),"changed owner rejected");
        Check(!SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft,actual with{Physical=actual.Physical with{Identity=sdb}}),"wrong target database rejected");
        Check(!SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft,actual with{Columns=actual.Columns.SetItem(0,actual.Columns[0] with{ColumnId=9})}),"changed physical column rejected");
        Check(!SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft,actual with{Catalog=target}),"missing selected graph rejected");
        Check(SqlServerSchemaCompositionObservation.Bind(schema,a,b with{DboSid=null}) is null,"unavailable target dbo identity rejected");
        Check(!SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft,actual with{DboSid="070809"}),"changed target dbo identity rejected");
        var readA=a with{LoginSid="0A0B",OrdinaryReader=true};
        var readB=b with{LoginSid="0C0D",OrdinaryReader=true};
        var review=SqlServerSchemaCompositionObservation.Bind(schema,readA,readB)!;
        var cmds=SqlServerAdapter.CompositionCommands(review);
        Check(cmds is {Length:7},"exact typed seven phase commands");
        var plan=new ExportPlan(Engine.SqlServer,source.Fingerprint,target.Fingerprint,[schema.Id],[schema.Id],[],[],
            ["Observed schema/table/index graph; application requires the separately qualified typed review. Review SHA-256: "+review.ReviewSha256],
            [new(schema.Id,schema,ChangeAction.Add,[],[],SqlServerAdapter.SchemaCompositionReviewLabel,null)],
            SqlServerSchemaCompositionClosedReview.CommentedScript(cmds!.Value),new("source","synthetic"),new("target","synthetic"),false,false);
        Check(SqlServerSchemaCompositionClosedReview.Remember(plan,review)&&SqlServerSchemaCompositionClosedReview.Digest(plan) is {Length:64},"original closed plan bound");
        Check(SqlServerSchemaCompositionClosedReview.Digest(plan with{}) is null,"copied equal plan has no proof");
        Check(!SqlServerSchemaCompositionClosedReview.Remember(plan with{Script=plan.Script+"SELECT 1;"},review),"tampered script rejected");
        Check(!SqlServerSchemaCompositionClosedReview.Remember(plan with{Warnings=[]},review),"missing reviewed evidence rejected");
        Check(!SqlServerSchemaCompositionClosedReview.Remember(plan with{DestructiveAllowed=true},review),"destructive scope rejected");
        Check(!SqlServerSchemaCompositionClosedReview.Remember(plan with{},draft),"unobserved reader rejected");
        Check(SqlServerSchemaCompositionClosedReview.SameSide(readA,readA,true)&&!SqlServerSchemaCompositionClosedReview.SameSide(readA,readA with{LoginSid="0102"},true),"reader identity bound independently");
        Check(SqlServerSchemaCompositionClosedReview.SameSide(readB,b with{LoginSid=b.DboSid},false)&&!SqlServerSchemaCompositionClosedReview.SameSide(readB,b with{LoginSid=b.DboSid},true),"writer observation cannot substitute for reader");
        var report=new ComparisonReport(Engine.SqlServer,source,target,[],[],SourceEndpoint:plan.SourceEndpoint,TargetEndpoint:plan.TargetEndpoint);
        var execution=SqlServerSchemaCompositionClosedReview.PrepareClosedExecution(plan,report);
        Check(execution is not null&&execution.Batches.Length==7&&
            execution.Expected.Length==review.Graph.Closure.Length,"typed execution remains stopped at independent admission gate");
        Check(execution!.MatchesOriginalPlan(plan)&&execution.MatchesPhysical(sdb,tdb)&&!execution.MatchesPhysical(tdb,sdb),"typed execution bound to reviewed object and distinct physical sides");
        Check(SqlServerSchemaCompositionClosedReview.PrepareClosedExecution(plan with{},report) is null&&!execution.MatchesOriginalPlan(plan with{}),"typed execution refuses cloned scope");
        Check(SqlServerSchemaCompositionClosedReview.PrepareClosedExecution(plan,report with{Target=source}) is null,"changed target report rejected");
        var fresh=plan with{};
        Check(SqlServerSchemaCompositionClosedReview.Remember(fresh,review)&&execution.MatchesFreshPlan(fresh)&&!execution.MatchesOriginalPlan(fresh),"newly captured equal fresh review required and original identity preserved");
        var witness=new SqlServerSchemaCompositionClosedReview.Witness(plan,execution.EvidenceSha256,null!,null!);
        var ledger=new SqlServerSchemaCompositionClosedReview.Ledger(execution,witness,execution.Batches);
        static bool Reject(Action a){try{a();return false;}catch(PlanBlockedException){return true;}}
        Check(Reject(()=>ledger.RequireComplete(execution,witness))&&Reject(()=>execution.BeginLedger(witness)),"incomplete ledger and forged native witness rejected");
        var first=ledger.Next();
        Check(first.Kind==SqlServerSchemaCompositionGraph.Kind.Schema&&Reject(()=>ledger.Next())&&Reject(()=>ledger.Confirm(first with{})),"first schema batch isolated and duplicate or forged acknowledgement rejected");
        ledger.Confirm(first);
        for(var i=1;i<7;i++){var command=ledger.Next();Check(command==execution.Batches[i],"immutable dependency-ordered batch "+(i+1));ledger.Confirm(command);}
        ledger.RequireComplete(execution,witness);
        Check(ledger.Completed==7&&Reject(()=>ledger.Next())&&Reject(()=>ledger.Confirm(first)),"seven exact acknowledgements; extra or repeated command refused");
        Console.WriteLine("Schema composition observation offline: 45 checks passed.");return 0;
    }
}
