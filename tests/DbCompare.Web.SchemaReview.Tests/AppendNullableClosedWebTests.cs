using System.Reflection;
using DbCompare.Core;

// Actual Web DdlApply.Prepare dispatch boundary: a closed/forged new append
// label must never fall through to the legacy writer. No database or gate flip.
internal static class AppendNullableClosedWebTests
{
    internal static void Run(Assembly web)
    {
        var prepare=web.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Public|BindingFlags.Static)!;
        const string draft="Ordered nullable append with exact native ordinal and preserved existing table";
        const string admitted="Independently reviewed SQL Server ordered nullable append";
        var key=new ObjectKey(ObjectKind.Column,"dbo","tail","fixture");
        var snapshot=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
        var source=new EndpointIdentity("synthetic-source","dbcmp");var target=new EndpointIdentity("synthetic-target","dbcmp");
        var report=new ComparisonReport(Engine.SqlServer,snapshot,snapshot,[],[],SourceEndpoint:source,TargetEndpoint:target);
        foreach(var label in new[]{draft,admitted})
        {
            var plan=new ExportPlan(Engine.SqlServer,report.SourceFingerprint,report.TargetFingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Add,[],[],label,null)],"ALTER TABLE [dbo].[fixture] ADD [tail] int NULL;",source,target,false,false);
            if(prepare.Invoke(null,[plan,report,true,null,null,null]) is not null)
                throw new InvalidOperationException("Closed or forged ordered append reached actual Web execution preparation.");
            Console.WriteLine("PASS actual Web ordered nullable append dispatch rejects closed or forged label");
        }
        // A legacy simple append outside the new exact native evidence scope
        // remains selectable. Its generic writer must compare actual ordinal;
        // a source ordinal that skips the next target position is not executable.
        var table=new ObjectKey(ObjectKind.Table,"dbo","fixture");
        var old=new ObjectKey(ObjectKind.Column,"dbo","id","fixture");
        var oldColumn=new CatalogObject(old,"{\"ordinal\":1}",true,null,[table.Id]);
        var parent=new CatalogObject(table,"{}",true,null,[]);
        foreach(var ordinal in new[]{2,3})
        {
            var added=new CatalogObject(key,ModelJson.Serialize(new{ordinal}),true,null,[table.Id]);
            var left=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldColumn,added],[]);
            var right=CatalogSnapshot.Create(Engine.SqlServer,[parent,oldColumn],[]);
            var legacyReport=new ComparisonReport(Engine.SqlServer,left,right,[],[],SourceEndpoint:source,TargetEndpoint:target);
            var script="-- SQL Server reviewed independent nullable-column export\nSET XACT_ABORT ON;\nIF DB_NAME() <> N'dbcmp' THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\nALTER TABLE [dbo].[fixture] ADD [tail] int NULL;\nCOMMIT;\n";
            var legacy=new ExportPlan(Engine.SqlServer,left.Fingerprint,right.Fingerprint,[key.Id],[key.Id],[],[],[],
                [new(key.Id,key,ChangeAction.Add,[],[],"Independent typed nullable-column addition",null)],script,source,target,false,false);
            var execution=prepare.Invoke(null,[legacy,legacyReport,true,null,null,null]);
            if(ordinal==3)
            {
                if(execution is not null)throw new InvalidOperationException("Legacy generic writer accepted a skipped native ordinal.");
                Console.WriteLine("PASS actual Web legacy generic append refuses a skipped ordinal");
            }
            else
            {
                if(execution is null)throw new InvalidOperationException("Legacy equivalent ordinary append route became unavailable.");
                var definitions=(System.Collections.IEnumerable)execution.GetType().GetProperty("ExpectedDefinitions")!.GetValue(execution)!;
                foreach(var definition in definitions)
                    if((bool)definition!.GetType().GetProperty("IgnoreOrdinal")!.GetValue(definition)!)
                        throw new InvalidOperationException("Legacy SQL generic append still ignores actual ordinal postcondition.");
                Console.WriteLine("PASS actual Web legacy equivalent route preserves exact column ordinal");
            }
        }
    }
}
