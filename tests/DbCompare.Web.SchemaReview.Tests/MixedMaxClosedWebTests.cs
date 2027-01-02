using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;

// Closed mixed native suffix group and its actual Workspace pre-dispatch consent.
// Synthetic DTO effects below do not create a native execution capability.
internal static class MixedMaxClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var key=new ObjectKey(ObjectKind.Column,"dbo","n","fixture");var key2=new ObjectKey(ObjectKind.Column,"dbo","other","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified mixed MAX native suffix (application-only review)","Independently reviewed SQL Server mixed MAX native suffix"})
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
        if(spec is null||ModelJson.Serialize(spec).Contains("sqlMixedMaxSuffix"))throw new InvalidOperationException("Unrelated spec serialization changed.");
        var helper=ddl.GetMethod("MixedMaxConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        bool Accept(string? hash,int? rows,long? cells,string? physical,bool confirmed,bool rewrites)=>(bool)helper.Invoke(null,[spec,hash,rows,cells,physical,confirmed,rewrites])!;
        if(!Accept(null,null,null,null,false,false)||!Accept(null,null,null,null,true,true)||Accept("wrong",3,1,null,true,true)||Accept(null,null,null,"wrong",true,true))
            throw new InvalidOperationException("Existing unrelated historical effect confirmation changed.");
        Console.WriteLine("PASS legacy execution spec serialization and unrelated effect confirmation unchanged");
        void Prop(string n,object? v)=>spec.GetType().GetProperty(n)!.SetValue(spec,v);
        var hash=new string('a',64);Prop("SqlMixedMaxSuffixEffectSha256",hash);Prop("SqlMixedMaxSuffixHistoricalRows",3);
        var itemType=Assembly.Load("DbCompare.SqlServer").GetType("DbCompare.SqlServer.SqlServerMultiDefaultEffectItem",true)!;
        object Effects(bool required)
        {
            var array=Array.CreateInstance(itemType,5);
            array.SetValue(Activator.CreateInstance(itemType,"n","(7)",required?"(7)":"NULL",!required),0);
            array.SetValue(Activator.CreateInstance(itemType,"other","(0)","NULL",true),1);
            array.SetValue(Activator.CreateInstance(itemType,"third","(0x00AF00FF)","(0x00AF00FF)",false),2);
            array.SetValue(Activator.CreateInstance(itemType,"fourth",null,"NULL",true),3);
            array.SetValue(Activator.CreateInstance(itemType,"fifth",null,"NULL",true),4);
            var create=typeof(ImmutableArray).GetMethods(BindingFlags.Public|BindingFlags.Static).Single(m=>m.Name=="Create"&&m.IsGenericMethodDefinition&&
                m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.IsArray);
            return create.MakeGenericMethod(itemType).Invoke(null,[array])!;
        }
        var phys=new string('b',64);
        Prop("SqlMixedMaxSuffixPhysicalEffectRequired",true);Prop("SqlMixedMaxSuffixPhysicalEffect","sql16_mixed_max_add_lob_and_row_overflow_v1");
        Prop("SqlMixedMaxSuffixPhysicalEffectSha256",phys);Prop("SqlMixedMaxSuffixPhysicalReferenceSha256",new string('c',64));
        Prop("SqlMixedMaxSuffixHistoryRequired",true);Prop("SqlMixedMaxSuffixRequiredCells",6L);Prop("SqlMixedMaxSuffixEffects",Effects(true));
        if(!Accept(hash,3,6L,phys,true,true)||Accept(hash,3,2L,phys,true,true)||Accept(hash,4,6L,phys,true,true)||Accept("wrong",3,6L,phys,true,true)||Accept(hash,3,6L,phys,false,true)||Accept(hash,3,6L,phys,true,false)||Accept(hash,3,6L,hash,true,true)||Accept(hash,3,6L,null,true,true))
            throw new InvalidOperationException("Exact group counts and hash or effect acknowledgement not required.");
        var rewrite=ddl.GetMethod("RewriteConsentAccepted",BindingFlags.NonPublic|BindingFlags.Static)!;
        if(!(bool)rewrite.Invoke(null,[spec,true])!||(bool)rewrite.Invoke(null,[spec,false])!)throw new InvalidOperationException("MAX physical confirmation not independent.");
        Console.WriteLine("PASS exact MAX historical and physical digests, row/cell counts, and separate effect acknowledgements");
    }
}
