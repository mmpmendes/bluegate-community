using DbCompare.Core;
using DbCompare.PostgreSql;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;
using E=DbCompare.PostgreSql.PostgreSqlExistingDefaultReplacementExecution;

internal static class PgExistingDefaultProtectionOffline
{
    private static void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);Console.WriteLine("PASS existing default protection: "+label);}
    internal static async Task<int> Run()
    {
        var table=new ObjectKey(ObjectKind.Table,"lab","t");var column=new ObjectKey(ObjectKind.Column,"lab","n","t");
        var source=CatalogSnapshot.Create(Engine.PostgreSql,[new(column,"source",true,null,[])],[]);
        var target=CatalogSnapshot.Create(Engine.PostgreSql,[new(column,"target",true,null,[])],[]);
        var expected=CatalogSnapshot.Create(Engine.PostgreSql,[new(column,"expected",true,null,[])],[]);
        var leftEndpoint=new EndpointIdentity("left:5432","db");var rightEndpoint=new EndpointIdentity("right:5432","db");
        var change=new PlanChange(column.Id,column,ChangeAction.Change,[],[],null,null);
        var plan=new ExportPlan(Engine.PostgreSql,source.Fingerprint,target.Fingerprint,[column.Id],[column.Id],[],[],[],[change],
            "-- synthetic offline review",leftEndpoint,rightEndpoint,false,false);
        var srcHistory=new A.MissingValueEvidence(column.Id,101,1,A.MissingValueKind.Int4Literal,2);
        var dstHistory=new A.MissingValueEvidence(column.Id,201,1,A.MissingValueKind.Int4Literal,3);
        var metadata=new A.DefaultAttributeMetadata(-1,null);
        var src=new A.ExistingDefaultObservation(column.Id,"123",1,"db","reader1","owner",11,"5:(0,1)","6:(0,1)",7,srcHistory,metadata);
        var dst=new A.ExistingDefaultObservation(column.Id,"124",2,"db","reader2","owner",22,"7:(0,1)","8:(0,1)",5,dstHistory,metadata);
        var reviewHash=ModelJson.Hash("synthetic review");
        var review=new A.ExistingDefaultReview(ModelJson.Hash("original plan"),plan.ScriptSha256,column,"owner",src,dst,reviewHash);
        var candidate=new A.ExistingDefaultCandidate("-- synthetic command",table,"owner",new(column,"expected",true,null,[]),"add","remove");
        var execution=new E(candidate,review,plan.PlanSha256,plan.ScriptSha256,source.Fingerprint,target.Fingerprint,expected.Fingerprint);
        var a=new A.IdentityDatabase("db",1,"123","127.0.0.1",5432);var b=new A.IdentityDatabase("db",2,"124","127.0.0.1",5433);
        var approvedA=new A.DateProtectionIdentity("db","1","123","127.0.0.1","5432");var approvedB=new A.DateProtectionIdentity("db","2","124","127.0.0.1","5433");
        var ja=new E.JournalDescriptor(a,leftEndpoint,source.Fingerprint,ModelJson.Hash("source journal"),"reader1");
        var jb=new E.JournalDescriptor(b,rightEndpoint,target.Fingerprint,ModelJson.Hash("target journal"),"reader2");
        var digest=execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,jb);
        Check(digest is not null&&execution.MatchesProtectionDigestForReview(plan,reviewHash,digest,approvedA,approvedB,ja,jb),"exact plan, review, identities and journal digests bind");
        Check(!execution.MatchesProtectionDigestForReview(plan,reviewHash,null,approvedA,approvedB,ja,jb),"missing protection digest rejected");
        Check(!execution.MatchesProtectionDigestForReview(plan,reviewHash,ModelJson.Hash("other"),approvedA,approvedB,ja,jb),"different protection digest rejected");
        Check(!execution.MatchesProtectionDigestForReview(plan,reviewHash,digest,approvedA,approvedB,ja,jb with{JournalDigest=ModelJson.Hash("changed")}),"changed journal rejected against approved digest");
        Check(execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,null) is null&&
            execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,jb with{JournalDigest=""}) is null,"missing journal evidence rejected");
        Check(execution.ProtectionDigestForReview(plan,null,approvedA,approvedB,ja,jb) is null&&
            execution.ProtectionDigestForReview(plan,ModelJson.Hash("different review"),approvedA,approvedB,ja,jb) is null,"missing or different review rejected");
        Check(execution.ProtectionDigestForReview(plan with{Warnings=["changed"]},reviewHash,approvedA,approvedB,ja,jb) is null,"changed plan rejected");
        Check(execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB with{DatabaseId="9"},ja,jb) is null&&
            execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,jb with{Physical=b with{Cluster="125"}}) is null,"physical identity divergence rejected");
        Check(execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,jb with{Endpoint=leftEndpoint}) is null&&
            execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,jb with{Principal="owner"}) is null,"endpoint and independent reader principal bound");
        Check(execution.ProtectionDigestForReview(plan,reviewHash,approvedA,approvedB,ja,jb with{CatalogFingerprint=source.Fingerprint}) is null,"original target fingerprint bound");
        Check(E.ReadOnlyProtection.Create(execution,plan,reviewHash,approvedA,approvedB,null,null,"reader1","reader2",leftEndpoint,rightEndpoint,null,null) is null,"actual journal objects required for artifact");
        var rows=new E.DraftRows(201,3,ModelJson.Hash("synthetic row multiset"));
        var original=dst with{Principal="owner"};
        Check(execution.MatchesWriterOriginalInputs(source,target,src,original,rows),"draft writer original catalog, identity and historical state match");
        Check(!execution.MatchesWriterOriginalInputs(source,target,src,original with{Historical=dstHistory with{Literal=4}},rows)&&
            !execution.MatchesWriterOriginalInputs(source,expected,src,original,rows)&&!execution.MatchesWriterOriginalInputs(source,target,src,original,null),
            "missing original rows, changed historical state or catalog rejected");
        var after=dst with{Principal="owner",DefaultOid=23,DefaultTupleVersion="9:(0,1)",Literal=7};
        Check(execution.MatchesWriterExpectedInputs(source,expected,src,after,rows,rows),"draft writer target, unchanged history and row digest match");
        Check(!execution.MatchesWriterExpectedInputs(source,target,src,after,rows,rows)&&
            !execution.MatchesWriterExpectedInputs(source,expected,src,after with{Historical=dstHistory with{Literal=4}},rows,rows),"writer catalog and target historical value checked");
        Check(!execution.MatchesWriterExpectedInputs(source,expected,src,after,rows,rows with{MultisetDigest=ModelJson.Hash("other rows")})&&
            !execution.MatchesWriterExpectedInputs(source,expected,src,after,rows,null)&&!E.MatchesRowDraft(rows,rows with{RelationOid=202},201),"missing or changed row draft rejected");
        Check(!execution.MatchesWriterExpectedInputs(source,expected,src with{Literal=8},after,rows,rows),"original source observation required");
        var fakeEndpoint=new Endpoint(Engine.PostgreSql,"Host=invalid;Database=none");
        Check(await execution.CaptureReadOnlyProtection(plan,null,fakeEndpoint,fakeEndpoint,approvedA,approvedB,CancellationToken.None) is null&&
            await execution.CaptureReadOnlyProtection(plan,reviewHash,fakeEndpoint,fakeEndpoint,approvedA,approvedB with{DatabaseId="9"},CancellationToken.None) is null,
            "missing review or wrong identity rejected before opening endpoints");
        Check(A.MatchesScopedExistingDefaultReader(review,src,dst)&&!A.MatchesScopedExistingDefaultReader(review,src,dst with{Historical=dstHistory with{Literal=4}}),
            "same-snapshot scoped history must match the reviewed observation");
        var beforePlan=plan.PlanSha256;var attempted=0;
        await A.CaptureOptionalExistingDefaultManualProtection(plan,_=>{attempted++;return Task.FromResult<E.ReadOnlyProtection?>(null);},CancellationToken.None);
        Check(attempted==1&&plan.PlanSha256==beforePlan&&E.ForClosedManualReview(plan) is null,"unavailable journal leaves the exact manual plan unchanged");
        await A.CaptureOptionalExistingDefaultManualProtection(plan,_=>Task.FromException<E.ReadOnlyProtection?>(new InvalidOperationException("synthetic failure")),CancellationToken.None);
        Check(plan.PlanSha256==beforePlan&&E.ForClosedManualReview(plan) is null,"read-only capture failure preserves manual review");
        await A.CaptureOptionalExistingDefaultManualProtection(plan,_=>Task.FromException<E.ReadOnlyProtection?>(new OperationCanceledException()),CancellationToken.None);
        Check(plan.PlanSha256==beforePlan&&E.ForClosedManualReview(plan) is null,"optional observation timeout leaves manual review available");
        var firstGeneration=E.ClearClosedManualProtection(plan);var secondGeneration=E.ClearClosedManualProtection(plan);
        Check(secondGeneration>firstGeneration&&!E.RememberClosedManualProtection(plan,firstGeneration,null)&&E.ForClosedManualReview(plan) is null,
            "superseded capture and missing artifact cannot be stored");
        Check(await execution.CaptureManualReviewProtection(plan with{Warnings=["changed"]},fakeEndpoint,fakeEndpoint,CancellationToken.None) is null,
            "changed manual plan rejected before contacting endpoints");
        using(var cancelled=new CancellationTokenSource()){
            cancelled.Cancel();var observedCancel=false;
            try{await A.CaptureOptionalExistingDefaultManualProtection(plan,_=>Task.FromResult<E.ReadOnlyProtection?>(null),cancelled.Token);}
            catch(OperationCanceledException){observedCancel=true;}
            Check(observedCancel&&E.ForClosedManualReview(plan) is null,"external cancellation is not swallowed or stored");
        }
        Check(E.ForClosedManualReview(plan) is null,"no real captured artifact means no writer authority");
        var blocked=false;try{execution.RequireExecutionAvailable();}catch(PlanBlockedException){blocked=true;}
        Check(blocked,"existing execution refusal remains in force");
        return 0;
    }
}
