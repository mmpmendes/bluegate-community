using System.Reflection;
using DbCompare.Core;

internal static class AdditionalAppendClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var ddl=web.GetType("DdlApply",true)!;
        var prepare=ddl.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        var key=new ObjectKey(ObjectKind.Column,"dbo","tail_vmax","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{"Catalog-verified SQL Server additional nullable append (application-only review)","Independently reviewed SQL Server additional nullable append"})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Add,[],[],label,null)],"ALTER TABLE [dbo].[fixture] ADD [tail_vmax] varchar(max) NULL;",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)
                throw new InvalidOperationException("Closed or forged additional native append reached actual Web Prepare.");
            Console.WriteLine("PASS actual Web additional nullable append rejects closed or forged native label");
        }
    }
}
