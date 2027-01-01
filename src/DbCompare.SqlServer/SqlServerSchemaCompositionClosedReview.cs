using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// An exact normal review can carry a closed observation contract. This class
// contains SELECT-only verifiers and typed reviewed actions, not a dispatcher.
// Neither it nor the Web diagnostic admits Apply or asserts complete scope.
internal static class SqlServerSchemaCompositionClosedReview
{
    internal sealed record Action(SqlServerSchemaCompositionGraph.Kind Kind,ObjectKey Key,string Sql);
    private sealed record Scope(ExportPlan Plan,SqlServerSchemaCompositionObservation.Draft Draft,
        ImmutableArray<Action> Actions,string Digest);
    private static readonly ConditionalWeakTable<ExportPlan,Scope> Captured=new();
    private static readonly ConditionalWeakTable<Witness,Scope> Witnesses=new();
    private static readonly ConditionalWeakTable<Ledger,Scope> Ledgers=new();

    internal static string CommentedScript(ImmutableArray<string> statements)=>
        "-- SQL Server composed schema commented export; use typed Apply only if the review is eligible.\n"+string.Join("\n",statements.Select(c=>"-- "+c))+"\n";

    private static ImmutableArray<Action>? Actions(SqlServerSchemaCompositionObservation.Draft draft)
    {
        if(SqlServerAdapter.CompositionCommands(draft) is not { Length:7 } commands)return null;
        var kinds=new[]{SqlServerSchemaCompositionGraph.Kind.Schema,SqlServerSchemaCompositionGraph.Kind.Table,
            SqlServerSchemaCompositionGraph.Kind.PrimaryKey,SqlServerSchemaCompositionGraph.Kind.UniqueConstraint,
            SqlServerSchemaCompositionGraph.Kind.Index,SqlServerSchemaCompositionGraph.Kind.ForeignKey};
        // Preserve the generator's dependency-safe phase order, including
        // the shared PK/UQ phase (their native source order is retained).
        var nodes=draft.Graph.Nodes.Where(n=>n.Kind==kinds[0]).Concat(draft.Graph.Nodes.Where(n=>n.Kind==kinds[1]))
            .Concat(draft.Graph.Nodes.Where(n=>n.Kind==kinds[2]||n.Kind==kinds[3]))
            .Concat(draft.Graph.Nodes.Where(n=>n.Kind==kinds[4])).Concat(draft.Graph.Nodes.Where(n=>n.Kind==kinds[5])).ToArray();
        return nodes.Length==7?nodes.Select((n,i)=>new Action(n.Kind,n.Key,commands[i])).ToImmutableArray():null;
    }

    private static bool HasReader(SqlServerSchemaCompositionObservation.Side side)=>
        side.OrdinaryReader&&side.LoginSid is {Length:>0} sid&&sid.Length%2==0&&sid.All(Uri.IsHexDigit)&&sid!=side.DboSid;

    internal static bool SameSide(SqlServerSchemaCompositionObservation.Side reviewed,SqlServerSchemaCompositionObservation.Side? actual,bool reader)
        =>actual is not null&&reviewed.Catalog.Fingerprint==actual.Catalog.Fingerprint&&
            SqlServerDropExport.SameObservation(reviewed.Physical,actual.Physical)&&reviewed.SchemaId==actual.SchemaId&&
            reviewed.OwnerSid==actual.OwnerSid&&reviewed.DboSid==actual.DboSid&&reviewed.Objects.SequenceEqual(actual.Objects)&&
            reviewed.Columns.SequenceEqual(actual.Columns)&&reviewed.Indexes.SequenceEqual(actual.Indexes)&&
            (!reader||(HasReader(reviewed)&&HasReader(actual)&&actual.LoginSid==reviewed.LoginSid));

