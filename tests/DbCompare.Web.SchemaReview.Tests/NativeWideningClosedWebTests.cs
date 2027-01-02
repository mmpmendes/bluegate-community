using System.Reflection;
using DbCompare.Core;

// Actual normal Web Prepare and Workspace StartApply boundaries. Synthetic
// review flags below never create a provider capability or open a database.
internal static class NativeWideningClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;
        var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var key=new ObjectKey(ObjectKind.Column,"dbo","payload","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified native widening (application-only review)","Independently reviewed SQL Server native widening"})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Change,[],[],label,null)],"ALTER TABLE [dbo].[fixture] ALTER COLUMN [payload] bigint NULL;",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)
                throw new InvalidOperationException("Closed or forged native widening reached actual Web execution preparation.");
            Console.WriteLine("PASS actual Web native widening dispatch rejects closed or forged label");
        }
        // A legacy equivalent append is used solely as a synthetic review
        // container. No actual native widening capability is fabricated.
        var table=new ObjectKey(ObjectKind.Table,"dbo","fixture");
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
        if(spec is null)throw new InvalidOperationException("Legacy equivalent append no longer prepared.");
        var prop=spec.GetType().GetProperty("SqlNativeWideningRewriteRequired")!;
        if(prop.GetValue(spec) is not null||ModelJson.Serialize(spec).Contains("sqlNativeWideningRewriteRequired"))
            throw new InvalidOperationException("Unrelated review gained rewrite confirmation or changed its serialized review shape.");
        var method=ddl.GetMethod("RewriteConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(bool flag)=>(bool)method.Invoke(null,[spec,flag])!;
        if(!Accept(false)||Accept(true))throw new InvalidOperationException("Unrelated scope rewrite confirmation not isolated.");
        Console.WriteLine("PASS unrelated actual Web DDL spec retains unchanged serialized review and no rewrite checkbox");
        var wsType=web.GetType("Workspace",true)!;var path=Path.Combine(Path.GetTempPath(),"bluegate-widen-review-"+Guid.NewGuid().ToString("N"));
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
            void Refuse(bool requires,bool confirm)
            {
                prop.SetValue(spec,requires?(bool?)true:null);
                var approval=ctor.Invoke(["revision","reviewhash",legacy.PlanSha256,"ddl",null,null,DateTimeOffset.UtcNow.AddMinutes(2),true,null,false,"APLICAR dbcmp",null,spec,data,null]);
                Set("review",approval);
                var req=Activator.CreateInstance(web.GetType("ApplyRequest",true)!,"revision","reviewhash",legacy.PlanSha256,"APLICAR dbcmp",null,true,true,true,"invalid-unopened-writer",false,false,confirm,null,null,null,null,null,null,null,null,null,null,null)!;
                try{wsType.GetMethod("StartApply")!.Invoke(ws,[req]);throw new InvalidOperationException("Unexpected dispatch.");}
                catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException {Code:"physical_rewrite_confirmation_required"}){}
                if(!ReferenceEquals(Get("review"),approval)||Get("active") is not null)
                    throw new InvalidOperationException("Refused rewrite handshake consumed review or dispatched work.");
                var history=Get("history")!;
                if(((Array)history.GetType().GetMethod("Read")!.Invoke(history,null)!).Length!=0)
                    throw new InvalidOperationException("Refused rewrite handshake added a dispatch marker.");
            }
            Refuse(true,false);
            Console.WriteLine("PASS actual normal Apply rejects missing physical rewrite confirmation before consume or dispatch");
            Refuse(false,true);
            Console.WriteLine("PASS actual normal Apply rejects unexpected rewrite confirmation before consume or dispatch");
        }
        finally
        {
            wsType.GetMethod("Erase")!.Invoke(ws,null);
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
}
