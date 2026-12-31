using System.Collections.Immutable;
using System.Data;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A bounded typed trial never retires the original table. The executor owns
// rollback and independent cleanup. No general SQL or writer capability is
// accepted from the caller. Admission is freshly derived inside the protected
// writer transaction; it is not a static capability flag.
internal sealed class SqlServerReorderPreparation
{
    private const string ShadowName="__bluegate_reorder_trial";
    private static readonly ObjectKey Shadow=new(ObjectKind.Table,"dbo",ShadowName);
    private readonly ExportPlan plan;
    private readonly SqlServerReorderDraft.Review review;
    private SqlServerReorderPreparation(ExportPlan plan,SqlServerReorderDraft.Review review)
    {this.plan=plan;this.review=review;}
    public ObjectKey Table=>review.Table;
    public int Rows=>review.Rows;
    public string Consent=>"PREPARAR E REVERTER "+plan.TargetEndpoint!.Database;
    public string ConsentHash=>ModelJson.Hash(ModelJson.Serialize(new{Kind="sql2022-reorder-preparation-trial-v1",plan.PlanSha256,review.ReviewHash,review.RecoveryHash,Shadow,Consent,CommandsHash=ModelJson.Hash(CreateShadow+"\n"+CopyRows)}));
    internal static SqlServerReorderPreparation? Bind(ExportPlan approved,ExportPlan fresh,SqlServerReorderDraft.Review review)
    {
        if(!SqlServerAdapter.IsReorderPreview(approved)||approved.Engine!=Engine.SqlServer||approved.PlanSha256!=fresh.PlanSha256||approved.Script!=fresh.Script||
            approved.Included is not [var selected]||selected!=review.Table.Id||approved.Requested is not [var requested]||requested!=selected||
            approved.DependenciesAllowed||approved.DestructiveAllowed||approved.TargetEndpoint is null||review.RecoveryHash is null||
            !fresh.Script.Split('\n').Contains("-- Review fingerprint: "+review.ReviewHash)||
            !fresh.Script.Split('\n').Contains("-- Observed recovery copy fingerprint: "+review.RecoveryHash)||
            review.Table.Schema!="dbo"||string.Equals(review.Table.Name,ShadowName,StringComparison.OrdinalIgnoreCase)||
            review.First.From!=2||review.First.To!=1||review.Second.From!=1||review.Second.To!=2||review.Rows is <0 or >10000||
            review.First.Name.Length is <1 or >128||review.Second.Name.Length is <1 or >128||
            string.Equals(review.First.Name,review.Second.Name,StringComparison.OrdinalIgnoreCase))return null;
        return new(approved,review);
    }
    public bool Accepts(ExportPlan approved,string fingerprint,string consent,bool reviewed,bool backup,bool maintenance,bool preparationConfirmed)=>
        approved.PlanSha256==plan.PlanSha256&&fingerprint==ConsentHash&&consent==Consent&&reviewed&&backup&&maintenance&&preparationConfirmed;
    // Distinct final consent binds the exact approved recovery plan and all typed commands.
    public string FinalConsent=>"RECONSTRUIR "+plan.TargetEndpoint!.Database;
    public string FinalConsentHash=>ModelJson.Hash(ModelJson.Serialize(new{Kind="sql2022-reorder-final-v1",plan.PlanSha256,review.ReviewHash,review.RecoveryHash,review.Postcondition.Fingerprint,ConsentHash,FinalConsent,CommandsHash=ModelJson.Hash(FinalCommands)}));
    internal bool AcceptsFinal(ExportPlan approved,string fingerprint,string consent,bool reviewed,bool backup,bool maintenance,bool replaceConfirmed)=>
        approved.PlanSha256==plan.PlanSha256&&fingerprint==FinalConsentHash&&consent==FinalConsent&&reviewed&&backup&&maintenance&&replaceConfirmed;
    private static string Literal(string name)=>"N'"+name.Replace("'","''",StringComparison.Ordinal)+"'";
    internal string DropOriginal=>"DROP TABLE "+Name(Table)+";";
    internal string RenameShadow=>"EXEC sys.sp_rename @objname="+Literal(Name(Shadow))+", @newname="+Literal(Table.Name)+", @objtype=N'OBJECT';";
    internal string FinalCommands=>CreateShadow+"\n"+CopyRows+"\n"+DropOriginal+"\n"+RenameShadow;
    private static string Q(string name)=>"["+name.Replace("]","]]")+"]";
    private static string Name(ObjectKey key)=>Q(key.Schema)+"."+Q(key.Name);
    // The source is the existing selected destination; the destination is a
    // fixed reserved name, proven absent. No DROP, RENAME, UPDATE, or caller SQL.
    internal string CreateShadow=>"CREATE TABLE "+Name(Shadow)+" ("+Q(review.First.Name)+" int NOT NULL, "+Q(review.Second.Name)+" int NOT NULL);";
    internal string CopyRows=>"INSERT INTO "+Name(Shadow)+" ("+Q(review.First.Name)+", "+Q(review.Second.Name)+") SELECT "+Q(review.First.Name)+", "+Q(review.Second.Name)+" FROM "+Name(Table)+";";
    private static void Require(bool ok,string code)
    {if(!ok)throw new PlanBlockedException(code,"Ordinary rollback-only preparation evidence unavailable or changed.");}
    private static void RequireTx(SqlConnection db,SqlTransaction tx)=>Require(ReferenceEquals(tx.Connection,db)&&tx.IsolationLevel==IsolationLevel.Serializable,"reorder_trial_transaction");
    private async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        RequireTx(db,tx);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 AND HAS_PERMS_BY_NAME('dbo','SCHEMA','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.security_predicates','OBJECT','SELECT')=1 AND NOT EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=OBJECT_ID(@table,'U')) THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Name(Table);
        Require(await q.ExecuteScalarAsync(token) is 1,"reorder_trial_authority");
    }
    // Conservative, bounded space estimate from existing allocated writable
    // default filegroup and current log only; no autogrowth assumption. This
    // is a precondition, not a promise that SQL Server cannot run out of space.
    internal static bool SpaceQualified(int rows,long? dataBytes,long? logBytes) => rows is >=0 and <=10000 &&
        dataBytes is >=0 && logBytes is >=0 && dataBytes>=Math.Max(2L*1024*1024,256L*rows) &&
        logBytes>=Math.Max(4L*1024*1024,512L*rows);
    private async Task CheckSpace(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        // SQL Server 2022 requires effective VIEW SERVER PERFORMANCE STATE
        // for sys.dm_db_log_space_usage. Do not issue the DMV query on the
        // previous (insufficient) database-scoped performance permission.
        q.CommandText="SELECT HAS_PERMS_BY_NAME(NULL,NULL,'VIEW SERVER PERFORMANCE STATE');";
        Require(await q.ExecuteScalarAsync(token) is 1,"reorder_trial_log_server_visibility");
        q.CommandText="""
            SELECT CASE WHEN COUNT_BIG(*)>0 AND COUNT_BIG(*)=COUNT_BIG(FILEPROPERTY(f.name,'SpaceUsed'))
             AND NOT EXISTS(SELECT 1 FROM sys.database_files x WHERE x.data_space_id=g.data_space_id AND (x.state<>0 OR x.type<>0))
             THEN SUM((CONVERT(bigint,f.size)-CONVERT(bigint,FILEPROPERTY(f.name,'SpaceUsed')))*8192) END
            FROM sys.filegroups g JOIN sys.database_files f ON f.data_space_id=g.data_space_id
            WHERE g.is_default=1 AND g.is_read_only=0 AND g.type='FG' GROUP BY g.data_space_id;
            SELECT total_log_size_in_bytes-used_log_space_in_bytes FROM sys.dm_db_log_space_usage;
            """;
        await using var r=await q.ExecuteReaderAsync(token);
        long? data=null,log=null;if(await r.ReadAsync(token)&&!r.IsDBNull(0))data=r.GetInt64(0);
        Require(!await r.ReadAsync(token)&&await r.NextResultAsync(token),"reorder_trial_space_ambiguous");
        if(await r.ReadAsync(token)&&!r.IsDBNull(0))log=r.GetInt64(0);
        Require(!await r.ReadAsync(token)&&SpaceQualified(review.Rows,data,log),"reorder_trial_space_unqualified");
    }
    private bool Absent(SqlServerAdapter.ObservedCatalog c)=>
        !c.Snapshot.Objects.Any(o=>o.Key.Schema==Shadow.Schema&&string.Equals(o.Key.Name,Shadow.Name,StringComparison.OrdinalIgnoreCase)||o.Key.Schema==Shadow.Schema&&string.Equals(o.Key.Parent,Shadow.Name,StringComparison.OrdinalIgnoreCase))&&
        !c.Drop.Objects.Values.Any(o=>o.Key.Schema==Shadow.Schema&&string.Equals(o.Key.Name,Shadow.Name,StringComparison.OrdinalIgnoreCase));
    private async Task<bool> NativeAbsent(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND OBJECT_ID(@shadow) IS NULL THEN 1 ELSE 0 END;";
        q.Parameters.Add("@shadow",SqlDbType.NVarChar,517).Value=Name(Shadow);
        return await q.ExecuteScalarAsync(token) is 1;
    }
    internal bool Baseline(SqlServerAdapter.ObservedCatalog source,SqlServerAdapter.ObservedCatalog target)=>
        source.Snapshot.Fingerprint==plan.SourceFingerprint&&source.Drop.Identity==review.SourceDatabase&&source.Drop.DdlSafe&&
        target.Snapshot.Fingerprint==review.OriginalCatalog&&target.Drop.Identity==review.Postcondition.Database&&target.Drop.DdlSafe&&
        target.Drop.Objects.TryGetValue(Table.Id,out var original)&&original==review.Postcondition.Original&&
        SqlServerReorderDraft.PhysicalDigest(target.Drop,Table)==review.Postcondition.UnselectedPhysical&&Absent(target);
    private async Task<ImmutableArray<SqlServerReorderDraft.Row>> OriginalRows(SqlConnection db,SqlTransaction tx,CancellationToken token)=>
        await SqlServerAdapter.ReadReorderRows(db,tx,Table,(review.First,review.Second),token);
    private bool ExactOriginal(ImmutableArray<SqlServerReorderDraft.Row> rows)=>
        SqlServerReorderDraft.PreservesRows(review,rows,rows.Select(review.Map).ToImmutableArray());
    internal bool OnlyShadowAdded(SqlServerAdapter.ObservedCatalog before,SqlServerAdapter.ObservedCatalog after,SqlServerAdapter.ObservedCatalog source)
    {
        if(after.Drop.Identity!=before.Drop.Identity||!after.Drop.DdlSafe||
            !after.Drop.Objects.TryGetValue(Shadow.Id,out var shadow)||shadow.Type!="U"||shadow.ObjectId<=0||
            before.Drop.Objects.Values.Any(o=>o.ObjectId==shadow.ObjectId)||after.Drop.Objects.Count!=before.Drop.Objects.Count+1||
            before.Drop.Objects.Any(x=>!after.Drop.Objects.TryGetValue(x.Key,out var v)||v!=x.Value))return false;
        var keys=new[]{Shadow,new ObjectKey(ObjectKind.Column,Shadow.Schema,review.First.Name,Shadow.Name),new ObjectKey(ObjectKind.Column,Shadow.Schema,review.Second.Name,Shadow.Name)}.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        if(after.Snapshot.Objects.Count(o=>keys.Contains(o.Id))!=3)return false;
        var allowedCoverage=before.Snapshot.CoverageLimits.Append(SqlServerSimpleIndexApply.UniqueTableEvidence(Shadow)).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if(!after.Snapshot.CoverageLimits.ToHashSet(StringComparer.Ordinal).SetEquals(allowedCoverage))return false;
        var filtered=CatalogSnapshot.Create(Engine.SqlServer,after.Snapshot.Objects.Where(o=>!keys.Contains(o.Id)),before.Snapshot.CoverageLimits);
        var shadowHeap=SqlServerReorderDraft.Heap(after.Snapshot,Shadow);var desired=SqlServerReorderDraft.Heap(source.Snapshot,Table);
        return filtered.Fingerprint==before.Snapshot.Fingerprint&&shadowHeap is not null&&desired is not null&&JsonNode.DeepEquals(shadowHeap["columns"],desired["columns"]);
    }
    // Shared typed shadow preparation; never retires the original or commits.
    // Existing rollback-only caller still owns mandatory rollback.
    public async Task PrepareInsideRollbackOnly(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction tx,CancellationToken token,Action<RollbackTrialStage> stage)
    { _=await PrepareShadow(source,sourceTx,writer,tx,token,stage); }
    private async Task<SqlServerAdapter.ObservedCatalog> PrepareShadow(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction tx,CancellationToken token,Action<RollbackTrialStage> stage)
    {
        stage(RollbackTrialStage.Identity);
        Require(!ReferenceEquals(source,writer)&&ReferenceEquals(sourceTx.Connection,source),"reorder_trial_identity");
        stage(RollbackTrialStage.Authority);
        await CheckWriter(writer,tx,token);
        stage(RollbackTrialStage.Catalog);
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(source,sourceTx,token);
        var before=await SqlServerAdapter.ObserveCatalogInTransaction(writer,tx,token);
        Require(Baseline(a,before)&&await NativeAbsent(writer,tx,token),"reorder_trial_baseline");
        var permissions=await SqlServerAdapter.ObserveNullabilityPermissions(writer,tx,before.Snapshot,token);
        var rows=await OriginalRows(writer,tx,token);Require(ExactOriginal(rows),"reorder_trial_rows");
        stage(RollbackTrialStage.Space);
        await CheckSpace(writer,tx,token); // all runtime checks precede first DDL
        stage(RollbackTrialStage.Authority);
        await CheckWriter(writer,tx,token);
        stage(RollbackTrialStage.Create);
        await using(var q=writer.CreateCommand()){q.Transaction=tx;q.CommandTimeout=30;q.CommandText=CreateShadow;await q.ExecuteNonQueryAsync(token);
            stage(RollbackTrialStage.Authority);
            q.CommandText="SELECT CASE WHEN HAS_PERMS_BY_NAME(@shadow,'OBJECT','INSERT')=1 AND HAS_PERMS_BY_NAME(@shadow,'OBJECT','SELECT')=1 THEN 1 ELSE 0 END;";
            q.Parameters.Add("@shadow",SqlDbType.NVarChar,517).Value=Name(Shadow);
            Require(await q.ExecuteScalarAsync(token) is 1,"reorder_trial_shadow_authority");q.Parameters.Clear();
            stage(RollbackTrialStage.Copy);
            q.CommandText=CopyRows;Require(await q.ExecuteNonQueryAsync(token)==review.Rows,"reorder_trial_copy_count");}
        stage(RollbackTrialStage.Catalog);
        // The shadow rows are read in desired order, with a bounded int pair.
        var shadowRows=await SqlServerAdapter.ReadReorderRows(writer,tx,Shadow,(review.Second,review.First),token);
        var after=await SqlServerAdapter.ObserveCatalogInTransaction(writer,tx,token);
        Require(SqlServerReorderDraft.PreservesRows(review,rows,shadowRows)&&ExactOriginal(await OriginalRows(writer,tx,token))&&OnlyShadowAdded(before,after,a)&&permissions.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(writer,tx,after.Snapshot,token)),"reorder_trial_postcondition");
        return after;
    }
    // Final reconstruction is narrower than the trial: an actual database-owner
    // read-only reference provides the original DB-scope security baseline. No
    // impersonation and never an administrator writer. The owner reference is
    // independent, obtained after the original writer lock before any DDL.
    internal static async Task<bool> IsActualDatabaseOwner(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db))return false;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN USER_NAME()=N'dbo' AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=SUSER_SID(ORIGINAL_LOGIN())) THEN 1 ELSE 0 END;";
        return await q.ExecuteScalarAsync(token) is 1;
    }
    // A direct, selected-securable absence observation. For the writer require
    // the actual effective DB role/user visibility and database security metadata
    // permissions documented by SQL Server, plus selected schema/object view
    // definition. This is NOT universal effective-rights completeness.
    private async Task RequireFinalScope(SqlConnection db,SqlTransaction tx,SqlServerAdapter.ObservedCatalog observation,ObjectKey table,int objectId,int schemaId,bool owner,CancellationToken token,bool requireSerializable=true)
    {
        Require(ReferenceEquals(tx.Connection,db)&&objectId>0&&schemaId>0&&
            observation.Snapshot.Objects.All(o=>o.Key.Kind is not (ObjectKind.View or ObjectKind.Procedure or ObjectKind.Function or ObjectKind.Trigger or ObjectKind.Other))&&
            SqlServerReorderDraft.Heap(observation.Snapshot,table) is not null,"reorder_final_independence");
        if(owner)Require(await IsActualDatabaseOwner(db,tx,token),"reorder_final_owner_reader");
        else if(requireSerializable)RequireTx(db,tx);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=15;
        var visibility=owner?"1=1":"HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER ANY ROLE')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER ANY USER')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 AND HAS_PERMS_BY_NAME(N'dbo','SCHEMA','VIEW DEFINITION')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','VIEW DEFINITION')=1";
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND "+visibility+" AND OBJECT_ID(@table,'U')=@object AND EXISTS(SELECT 1 FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.object_id=@object AND t.schema_id=@schema AND t.principal_id IS NULL AND s.name=N'dbo' AND USER_NAME(s.principal_id)=N'dbo') AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE (class=1 AND major_id=@object) OR (class=3 AND major_id=@schema)) AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=@object OR referenced_object_id=@object) AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE parent_object_id=@object) AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies WHERE referencing_id=@object OR referenced_id=@object OR (referenced_schema_name=N'dbo' AND referenced_entity_name=@name)) AND NOT EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=@object) THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Name(table);q.Parameters.Add("@object",SqlDbType.Int).Value=objectId;q.Parameters.Add("@schema",SqlDbType.Int).Value=schemaId;q.Parameters.Add("@name",SqlDbType.NVarChar,128).Value=table.Name;
        Require(await q.ExecuteScalarAsync(token) is 1,"reorder_final_scope_visibility");
    }
    internal bool FinalSource(SqlServerAdapter.ObservedCatalog source)=>source.Snapshot.Fingerprint==plan.SourceFingerprint&&
        source.Drop.Identity==review.SourceDatabase&&source.Drop.DdlSafe&&source.Drop.Objects.TryGetValue(Table.Id,out var observed)&&observed==review.SourceObject;
    internal sealed record OwnerReference(SqlServerAdapter.ObservedCatalog Catalog,SqlServerAdapter.NullabilityPermissionEvidence Permissions);
    internal async Task<OwnerReference> CaptureFinalOwner(SqlConnection source,SqlTransaction sourceTx,SqlConnection owner,SqlTransaction ownerTx,CancellationToken token)
    {
        await VerifyCleanup(source,sourceTx,owner,ownerTx,token);
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(source,sourceTx,token);
        var b=await SqlServerAdapter.ObserveCatalogInTransaction(owner,ownerTx,token);
        Require(FinalSource(a)&&Baseline(a,b),"reorder_final_owner_baseline");
        await RequireFinalScope(owner,ownerTx,b,Table,review.Postcondition.Original.ObjectId,review.Postcondition.Original.SchemaId,true,token);
        return new(b,await SqlServerAdapter.ObserveNullabilityPermissions(owner,ownerTx,b.Snapshot,token));
    }
    private async Task RequireNativeFinalAuthority(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await CheckWriter(db,tx,token);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN HAS_PERMS_BY_NAME(N'dbo','SCHEMA','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@shadow,'OBJECT','ALTER')=1 THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Name(Table);q.Parameters.Add("@shadow",SqlDbType.NVarChar,517).Value=Name(Shadow);
        Require(await q.ExecuteScalarAsync(token) is 1,"reorder_final_authority");
    }
    // Only called under the existing protected writer lifecycle. The executor
    // owns commit/rollback. The prior owner baseline is never used as proof of
    // invisible uncommitted metadata; current writer checks are independent.
    internal async Task<DropPhysicalObject> ReplaceInsideTransaction(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction tx,OwnerReference owner,CancellationToken token,Action<RollbackTrialStage> stage)
    {
        var before=await SqlServerAdapter.ObserveCatalogInTransaction(writer,tx,token);
        Require(before.Snapshot.Fingerprint==owner.Catalog.Snapshot.Fingerprint&&SqlServerDropExport.SameObservation(before.Drop,owner.Catalog.Drop),"reorder_final_reference");
        await RequireFinalScope(writer,tx,before,Table,review.Postcondition.Original.ObjectId,review.Postcondition.Original.SchemaId,false,token);
        Require(owner.Permissions.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(writer,tx,before.Snapshot,token)),"reorder_final_acl_reference");
        var prepared=await PrepareShadow(source,sourceTx,writer,tx,token,stage);
        var shadow=prepared.Drop.Objects[Shadow.Id];
        // Before first destructive statement the shadow must be the exact newly
        // created independent native object with inherited owner and no ACL.
        await RequireFinalScope(writer,tx,prepared,Table,review.Postcondition.Original.ObjectId,review.Postcondition.Original.SchemaId,false,token);
        await RequireFinalScope(writer,tx,prepared,Shadow,shadow.ObjectId,shadow.SchemaId,false,token);
        await RequireNativeFinalAuthority(writer,tx,token);
        Require(owner.Permissions.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(writer,tx,prepared.Snapshot,token)),"reorder_final_acl_precommit");
        stage(RollbackTrialStage.Create);
        await using(var q=writer.CreateCommand())
        {
            q.Transaction=tx;q.CommandTimeout=30;q.CommandText=DropOriginal;await q.ExecuteNonQueryAsync(token);
            q.CommandText="EXEC sys.sp_rename @objname=@shadow, @newname=@name, @objtype=N'OBJECT';";
            q.Parameters.Add("@shadow",SqlDbType.NVarChar,517).Value=Name(Shadow);q.Parameters.Add("@name",SqlDbType.NVarChar,128).Value=Table.Name;
            await q.ExecuteNonQueryAsync(token);
        }
        stage(RollbackTrialStage.Catalog);
        return await VerifyFinal(source,sourceTx,writer,tx,shadow.ObjectId,owner,false,token);
    }
    internal async Task<DropPhysicalObject> VerifyFinal(SqlConnection source,SqlTransaction sourceTx,SqlConnection target,SqlTransaction targetTx,int expectedId,OwnerReference owner,bool ownerReader,CancellationToken token,bool inWriteTransaction=true)
    {
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(source,sourceTx,token);
        var b=await SqlServerAdapter.ObserveCatalogInTransaction(target,targetTx,token);
        var values=await SqlServerAdapter.ReadReorderRows(target,targetTx,Table,(review.Second,review.First),token);
        Require(FinalSource(a)&&
            review.Postcondition.Matches(b.Snapshot,b.Drop,values)&&b.Drop.Objects.TryGetValue(Table.Id,out var replacement)&&replacement.ObjectId==expectedId&&Absent(b)&&await NativeAbsent(target,targetTx,token),"reorder_final_postcondition");
        await RequireFinalScope(target,targetTx,b,Table,expectedId,review.Postcondition.Original.SchemaId,ownerReader,token,inWriteTransaction);
        Require(owner.Permissions.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(target,targetTx,b.Snapshot,token)),"reorder_final_acl_postcondition");
        return b.Drop.Objects[Table.Id];
    }
    // Independent read transactions after confirmed rollback. No write API.
    public async Task VerifyCleanup(SqlConnection source,SqlTransaction sourceTx,SqlConnection target,SqlTransaction targetTx,CancellationToken token)
    {
        Require(!ReferenceEquals(source,target)&&ReferenceEquals(sourceTx.Connection,source)&&ReferenceEquals(targetTx.Connection,target),"reorder_trial_cleanup_identity");
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(source,sourceTx,token);
        var b=await SqlServerAdapter.ObserveCatalogInTransaction(target,targetTx,token);
        Require(Baseline(a,b)&&await NativeAbsent(target,targetTx,token)&&ExactOriginal(await OriginalRows(target,targetTx,token)),"reorder_trial_cleanup");
        _=await SqlServerAdapter.ObserveNullabilityPermissions(target,targetTx,b.Snapshot,token);
    }
}