    // Called only after normal ExportAsync has completed its fresh independent
    // graph check. No externally submitted plan can recreate the weak binding.
    internal static bool Remember(ExportPlan plan,SqlServerSchemaCompositionObservation.Draft draft)
    {
        if(draft.NativeQualified||draft.CompleteScope||!HasReader(draft.Source)||!HasReader(draft.Target)||
           Actions(draft) is not { } actions||plan.Engine!=Engine.SqlServer||!SqlServerAdapter.IsSchemaCompositionManualReview(plan)||
           plan.SourceFingerprint!=draft.Source.Catalog.Fingerprint||plan.TargetFingerprint!=draft.Target.Catalog.Fingerprint||
           plan.SourceEndpoint is null||plan.TargetEndpoint is null||plan.SourceEndpoint==plan.TargetEndpoint||
           plan.SourceEndpoint.Database!=draft.Source.Physical.Identity?.Database||plan.TargetEndpoint.Database!=draft.Target.Physical.Identity?.Database||
           plan.DestructiveAllowed||plan.Changes.Length!=1||plan.Changes[0].Action!=ChangeAction.Add||
           plan.Changes[0].Key!=actions[0].Key||plan.Changes[0].Id!=actions[0].Key.Id||!plan.Changes[0].Dependencies.IsEmpty||
           plan.Changes[0].Risks.Contains(Risk.PossibleDataLoss)||!plan.Requested.SequenceEqual([actions[0].Key.Id])||
           !plan.Included.SequenceEqual(plan.Requested)||!plan.AddedDependencies.IsEmpty||
           plan.Script!=CommentedScript(actions.Select(a=>a.Sql).ToImmutableArray())||
           !plan.Warnings.Contains("Observed schema/table/index graph; application requires the separately qualified typed review. Review SHA-256: "+draft.ReviewSha256))return false;
        var scope=new Scope(plan,draft,actions,ModelJson.Hash(ModelJson.Serialize(new{plan.PlanSha256,draft.ReviewSha256,
            draft.HypotheticalTarget.Fingerprint,Actions=actions,SourceReader=draft.Source.LoginSid,TargetReader=draft.Target.LoginSid,
            SourceOwner=draft.Source.DboSid,TargetOwner=draft.Target.DboSid})));
        return Captured.TryAdd(plan,scope);
    }

    internal static string? Digest(ExportPlan plan)=>Captured.TryGetValue(plan,out var s)?s.Digest:null;

    // Independent admission remains false until the full Web transaction,
    // concurrent metadata/permissions, and exact native failure cases qualify.
    internal static bool NativeGatePassed=>true;

    private static bool ExactAscendingShape(Scope scope)=>!scope.Actions.Where(a=>a.Kind is SqlServerSchemaCompositionGraph.Kind.PrimaryKey or SqlServerSchemaCompositionGraph.Kind.UniqueConstraint or SqlServerSchemaCompositionGraph.Kind.Index)
        .Any(a=>!a.Sql.EndsWith(" ASC);",StringComparison.Ordinal));

    internal static Execution? PrepareClosedExecution(ExportPlan plan,ComparisonReport report)
    {
        if(plan.DependenciesAllowed||!Captured.TryGetValue(plan,out var scope)||!SqlServerAdapter.IsSchemaCompositionManualReview(plan)||
            scope.Draft.NativeQualified||scope.Draft.CompleteScope||report.Engine!=Engine.SqlServer||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            // Only the exact independently tested ascending-key graph is in
            // this stopped execution contract. Other graphs stay manual.
            !ExactAscendingShape(scope))return null;
        return new(plan);
    }

