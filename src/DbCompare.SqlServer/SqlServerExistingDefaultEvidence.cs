using System.Text.Json;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A separate review fingerprint avoids changing the coverage contract and
// postconditions of unrelated DDL classes. This is observation, not an apply
// capability: it is never trusted without fresh in-transaction revalidation.
internal sealed record ExistingDefaultEvidence(ObjectKey Constraint,ObjectKey Column,int SchemaId,int TableId,
    string TableCreated,int ColumnId,int ConstraintId,string ConstraintCreated,string Definition,string Owner,
    bool MetadataVisible,bool DependenciesAbsent,bool UnpreservedMetadataAbsent);
internal sealed record ExistingDefaultReviewEvidence(string SourceFingerprint,string TargetFingerprint,
    DropObservation SourcePhysical,DropObservation TargetPhysical,ExistingDefaultEvidence Source,ExistingDefaultEvidence Target)
{
    internal string Fingerprint=>ModelJson.Hash(JsonSerializer.Serialize(new {
        SourceFingerprint,TargetFingerprint,SourceIdentity=SourcePhysical.Identity,TargetIdentity=TargetPhysical.Identity,
        SourcePhysical.DdlSafe,TargetDdlSafe=TargetPhysical.DdlSafe,
        SourceTable=SourcePhysical.Objects.GetValueOrDefault(new ObjectKey(ObjectKind.Table,Source.Constraint.Schema,Source.Constraint.Parent!).Id),
        TargetTable=TargetPhysical.Objects.GetValueOrDefault(new ObjectKey(ObjectKind.Table,Target.Constraint.Schema,Target.Constraint.Parent!).Id),Source,Target
    },ModelJson.Options));
}

internal static class SqlServerExistingDefaultEvidence
{
    // Extremely narrow: one column and one named DEFAULT, dbo ownership,
    // no modules or synonyms anywhere, no table dependencies, ACLs or extended
    // properties. Unknown/external consumers still require separate review.
    // No evidence is emitted if the relevant catalog visibility is incomplete.
    internal static async Task<ExistingDefaultEvidence?> Read(SqlConnection db,SqlTransaction tx,ObjectKey key,CancellationToken token)
    {
        if(key.Kind!=ObjectKind.Constraint||key.Parent is null)return null;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="""
SELECT s.schema_id,t.object_id,CONVERT(nvarchar(30),t.create_date,126),c.column_id,
       d.object_id,CONVERT(nvarchar(30),d.create_date,126),d.definition,c.name,USER_NAME(s.principal_id)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.default_constraints d ON d.parent_object_id=t.object_id
JOIN sys.columns c ON c.object_id=t.object_id AND c.column_id=d.parent_column_id AND c.default_object_id=d.object_id
WHERE CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),@schema)
 AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),@table)
 AND CONVERT(varbinary(512),d.name)=CONVERT(varbinary(512),@constraint)
 AND USER_NAME(s.principal_id)=N'dbo' AND t.principal_id IS NULL AND d.is_system_named=0
 AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=t.object_id)=1
 AND (SELECT COUNT(*) FROM sys.objects WHERE parent_object_id=t.object_id)=1
 AND NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=t.object_id AND index_id>0)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x WHERE x.referencing_id IN (t.object_id,d.object_id) OR x.referenced_id IN (t.object_id,d.object_id) OR
     (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN (t.name,d.name))))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms)
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND parent_object_id=0 AND type NOT IN ('U','D'))
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND type IN ('V','P','PC','FN','IF','TF','FS','FT','TR','TA'))
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE (p.class=1 AND p.major_id IN (t.object_id,d.object_id)) OR (p.class=3 AND p.major_id=s.schema_id))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties e WHERE (e.class=1 AND e.major_id IN (t.object_id,d.object_id)) OR (e.class=3 AND e.major_id=s.schema_id) OR (e.class=7 AND e.major_id=t.object_id));
""";
        q.Parameters.AddWithValue("@schema",key.Schema);q.Parameters.AddWithValue("@table",key.Parent);q.Parameters.AddWithValue("@constraint",key.Name);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token))return null;
        var column=new ObjectKey(ObjectKind.Column,key.Schema,r.GetString(7),key.Parent);
        var evidence=new ExistingDefaultEvidence(key,column,r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3),r.GetInt32(4),r.GetString(5),r.GetString(6),r.GetString(8),true,true,true);
        return await r.ReadAsync(token)?null:evidence;
    }

    internal static bool Matches(ExistingDefaultReviewEvidence? evidence,CatalogSnapshot source,CatalogSnapshot target,
        ObjectKey constraint,ObjectKey column,string newDefinition,string oldDefinition)
    {
        if(evidence is null||evidence.SourceFingerprint!=source.Fingerprint||evidence.TargetFingerprint!=target.Fingerprint||
            !evidence.SourcePhysical.DdlSafe||!evidence.TargetPhysical.DdlSafe||
            !SqlServerDropExport.Distinct(evidence.SourcePhysical.Identity,evidence.TargetPhysical.Identity))return false;
        static bool Side(ExistingDefaultEvidence e,DropObservation physical,ObjectKey key,ObjectKey col,string definition)
        {
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
            return e.Constraint==key&&e.Column==col&&e.SchemaId>0&&e.TableId>0&&e.ColumnId==1&&e.ConstraintId>0&&
                !string.IsNullOrWhiteSpace(e.TableCreated)&&!string.IsNullOrWhiteSpace(e.ConstraintCreated)&&e.Definition==definition&&e.Owner=="dbo"&&e.MetadataVisible&&e.DependenciesAbsent&&e.UnpreservedMetadataAbsent&&
                physical.Objects.TryGetValue(table.Id,out var observed)&&observed.Type=="U"&&observed.ObjectId==e.TableId&&observed.SchemaId==e.SchemaId&&
                !string.IsNullOrWhiteSpace(observed.Modified);
        }
        return Side(evidence.Source,evidence.SourcePhysical,constraint,column,newDefinition)&&
            Side(evidence.Target,evidence.TargetPhysical,constraint,column,oldDefinition);
    }
}
