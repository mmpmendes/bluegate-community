using System.Data;
using DbCompare.Core;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Optional observation of an already-provisioned disposable lab only.
// Credentials arrive on stdin; no account or privilege is created or changed.
internal static class SchemaCompositionReadOnlyLab
{
    private static async Task<bool> OrdinaryProfile(SqlConnection db,SqlTransaction tx)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="""
SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0
 AND USER_NAME() NOT IN(N'dbo',N'guest') AND ORIGINAL_LOGIN()<>N'sa' THEN 1 ELSE 0 END;
""";
        return Convert.ToInt32(await q.ExecuteScalarAsync())==1;
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_SQL_COMPOSITION_READONLY_LAB")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_CONFIRM_DISPOSABLE_SYNTHETIC")!="1")
        {Console.WriteLine("readonly_lab_not_explicitly_enabled");return 2;}
        var source=Console.ReadLine();var target=Console.ReadLine();
        if(string.IsNullOrWhiteSpace(source)||string.IsNullOrWhiteSpace(target))
        {Console.WriteLine("readonly_lab_input_missing");return 2;}
        try
        {
            await using var a=new SqlConnection(source);await using var b=new SqlConnection(target);
            await a.OpenAsync();await b.OpenAsync();
            await using var at=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            await using var bt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            if(!await OrdinaryProfile(a,at)||!await OrdinaryProfile(b,bt))
            {Console.WriteLine("readonly_lab_profile_unavailable");return 2;}
            var schema=new ObjectKey(ObjectKind.Schema,"bg_compose","bg_compose");
            var left=await SqlServerSchemaCompositionObservation.Read(a,at,schema,CancellationToken.None);
            var right=await SqlServerSchemaCompositionObservation.Read(b,bt,schema,CancellationToken.None);
            var draft=left is null||right is null?null:SqlServerSchemaCompositionObservation.Bind(schema,left,right);
            if(draft is null){Console.WriteLine("readonly_observation_incomplete");return 2;}
            Console.WriteLine("readonly_observation_recorded;complete_scope=false;native_qualified=false");
            var sourceEndpoint=new Endpoint(Engine.SqlServer,source,true);
            var targetEndpoint=new Endpoint(Engine.SqlServer,target,true);
            var adapter=new SqlServerAdapter();
            var report=await adapter.CompareAsync(sourceEndpoint,targetEndpoint,CancellationToken.None);
            var selected=report.Differences.SingleOrDefault(x=>x.Key==schema);
            if(selected is not {ExportSupported:true}||selected.SelectionGranularity!="Independent composed SQL Server schema (typed review)")
            {
                Console.WriteLine("normal_composition_review_unavailable;externalDifferences="+report.Differences.Count(x=>x.Key.Schema!=schema.Name)+
                    ";externalExportable="+report.Differences.Count(x=>x.Key.Schema!=schema.Name&&x.ExportSupported)+
                    ";schemaSelected="+(selected is not null)+";schemaSelectable="+(selected?.ExportSupported==true)+
                    ";typedCommandCount="+(SqlServerAdapter.CompositionCommands(draft)?.Length??0)+
                    ";sameSourceFingerprint="+(report.SourceFingerprint==left!.Catalog.Fingerprint)+
                    ";sameTargetFingerprint="+(report.TargetFingerprint==right!.Catalog.Fingerprint));
                return 2;
            }
            var req=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[schema.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var plan=await adapter.ExportAsync(sourceEndpoint,targetEndpoint,req,CancellationToken.None);
            var lines=plan.Script.Split('\n',StringSplitOptions.RemoveEmptyEntries);
            if(!SqlServerAdapter.IsSchemaCompositionManualReview(plan)||!plan.Requested.SequenceEqual([schema.Id])||!plan.Included.SequenceEqual([schema.Id])||
                lines.Length!=8||!lines.All(x=>x.StartsWith("--",StringComparison.Ordinal)))
            {Console.WriteLine("normal_composition_artifact_incomplete");return 2;}
            Console.WriteLine("PASS normal schema selection, seven ordered commented commands, no Apply route");
            return 0;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or ArgumentException or PlanBlockedException)
        {Console.WriteLine("readonly_observation_unavailable"+(e is PlanBlockedException pb?":"+pb.Code:""));return 2;}
    }
}
