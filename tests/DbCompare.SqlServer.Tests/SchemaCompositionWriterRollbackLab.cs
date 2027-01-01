using System.Data;
using DbCompare.Core;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Synthetic fixed-fixture rollback trial only. Product writer remains closed.
internal static class SchemaCompositionWriterRollbackLab
{
    private static readonly ObjectKey Schema=new(ObjectKind.Schema,"bg_compose","bg_compose");
    private static readonly string[] Commands=[
        "CREATE SCHEMA [bg_compose] AUTHORIZATION [dbo];",
        "CREATE TABLE [bg_compose].[parent] ([id] int NOT NULL, [code] int NOT NULL);",
        "CREATE TABLE [bg_compose].[child] ([id] int NOT NULL, [parent_id] int NULL);",
        "ALTER TABLE [bg_compose].[parent] ADD CONSTRAINT [PK_bg_compose_parent] PRIMARY KEY NONCLUSTERED ([id] ASC);",
        "ALTER TABLE [bg_compose].[parent] ADD CONSTRAINT [UQ_bg_compose_parent] UNIQUE NONCLUSTERED ([code] ASC);",
        "CREATE NONCLUSTERED INDEX [IX_bg_compose_child_parent] ON [bg_compose].[child] ([parent_id] ASC);",
        "ALTER TABLE [bg_compose].[child] WITH CHECK ADD CONSTRAINT [FK_bg_compose_child_parent] FOREIGN KEY ([parent_id]) REFERENCES [bg_compose].[parent] ([id]) ON DELETE NO ACTION ON UPDATE NO ACTION;"
    ];
    private static void Need(bool condition,string code){if(!condition)throw new InvalidOperationException(code);Console.WriteLine("PASS composition: "+code);}
    private static async Task<SqlServerSchemaCompositionObservation.Side?> Observe(string cs)
    {
        await using var db=new SqlConnection(cs);await db.OpenAsync();await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var side=await SqlServerSchemaCompositionObservation.Read(db,tx,Schema,CancellationToken.None);await tx.CommitAsync();return side;
    }
    private static bool Same(SqlServerSchemaCompositionObservation.Side expected,SqlServerSchemaCompositionObservation.Side? current)=>
        current is not null&&expected.Catalog.Fingerprint==current.Catalog.Fingerprint&&SqlServerDropExport.SameObservation(expected.Physical,current.Physical)&&
        expected.SchemaId==current.SchemaId&&expected.OwnerSid==current.OwnerSid&&expected.DboSid==current.DboSid&&
        expected.Objects.SequenceEqual(current.Objects)&&expected.Columns.SequenceEqual(current.Columns)&&expected.Indexes.SequenceEqual(current.Indexes);
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_SQL_COMPOSITION_WRITER_ROLLBACK_ONLY")!="1"||Environment.GetEnvironmentVariable("BLUEGATE_CONFIRM_DISPOSABLE_SYNTHETIC")!="1")return 2;
        var a=Console.ReadLine();var b=Console.ReadLine();var w=Console.ReadLine();
        if(string.IsNullOrWhiteSpace(a)||string.IsNullOrWhiteSpace(b)||string.IsNullOrWhiteSpace(w))return 2;
        try
        {
            var left=await Observe(a);var right=await Observe(b);
            var draft=left is null||right is null?null:SqlServerSchemaCompositionObservation.Bind(Schema,left,right);
            Need(draft is not null&&!draft.NativeQualified&&!draft.CompleteScope,"exact closed graph");
            var src=new Endpoint(Engine.SqlServer,a,true);var dst=new Endpoint(Engine.SqlServer,b,true);var adapter=new SqlServerAdapter();
            var report=await adapter.CompareAsync(src,dst,CancellationToken.None);
            var req=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[Schema.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var plan=await adapter.ExportAsync(src,dst,req,CancellationToken.None);
            var ordered=SqlServerAdapter.CompositionCommands(draft!);
            var lines=plan.Script.Split('\n',StringSplitOptions.RemoveEmptyEntries);
            Need(SqlServerAdapter.IsSchemaCompositionManualReview(plan)&&ordered.HasValue&&ordered.Value.Length==7&&ordered.Value.ToHashSet(StringComparer.Ordinal).SetEquals(Commands)&&
                lines.Skip(1).SequenceEqual(ordered.Value.Select(c=>"-- "+c))&&plan.Requested.SequenceEqual([Schema.Id])&&plan.Included.SequenceEqual([Schema.Id])&&
                SqlServerSchemaCompositionClosedReview.Digest(plan) is {Length:64}&&
                SqlServerSchemaCompositionClosedReview.Digest(plan with{}) is null,"exact seven reviewed fixture commands and original plan binding");
            var execution=SqlServerSchemaCompositionClosedReview.PrepareClosedExecution(plan,report);
            if(execution is null||SqlServerSchemaCompositionClosedReview.NativeGatePassed||!execution.MatchesOriginalPlan(plan)||
                !execution.Batches.Select(x=>x.Sql).SequenceEqual(ordered!.Value))
                throw new InvalidOperationException("closed_typed_execution_unavailable");
            await using(var db=new SqlConnection(w))
            {
                await db.OpenAsync();await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable);
                try
                {
                    await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
                    q.CommandText="""
SELECT CASE WHEN DB_NAME()='dbcmp' AND XACT_STATE()=1 AND USER_NAME()='dbo' AND USER_ID()=1
 AND ORIGINAL_LOGIN()='dbcmp_dbo_writer' AND SUSER_SNAME()=ORIGINAL_LOGIN() AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN())
 AND IS_SRVROLEMEMBER('sysadmin')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0
 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1
 AND EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=SUSER_SID()) THEN 1 ELSE 0 END;
""";
                    Need(await q.ExecuteScalarAsync() is int ok&&ok==1,"ordinary authenticated database owner");
                    var witness=await execution.VerifyBefore(src,dst,db,tx,CancellationToken.None);
                    var ledger=execution.BeginLedger(witness);
                    var before=await SqlServerSchemaCompositionObservation.Read(db,tx,Schema,CancellationToken.None);
                    Need(Same(right!,before)&&Same(left!,await Observe(a))&&Same(right!,await Observe(b)),"independent source/target and writer baseline match");
                    // Fixed fixture DDL only. The actual closed typed execution
                    // ledger/owner/catalog/ACL boundary guards are exercised
                    // through all seven actions, without entering product Apply.
                    foreach(var expected in ordered!.Value)
                    {
                        await execution.CheckBoundary(witness,ledger,db,tx,CancellationToken.None);
                        var action=ledger.Next();
                        if(action.Sql!=expected||!Commands.Contains(action.Sql,StringComparer.Ordinal))
                            throw new InvalidOperationException("fixture_command_mismatch");
                        q.CommandText=action.Sql;await q.ExecuteNonQueryAsync();ledger.Confirm(action);
                    }
                    ledger.RequireComplete(execution,witness);
                    var after=await SqlServerSchemaCompositionObservation.Read(db,tx,Schema,CancellationToken.None);
                    if(!SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(draft!,after))
                    {
                        Console.WriteLine("post_catalog_match="+(after?.Catalog.Fingerprint==draft!.HypotheticalTarget.Fingerprint)+";post_physical_count="+(after?.Physical.Objects.Count??-1));
                        throw new InvalidOperationException("postcondition_mismatch");
                    }
                    await execution.VerifyAfter(witness,ledger,src,db,tx,CancellationToken.None);
                    q.CommandText="SELECT (SELECT COUNT_BIG(*) FROM bg_compose.parent)+(SELECT COUNT_BIG(*) FROM bg_compose.child);";
                    Need(await q.ExecuteScalarAsync() is long rows&&rows==0,"exact new graph and empty tables");
                    Need(Same(left!,await Observe(a)),"independent source unchanged");
                }
                finally{await tx.RollbackAsync();}
            }
            Need(Same(right!,await Observe(b))&&Same(left!,await Observe(a)),"rollback restores original catalog and physical identities");
            return 0;
        }
        catch(InvalidOperationException e){Console.WriteLine("composition_trial_failed:"+(e.Message.All(c=>char.IsLetterOrDigit(c)||c is '_' or '/' or ' ')?e.Message:"invalid_state"));return 2;}
        catch(SqlException e){Console.WriteLine("composition_trial_sql_error:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("composition_trial_plan_blocked:"+e.Code);return 2;}
    }
}
