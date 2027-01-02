using System.Reflection;
using DbCompare.Core;

// Actual closed Web preparation and normal Apply pre-dispatch confirmation
// boundary. Synthetic spec fields do not fabricate a native capability.
internal static class TypedDefaultClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var key=new ObjectKey(ObjectKind.Column,"dbo","n","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified broad typed literal DEFAULT (application-only review)","Independently reviewed SQL Server broad typed literal DEFAULT"})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Add,[],[],label,null)],"ALTER TABLE [dbo].[fixture] ADD [n] int NOT NULL CONSTRAINT [df] DEFAULT (0);",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)
                throw new InvalidOperationException("Closed or forged typed DEFAULT reached actual Web writer preparation.");
            Console.WriteLine("PASS actual Web broad typed literal DEFAULT dispatch rejects closed or forged label");
        }
        var table=new ObjectKey(ObjectKind.Table,"dbo","fixture");var old=new ObjectKey(ObjectKind.Column,"dbo","id","fixture");
        var parent=new CatalogObject(table,"{}",true,null,[]);var oldCol=new CatalogObject(old,"{\"ordinal\":1}",true,null,[table.Id]);var newCol=new CatalogObject(key,"{\"ordinal\":2}",true,null,[table.Id]);
        var a=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldCol,newCol],[]);var b=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldCol],[]);
        var legacyReport=new ComparisonReport(Engine.SqlServer,a,b,[],[],SourceEndpoint:source,TargetEndpoint:target);
        var script="-- SQL Server reviewed independent nullable-column export\nSET XACT_ABORT ON;\nIF DB_NAME() <> N'dbcmp' THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\nALTER TABLE [dbo].[fixture] ADD [n] int NULL;\nCOMMIT;\n";
        var legacy=new ExportPlan(Engine.SqlServer,a.Fingerprint,b.Fingerprint,[key.Id],[key.Id],[],[],[],
            [new(key.Id,key,ChangeAction.Add,[],[],"Independent typed nullable-column addition",null)],script,source,target,false,false);
        var spec=prepare.Invoke(null,[legacy,legacyReport,true,null,null,null])!;
        if(spec is null||ModelJson.Serialize(spec).Contains("sqlTypedDefault"))throw new InvalidOperationException("Unrelated legacy execution spec changed serialization.");
        var helper=ddl.GetMethod("TypedDefaultConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(string? hash,int? rows,bool confirmed)=>(bool)helper.Invoke(null,[spec,hash,rows,confirmed])!;
        if(!Accept(null,null,false)||!Accept(null,null,true)||Accept("wrong",3,true))
            throw new InvalidOperationException("Old unrelated effect confirmation changed.");
        Console.WriteLine("PASS unrelated actual Web DEFAULT and other execution spec serialization/confirmation unchanged");
        var historical=ddl.GetMethod("NullableWithValuesConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Historical(string? intent,string? effect,int? count,bool confirm)=>(bool)historical.Invoke(null,[spec,intent,effect,count,confirm])!;
        const string fillIntent=HistoricalDefaultIntents.FillNewNullableRowsWithDefault;
        if(!Historical(null,null,null,false)||!Historical(null,null,null,true)||Historical(fillIntent,null,null,false)||Historical(null,new string('a',64),3,true)||
            ModelJson.Serialize(spec).Contains("sqlNullableWithValues")||ModelJson.Serialize(legacy).Contains("historicalDefaultIntent"))
            throw new InvalidOperationException("Legacy nullable DEFAULT or unrelated spec changed explicit intent/consent behavior.");
        foreach(var forged in new[]{legacy with{HistoricalDefaultIntent=fillIntent},legacy with{HistoricalDefaultRows=3,HistoricalDefaultEffectSha256=new string('a',64)},
            legacy with{HistoricalDefaultIntent=HistoricalDefaultIntents.PreserveNewNullableRowsAsNull},legacy with{HistoricalDefaultIntent="unknown"}})
            if(prepare.Invoke(null,[forged,legacyReport,true,null,null,null]) is not null)
                throw new InvalidOperationException("Forged historical intent reached old writer route.");
        Console.WriteLine("PASS explicit intent cannot enter ordinary legacy writer/spec; omitted request unchanged");
        void Prop(string n,object? v)=>spec.GetType().GetProperty(n)!.SetValue(spec,v);
        var hash=new string('a',64);Prop("SqlTypedDefaultOperation","AppendRequired");
        Prop("SqlTypedDefaultEffectSha256",hash);Prop("SqlTypedDefaultHistoricalRows",3);Prop("SqlTypedDefaultLiteral","N'Å漢 '");
        if(!Accept(hash,3,true)||Accept(hash,4,true)||Accept("wrong",3,true)||Accept(hash,3,false)||
            System.Text.Json.Nodes.JsonNode.Parse(ModelJson.Serialize(spec))?["sqlTypedDefaultLiteral"]?.GetValue<string>()!="N'Å漢 '")
            throw new InvalidOperationException("Exact native DEFAULT historical effect/count or 64-bit literal not retained.");
        Console.WriteLine("PASS exact effect digest, historical count, explicit approval and bigint literal text");
        Prop("SqlNullableWithValuesIntent",fillIntent);Prop("SqlNullableWithValuesEffectSha256",hash);Prop("SqlNullableWithValuesHistoricalRows",3);
        if(!Historical(fillIntent,hash,3,true)||Historical(fillIntent,hash,4,true)||Historical(fillIntent,"wrong",3,true)||
            Historical(fillIntent,hash,3,false)||Historical(null,hash,3,true)||Historical(HistoricalDefaultIntents.PreserveNewNullableRowsAsNull,hash,3,true))
            throw new InvalidOperationException("Explicit mode/digest/count/confirmation not independently enforced.");
        Console.WriteLine("PASS explicit nullable WITH VALUES echo rejects changed mode, count, digest or missing consent");
        Prop("SqlNullableWithValuesIntent",null);Prop("SqlNullableWithValuesEffectSha256",null);Prop("SqlNullableWithValuesHistoricalRows",null);
        var wsType=web.GetType("Workspace",true)!;var path=Path.Combine(Path.GetTempPath(),"bluegate-typed-default-"+Guid.NewGuid().ToString("N"));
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
            void Refuse(string? suppliedHash,int? count,bool confirmed,string? requestedIntent=null,string? historicalHash=null,int? historicalCount=null,string code="typed_default_effect_confirmation")
            {
                var approval=ctor.Invoke(["revision","reviewhash",legacy.PlanSha256,"ddl",null,null,DateTimeOffset.UtcNow.AddMinutes(2),true,null,false,"APLICAR dbcmp",null,spec,data,null]);
                Set("review",approval);
                var req=Activator.CreateInstance(web.GetType("ApplyRequest",true)!,"revision","reviewhash",legacy.PlanSha256,"APLICAR dbcmp",null,true,true,true,"invalid-unopened-writer",false,confirmed,false,null,null,null,null,null,suppliedHash,count,null,null,null,null)!;
                req.GetType().GetProperty("HistoricalDefaultIntent")!.SetValue(req,requestedIntent);
                req.GetType().GetProperty("SqlNullableWithValuesEffectSha256")!.SetValue(req,historicalHash);
                req.GetType().GetProperty("SqlNullableWithValuesHistoricalRows")!.SetValue(req,historicalCount);
                try{wsType.GetMethod("StartApply")!.Invoke(ws,[req]);throw new InvalidOperationException("Unexpected dispatch.");}
                catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException blocked&&blocked.Code==code){}
                if(!ReferenceEquals(Get("review"),approval)||Get("active") is not null)
                    throw new InvalidOperationException("Refused typed DEFAULT acknowledgement consumed revision or dispatched work.");
                var history=Get("history")!;
                if(((Array)history.GetType().GetMethod("Read")!.Invoke(history,null)!).Length!=0)
                    throw new InvalidOperationException("Refused confirmation added dispatch marker.");
            }
            Refuse(hash,4,true);Refuse("wrong",3,true);Refuse(hash,3,false);
            Console.WriteLine("PASS actual normal Apply rejects changed count/digest or missing history consent without consuming review or dispatch");
            Prop("SqlTypedDefaultOperation","AppendNullable");Prop("SqlTypedDefaultEffectSha256",null);Prop("SqlTypedDefaultHistoricalRows",null);
            if(!Accept(null,null,false)||Accept(null,null,true)||Accept(hash,3,true))
                throw new InvalidOperationException("Future-only DEFAULT effect incorrectly approved.");
            Refuse(hash,3,true);Refuse(null,null,true);
            Console.WriteLine("PASS actual normal Apply refuses historical acknowledgement for future-only DEFAULT before dispatch");
            Refuse(null,null,true,fillIntent,hash,3,"nullable_with_values_confirmation");
            Refuse(null,null,false,null,hash,3,"nullable_with_values_confirmation");
            Console.WriteLine("PASS actual normal Apply refuses late explicit WITH VALUES mode/effect on ordinary nullable preview; revision unconsumed");
            Prop("SqlNullableWithValuesIntent",fillIntent);Prop("SqlNullableWithValuesEffectSha256",hash);Prop("SqlNullableWithValuesHistoricalRows",3);
            Refuse(null,null,true,fillIntent,hash,4,"nullable_with_values_confirmation");
            Refuse(null,null,true,HistoricalDefaultIntents.PreserveNewNullableRowsAsNull,hash,3,"nullable_with_values_confirmation");
            Refuse(null,null,false,fillIntent,hash,3,"nullable_with_values_confirmation");
            Console.WriteLine("PASS actual normal Apply refuses mismatched explicit mode/count/confirmation before opening writer");
            Prop("SqlNullableWithValuesIntent",null);Prop("SqlNullableWithValuesEffectSha256",null);Prop("SqlNullableWithValuesHistoricalRows",null);
            Set("ddl",legacyReport);
            var previewRequest=Activator.CreateInstance(web.GetType("PreviewRequest",true)!,"ddl",new[]{key.Id},false,false,false,null)!;
            previewRequest.GetType().GetProperty("HistoricalDefaultIntent")!.SetValue(previewRequest,HistoricalDefaultIntents.PreserveNewNullableRowsAsNull);
            try{wsType.GetMethod("StartPreview")!.Invoke(ws,[previewRequest]);throw new InvalidOperationException("Unexpected unsupported historical preview.");}
            catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException {Code:"historical_default_intent"}){}
            if(Get("active") is not null)throw new InvalidOperationException("Invalid explicit intent dispatched provider work.");
            Console.WriteLine("PASS reserved other-engine intent fails before ordinary preview overlay or provider work");

        }
        finally
        {
            wsType.GetMethod("Erase")!.Invoke(ws,null);
            if(Directory.Exists(path))Directory.Delete(path,true);
        }
    }
}
