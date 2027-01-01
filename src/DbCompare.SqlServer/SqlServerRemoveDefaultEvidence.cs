using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

internal static class SqlServerRemoveDefaultEvidence
{
    internal sealed record Absence(ObjectKey Constraint,ObjectKey Column,int SchemaId,int TableId,string TableCreated,int ColumnId);
    internal sealed record Bound(CatalogSnapshot Catalog,DropObservation Physical,SqlServerWideningStatistics.Observation Statistics,ExistingDefaultEvidence? Present,Absence? Absent);
    internal sealed record Review(Bound Source,Bound Target,RemoveDefaultProposal Proposal,string Digest);
    private static ObjectKey TableFor(ObjectKey constraint)=>new(ObjectKind.Table,constraint.Schema,constraint.Parent!);

    // Absence is positive catalog evidence on the existing table/column, not
    // an interpretation of a missing DEFAULT row. Require the same dependency,
    // permission and feature exclusions as the proven replacement observer.
    private static async Task<Absence?> ReadAbsent(SqlConnection db,SqlTransaction tx,ObjectKey constraint,ObjectKey column,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="""
SELECT s.schema_id,t.object_id,CONVERT(nvarchar(30),t.create_date,126),c.column_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
WHERE CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),@schema)
 AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),@table)
 AND CONVERT(varbinary(512),c.name)=CONVERT(varbinary(512),@column)
 AND USER_NAME(s.principal_id)=N'dbo' AND t.principal_id IS NULL AND c.column_id=1 AND c.default_object_id=0 AND c.rule_object_id=0
 AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=t.object_id)=1
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE parent_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=s.schema_id AND o.name=@constraint)
 AND NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=t.object_id AND index_id>0)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x WHERE x.referencing_id=t.object_id OR x.referenced_id=t.object_id OR
     (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN (t.name,@constraint))))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms)
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND parent_object_id=0 AND type NOT IN ('U','D'))
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND type IN ('V','P','PC','FN','IF','TF','FS','FT','TR','TA'))
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE (p.class=1 AND p.major_id=t.object_id) OR (p.class=3 AND p.major_id=s.schema_id))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties e WHERE (e.class=1 AND e.major_id=t.object_id) OR (e.class=3 AND e.major_id=s.schema_id) OR (e.class=7 AND e.major_id=t.object_id));
""";
        foreach(var (name,value) in new[]{("@schema",constraint.Schema),("@table",constraint.Parent!),("@column",column.Name),("@constraint",constraint.Name)})
            q.Parameters.Add(new SqlParameter(name,System.Data.SqlDbType.NVarChar,128){Value=value});
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token))return null;
        var result=new Absence(constraint,column,r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3));
        return await r.ReadAsync(token)?null:result;
    }
    internal static async Task<Bound?> Read(SqlConnection db,SqlTransaction tx,ObjectKey constraint,ObjectKey column,bool present,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||constraint.Kind!=ObjectKind.Constraint||constraint.Parent is null||
            column.Kind!=ObjectKind.Column||column.Schema!=constraint.Schema||column.Parent!=constraint.Parent)return null;
        var table=TableFor(constraint);
        var state=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token,present?constraint:null);
        if(!state.Drop.DdlSafe||state.Drop.Identity is null)return null;
        var stats=await SqlServerWideningStatistics.Read(db,tx,table,token);
        if(!SqlServerWideningStatistics.Empty(stats,table))return null;
        var absent=present?null:await ReadAbsent(db,tx,constraint,column,token);
        if(present?state.DefaultEvidence is null:absent is null)return null;
        return new(state.Snapshot,state.Drop,stats!,state.DefaultEvidence,absent);
    }
    private static bool Physical(Bound b,ObjectKey table,int id,int schema)=>
        b.Physical.Identity is not null&&b.Physical.DdlSafe&&id>0&&schema>0&&SqlServerWideningStatistics.Empty(b.Statistics,table)&&b.Statistics.ObjectId==id&&
        b.Physical.Objects.TryGetValue(table.Id,out var row)&&row.ObjectId==id&&row.SchemaId==schema&&row.Type=="U"&&!string.IsNullOrWhiteSpace(row.Modified);
    private static bool ValidPresent(Bound b,RemoveDefaultProposal p)=>b.Present is { } e&&b.Absent is null&&
        e.Constraint==p.Constraint&&e.Column==p.Column&&e.ColumnId==1&&e.ConstraintId>0&&e.Owner=="dbo"&&e.Definition==p.Definition&&
        !string.IsNullOrWhiteSpace(e.TableCreated)&&!string.IsNullOrWhiteSpace(e.ConstraintCreated)&&e.MetadataVisible&&e.DependenciesAbsent&&e.UnpreservedMetadataAbsent&&
        Physical(b,p.Table,e.TableId,e.SchemaId);
    private static bool ValidAbsent(Bound b,RemoveDefaultProposal p)=>b.Absent is { } e&&b.Present is null&&
        e.Constraint==p.Constraint&&e.Column==p.Column&&e.ColumnId==1&&!string.IsNullOrWhiteSpace(e.TableCreated)&&Physical(b,p.Table,e.TableId,e.SchemaId);
    internal static Review? Bind(Bound? source,Bound? target,ObjectKey constraint)
    {
        if(source is null||target is null||!SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity))return null;
        var p=SqlServerExistingDefaultReview.AnalyzeRemoval(source.Catalog,target.Catalog,constraint);
        if(p is null||!ValidAbsent(source,p)||!ValidPresent(target,p))return null;
        object Side(Bound b)=>new{Fingerprint=b.Catalog.Fingerprint,b.Physical.Identity,b.Physical.DdlSafe,
            Objects=b.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),b.Statistics,b.Present,b.Absent};
        var digest=p.ValueType==RemoveDefaultValueType.Int32
            ?ModelJson.Hash(ModelJson.Serialize(new{Version=2,Source=Side(source),Target=Side(target),p.Constraint,p.Column,p.Sql,p.ValueType,Expected=p.ExpectedTarget.Fingerprint}))
            :ModelJson.Hash(ModelJson.Serialize(new{Version=1,Source=Side(source),Target=Side(target),p.Constraint,p.Column,p.Sql,Expected=p.ExpectedTarget.Fingerprint}));
        return new(source,target,p,digest);
    }
    internal static bool Same(Bound reviewed,Bound? fresh,ObjectKey table)=>fresh is not null&&
        reviewed.Catalog.Fingerprint==fresh.Catalog.Fingerprint&&reviewed.Present==fresh.Present&&reviewed.Absent==fresh.Absent&&
        SqlServerDropExport.SameObservation(reviewed.Physical,fresh.Physical)&&SqlServerWideningStatistics.SameEmptyTable(reviewed.Statistics,fresh.Statistics,table);
    internal static bool MatchesBefore(Review review,Bound? source,Bound? target)=>Same(review.Source,source,review.Proposal.Table)&&Same(review.Target,target,review.Proposal.Table);
    internal static bool MatchesAfter(Review review,Bound? source,Bound? target)
    {
        var p=review.Proposal;var prior=review.Target;
        if(!Same(review.Source,source,p.Table)||target is null||target.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||!ValidAbsent(target,p)||
            target.Absent is not { } now||prior.Present is not { } before||now.TableId!=before.TableId||now.SchemaId!=before.SchemaId||
            now.TableCreated!=before.TableCreated||now.ColumnId!=before.ColumnId||
            prior.Physical.Identity!=target.Physical.Identity||prior.Physical.Objects.Count!=target.Physical.Objects.Count||
            !SqlServerWideningStatistics.SameEmptyTable(prior.Statistics,target.Statistics,p.Table))return false;
        return prior.Physical.Objects.All(x=>target.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
}
