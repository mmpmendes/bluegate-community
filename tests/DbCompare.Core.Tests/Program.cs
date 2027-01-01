using System.Collections.Immutable;
using DbCompare.Core;
static void Check(bool success,string label){if(!success)throw new Exception(label);Console.WriteLine("PASS "+label);}
static void Block(string code,Action action){try{action();}catch(PlanBlockedException e)when(e.Code==code){Check(true,code);return;}throw new Exception("Expected block "+code);}
OrdinarySchemaReviewTests.Run(Check);
await TransactionCompletionTests.Run(Check);
OrdinarySchemaGraphTests.Run(Check);
OrdinarySchemaGraphPermutationTests.Run(Check);
OrdinaryTableContractTests.Run(Check);
OrdinaryTableScopeReviewTests.Run(Check);
NativeScalarContractTests.Run(Check);
foreach(var consent in Enumerable.Range(0,8))
{
    bool approvedReview=(consent&1)!=0,approvedBackup=(consent&2)!=0,approvedMaintenance=(consent&4)!=0;
    if(approvedReview&&approvedBackup&&approvedMaintenance){DdlMaintenanceConsent.Require(approvedReview,approvedBackup,approvedMaintenance);Check(true,"DDL executor explicit maintenance consent accepted");}
    else Block("confirmation_required",()=>DdlMaintenanceConsent.Require(approvedReview,approvedBackup,approvedMaintenance));
}
var a=new ObjectKey(ObjectKind.Table,"a.b","x");var b=new ObjectKey(ObjectKind.Table,"a","b.x");
Check(a.Id!=b.Id,"Object identity collision-resistant for dotted names");
var x=new ObjectKey(ObjectKind.Column,"a.b","col","x");var z=new ObjectKey(ObjectKind.Table,"a","remove");
var objects=new[]{new CatalogObject(a,"table",true,null,[x.Id]),new CatalogObject(x,"column",true,null,[a.Id]),new CatalogObject(b,"table",true,null,[])};
var source=CatalogSnapshot.Create(Engine.PostgreSql,objects,["limit"]);
var target=CatalogSnapshot.Create(Engine.PostgreSql,[],["limit"]);
Check(source.Fingerprint==CatalogSnapshot.Create(Engine.PostgreSql,objects.Reverse(),["limit"]).Fingerprint,"Fingerprint deterministic independent of load order");
var differences=objects.Select(o=>new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,true,null,o.Dependencies,[])).ToImmutableArray();
var report=new ComparisonReport(Engine.PostgreSql,source,target,differences,["limit"]);
SelectionRequest Req(params string[] ids)=>new(source.Fingerprint,target.Fingerprint,ids.ToImmutableArray());
Block("dependencies_required",()=>Planning.CloseSelection(report,Req(a.Id)));
var selected=Planning.CloseSelection(report,Req(a.Id) with {IncludeDependencies=true});
Check(selected.Length==2&&selected.Contains(x.Id)&&!selected.Contains(b.Id),"Dependency closure terminates on cycle and excludes independent object");
Block("empty_selection",()=>Planning.CloseSelection(report,Req()));
Block("unknown_difference",()=>Planning.CloseSelection(report,Req("invalid")));
Block("stale_comparison",()=>Planning.CloseSelection(report,Req(b.Id) with {TargetFingerprint="stale"}));
var bad=report with{Differences=report.Differences.Add(new(z.Id,z,ChangeAction.Remove,null,"populated",true,null,[],[Risk.PossibleDataLoss]))};
Block("destructive_not_approved",()=>Planning.CloseSelection(bad,Req(z.Id)));
Check(Planning.CloseSelection(bad,Req(z.Id) with {AllowDestructive=true}).Length==1,"Explicit destructive export opt-in only");
bad=report with{Differences=report.Differences.Select(d=>d.Id==x.Id?d with{ExportSupported=false,UnsupportedReason="unknown child"}:d).ToImmutableArray()};
Block("unsupported_difference",()=>Planning.CloseSelection(bad,Req(a.Id) with{IncludeDependencies=true}));
Block("cross_engine",()=>Planning.ValidateEndpoints(Engine.PostgreSql,new(Engine.PostgreSql,"secret"),new(Engine.SqlServer,"secret")));
Check(!report.GlobalEqualityCertified,"Incomplete coverage never certifies global equality");
var e=new Endpoint(Engine.PostgreSql,"secret-password");
Check(!e.ToString().Contains("secret")&&!ModelJson.Serialize(e).Contains("secret"),"Endpoint secret not serialized or formatted");
var u=new CatalogObject(new(ObjectKind.Permission,"a","acl"),"same metadata",false,"inventory only",[]);
var srcWith=CatalogSnapshot.Create(Engine.PostgreSql,objects.Append(u),["limit"]);
var dstWith=CatalogSnapshot.Create(Engine.PostgreSql,[objects[2],u],["limit"]);
var align=new ComparisonReport(Engine.PostgreSql,srcWith,dstWith,differences.Where(d=>d.Id!=b.Id).ToImmutableArray(),["limit"]);
Check(align.Rows.Single(r=>r.Id==u.Id).State==AlignmentState.Indeterminate&&!align.Rows.Single(r=>r.Id==u.Id).Selectable,"Unsupported coincident metadata is indeterminate, never equal/selectable");
Check(align.FilterRows(AlignmentFilter.Equal).Select(r=>r.Id).SequenceEqual([b.Id]),"Equal filter uses aligned identity");
Check(align.FilterRows(AlignmentFilter.Different).All(r=>r.State!=AlignmentState.Equal)&&align.FilterRows(AlignmentFilter.Different).Any(r=>r.Id==u.Id),"Different filter includes explicit indeterminate attention");
Check(align.Rows.Select(r=>r.Id).Distinct().Count()==align.Rows.Length,"Alignment IDs unique");
var ident=new EndpointIdentity("server1:123","db");
var reviewed=report with {SourceEndpoint=ident,TargetEndpoint=new("server2:456","db")};
var req=Req(b.Id) with {SourceEndpoint=reviewed.SourceEndpoint,TargetEndpoint=reviewed.TargetEndpoint};
var plan1=Planning.CreatePlan(reviewed,req,[b.Id],"SQL one",[]);
var plan2=Planning.CreatePlan(reviewed,req,[b.Id],"SQL two",[]);
Check(plan1.PlanSha256!=plan2.PlanSha256&&plan1.ScriptSha256!=plan2.ScriptSha256,"Changing exact preview SQL invalidates both hashes");
Block("endpoint_changed",()=>Planning.CloseSelection(reviewed,req with{TargetEndpoint=new("server2:456","otherdb")}));
Check(plan1.Changes.Select(c=>c.Id).SequenceEqual([b.Id]),"Preview includes exact selection change metadata");