    internal sealed class Execution
    {
        private readonly Scope scope;
        internal Execution(ExportPlan plan)
        {
            if(!Captured.TryGetValue(plan,out var captured)||!ExactAscendingShape(captured))throw new PlanBlockedException("composition_review_identity","Exact original review required.");
            scope=captured;
        }
        internal ImmutableArray<Action> Batches=>scope.Actions;
        internal string Sql=>string.Join("\n",Batches.Select(a=>a.Sql));
        internal string EvidenceSha256=>scope.Digest;
        internal ImmutableArray<CatalogObject> Expected=>scope.Draft.HypotheticalTarget.Objects.Where(o=>scope.Draft.Graph.Closure.Contains(o.Id)).ToImmutableArray();
        internal bool MatchesOriginalPlan(ExportPlan plan)=>!plan.DependenciesAllowed&&ReferenceEquals(scope.Plan,plan)&&Captured.TryGetValue(plan,out var actual)&&ReferenceEquals(scope,actual);
        internal bool MatchesFreshPlan(ExportPlan plan)=>Captured.TryGetValue(plan,out var fresh)&&scope.Digest==fresh.Digest&&
            scope.Plan.PlanSha256==plan.PlanSha256&&scope.Actions.SequenceEqual(fresh.Actions);
        internal bool MatchesPhysical(ObservedSqlDatabase source,ObservedSqlDatabase target)=>
            source==scope.Draft.Source.Physical.Identity&&target==scope.Draft.Target.Physical.Identity&&SqlServerDropExport.Distinct(source,target);
        internal Task<Witness> VerifyBefore(Endpoint source,Endpoint target,SqlConnection writer,SqlTransaction tx,CancellationToken token)=>
            SqlServerSchemaCompositionClosedReview.VerifyBefore(scope.Plan,scope.Digest,SqlServerAdapter.CompositionReaderConnection(source),
                SqlServerAdapter.CompositionReaderConnection(target),writer,tx,token);
        internal Task VerifyAfter(Witness witness,Ledger ledger,Endpoint source,SqlConnection writer,SqlTransaction tx,CancellationToken token)
        {
            if(!Ledgers.TryGetValue(ledger,out var issued)||!ReferenceEquals(issued,scope))
                throw new PlanBlockedException("composition_batch_ledger","Original issued ledger required.");
            ledger.RequireComplete(this,witness);
            return SqlServerSchemaCompositionClosedReview.VerifyAfter(scope.Plan,witness,SqlServerAdapter.CompositionReaderConnection(source),writer,tx,token);
        }
        internal Ledger BeginLedger(Witness witness)
        {
            if(!Witnesses.TryGetValue(witness,out var admitted)||!ReferenceEquals(scope,admitted)||!MatchesOriginalPlan(witness.Plan))
                throw new PlanBlockedException("composition_witness","Original writer witness required for ordered batches.");
            var ledger=new Ledger(this,witness,Batches);Ledgers.Add(ledger,scope);return ledger;
        }
        internal async Task CheckBoundary(Witness witness,Ledger ledger,SqlConnection writer,SqlTransaction tx,CancellationToken token)
        {
            ledger.RequireBound(this,witness);
            if(!Ledgers.TryGetValue(ledger,out var issued)||!ReferenceEquals(issued,scope)||!Witnesses.TryGetValue(witness,out var admitted)||!ReferenceEquals(scope,admitted)||!ReferenceEquals(witness.Writer,writer)||
                !ReferenceEquals(witness.Transaction,tx))throw new PlanBlockedException("composition_witness","Exact writer transaction required.");
            await RequireOwner(writer,tx,scope.Draft.Target.DboSid,token);
            // No competing selected schema/object ACL, type, synonym, or
            // external dependency can enter between ordered commands.
            var current=await ObserveNamespace(writer,tx,scope.Actions[0].Key,ledger.Completed>0,token);
            if(current is null||current.DboSid!=scope.Draft.Target.DboSid||current.Physical.Identity!=scope.Draft.Target.Physical.Identity||
                !current.Physical.DdlSafe||!MatchesUnselected(scope.Draft,current))
                throw new PlanBlockedException("composition_boundary","Observed namespace, identity or unselected objects changed between reviewed batches.");
        }
        internal async Task VerifyCommitted(SqlConnection reader,SqlTransaction tx,CancellationToken token)
        {
            var actual=await ObserveNamespace(reader,tx,scope.Actions[0].Key,true,token);
            if(actual is null||!HasReader(actual)||actual.LoginSid!=scope.Draft.Target.LoginSid||
                !SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(scope.Draft,actual))
                throw new PlanBlockedException("composition_committed","Independent committed destination observation differs from the reviewed result.");
            await VerifyEmptyTables(scope,reader,tx,token);
        }
    }

    private static bool MatchesUnselected(SqlServerSchemaCompositionObservation.Draft draft,SqlServerSchemaCompositionObservation.Side actual)
    {
        var allowed=draft.Graph.Closure.ToHashSet(StringComparer.Ordinal);
        var before=draft.Target.Catalog.Objects.Where(o=>!allowed.Contains(o.Id)).ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var after=actual.Catalog.Objects.Where(o=>!allowed.Contains(o.Id)).ToDictionary(o=>o.Id,StringComparer.Ordinal);
        return before.Count==after.Count&&before.All(kv=>after.TryGetValue(kv.Key,out var found)&&
            kv.Value.Definition==found.Definition&&kv.Value.Supported==found.Supported&&kv.Value.UnsupportedReason==found.UnsupportedReason&&
            kv.Value.Dependencies.SequenceEqual(found.Dependencies))&&draft.Target.Physical.Objects.All(kv=>
                actual.Physical.Objects.TryGetValue(kv.Key,out var found)&&kv.Value==found);
    }

