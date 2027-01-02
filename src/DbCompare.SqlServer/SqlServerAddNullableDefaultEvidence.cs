using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A fresh observation of an independent ordinary table before or after a
// proposed column addition. Nothing here changes permissions or data.
internal static class SqlServerAddNullableDefaultEvidence
{
    internal sealed record Shape(int TableId,int SchemaId,string TableCreated,int SeedId,int? ColumnId,int? DefaultId,string? DefaultCreated,string? Definition);
    internal sealed record Bound(CatalogSnapshot Catalog,DropObservation Physical,SqlServerWideningStatistics.Observation Statistics,Shape Shape);
    internal sealed record Review(Bound Source,Bound Target,SqlServerAddNullableDefaultProposal Proposal,string Digest);
    internal static async Task<Bound?> Read(SqlConnection db,SqlTransaction tx,ObjectKey table,ObjectKey seed,ObjectKey column,ObjectKey constraint,bool present,CancellationToken token,bool additionalFill=false,Action<string>? diagnostic=null)
    {
        Bound? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        if(tx.Connection!=db||table.Kind!=ObjectKind.Table||table.Schema!="dbo"||seed.Kind!=ObjectKind.Column||column.Kind!=ObjectKind.Column||constraint.Kind!=ObjectKind.Constraint||
            new[]{seed,column,constraint}.Any(k=>k.Schema!=table.Schema||k.Parent!=table.Name)||seed.Name==column.Name)return Reject("scope");
        var observed=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(observed.Drop.Identity is null||!observed.Drop.DdlSafe||!observed.Drop.Objects.TryGetValue(table.Id,out var identity)||identity.Type!="U")return Reject("catalog_physical");
        var statistics=await SqlServerWideningStatistics.Read(db,tx,table,token,additionalFill&&present);
        if(!(additionalFill&&present?SqlServerAdditionalFillStatistics.Valid(statistics,table,column):SqlServerWideningStatistics.Empty(statistics,table))||statistics!.ObjectId!=identity.ObjectId)return Reject("statistics");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="""
SELECT t.object_id,s.schema_id,CONVERT(nvarchar(30),t.create_date,126),seed.column_id,n.column_id,d.object_id,CONVERT(nvarchar(30),d.create_date,126),d.definition
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.columns seed ON seed.object_id=t.object_id AND CONVERT(varbinary(512),seed.name)=CONVERT(varbinary(512),@seed)
LEFT JOIN sys.columns n ON n.object_id=t.object_id AND CONVERT(varbinary(512),n.name)=CONVERT(varbinary(512),@column)
LEFT JOIN sys.default_constraints d ON d.object_id=n.default_object_id AND d.parent_object_id=t.object_id AND d.parent_column_id=n.column_id
WHERE CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),@schema) AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),@table)
 AND USER_NAME(s.principal_id)=N'dbo' AND t.principal_id IS NULL AND seed.column_id=1 AND seed.default_object_id=0
 AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=t.object_id)=CASE WHEN @present=1 THEN 2 ELSE 1 END
 AND (SELECT COUNT(*) FROM sys.objects WHERE parent_object_id=t.object_id)=CASE WHEN @present=1 THEN 1 ELSE 0 END
 AND ((@present=1 AND n.column_id=2 AND d.is_system_named=0 AND CONVERT(varbinary(512),d.name)=CONVERT(varbinary(512),@constraint)) OR
      (@present=0 AND n.column_id IS NULL AND d.object_id IS NULL AND NOT EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=s.schema_id AND o.name=@constraint)))
 AND NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=t.object_id AND index_id>0)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x WHERE x.referencing_id IN(t.object_id,ISNULL(d.object_id,-1)) OR x.referenced_id IN(t.object_id,ISNULL(d.object_id,-1)) OR (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN(t.name,@constraint))))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms)
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND type IN('V','P','PC','FN','IF','TF','FS','FT','TR','TA'))
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE (p.class=1 AND p.major_id IN(t.object_id,ISNULL(d.object_id,-1))) OR(p.class=3 AND p.major_id=s.schema_id))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties e WHERE (e.class=1 AND e.major_id IN(t.object_id,ISNULL(d.object_id,-1))) OR(e.class=3 AND e.major_id=s.schema_id) OR(e.class=7 AND e.major_id=t.object_id));
""";
        foreach(var (name,value) in new[]{("@schema",table.Schema),("@table",table.Name),("@seed",seed.Name),("@column",column.Name),("@constraint",constraint.Name)})q.Parameters.Add(new SqlParameter(name,System.Data.SqlDbType.NVarChar,128){Value=value});
        q.Parameters.Add(new SqlParameter("@present",System.Data.SqlDbType.Bit){Value=present});
        await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token))return Reject("native_shape_missing");
        var shape=new Shape(r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3),r.IsDBNull(4)?null:r.GetInt32(4),r.IsDBNull(5)?null:r.GetInt32(5),r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:r.GetString(7));
        if(await r.ReadAsync(token)||shape.TableId!=identity.ObjectId||shape.SchemaId!=identity.SchemaId||string.IsNullOrWhiteSpace(shape.TableCreated)||shape.SeedId!=1||
            present&&(shape.ColumnId!=2||shape.DefaultId is not >0||string.IsNullOrWhiteSpace(shape.DefaultCreated)||string.IsNullOrWhiteSpace(shape.Definition))||
            !present&&(shape.ColumnId is not null||shape.DefaultId is not null||shape.DefaultCreated is not null||shape.Definition is not null))return Reject("native_shape");
        return new(observed.Snapshot,observed.Drop,statistics,shape);
    }
    internal static Review? Bind(Bound? source,Bound? target,ObjectKey column,ObjectKey constraint)
    {
        if(source is null||target is null||!source.Physical.DdlSafe||!target.Physical.DdlSafe||!SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity))return null;
        var proposal=SqlServerAddNullableDefaultProposal.Analyze(source.Catalog,target.Catalog,column,constraint);
        if(proposal is null||source.Shape.Definition!=System.Text.Json.Nodes.JsonNode.Parse(proposal.ExpectedSelected.Single(x=>x.Id==constraint.Id).Definition)?["definition"]?.GetValue<string>()||source.Shape.ColumnId!=2||source.Shape.DefaultId is not >0||target.Shape.ColumnId is not null||target.Shape.DefaultId is not null||
            !SqlServerWideningStatistics.Empty(source.Statistics,proposal.Table)||!SqlServerWideningStatistics.Empty(target.Statistics,proposal.Table)||
            source.Statistics.ObjectId!=source.Shape.TableId||target.Statistics.ObjectId!=target.Shape.TableId||
            !source.Physical.Objects.TryGetValue(proposal.Table.Id,out var a)||!target.Physical.Objects.TryGetValue(proposal.Table.Id,out var b)||a.ObjectId!=source.Shape.TableId||b.ObjectId!=target.Shape.TableId)return null;
        object Evidence(Bound side)=>new{Fingerprint=side.Catalog.Fingerprint,side.Physical.Identity,side.Physical.DdlSafe,Objects=side.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),side.Statistics,side.Shape};
        var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Source=Evidence(source),Target=Evidence(target),proposal.Column,proposal.Constraint,proposal.Sql,Expected=proposal.ExpectedTarget.Fingerprint}));
        return new(source,target,proposal,digest);
    }
    internal static bool MatchesBefore(Bound? reviewed,Bound? fresh,ObjectKey table,ObjectKey? additionalFillColumn=null)=>reviewed is not null&&fresh is not null&&reviewed.Catalog.Fingerprint==fresh.Catalog.Fingerprint&&reviewed.Shape==fresh.Shape&&
        SqlServerDropExport.SameObservation(reviewed.Physical,fresh.Physical)&&(additionalFillColumn is null?SqlServerWideningStatistics.SameEmptyTable(reviewed.Statistics,fresh.Statistics,table):
            SqlServerAdditionalFillStatistics.Same(reviewed.Statistics,fresh.Statistics,table,additionalFillColumn));
    internal static bool MatchesAfter(Review reviewed,Bound? source,Bound? writer)
    {
        var p=reviewed.Proposal;var prior=reviewed.Target;
        if(!MatchesBefore(reviewed.Source,source,p.Table)||writer is null||writer.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||
            !writer.Physical.DdlSafe||writer.Physical.Identity!=prior.Physical.Identity||writer.Physical.Objects.Count!=prior.Physical.Objects.Count||
            !SqlServerWideningStatistics.SameEmptyTable(prior.Statistics,writer.Statistics,p.Table)||
            writer.Shape.TableId!=prior.Shape.TableId||writer.Shape.SchemaId!=prior.Shape.SchemaId||writer.Shape.TableCreated!=prior.Shape.TableCreated||
            writer.Shape.SeedId!=prior.Shape.SeedId||writer.Shape.ColumnId!=2||writer.Shape.DefaultId is not >0||string.IsNullOrWhiteSpace(writer.Shape.DefaultCreated)||writer.Shape.Definition!=reviewed.Source.Shape.Definition)return false;
        return prior.Physical.Objects.All(x=>writer.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }

}