var exportOnly=new Difference(u.Id,u.Key,ChangeAction.Change,"reviewed SQL",u.Definition,true,null,[],[Risk.Security]);
var selectableCatalog=align with{Differences=[exportOnly]};
var exportRow=selectableCatalog.Rows.Single(r=>r.Id==u.Id);
Check(exportRow.Selectable&&exportRow.UnsupportedReason is null&&exportRow.Source?.CatalogSupported==false,"verified manual export does not display contradictory inventory-only denial");


// Exact catalog/plan binding checks use plain independent synthetic values.
// They prove logical staleness rejection, not continuity of physical objects.
foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
{
    var key=new ObjectKey(ObjectKind.Table,"s","t");
    var beforeObject=new CatalogObject(key,"column int",true,null,[]);
    var afterObject=beforeObject with{Definition="column bigint"};
    var catalog=CatalogSnapshot.Create(engine,[beforeObject],["observed"]);
    var changedCatalog=CatalogSnapshot.Create(engine,[afterObject],["observed"]);
    var changedCoverage=CatalogSnapshot.Create(engine,[beforeObject],["different-coverage"]);
    var destination=CatalogSnapshot.Create(engine,[],["observed"]);
    var delta=new Difference(key.Id,key,ChangeAction.Add,beforeObject.Definition,null,true,null,[],[]);
    var compared=new ComparisonReport(engine,catalog,destination,[delta],[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","db"));
    var request=new SelectionRequest(compared.SourceFingerprint,compared.TargetFingerprint,[key.Id],SourceEndpoint:compared.SourceEndpoint,TargetEndpoint:compared.TargetEndpoint);
    Planning.ValidateFingerprints(compared,request);
    Planning.VerifyUnchanged(compared,catalog,destination);
    Check(true,engine+" exact catalog review accepted");
    Block("stale_comparison",()=>Planning.ValidateFingerprints(compared with{Source=changedCatalog},request));
    Block("stale_comparison",()=>Planning.ValidateFingerprints(compared with{Target=catalog},request));
    Block("stale_comparison",()=>Planning.ValidateFingerprints(compared with{Source=changedCoverage},request));
    Block("endpoint_changed",()=>Planning.ValidateFingerprints(compared with{SourceEndpoint=new("other","db")},request));
    Block("endpoint_changed",()=>Planning.ValidateFingerprints(compared with{TargetEndpoint=new("other","db")},request));
    Block("catalog_changed_during_export",()=>Planning.VerifyUnchanged(compared,changedCatalog,destination));
    Block("catalog_changed_during_export",()=>Planning.VerifyUnchanged(compared,catalog,changedCoverage));
    var reviewedPlan=Planning.CreatePlan(compared,request,[key.Id],"reviewed SQL",[]);
    Check(reviewedPlan.PlanSha256!=(reviewedPlan with{SourceFingerprint=changedCatalog.Fingerprint}).PlanSha256,engine+" source catalog committed to plan");
    Check(reviewedPlan.PlanSha256!=(reviewedPlan with{TargetFingerprint=catalog.Fingerprint}).PlanSha256,engine+" target catalog committed to plan");
    Check(reviewedPlan.PlanSha256!=(reviewedPlan with{SourceEndpoint=new("other","db")}).PlanSha256,engine+" source endpoint committed to plan");
    Check(reviewedPlan.PlanSha256!=(reviewedPlan with{TargetEndpoint=new("other","db")}).PlanSha256,engine+" target endpoint committed to plan");
}
