using System.Reflection;
using DbCompare.Core;

internal static class NativeNullabilityClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;
        var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var key=new ObjectKey(ObjectKind.Column,"dbo","payload","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified native direct nullability (application-only review)","Independently reviewed SQL Server native direct nullability","Catalog-verified additional native direct nullability (application-only review)","Independently reviewed SQL Server additional native direct nullability"})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Change,[],[],label,null)],"ALTER TABLE [dbo].[fixture] ALTER COLUMN [payload] nvarchar(12) NOT NULL;",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)
                throw new InvalidOperationException("Closed or forged direct nullability reached actual Web Prepare.");
            Console.WriteLine("PASS actual Web direct nullability rejects closed or forged native label");
        }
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
        var physical=spec.GetType().GetProperty("SqlNativeNullabilityPhysicalEffectRequired")!;
        var method=ddl.GetMethod("RewriteConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(bool confirm)=>(bool)method.Invoke(null,[spec,confirm])!;
        if(!Accept(false)||Accept(true)||ModelJson.Serialize(spec).Contains("sqlNativeNullabilityPhysicalEffectRequired"))
            throw new InvalidOperationException("Unrelated DDL gained direct physical effect acknowledgement.");
        physical.SetValue(spec,(bool?)true);
        try
        {
            if(Accept(false)||!Accept(true))throw new InvalidOperationException("Direct reviewed physical consent handshake not enforced.");
        }
        finally{physical.SetValue(spec,null);}
        Console.WriteLine("PASS separate direct physical effect consent flag rejects missing or unexpected acknowledgement, unrelated serialized review unchanged");
        // The synthetic flag does not create an actual native capability;
        // it exercises the same real predispatch consent boundary.
        var wsType=web.GetType("Workspace",true)!;
        var path=Path.Combine(Path.GetTempPath(),"bluegate-direct-physical-review-"+Guid.NewGuid().ToString("N"));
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
                physical.SetValue(spec,requires?(bool?)true:null);
                var approval=ctor.Invoke(["revision","reviewhash",legacy.PlanSha256,"ddl",null,null,DateTimeOffset.UtcNow.AddMinutes(2),true,null,false,"APLICAR dbcmp",null,spec,data,null]);
                Set("review",approval);
                var req=Activator.CreateInstance(web.GetType("ApplyRequest",true)!,"revision","reviewhash",legacy.PlanSha256,"APLICAR dbcmp",null,true,true,true,"invalid-unopened-writer",false,false,confirm,null,null,null,null,null,null,null,null,null,null,null)!;
                try{wsType.GetMethod("StartApply")!.Invoke(ws,[req]);throw new InvalidOperationException("Unexpected direct physical dispatch.");}
                catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException {Code:"physical_rewrite_confirmation_required"}){}
                if(!ReferenceEquals(Get("review"),approval)||Get("active") is not null||((Array)Get("history")!.GetType().GetMethod("Read")!.Invoke(Get("history"),null)!).Length!=0)
                    throw new InvalidOperationException("Refused direct physical handshake consumed review or dispatched work.");
            }
            Refuse(true,false);Console.WriteLine("PASS actual Web rejects missing direct physical effect consent before dispatch");
            Refuse(false,true);Console.WriteLine("PASS actual Web rejects unexpected direct physical effect consent before dispatch");
        }
        finally
        {
            physical.SetValue(spec,null);
            wsType.GetMethod("Erase")!.Invoke(ws,null);
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
}