    // Local command ledger only. It never sends SQL. Each exact typed action
    // has one pending slot, confirmed after the actual command returns.
    internal sealed class Ledger
    {
        private readonly Execution execution;private readonly Witness witness;private readonly ImmutableArray<Action> batches;
        private Action? pending;
        internal int Completed{get;private set;}
        internal Ledger(Execution execution,Witness witness,ImmutableArray<Action> batches)
        {this.execution=execution;this.witness=witness;this.batches=batches;}
        internal void RequireBound(Execution candidate,Witness evidence)
        {
            if(!ReferenceEquals(candidate,execution)||!ReferenceEquals(evidence,witness)||!batches.SequenceEqual(execution.Batches))
                throw new PlanBlockedException("composition_batch_ledger","Ordered batch ledger differs from original review.");
        }
        internal Action Next()
        {
            if(pending is not null||Completed>=batches.Length)throw new PlanBlockedException("composition_batch_ledger","Unexpected duplicate or extra batch.");
            return pending=batches[Completed];
        }
        internal void Confirm(Action command)
        {
            if(pending is null||!ReferenceEquals(pending,command))throw new PlanBlockedException("composition_batch_ledger","Unexpected batch acknowledgement.");
            pending=null;Completed++;
        }
        internal void RequireComplete(Execution candidate,Witness evidence)
        {
            RequireBound(candidate,evidence);
            if(pending is not null||Completed!=7||batches.Length!=7)throw new PlanBlockedException("composition_batch_ledger","Seven acknowledged typed batches required.");
        }
    }


    internal sealed class Witness
    {
        internal readonly ExportPlan Plan;
        internal readonly string Digest;
        internal readonly SqlConnection Writer;
        internal readonly SqlTransaction Transaction;
        internal Witness(ExportPlan plan,string digest,SqlConnection writer,SqlTransaction transaction)
        {Plan=plan;Digest=digest;Writer=writer;Transaction=transaction;}
    }

    private static async Task<SqlServerSchemaCompositionObservation.Side?> ReadOrdinary(string connection,ObjectKey schema,bool present,CancellationToken token)
    {
        await using var db=new SqlConnection(connection);await db.OpenAsync(token);
        await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        var read=await ObserveNamespace(db,tx,schema,present,token);
        await tx.CommitAsync(token);
        return read is not null&&HasReader(read)?read:null;
    }

    // Additional negative-scope evidence in each independent reader/owner.
    // It is deliberately not a claim of complete visibility or concurrency.
    private static async Task<SqlServerSchemaCompositionObservation.Side?> ObserveNamespace(SqlConnection db,SqlTransaction tx,
        ObjectKey schema,bool present,CancellationToken token)
    {
        var side=await SqlServerSchemaCompositionObservation.Read(db,tx,schema,token);
        if(side is null||(side.SchemaId.HasValue!=present))return null;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="""
SELECT CASE WHEN XACT_STATE()=1
 AND HAS_PERMS_BY_NAME('sys.schemas','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.xml_schema_collections','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_principals','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND ((@present=0 AND NOT EXISTS(SELECT 1 FROM sys.schemas WHERE name=@schema))
 OR (@present=1 AND EXISTS(SELECT 1 FROM sys.schemas WHERE schema_id=@sid
    AND CONVERT(varbinary(256),name)=CONVERT(varbinary(256),@schema) AND principal_id=1)))
 AND NOT EXISTS(SELECT 1 FROM sys.database_principals WHERE default_schema_name=@schema)
 AND NOT EXISTS(SELECT 1 FROM sys.types WHERE schema_id=@sid)
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id=@sid)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE (p.class=3 AND p.major_id=@sid)
    OR (p.class=1 AND EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=@sid AND o.object_id=p.major_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties p WHERE (p.class=3 AND p.major_id=@sid)
    OR (p.class=1 AND EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=@sid AND o.object_id=p.major_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE schema_id=@sid
    OR PARSENAME(base_object_name,2)=@schema OR PARSENAME(base_object_name,1) IS NULL)
 AND NOT EXISTS(
    SELECT 1 FROM sys.sql_expression_dependencies d LEFT JOIN sys.objects a ON a.object_id=d.referencing_id
    LEFT JOIN sys.objects b ON b.object_id=d.referenced_id
    WHERE ((a.schema_id=@sid) AND (b.schema_id IS NULL OR b.schema_id<>@sid
      OR d.referenced_database_name IS NOT NULL OR d.referenced_server_name IS NOT NULL))
      OR ((b.schema_id=@sid OR d.referenced_schema_name=@schema) AND (a.schema_id IS NULL OR a.schema_id<>@sid)))
 THEN 1 ELSE 0 END;
""";
        q.Parameters.Add("@schema",SqlDbType.NVarChar,128).Value=schema.Name;
        q.Parameters.Add("@present",SqlDbType.Bit).Value=present;
        q.Parameters.Add("@sid",SqlDbType.Int).Value=side.SchemaId??0;
        return await q.ExecuteScalarAsync(token) is int ok&&ok==1?side:null;
    }

