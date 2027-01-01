using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.Data;
public sealed record PhysicalDatabase(Engine Engine,string Server,string Database,string DatabaseId,string Address,string Port,string ClusterId="");
public sealed record ApplyOutcome(string State,int Changes,string Code,string Message);
// Only call around read-only preparation, before a write transaction can send
// an approved mutation. Execution and commit failures have separate handling.
public static class ApplyPreflight
{
    public static async Task<T> Read<T>(Func<Task<T>> operation)
    {
        try{return await operation();}
        catch(PostgresException ex) when(ex.SqlState==PostgresErrorCodes.InsufficientPrivilege)
        {throw new PlanBlockedException("preflight_permission_denied","Insufficient database permissions during pre-execution checks. No approved mutations were sent.");}
    }
}
public static class DatabaseGuard
{
    public static async Task<PhysicalDatabase> Read(Endpoint endpoint,CancellationToken token)
    {await using var s=await DataSession.Open(endpoint,true,token);return await s.ActualIdentity(token);}
    public static async Task<string> CheckWriterPrincipal(Endpoint source,Endpoint target,Endpoint writer,CancellationToken token)
    {
        async Task<string> Principal(Endpoint endpoint){await using var session=await DataSession.Open(endpoint,true,token);return await session.ActualPrincipal(token);}
        var principals=await Task.WhenAll(Principal(source),Principal(target),Principal(writer));
        if(string.IsNullOrWhiteSpace(principals[2])||string.Equals(principals[0],principals[2],StringComparison.OrdinalIgnoreCase)||string.Equals(principals[1],principals[2],StringComparison.OrdinalIgnoreCase))throw new PlanBlockedException("separate_writer","Actual server login must differ from both read logins");return principals[2];
    }
    // Observed transport is bound to the review and writer, but it cannot
    // prove two databases distinct: one instance can listen on multiple IPs.
    public static void Check(PhysicalDatabase source,PhysicalDatabase target,PhysicalDatabase write)
    {
        if(source.Engine!=target.Engine||target.Engine!=write.Engine)throw new PlanBlockedException("destination_identity","Engine mismatch");
        foreach(var id in new[]{source,target,write})
            if(string.IsNullOrWhiteSpace(id.Server)||string.IsNullOrWhiteSpace(id.Database)||string.IsNullOrWhiteSpace(id.DatabaseId)||string.IsNullOrWhiteSpace(id.Address)||string.IsNullOrWhiteSpace(id.Port))
                throw new PlanBlockedException("identity_unavailable","Stable database and TCP identity required for safe apply");
        CheckDistinct(source,target);CheckDistinct(source,write);
        if(target!=write)throw new PlanBlockedException("destination_identity","Writing connection does not identify the reviewed destination");
    }
    static void CheckDistinct(PhysicalDatabase a,PhysicalDatabase b)
    {
        bool Same(string x,string y)=>string.Equals(x,y,StringComparison.OrdinalIgnoreCase);
        var sameTransport=Same(a.Address,b.Address)&&a.Port==b.Port;
        if(a.Engine==Engine.SqlServer)
        {
            if(a.DatabaseId==b.DatabaseId&&(Same(a.Server,b.Server)||sameTransport))
                throw new PlanBlockedException("same_database","Source and destination identify the same SQL Server database (including aliases/interfaces)");
            return;
        }
        if(a.DatabaseId!=b.DatabaseId)return;
        if(!string.IsNullOrEmpty(a.ClusterId)&&!string.IsNullOrEmpty(b.ClusterId))
        {
            if(a.ClusterId==b.ClusterId||sameTransport)throw new PlanBlockedException("same_database","Source and destination identify the same PostgreSQL database (including aliases/interfaces)");
            return;
        }
        if(sameTransport)throw new PlanBlockedException("same_database","Source and destination identify the same PostgreSQL database");
        // OIDs can coincide across independent clusters, and database names
        // can change. With no cluster identifier, coincident OIDs cannot
        // establish distinctness; export-only rather than risk source writes.
        throw new PlanBlockedException("identity_indeterminate","PostgreSQL database OIDs coincide but cluster identity is unavailable. Export only; distinct cluster identity must be proven.");
    }
}
public sealed class DataApply
{
    public static async Task LockAndCheckRelation(Func<Task> acquireLocks,Func<Task<RelationIdentity?>> observe,RelationIdentity? expected)
    {
        await acquireLocks();
        RelationIdentityGuard.Check(expected,await observe());
    }
    public static ImmutableArray<TableRef> RequiredLockTables(TableShape target,ImmutableArray<DataOperation> operations)
    {
        // The exact operations were bound to the plan hash and revalidated
        // before this is used. For updates exclusively to non-FK columns no
        // parent/child key is removed or changed. Keep the target lock and
        // full target/source fingerprint checks, but do not require mutation-
        // strength privileges/locks on unrelated tables. Inserts, deletes,
        // FK-column updates and unknown selections keep the full prior guard.
        // Both incoming and outgoing FK columns plus every inventoried
        // primary/unique key (including non-enforced candidates) are excluded.
        var relationOrKeyColumns=target.ForeignKeys.SelectMany(f=>f.Columns)
            .Concat(target.Keys.SelectMany(k=>k.Columns)).Distinct(StringComparer.Ordinal).ToArray();
        var nonFkOnly=target.CompleteDependencyMetadata&&!target.HasTriggers&&!target.SpecialTable&&!target.WriteRestricted&&
            !target.Columns.Any(c=>c.Generated)&&target.Keys.All(k=>k.Enforced)&&!operations.IsEmpty&&operations.All(op=>op.Action==ChangeAction.Change&&
            !op.SelectedColumnIds.IsEmpty&&!relationOrKeyColumns.Any(c=>op.SelectedColumnIds.Contains(DataRules.ColumnId(op.RowId,c),StringComparer.Ordinal)));
        if(nonFkOnly)return [target.Table];
        return target.ForeignKeys.Select(f=>f.RelatedTable).Append(target.Table).Distinct()
            .OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Table,StringComparer.Ordinal).ToImmutableArray();
    }
    static bool Touches(DataOperation op,ForeignKey fk)=>op.Action==ChangeAction.Change&&
        (op.SelectedColumnIds.IsEmpty||fk.Columns.Any(c=>op.SelectedColumnIds.Contains(DataRules.ColumnId(op.RowId,c),StringComparer.Ordinal)));
    static bool Relevant(DataOperation op,ForeignKey fk)=>fk.Incoming
        ?op.Action==ChangeAction.Remove||Touches(op,fk)
        :op.Action==ChangeAction.Add||Touches(op,fk);
    static bool Restrictive(string action)=>action is "NO_ACTION" or "NO ACTION" or "RESTRICT" or "a" or "r";
    public static string? CascadeBlockReason(TableShape target,ImmutableArray<DataOperation> operations)
        =>target.ForeignKeys.Any(f=>f.Incoming&&operations.Any(op=>(op.Action==ChangeAction.Remove&&!Restrictive(f.DeleteAction))||
            (Touches(op,f)&&!Restrictive(f.UpdateAction))))?
            "Inbound foreign key cascade/SET NULL/SET DEFAULT or unknown action could affect unselected rows. Export only.":null;
    public static bool RelatedShapeSafe(TableShape shape)=>shape.CompleteDependencyMetadata&&!shape.SpecialTable&&!shape.HasTriggers&&!shape.WriteRestricted;
    public static async Task CheckDependencySafety(DataSession session,TableShape target,ImmutableArray<DataOperation> operations,CancellationToken token)
    {
        if(CascadeBlockReason(target,operations) is { } reason)throw new PlanBlockedException("cascade_unproven",reason);
        foreach(var fk in target.ForeignKeys.Where(f=>operations.Any(op=>Relevant(op,f))))
        {
            var related=fk.RelatedTable==target.Table?target:await session.Inspect(fk.RelatedTable,token);
            if(!RelatedShapeSafe(related)||fk.RelatedColumns.Any(n=>!related.Columns.Any(c=>c.Name==n&&c.Supported)))
                throw new PlanBlockedException("dependency_visibility","Related foreign-key table visibility or execution safety cannot be proven (including row security); export only.");
        }
    }
    public static string? BlockReason(DataExportPlan plan,DataManifest manifest)
    {
        if(!RelationIdentityGuard.ManifestIdentitiesComplete(manifest))return "Table identity unavailable; automatic application blocked. Recompare with sufficient metadata visibility.";
        if(!manifest.Source.CompleteDependencyMetadata||!manifest.Target.CompleteDependencyMetadata)
            return "Incomplete dependency metadata: automatic application requires full catalog visibility (SQL Server VIEW DEFINITION). Export-only.";
        if((manifest.Source.HasSequenceDefault||manifest.Target.HasSequenceDefault)&&plan.Operations.Any(o=>o.Action==ChangeAction.Add))return "Sequence-backed defaults/serial inserts are export-only: future allocation must be reviewed, no automatic reseed.";
        if(manifest.Source.Columns.Any(c=>c.Generated)||manifest.Source.Columns.Any(c=>c.Identity)&&plan.Operations.Any(o=>o.Action==ChangeAction.Add))return "Identity/generated inserts are export-only: sequence allocation or generated effects may not roll back.";
        if(manifest.Source.WriteRestricted||manifest.Target.WriteRestricted)return "Expression/filtered or unproven index access methods, operator classes, or constraint evaluation are export-only.";
        if(manifest.Source.HasTriggers||manifest.Target.HasTriggers||manifest.Source.SpecialTable||manifest.Target.SpecialTable)return "Trigger/special-table writes are export-only.";
        return CascadeBlockReason(manifest.Target,plan.Operations);
    }
    // The execution context and the independently regenerated plan must
    // refer to the same exact immutable manifest. Compare explicit fields too
    // so the context cannot accidentally carry an inconsistent plan scope.
    public static void CheckReviewedManifest(DataExportPlan approved,DataManifest manifest)
    {
        if(approved.ManifestId!=manifest.Id||approved.Engine!=manifest.Engine||
            approved.SourceEndpoint!=manifest.SourceEndpoint||approved.TargetEndpoint!=manifest.TargetEndpoint||
            approved.Table!=manifest.Source.Table||approved.Table!=manifest.Target.Table||
            approved.SourceFingerprint!=manifest.SourceDataFingerprint||approved.TargetFingerprint!=manifest.TargetDataFingerprint||
            approved.SourceSchemaFingerprint!=manifest.Source.Fingerprint||approved.TargetSchemaFingerprint!=manifest.Target.Fingerprint||
            approved.SpoolSha256!=manifest.SpoolSha256)
            throw new PlanBlockedException("stale_manifest","The execution manifest differs from the reviewed comparison; recompare before applying.");
    }
    public async Task<ApplyOutcome> ExecuteAsync(Endpoint source,Endpoint target,Endpoint writer,DataExportPlan approved,string job,bool allowLockingRead,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,CancellationToken token)
    {
        var manifest=DataComparison.Manifest(job);CheckReviewedManifest(approved,manifest);
        var block=BlockReason(approved,manifest);if(block is not null)throw new PlanBlockedException("export_only",block);
        var fresh=await ApplyPreflight.Read(()=>new DataPlanning().ExportAsync(source,target,job,approved.Selected,approved.DestructiveAllowed,approved.IdentityAllowed,allowLockingRead,token));
        if(fresh.PlanSha256!=approved.PlanSha256)throw new PlanBlockedException("stale_plan","Revalidated plan differs from approved plan");
        var sa=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));var tb=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));
        if(sa!=reviewedSource||tb!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review");
        DatabaseGuard.Check(sa,tb,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));
        var principal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));
        await using var session=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token,write:true));
        if(session.Identity!=approved.TargetEndpoint)throw new PlanBlockedException("destination_identity","Writer endpoint must match reviewed destination");
        bool sent=false;var completion=new TransactionCompletion();int count=0;
        try
        {
            // Check actual writer before locking any table or relying on
            // potentially permission-filtered foreign-key/catalog queries.
            if(!await session.DependencyMetadataVisible(token))throw new PlanBlockedException("catalog_visibility","Writer requires complete dependency metadata (SQL Server VIEW DEFINITION)");
            await session.PrepareWrite(token);
            await LockAndCheckRelation(async ()=>{
                foreach(var t in RequiredLockTables(manifest.Target,approved.Operations))await session.LockTable(t,token);
            },()=>session.ObserveRelation(approved.Table,token),manifest.TargetRelation);
            DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
            if(await session.ActualPrincipal(token)!=principal)throw new PlanBlockedException("principal_changed","Writer login changed before execution");
            // PostgreSQL serializable may have acquired its snapshot before
            // the lock. A new snapshot is required to detect replacement
            // while waiting; retain the writer's locks throughout this check.
            await using(var current=await DataSession.Open(writer,true,token)){
                DatabaseGuard.Check(sa,tb,await current.ActualIdentity(token));
                if(await current.ActualPrincipal(token)!=principal)throw new PlanBlockedException("principal_changed","Writer login changed during identity check");
                RelationIdentityGuard.Check(manifest.TargetRelation,await current.ObserveRelation(approved.Table,token));
            }
            var shape=await session.Inspect(approved.Table,token);
            if(!shape.CompleteDependencyMetadata)throw new PlanBlockedException("catalog_visibility","Writer requires complete dependency metadata (SQL Server VIEW DEFINITION)");
            if(shape.Fingerprint!=approved.TargetSchemaFingerprint||shape.HasTriggers||shape.SpecialTable||shape.WriteRestricted)throw new PlanBlockedException("stale_schema","Destination schema changed inside write transaction");
            await CheckDependencySafety(session,shape,approved.Operations,token);
            if(manifest.UserMappedKey)await session.ValidateKey(shape.Table,manifest.Key,token);
            var fp=await DataComparison.Fingerprint(session,shape,manifest.Key,token);
            if(fp.Count!=manifest.TargetRows||fp.Fingerprint!=approved.TargetFingerprint)throw new PlanBlockedException("stale_data","Destination data changed inside write transaction");
            // Source is read again immediately before mutation; no distributed transaction is promised.
            await using(var read=await DataSession.Open(source,allowLockingRead,token)){
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("endpoint_changed","Source changed before write");
                RelationIdentityGuard.Check(manifest.SourceRelation,await read.ObserveRelation(approved.Table,token));
                var shapeA=await read.Inspect(approved.Table,token);var f=await DataComparison.Fingerprint(read,shapeA,manifest.Key,token);
                if(shapeA.Fingerprint!=approved.SourceSchemaFingerprint||f.Count!=manifest.SourceRows||f.Fingerprint!=approved.SourceFingerprint)throw new PlanBlockedException("stale_source","Source changed before write");
            }
            foreach(var op in approved.Operations){token.ThrowIfCancellationRequested();sent=true;var affected=await session.ExecuteApproved(op.SqlTemplate,op.Parameters,token);if(affected!=op.ExpectedAffectedRows)throw new PlanBlockedException("row_count","Unexpected affected row count; transaction aborted");count++;}
            token.ThrowIfCancellationRequested();await completion.Commit(session.Commit);return new("committed",count,"ok","Committed. Recompare the destination to verify the result.");
        }
        catch(Exception ex)
        {
            var disposition=await completion.OnFailure(session.Rollback);
            if(disposition==FailedTransactionDisposition.CommitUnconfirmed)return new("unknown",0,"commit_unknown","Commit acknowledgement unavailable. Do not retry; inspect destination and recompare.");
            if(disposition==FailedTransactionDisposition.RollbackUnconfirmed)return new(sent?"unknown":"rejected",0,"rollback_unconfirmed","Rollback acknowledgement unavailable; inspect destination before retrying.");
            return new(sent?"rolled_back":"rejected",0,ex is PlanBlockedException pb?pb.Code:ex is OperationCanceledException?"cancelled":"database_error","Transaction rolled back; no approved mutations committed. Recompare before another attempt.");
        }
    }
}
