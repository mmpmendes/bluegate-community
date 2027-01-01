using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using P=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgDropProtectionOffline
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Key,WeakReference Value) StoreTemporary(P.WeakPlanEvidence<object> registry,ExportPlan template)
    {
        var key=template with{Warnings=["temporary"]};var value=new object();
        if(!registry.Remember(key,value))throw new InvalidOperationException("temporary entry");
        return (new(key),new(value));
    }
    internal static int Run()
    {
        void Check(bool good,string label){if(!good)throw new InvalidOperationException(label);Console.WriteLine("PASS DROP protection offline: "+label);}
        var table=new ObjectKey(ObjectKind.Table,"lab","scores");
        var selected=new ObjectKey(ObjectKind.Column,"lab","score","scores");
        var other=new ObjectKey(ObjectKind.Column,"lab","other","scores");
        var aEp=new EndpointIdentity("left:5432","dbcmp");var bEp=new EndpointIdentity("right:5432","dbcmp");
        var aId=new P.IdentityDatabase("dbcmp",100,"123456789","127.0.0.1",5432);
        var bId=new P.IdentityDatabase("dbcmp",101,"123456790","127.0.0.2",5432);
        CatalogObject Col(ObjectKey col,int pos,string? def=null,string type="integer")=>new(col,ModelJson.Serialize(new{
            Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=false,Default=def,Identity="",Generated="",CollationSchema=(string?)null,
            Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0
        }),true,null,[table.Id]);
        CatalogSnapshot Snap(params CatalogObject[] cols)=>CatalogSnapshot.Create(Engine.PostgreSql,cols,[]);
        var aCat=Snap(Col(selected,1),Col(other,2));
        var bCat=Snap(Col(selected,1,"7"),Col(other,2));
        var aScope=P.DropHistoryScope(aCat,selected);var bScope=P.DropHistoryScope(bCat,selected);
        Check(aScope.Length==2&&aScope.SequenceEqual(bScope)&&aScope[0].Column==selected,"all existing columns in canonical ordinal order");
        Check(P.DropHistoryScope(Snap(Col(selected,2),Col(other,3)),selected).IsDefault,"gapped history scope refused");
        Check(P.DropHistoryScope(Snap(Col(selected,1),Col(other,1)),selected).IsDefault,"duplicate ordinal refused");
        Check(P.DropHistoryScope(Snap(Col(selected,1),Col(other,2,type:"bigint")),selected).IsDefault,"unknown history type refused");
        Check(P.DropHistoryScope(Snap(Col(other,1)),selected).IsDefault,"selected column absent");
        var many=Enumerable.Range(1,65).Select(i=>Col(i==1?selected:new(ObjectKind.Column,"lab","c"+i,"scores"),i)).ToArray();
        Check(P.DropHistoryScope(Snap(many[..64]),selected).Length==64&&P.DropHistoryScope(Snap(many),selected).IsDefault,"history column bound 64 exact");
        var plan=new ExportPlan(Engine.PostgreSql,aCat.Fingerprint,bCat.Fingerprint,[selected.Id],[selected.Id],[],[],[],
            [new(selected.Id,selected,ChangeAction.Change,[],[],null,null)],"ALTER TABLE \"lab\".\"scores\" ALTER COLUMN \"score\" DROP DEFAULT;",
            aEp,bEp,false,false);
        var meta=new P.DefaultAttributeMetadata(-1,null);
        P.RemoveDefaultObservation Scoped(P.IdentityDatabase d,long relation,bool present)=>new(selected.Id,d.Cluster,d.Oid,d.Name,
            "reader","owner",present?501:null,"123:(0,1)",present?"124:(0,2)":null,present?7:null,
            new(selected.Id,relation,1,P.MissingValueKind.Int4Literal,present?11:-3),meta,new(10,relation,20,21));
        var aScoped=Scoped(aId,200,false);var bScoped=Scoped(bId,201,true);
        var reviewHash=ModelJson.Hash(ModelJson.Serialize(new{plan.PlanSha256,plan.ScriptSha256,column=selected,Owner="owner",Source=aScoped,Target=bScoped}));
        var review=new P.RemoveDefaultReview(plan.PlanSha256,plan.ScriptSha256,selected,"owner",aScoped,bScoped,reviewHash);
        var bound=plan with{Warnings=["Existing DEFAULT removal conditional review; exact writer protection required. Scoped observation SHA-256: "+reviewHash]};
        P.DropProtectionSide Side(P.IdentityDatabase d,EndpointIdentity ep,string fingerprint,P.RemoveDefaultObservation scoped,int history)=>new(d,ep,fingerprint,
            ModelJson.Hash(ep.Server),scoped,[new(scoped.Historical,meta),new(new(other.Id,scoped.Historical.RelationOid,2,P.MissingValueKind.Int4Literal,history),meta)]);
        var a=Side(aId,aEp,aCat.Fingerprint,aScoped,8);var b=Side(bId,bEp,bCat.Fingerprint,bScoped,19);
        string? Digest(P.DropProtectionSide? src,P.DropProtectionSide? dst,ExportPlan? p=null,ExportPlan? bp=null,P.RemoveDefaultReview? r=null)=>
            P.DropProtectionDigest(p??plan,bp??bound,r??review,aScope,bScope,src,dst);
        var digest=Digest(a,b);
        Check(digest is {Length:64}&&Digest(a,b)==digest,"stable synthetic binding; distinct endpoint histories allowed");
        Check(Digest(null,b) is null&&Digest(a,null) is null,"both journals required");
        Check(Digest(a with{JournalDigest=""},b) is null,"missing journal digest rejected");
        Check(Digest(a with{JournalDigest=ModelJson.Hash("other")},b)!=digest,"journal digest bound");
        Check(Digest(a,b with{Physical=bId with{Oid=102}}) is null,"same database name with different OID rejected");
        Check(Digest(a,b with{Physical=bId with{Cluster="123456791"}}) is null,"different physical cluster rejected");
        Check(Digest(a,b with{Physical=bId with{Address="127.0.0.9"}})!=digest,"physical transport bound");
        Check(Digest(a,b with{Physical=bId with{Port=5433}})!=digest,"physical port bound");
        Check(Digest(a,b with{Physical=bId with{Port=0}}) is null,"missing physical port rejected");
        Check(Digest(a,b with{Fingerprint=aCat.Fingerprint}) is null,"catalog fingerprint mismatch");
        Check(Digest(a,b with{Endpoint=aEp}) is null,"logical endpoint mismatch");
        Check(Digest(a,b with{Scoped=bScoped with{DefaultOid=502}}) is null,"selected DEFAULT identity mismatch");
        Check(Digest(a,b,bp:bound with{Warnings=[]}) is null,"warning-bound plan cannot be removed");
        Check(Digest(a,b,p:plan with{Script=plan.Script+" "}) is null,"reviewed SQL change rejected");
        Check(Digest(a,b,r:review with{ReviewHash=ModelJson.Hash("other")}) is null,"review digest alteration rejected");
        Check(Digest(a,b with{History=[]}) is null,"no historical scope");
        Check(Digest(a,b with{History=[b.History[0]]}) is null,"missing unselected column rejected");
        Check(Digest(a,b with{History=[b.History[1],b.History[0]]}) is null,"reordered history rejected");
        Check(Digest(a,b with{History=[b.History[0],b.History[0]]}) is null,"duplicate history rejected");
        Check(Digest(a,b with{History=b.History.SetItem(0,b.History[0] with{Evidence=bScoped.Historical with{Literal=7}})}) is null,"current DEFAULT not historical selected value");
        Check(Digest(a,b with{History=b.History.SetItem(1,b.History[1] with{Evidence=b.History[1].Evidence with{RelationOid=999}})}) is null,"unselected history must belong to exact table");
        Check(Digest(a,b with{History=b.History.SetItem(1,b.History[1] with{Evidence=b.History[1].Evidence with{Kind=P.MissingValueKind.NullElement,Literal=null}})}) is null,"indeterminate missing value rejected");
        Check(Digest(a,b with{History=b.History.SetItem(1,b.History[1] with{Evidence=b.History[1].Evidence with{Literal=20}})})!=digest,"unselected history change detected by digest");
        Check(Digest(a,b with{History=b.History.SetItem(1,b.History[1] with{Evidence=b.History[1].Evidence with{Kind=P.MissingValueKind.Absent,Literal=null}})}) is {Length:64},"known absence distinct from unavailable");
        var registry=new P.WeakPlanEvidence<object>();var marker=new object();
        Check(registry.Find(bound) is null&&registry.Remember(bound,marker)&&ReferenceEquals(registry.Find(bound),marker),"exact plan key retains evidence");
        Check(registry.Find(bound with{}) is null&&!registry.Remember(bound,new object()),"equivalent distinct plan and duplicate evidence rejected");
        var weak=StoreTemporary(registry,plan);
        for(var i=0;i<5&&(weak.Key.IsAlive||weak.Value.IsAlive);i++){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();}
        Check(!weak.Key.IsAlive&&!weak.Value.IsAlive,"discarded plan and evidence expire together");
        var unrelated=new ComparisonReport(Engine.PostgreSql,aCat,bCat,[],[],SourceEndpoint:aEp,TargetEndpoint:bEp);
        Check(P.RemoveDefaultPlanProtection.Create(unrelated,bound) is null&&P.ForClosedRemoveDefaultManualReview(bound) is null,
            "missing report-bound capture cannot create or retrieve evidence");
        Check(P.PrepareRemoveDefaultApply(bound,new(Engine.PostgreSql,aCat,bCat,[],[],SourceEndpoint:aEp,TargetEndpoint:bEp)) is null,"synthetic binding cannot enable DROP Apply");
        return 0;
    }
}
