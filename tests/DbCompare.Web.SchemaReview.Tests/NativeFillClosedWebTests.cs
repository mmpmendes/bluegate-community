using System.Reflection;
using DbCompare.Core;

internal static class NativeFillClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;
        var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var table=new ObjectKey(ObjectKind.Table,"dbo","fixture");
        var key=new ObjectKey(ObjectKind.Column,"dbo","payload","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified native existing DEFAULT fill (application-only review)","Independently reviewed SQL Server native existing DEFAULT fill"})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Change,[],[],label,null)],"UPDATE dbo.fixture SET payload=DEFAULT WHERE payload IS NULL; ALTER TABLE dbo.fixture ALTER COLUMN payload int NOT NULL;",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)
                throw new InvalidOperationException("Closed or forged native existing DEFAULT fill reached actual Web Prepare.");
            Console.WriteLine("PASS actual Web historical fill rejects closed or forged native label");
        }
        // Existing unrelated plan has no native effect fields; new fields
        // cannot fabricate a capability or force historical effect acceptance.
        var old=new ObjectKey(ObjectKind.Column,"dbo","id","fixture");
        var parent=new CatalogObject(table,"{}",true,null,[]);
        var oldCol=new CatalogObject(old,"{\"ordinal\":1}",true,null,[table.Id]);
        var newCol=new CatalogObject(key,"{\"ordinal\":2}",true,null,[table.Id]);
        var a=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldCol,newCol],[]);
        var b=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldCol],[]);
        var legacyReport=new ComparisonReport(Engine.SqlServer,a,b,[],[],SourceEndpoint:source,TargetEndpoint:target);
        var script="-- SQL Server reviewed independent nullable-column export\nSET XACT_ABORT ON;\nIF DB_NAME() <> N'dbcmp' THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\nALTER TABLE [dbo].[fixture] ADD [payload] int NULL;\nCOMMIT;\n";
        var legacy=new ExportPlan(Engine.SqlServer,a.Fingerprint,b.Fingerprint,[key.Id],[key.Id],[],[],[],
            [new(key.Id,key,ChangeAction.Add,[],[],"Independent typed nullable-column addition",null)],script,source,target,false,false);
        var spec=prepare.Invoke(null,[legacy,legacyReport,true,null,null,null])!;
        if(spec is null)throw new InvalidOperationException("Existing legacy append no longer prepared.");
        var method=ddl.GetMethod("NativeFillConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(string? hash,int? count,bool confirmed)=>(bool)method.Invoke(null,[spec,hash,count,confirmed])!;
        var hash=ModelJson.Hash("fixture");
        if(!Accept(null,null,false)||Accept(hash,3,true)||Accept(hash,null,true)||Accept(null,3,true)||(ModelJson.Serialize(spec).Contains("sqlNativeFillEffectSha256")||ModelJson.Serialize(spec).Contains("sqlNativeFillPhysicalEffectRequired")))
            throw new InvalidOperationException("Unrelated operation gained historical fill acknowledgement or serialized fields.");
        Console.WriteLine("PASS unrelated Web review rejects unexpected historical fill hash/count and retains serialized shape");
        var wsType=web.GetType("Workspace",true)!;var path=Path.Combine(Path.GetTempPath(),"bluegate-native-fill-review-"+Guid.NewGuid().ToString("N"));
        var ws=Activator.CreateInstance(wsType,path,TimeSpan.FromMinutes(5),true,false)!;
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        void Set(string n,object? v)=>wsType.GetField(n,fields)!.SetValue(ws,v);
        object? Get(string n)=>wsType.GetField(n,fields)!.GetValue(ws);
        try
        {
            Set("source",new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1433;Database=dbcmp;User Id=reader;Password=synthetic",true));
            Set("target",new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1434;Database=dbcmp;User Id=reader2;Password=synthetic",true));
            Set("adapter",new FakeProvider());Set("preview",legacy);
            var ctor=web.GetType("ExecutionReview",true)!.GetConstructors().Single();
            var data=Activator.CreateInstance(ctor.GetParameters()[13].ParameterType);
            var approval=ctor.Invoke(["revision","reviewhash",legacy.PlanSha256,"ddl",null,null,DateTimeOffset.UtcNow.AddMinutes(2),true,null,false,"APLICAR dbcmp",null,spec,data,null]);
            Set("review",approval);
            var req=Activator.CreateInstance(web.GetType("ApplyRequest",true)!,"revision","reviewhash",legacy.PlanSha256,"APLICAR dbcmp",null,true,true,true,"invalid-unopened-writer",false,true,false,null,null,null,null,null,null,null,hash,3,null,null)!;
            try{wsType.GetMethod("StartApply")!.Invoke(ws,[req]);throw new InvalidOperationException("Unexpected dispatch.");}
            catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException {Code:"native_existing_fill_confirmation"}){}
            if(!ReferenceEquals(Get("review"),approval)||Get("active") is not null||((Array)Get("history")!.GetType().GetMethod("Read")!.Invoke(Get("history"),null)!).Length!=0)
                throw new InvalidOperationException("Refused native fill fields consumed review or dispatched.");
            Console.WriteLine("PASS actual normal Apply rejects unrelated supplied historical fill hash and count before dispatch");
            // Synthetic serialized review flag only: no product capability is
            // created. Exercise the exact server predispatch rejection of a
            // missing explicitly reviewed physical effect acknowledgement.
            var physical=spec.GetType().GetProperty("SqlNativeFillPhysicalEffectRequired")!;
            physical.SetValue(spec,(bool?)true);
            try
            {
                wsType.GetMethod("StartApply")!.Invoke(ws,[req]);throw new InvalidOperationException("Unexpected dispatch without physical consent.");
            }
            catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException {Code:"physical_rewrite_confirmation_required"}){}
            finally{physical.SetValue(spec,null);}
            if(!ReferenceEquals(Get("review"),approval)||Get("active") is not null||((Array)Get("history")!.GetType().GetMethod("Read")!.Invoke(Get("history"),null)!).Length!=0)
                throw new InvalidOperationException("Refused physical allocation confirmation consumed review or dispatched.");
            Console.WriteLine("PASS actual normal Apply refuses missing reviewed native fill physical confirmation before consume or dispatch");
        }
        finally
        {
            wsType.GetMethod("Erase")!.Invoke(ws,null);
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
}
