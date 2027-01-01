using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Dormant, typed transaction contract. A stopped review can bind a scope,
// but cannot authorize a writer. Native scope/namespace and owner evidence
// still need independent validation; no change to the product gate.
internal static class SqlServerSchemaTableTransaction
{
    internal sealed record Scope(ExportPlan Plan,SqlServerSchemaTableApply.Draft Draft,
        CatalogSnapshot Source,CatalogSnapshot Before,CatalogSnapshot After,
        ImmutableArray<CatalogObject> Expected,ImmutableArray<string> AddedCoverage,
        DropObservation SourcePhysical,DropObservation BeforePhysical,string Collation,string TypedBody);
    private static readonly ConditionalWeakTable<ExportPlan,Scope> StoppedReviews=new();
    internal static Scope? For(ExportPlan plan)=>StoppedReviews.TryGetValue(plan,out var scope)?scope:null;

    internal static Scope? Bind(ExportPlan plan,ComparisonReport report,DropObservation? sourcePhysical,DropObservation? targetPhysical)
    {
        if(!SqlServerSchemaTableApply.IsGroupScope(plan)||report.Engine!=Engine.SqlServer||
           plan.SourceEndpoint is null||plan.TargetEndpoint is null||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
           plan.SourceEndpoint==plan.TargetEndpoint||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
           plan.DestructiveAllowed||!plan.DependenciesAllowed||plan.Requested.Length!=1||plan.Included.Length!=2||plan.AddedDependencies.Length!=1||
           plan.Changes.Any(c=>c.Action!=ChangeAction.Add||c.Risks.Contains(Risk.PossibleDataLoss))||
           sourcePhysical is not {DdlSafe:true,Identity:not null}||targetPhysical is not {DdlSafe:true,Identity:not null}||
           !SqlServerDropExport.Distinct(sourcePhysical.Identity,targetPhysical.Identity)||
           sourcePhysical.Identity.Database!=plan.SourceEndpoint.Database||targetPhysical.Identity.Database!=plan.TargetEndpoint.Database)return null;
        try
        {
            var table=plan.Changes.Single(c=>c.Key.Kind==ObjectKind.Table);
            var schema=plan.Changes.Single(c=>c.Key.Kind==ObjectKind.Schema);
            if(plan.Requested[0]!=table.Id||plan.AddedDependencies[0]!=schema.Id||
                !plan.Included.ToHashSet(StringComparer.Ordinal).SetEquals([schema.Id,table.Id])||
                !table.Dependencies.SequenceEqual([schema.Id])||!schema.Dependencies.IsEmpty||
                table.SelectionGranularity!=SqlServerSchemaTableApply.PreviewLabel)return null;
            var sourceTable=report.Source.Objects.SingleOrDefault(o=>o.Id==table.Id);
            if(sourceTable is null||SqlServerSchemaTableApply.CatalogDraft(report.Source,report.Target,sourceTable,sourcePhysical,targetPhysical) is not { } draft||
                draft.Schema!=schema.Key||draft.Table!=table.Key)return null;
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,[table.Id],true,false,plan.SourceEndpoint,plan.TargetEndpoint);
            var selected=Planning.CloseSelection(report,request);
            var stopped=SqlServerSchemaTableApply.Preview(draft,report,request,selected);
            if(stopped.PlanSha256!=plan.PlanSha256||stopped.Script!=plan.Script)return null;
            var expected=draft.Closure.Select(id=>report.Source.Objects.Single(o=>o.Id==id)).ToImmutableArray();
            if(expected.Any(o=>!o.Supported)||expected.Length!=draft.Columns.Length+2||
                report.Target.Objects.Any(o=>draft.Closure.Contains(o.Id)))return null;
            // A populated schema never gains an empty-schema marker. The
            // independently observed table marker is the only allowed delta.
            var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(draft.Table);
            if(!report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal)||
                report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)||
                report.Source.CoverageLimits.Contains(SqlServerEmptySchemaApply.Evidence(schema.Id),StringComparer.Ordinal)||
                report.Source.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboIndependenceEvidence(schema.Id),StringComparer.Ordinal))return null;
            var context=report.Source.CoverageLimits.Single(c=>c.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            var collation=JsonNode.Parse(context[SqlServerExtendedTableExport.ContextPrefix.Length..])?["databaseCollation"]?.GetValue<string>();
            if(string.IsNullOrEmpty(collation))return null;
            var after=CatalogSnapshot.Create(Engine.SqlServer,report.Target.Objects.Concat(expected),report.Target.CoverageLimits.Append(marker));
            // CREATE SCHEMA is a separate batch inside the same serializable
            // transaction. No COMMIT, authority, grants, rows or arbitrary SQL
            // are emitted by the typed body.
            const string settings="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n";
            return new(plan,draft,report.Source,report.Target,after,expected,[marker],sourcePhysical,targetPhysical,collation,settings+draft.Sql);
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or PlanBlockedException or System.Text.Json.JsonException or KeyNotFoundException){return null;}
    }
    internal static void RememberStoppedPlan(ExportPlan plan,ComparisonReport report,DropObservation? source,DropObservation? target)
    {
        if(Bind(plan,report,source,target) is { } scope)StoppedReviews.Add(plan,scope);
    }

    internal sealed record Namespace(string OwnerSid,int FilegroupId,int? SchemaId,int? TableId,string? Created);
    internal sealed record Bound(CatalogSnapshot Catalog,DropObservation Physical,Namespace Native,bool? Empty);
    internal static bool Valid(Scope scope,Bound? b,bool present,bool created=false)
    {
        if(b is null||b.Catalog.Engine!=Engine.SqlServer||b.Physical.Identity is null||!b.Physical.DdlSafe||
            string.IsNullOrWhiteSpace(b.Native.OwnerSid)||b.Native.FilegroupId<=0||b.Empty!=(created?true:null)||created&&!present)return false;
        var s=scope.Draft.Schema;var t=scope.Draft.Table;
        if(!present)return b.Native.SchemaId is null&&b.Native.TableId is null&&b.Native.Created is null&&
            !b.Physical.Objects.Values.Any(o=>o.Key.Schema.Equals(s.Name,StringComparison.OrdinalIgnoreCase));
        return b.Native.SchemaId is >0&&b.Native.TableId is >0&&!string.IsNullOrWhiteSpace(b.Native.Created)&&
            b.Physical.Objects.TryGetValue(s.Id,out var ps)&&ps.Type=="SCHEMA"&&ps.SchemaId==b.Native.SchemaId&&
            b.Physical.Objects.TryGetValue(t.Id,out var pt)&&pt.Type=="U"&&pt.SchemaId==b.Native.SchemaId&&pt.ObjectId==b.Native.TableId&&!string.IsNullOrWhiteSpace(pt.Modified)&&
            b.Physical.Objects.Values.Where(o=>o.Key.Schema.Equals(s.Name,StringComparison.OrdinalIgnoreCase)).Select(o=>o.Key.Id).ToHashSet(StringComparer.Ordinal).SetEquals([s.Id,t.Id]);
    }
    internal static bool MatchesBefore(Scope scope,Bound? actual,bool source)
    {
        var expected=source?scope.Source:scope.Before;var physical=source?scope.SourcePhysical:scope.BeforePhysical;
        return Valid(scope,actual,source)&&actual!.Catalog.Fingerprint==expected.Fingerprint&&SqlServerDropExport.SameObservation(physical,actual.Physical);
    }
    internal static bool SameSource(Scope scope,Bound before,Bound? after)=>
        MatchesBefore(scope,before,true)&&MatchesBefore(scope,after,true)&&before.Native==after!.Native;
    internal static bool MatchesAfter(Scope scope,Bound before,Bound? after)
    {
        if(!MatchesBefore(scope,before,false)||!Valid(scope,after,true,true)||after!.Catalog.Fingerprint!=scope.After.Fingerprint||
            after.Physical.Identity!=before.Physical.Identity||after.Native.OwnerSid!=before.Native.OwnerSid||after.Native.FilegroupId!=before.Native.FilegroupId||
            after.Physical.Objects.Count!=before.Physical.Objects.Count+2||
            before.Physical.Objects.Any(p=>!after.Physical.Objects.TryGetValue(p.Key,out var v)||v!=p.Value))return false;
        return !before.Physical.Objects.Values.Any(v=>v.SchemaId==after.Native.SchemaId||
            v.ObjectId>0&&v.ObjectId==after.Native.TableId);
    }

    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql,Scope? scope=null)
    {
        var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;q.CommandText=sql;
        if(scope is not null)
        {
            q.Parameters.Add("@schema",SqlDbType.NVarChar,128).Value=scope.Draft.Schema.Name;
            q.Parameters.Add("@table",SqlDbType.NVarChar,128).Value=scope.Draft.Table.Name;
            q.Parameters.Add("@collation",SqlDbType.NVarChar,128).Value=scope.Collation;
            q.Parameters.Add("@columns",SqlDbType.Int).Value=scope.Draft.Columns.Length;
        }
        return q;
    }
    // Separate from the existing partial observer: all these independent
    // observations must succeed. They remain unqualified until native tests.
    internal static async Task<Bound?> Read(SqlConnection db,SqlTransaction tx,Scope scope,bool present,bool created,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||created&&!present)return null;
        var obs=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(!obs.Drop.DdlSafe||obs.Drop.Identity is null)return null;
        string ownerSid;int filegroupId;
        await using(var q=Query(db,tx,"""
SELECT CONVERT(varchar(170),p.sid,2),f.data_space_id
FROM sys.database_principals p JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
CROSS JOIN sys.filegroups f
WHERE p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN(2,3,4)
 AND d.compatibility_level=160 AND CONVERT(varbinary(256),d.collation_name)=CONVERT(varbinary(256),@collation)
 AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.schemas','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.database_principals','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.xml_schema_collections','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.database_principals WHERE default_schema_name=@schema)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_schema_name=@schema)
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE PARSENAME(base_object_name,2)=@schema OR PARSENAME(base_object_name,1) IS NULL);
""",scope))
        await using(var r=await q.ExecuteReaderAsync(token))
        {
            if(!await r.ReadAsync(token)||r.IsDBNull(0))return null;ownerSid=r.GetString(0);filegroupId=r.GetInt32(1);if(await r.ReadAsync(token))return null;
        }
        int? schemaId=null,tableId=null;string? createdAt=null;
        if(present)
        {
            await using var q=Query(db,tx,"""
SELECT s.schema_id,t.object_id,CONVERT(nvarchar(30),t.create_date,126)
FROM sys.schemas s JOIN sys.tables t ON t.schema_id=s.schema_id
JOIN sys.indexes i ON i.object_id=t.object_id AND i.index_id=0 AND i.type=0
JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
WHERE s.name=@schema AND t.name=@table
 AND CONVERT(varbinary(256),s.name)=CONVERT(varbinary(256),@schema)
 AND CONVERT(varbinary(256),t.name)=CONVERT(varbinary(256),@table)
 AND s.principal_id=1 AND t.principal_id IS NULL AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND (SELECT COUNT_BIG(*) FROM sys.objects WHERE schema_id=s.schema_id)=1
 AND (SELECT COUNT_BIG(*) FROM sys.columns WHERE object_id=t.object_id)=@columns
 AND (SELECT COUNT_BIG(*) FROM sys.indexes WHERE object_id=t.object_id)=1
 AND (SELECT COUNT_BIG(*) FROM sys.partitions WHERE object_id=t.object_id AND index_id=0)=1
 AND NOT EXISTS(SELECT 1 FROM sys.partitions WHERE object_id=t.object_id AND data_compression<>0)
 AND NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=t.object_id AND (user_type_id<>system_type_id OR is_identity<>0 OR is_computed<>0 OR default_object_id<>0 OR rule_object_id<>0))
 AND NOT EXISTS(SELECT 1 FROM sys.stats WHERE object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies WHERE referencing_id=t.object_id OR referenced_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.types WHERE schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE (class=3 AND major_id=s.schema_id) OR (class=1 AND major_id=t.object_id))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE (class=3 AND major_id=s.schema_id) OR (class=1 AND major_id=t.object_id));
""",scope);
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||r.IsDBNull(2))return null;schemaId=r.GetInt32(0);tableId=r.GetInt32(1);createdAt=r.GetString(2);if(await r.ReadAsync(token))return null;
        }
        else
        {
            await using var q=Query(db,tx,"SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM sys.schemas WHERE name=@schema) THEN 1 ELSE 0 END;",scope);
            if(await q.ExecuteScalarAsync(token) is not int absent||absent!=1)return null;
        }
        bool? empty=null;
        if(created)
        {
            static string Q(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
            await using var q=Query(db,tx,"SELECT COUNT_BIG(*) FROM "+Q(scope.Draft.Schema.Name)+"."+Q(scope.Draft.Table.Name)+";");
            if(await q.ExecuteScalarAsync(token) is not long count||count!=0)return null;
            empty=true;
        }
        var bound=new Bound(obs.Snapshot,obs.Drop,new(ownerSid,filegroupId,schemaId,tableId,createdAt),empty);
        return Valid(scope,bound,present,created)?bound:null;
    }

    // Native review capture is separate from the stopped plan attachment.
    // No evidence from the partial observer may be substituted for this pair.
    internal sealed record Review(Scope Scope,Bound Source,Bound Before);
    internal static Review? MakeReview(Scope scope,Bound? source,Bound? before)=>
        MatchesBefore(scope,source,true)&&MatchesBefore(scope,before,false)?new(scope,source!,before!):null;
    internal static bool SameReview(Review review,Bound? source,Bound? before)=>
        MakeReview(review.Scope,source,before) is not null&&
        SameSource(review.Scope,review.Source,source)&&review.Before.Native==before!.Native;
    internal static string ReviewDigest(Review review)
    {
        object Side(Bound b)=>new{Fingerprint=b.Catalog.Fingerprint,b.Physical.Identity,b.Native,
            b.Physical.DdlSafe,Objects=b.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()};
        return ModelJson.Hash(ModelJson.Serialize(new{review.Scope.Plan.PlanSha256,
            Expected=review.Scope.After.Fingerprint,Sql=ModelJson.Hash(review.Scope.TypedBody),
            Source=Side(review.Source),Target=Side(review.Before)}));
    }
    internal static async Task<Review?> CaptureReview(Scope scope,string source,string target,CancellationToken token)
    {
        async Task<Bound?> Side(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var result=await Read(db,tx,scope,present,false,token);await tx.CommitAsync(token);return result;
        }
        return MakeReview(scope,await Side(source,true),await Side(target,false));
    }

    internal sealed class Witness
    {
        internal readonly Scope Scope;
        internal readonly Bound Source,Before;
        internal readonly SqlConnection Writer;
        internal readonly SqlTransaction WriterTx;
        internal Witness(Scope scope,Bound source,Bound before,SqlConnection writer,SqlTransaction writerTx)
        {Scope=scope;Source=source;Before=before;Writer=writer;WriterTx=writerTx;}
    }
    private static async Task RequireExistingOwnerWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("schema_table_transaction","Active serializable writer required");
        await using var q=Query(db,tx,"""
SELECT CASE WHEN XACT_STATE()=1 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND USER_NAME()=N'dbo' AND USER_ID()=1
 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND SUSER_SNAME()=ORIGINAL_LOGIN()
 AND IS_SRVROLEMEMBER('sysadmin')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0
 AND EXISTS(SELECT 1 FROM sys.server_principals loginp WHERE loginp.sid=SUSER_SID() AND loginp.type='S' AND loginp.is_disabled=0)
 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=1
 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1
 AND EXISTS(SELECT 1 FROM sys.database_principals p JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
   WHERE p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0 AND d.owner_sid=SUSER_SID())
 THEN 1 ELSE 0 END;
""");
        if(await q.ExecuteScalarAsync(token) is not int ok||ok!=1)
            throw new PlanBlockedException("schema_table_owner","Separate writer must already be the authenticated database owner with CREATE SCHEMA and CREATE TABLE rights; no rights granted");
    }
    internal static async Task<Witness> VerifyBefore(Review review,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        var scope=review.Scope;
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("schema_table_transaction","Distinct active reader and writer required");
        await RequireExistingOwnerWriter(writer,writerTx,token);
        var left=await Read(source,sourceTx,scope,true,false,token);var before=await Read(writer,writerTx,scope,false,false,token);
        if(!SameReview(review,left,before))
            throw new PlanBlockedException("schema_table_precondition","Exact reviewed schema, table, catalog or namespace evidence unavailable");
        return new(scope,left!,before!,writer,writerTx);
    }
    internal static async Task VerifyAfter(Scope scope,Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!ReferenceEquals(witness.Scope,scope)||!ReferenceEquals(witness.Writer,writer)||!ReferenceEquals(witness.WriterTx,writerTx)||
            !ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("schema_table_transaction","Exact reviewed writer transaction witness required");
        await RequireExistingOwnerWriter(writer,writerTx,token);
        var left=await Read(source,sourceTx,scope,true,false,token);var after=await Read(writer,writerTx,scope,true,true,token);
        if(!SameSource(scope,witness.Source,left)||!MatchesAfter(scope,witness.Before,after))
            throw new PlanBlockedException("schema_table_postcondition","Expected empty schema/table closure, catalog or unselected objects differ");
    }
}
