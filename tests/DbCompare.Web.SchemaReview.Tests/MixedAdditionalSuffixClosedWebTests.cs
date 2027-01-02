using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;

// Closed mixed native suffix group and its actual Workspace pre-dispatch consent.
// Synthetic DTO effects below do not create a native execution capability.
internal static class MixedAdditionalSuffixClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var key=new ObjectKey(ObjectKind.Column,"dbo","n","fixture");var key2=new ObjectKey(ObjectKind.Column,"dbo","other","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified mixed finite/additional native suffix (application-only review)","Independently reviewed SQL Server mixed finite/additional native suffix"})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id,key2.Id],[key.Id,key2.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Add,[],[],label,null),new(key2.Id,key2,ChangeAction.Add,[],[],label,null)],
                "ALTER TABLE dbo.fixture ADD n int NOT NULL CONSTRAINT df DEFAULT (7),other int NULL;",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)throw new InvalidOperationException("Closed/forged mixed native suffix reached Web writer.");
            Console.WriteLine("PASS actual Web mixed native suffix dispatch rejects closed or forged label");
        }
        var table=new ObjectKey(ObjectKind.Table,"dbo","fixture");var old=new ObjectKey(ObjectKind.Column,"dbo","id","fixture");
        var parent=new CatalogObject(table,"{}",true,null,[]);var oldCol=new CatalogObject(old,"{\"ordinal\":1}",true,null,[table.Id]);var newCol=new CatalogObject(key,"{\"ordinal\":2}",true,null,[table.Id]);
        var a=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldCol,newCol],[]);var b=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldCol],[]);
        var legacyReport=new ComparisonReport(Engine.SqlServer,a,b,[],[],SourceEndpoint:source,TargetEndpoint:target);
        var script="-- SQL Server reviewed independent nullable-column export\nSET XACT_ABORT ON;\nIF DB_NAME() <> N'dbcmp' THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\nALTER TABLE [dbo].[fixture] ADD [n] int NULL;\nCOMMIT;\n";
        var legacy=new ExportPlan(Engine.SqlServer,a.Fingerprint,b.Fingerprint,[key.Id],[key.Id],[],[],[],
            [new(key.Id,key,ChangeAction.Add,[],[],"Independent typed nullable-column addition",null)],script,source,target,false,false);
        var spec=prepare.Invoke(null,[legacy,legacyReport,true,null,null,null])!;
        if(spec is null||ModelJson.Serialize(spec).Contains("sqlMixedAdditionalSuffix"))throw new InvalidOperationException("Unrelated spec serialization changed.");
        var helper=ddl.GetMethod("MixedExtraConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(string? hash,int? rows,long? cells,bool confirmed)=>(bool)helper.Invoke(null,[spec,hash,rows,cells,confirmed])!;
        if(!Accept(null,null,null,false)||!Accept(null,null,null,true)||Accept("wrong",3,1,true))
            throw new InvalidOperationException("Existing unrelated historical effect confirmation changed.");
        Console.WriteLine("PASS legacy execution spec serialization and unrelated effect confirmation unchanged");
        void Prop(string n,object? v)=>spec.GetType().GetProperty(n)!.SetValue(spec,v);
        var hash=new string('a',64);Prop("SqlMixedAdditionalSuffixEffectSha256",hash);Prop("SqlMixedAdditionalSuffixHistoricalRows",3);
        var itemType=Assembly.Load("DbCompare.SqlServer").GetType("DbCompare.SqlServer.SqlServerMultiDefaultEffectItem",true)!;
        object Effects(bool required)
        {
            var array=Array.CreateInstance(itemType,2);
            array.SetValue(Activator.CreateInstance(itemType,"n","(7)",required?"(7)":"NULL",!required),0);
            array.SetValue(Activator.CreateInstance(itemType,"other","(0)","NULL",true),1);
            var create=typeof(ImmutableArray).GetMethods(BindingFlags.Public|BindingFlags.Static).Single(m=>m.Name=="Create"&&m.IsGenericMethodDefinition&&
                m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.IsArray);
            return create.MakeGenericMethod(itemType).Invoke(null,[array])!;
        }
        Prop("SqlMixedAdditionalSuffixHistoryRequired",true);Prop("SqlMixedAdditionalSuffixRequiredCells",3L);Prop("SqlMixedAdditionalSuffixEffects",Effects(true));
        if(!Accept(hash,3,3L,true)||Accept(hash,3,2L,true)||Accept(hash,4,3L,true)||Accept("wrong",3,3L,true)||Accept(hash,3,3L,false))
            throw new InvalidOperationException("Exact group counts and hash or effect acknowledgement not required.");
        Console.WriteLine("PASS exact combined digest, historical row/cell counts and per-column effect confirmation");
        var wsType=web.GetType("Workspace",true)!;var path=Path.Combine(Path.GetTempPath(),"bluegate-mixed-extra-"+Guid.NewGuid().ToString("N"));
        var ws=Activator.CreateInstance(wsType,path,TimeSpan.FromMinutes(5),true,false)!;
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        void Set(string n,object? v)=>wsType.GetField(n,fields)!.SetValue(ws,v);
        object? Get(string n)=>wsType.GetField(n,fields)!.GetValue(ws);
        try
        {
            Set("source",new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1433;Database=dbcmp;User Id=reader;Password=synthetic",true));
            Set("target",new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1434;Database=dbcmp;User Id=reader2;Password=synthetic",true));
            Set("adapter",new FakeProvider());Set("preview",legacy);
            var ctor=web.GetType("ExecutionReview",true)!.GetConstructors().Single();var data=Activator.CreateInstance(ctor.GetParameters()[13].ParameterType);
            void Refuse(string? suppliedHash,int? rowCount,long? cellCount,bool confirmed)
            {
                var approval=ctor.Invoke(["revision","reviewhash",legacy.PlanSha256,"ddl",null,null,DateTimeOffset.UtcNow.AddMinutes(2),true,null,false,"APLICAR dbcmp",null,spec,data,null]);
                Set("review",approval);
                var req=Activator.CreateInstance(web.GetType("ApplyRequest",true)!,"revision","reviewhash",legacy.PlanSha256,"APLICAR dbcmp",null,true,true,true,"invalid-unopened-writer",false,confirmed,false,null,null,null,null,null,null,null,null,null,null,null)!;
                req.GetType().GetProperty("SqlMixedAdditionalSuffixEffectSha256")!.SetValue(req,suppliedHash);
                req.GetType().GetProperty("SqlMixedAdditionalSuffixHistoricalRows")!.SetValue(req,rowCount);
                req.GetType().GetProperty("SqlMixedAdditionalSuffixRequiredCells")!.SetValue(req,cellCount);
                try{wsType.GetMethod("StartApply")!.Invoke(ws,[req]);throw new InvalidOperationException("Unexpected dispatch.");}
                catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException {Code:"mixed_extra_effect_confirmation"}){}
                if(!ReferenceEquals(Get("review"),approval)||Get("active") is not null)
                    throw new InvalidOperationException("Refused group acknowledgement consumed revision or dispatched work.");
                var history=Get("history")!;
                if(((Array)history.GetType().GetMethod("Read")!.Invoke(history,null)!).Length!=0)throw new InvalidOperationException("Refused confirmation added dispatch marker.");
            }
            Refuse(hash,3,2L,true);Refuse("wrong",3,3L,true);Refuse(hash,3,3L,false);
            Console.WriteLine("PASS actual normal Apply refuses wrong mixed native suffix cells/hash/ack before consumption and dispatch");
            Prop("SqlMixedAdditionalSuffixHistoryRequired",false);Prop("SqlMixedAdditionalSuffixRequiredCells",0L);Prop("SqlMixedAdditionalSuffixEffects",Effects(false));
            if(!Accept(hash,3,0L,false)||Accept(hash,3,0L,true)||Accept(null,null,null,false))
                throw new InvalidOperationException("Nullable-only group lost exact effect binding or required historical value acknowledgement.");
            Refuse(hash,3,0L,true);Refuse(null,null,null,false);
            Console.WriteLine("PASS actual normal Apply nullable-only group still binds count/hash but rejects historical value confirmation");
        }
        finally
        {
            wsType.GetMethod("Erase")!.Invoke(ws,null);
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
}