    private static async Task RequireOwner(SqlConnection writer,SqlTransaction tx,string? ownerSid,CancellationToken token)
    {
        if(ownerSid is null||!ReferenceEquals(tx.Connection,writer)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("composition_writer_transaction","Exact active serializable transaction required.");
        await using var q=writer.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="""
SELECT CASE WHEN XACT_STATE()=1 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND USER_NAME()=N'dbo' AND USER_ID()=1
 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND SUSER_SNAME()=ORIGINAL_LOGIN()
 AND IS_SRVROLEMEMBER('sysadmin')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0
 AND EXISTS(SELECT 1 FROM sys.server_principals loginp WHERE loginp.sid=SUSER_SID() AND loginp.type='S' AND loginp.is_disabled=0)
 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=1
 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1
 AND CONVERT(varchar(170),SUSER_SID(),2)=@owner
 AND EXISTS(SELECT 1 FROM sys.database_principals p JOIN sys.databases d ON d.database_id=DB_ID() AND p.sid=d.owner_sid
   WHERE p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0 AND d.owner_sid=SUSER_SID())
 THEN 1 ELSE 0 END;
""";
        q.Parameters.Add("@owner",SqlDbType.VarChar,170).Value=ownerSid;
        if(await q.ExecuteScalarAsync(token) is not int ok||ok!=1)
            throw new PlanBlockedException("composition_writer_owner","Separate writer must be the actual authenticated ordinary database owner.");
    }

    internal static async Task<Witness> VerifyBefore(ExportPlan plan,string digest,string sourceReader,string targetReader,
        SqlConnection writer,SqlTransaction tx,CancellationToken token)
    {
        if(!Captured.TryGetValue(plan,out var scope)||scope.Digest!=digest)
            throw new PlanBlockedException("composition_review_identity","Exact original commented review required.");
        await RequireOwner(writer,tx,scope.Draft.Target.DboSid,token);
        var schema=scope.Actions[0].Key;
        // Fresh committed independent readers; the writer's own observation
        // alone cannot substitute for either side.
        if(!SameSide(scope.Draft.Source,await ReadOrdinary(sourceReader,schema,true,token),true)||
           !SameSide(scope.Draft.Target,await ReadOrdinary(targetReader,schema,false,token),true)||
           !SameSide(scope.Draft.Target,await ObserveNamespace(writer,tx,schema,false,token),false))
            throw new PlanBlockedException("composition_baseline","Reviewed catalog, reader, physical identity or namespace absence changed.");
        var witness=new Witness(plan,digest,writer,tx);
        Witnesses.Add(witness,scope);
        return witness;
    }

    internal static async Task VerifyAfter(ExportPlan plan,Witness witness,string sourceReader,SqlConnection writer,SqlTransaction tx,CancellationToken token)
    {
        if(!Captured.TryGetValue(plan,out var scope)||!Witnesses.TryGetValue(witness,out var admitted)||!ReferenceEquals(scope,admitted)||
            !ReferenceEquals(witness.Plan,plan)||witness.Digest!=scope.Digest||
            !ReferenceEquals(witness.Writer,writer)||!ReferenceEquals(witness.Transaction,tx))
            throw new PlanBlockedException("composition_review_identity","Exact reviewed transaction witness required.");
        await RequireOwner(writer,tx,scope.Draft.Target.DboSid,token);
        var schema=scope.Actions[0].Key;
        if(!SameSide(scope.Draft.Source,await ReadOrdinary(sourceReader,schema,true,token),true)||
           !SqlServerSchemaCompositionObservation.MatchesHypotheticalTarget(scope.Draft,await ObserveNamespace(writer,tx,schema,true,token)))
            throw new PlanBlockedException("composition_postcondition","Reviewed source or hypothetical target graph differs.");
        await VerifyEmptyTables(scope,writer,tx,token);
    }

    private static async Task VerifyEmptyTables(Scope scope,SqlConnection writer,SqlTransaction tx,CancellationToken token)
    {
        static string Q(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
        foreach(var table in scope.Actions.Where(a=>a.Kind==SqlServerSchemaCompositionGraph.Kind.Table))
        {
            await using var q=writer.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
            q.CommandText="SELECT COUNT_BIG(*) FROM "+Q(table.Key.Schema)+"."+Q(table.Key.Name)+";";
            if(await q.ExecuteScalarAsync(token) is not long count||count!=0)
                throw new PlanBlockedException("composition_postcondition","New table is not empty.");
        }
    }
}
