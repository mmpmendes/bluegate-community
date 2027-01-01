using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Diagnostic only. No planner, preview, route or writer consumes this type.
internal static class SqlServerSchemaCompositionObservation
{
    internal sealed record NativeObject(string Name,string Type,int ObjectId,int ParentObjectId);
    internal sealed record NativeColumn(string Table,int ObjectId,string Name,int ColumnId);
    internal sealed record NativeIndex(string Table,int ObjectId,string Name,int IndexId);
    internal sealed record Side(CatalogSnapshot Catalog,DropObservation Physical,int? SchemaId,string? OwnerSid,
        ImmutableArray<NativeObject> Objects,ImmutableArray<NativeColumn> Columns,ImmutableArray<NativeIndex> Indexes,string? DboSid,string? LoginSid=null,bool OrdinaryReader=false)
    {
        // None of the observed counts establishes complete namespace, dependency,
        // object-level visibility, concurrency safety, or write authority.
        internal bool CompleteScope=>false;
    }
    internal sealed record Draft(SqlServerSchemaCompositionGraph.Proposal Graph,Side Source,Side Target,
        CatalogSnapshot HypotheticalTarget,string ReviewSha256)
    {
        internal bool NativeQualified=>false;
        internal bool CompleteScope=>false;
    }

    // Only SELECT statements, on the caller's connection and transaction. The
    // existing adapter checks its own catalog visibility and physical identity.
    // These observations cannot establish schema/dependency completeness.
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,ObjectKey schema,CancellationToken token)
    {
        if(tx.Connection!=db||schema.Kind!=ObjectKind.Schema||schema.Parent is not null||schema.Name!=schema.Schema||string.IsNullOrWhiteSpace(schema.Name))return null;
        try
        {
            var catalog=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
            if(catalog.Drop.Identity is null||!catalog.Drop.DdlSafe)return null;
            await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
            q.CommandText="""
SELECT s.schema_id,CASE WHEN p.name=N'dbo' THEN CONVERT(varchar(170),p.sid,2) END,
 (SELECT CONVERT(varchar(170),ownerp.sid,2) FROM sys.database_principals ownerp JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=ownerp.sid WHERE ownerp.principal_id=1 AND ownerp.name=N'dbo' AND ownerp.type='S' AND ownerp.is_fixed_role=0),
 CONVERT(varchar(170),SUSER_SID(),2),
 CASE WHEN SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND SUSER_SNAME()=ORIGINAL_LOGIN()
  AND IS_SRVROLEMEMBER('sysadmin')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0
  AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=0
  AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER ANY SCHEMA')=0
  AND USER_NAME() NOT IN(N'dbo',N'guest') THEN 1 ELSE 0 END
FROM (SELECT 1 AS n) seed LEFT JOIN sys.schemas s ON s.name=@schema
LEFT JOIN sys.database_principals p ON p.principal_id=s.principal_id;
SELECT o.name,RTRIM(o.type),o.object_id,o.parent_object_id
FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id WHERE s.name=@schema ORDER BY o.object_id;
SELECT t.name,t.object_id,c.name,c.column_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
WHERE s.name=@schema ORDER BY t.object_id,c.column_id;
SELECT t.name,t.object_id,i.name,i.index_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.indexes i ON i.object_id=t.object_id
WHERE s.name=@schema AND i.index_id>0 ORDER BY t.object_id,i.index_id;
""";
            q.Parameters.Add("@schema",SqlDbType.NVarChar,128).Value=schema.Name;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token))return null;
            int? schemaId=r.IsDBNull(0)?null:r.GetInt32(0);string? owner=r.IsDBNull(1)?null:r.GetString(1);string? dboSid=r.IsDBNull(2)?null:r.GetString(2);
            string? loginSid=r.IsDBNull(3)?null:r.GetString(3);bool ordinaryReader=!r.IsDBNull(4)&&r.GetInt32(4)==1;
            if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return null;
            var objects=ImmutableArray.CreateBuilder<NativeObject>();
            while(await r.ReadAsync(token))
            {
                if(Enumerable.Range(0,4).Any(r.IsDBNull)||objects.Count>=1024)return null;
                objects.Add(new(r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3)));
            }
            if(!await r.NextResultAsync(token))return null;
            var columns=ImmutableArray.CreateBuilder<NativeColumn>();
            while(await r.ReadAsync(token))
            {
                if(Enumerable.Range(0,4).Any(r.IsDBNull)||columns.Count>=2048)return null;
                columns.Add(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3)));
            }
            if(!await r.NextResultAsync(token))return null;
            var indexes=ImmutableArray.CreateBuilder<NativeIndex>();
            while(await r.ReadAsync(token))
            {
                if(Enumerable.Range(0,4).Any(r.IsDBNull)||indexes.Count>=1024)return null;
                indexes.Add(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3)));
            }
            if(await r.NextResultAsync(token))return null;
            return new(catalog.Snapshot,catalog.Drop,schemaId,owner,objects.ToImmutable(),columns.ToImmutable(),indexes.ToImmutable(),dboSid,loginSid,ordinaryReader);
        }
        catch(SqlException e) when(e.Number is 207 or 208 or 229 or 297 or 300 or 1222 or 40515){token.ThrowIfCancellationRequested();return null;}
        catch(PlanBlockedException){token.ThrowIfCancellationRequested();return null;}
    }

    // Closed postcondition verifier for a rollback-only native trial. It does not
    // grant completeness or admission, issue SQL writes, or authorize Apply.
    internal static bool MatchesHypotheticalTarget(Draft draft,Side? actual)
    {
        if(actual is null||actual.Physical.Identity!=draft.Target.Physical.Identity||!actual.Physical.DdlSafe||
            !draft.Target.Physical.DdlSafe||actual.Catalog.Fingerprint!=draft.HypotheticalTarget.Fingerprint||
            actual.SchemaId is not >0||actual.DboSid!=draft.Target.DboSid||actual.OwnerSid!=draft.Target.DboSid||
            actual.Objects.Length!=draft.Source.Objects.Length||actual.Columns.Length!=draft.Source.Columns.Length||
            actual.Indexes.Length!=draft.Source.Indexes.Length||actual.Objects.Any(o=>o.ObjectId<=0)||
            actual.Objects.Select(o=>o.ObjectId).Distinct().Count()!=actual.Objects.Length)return false;
        var names=draft.Graph.Nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Table).Select(n=>n.Key.Name).ToArray();
        var schema=draft.Graph.Nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Schema).Key;
        if(!actual.Physical.Objects.TryGetValue(schema.Id,out var sp)||sp.Type!="SCHEMA"||sp.SchemaId!=actual.SchemaId||
            !draft.Target.Physical.Objects.All(kv=>actual.Physical.Objects.TryGetValue(kv.Key,out var value)&&value==kv.Value)||
            actual.Physical.Objects.Any(kv=>!draft.Target.Physical.Objects.ContainsKey(kv.Key)&&!draft.Graph.Closure.Contains(kv.Key)))return false;
        foreach(var name in names)
        {
            var old=draft.Source.Objects.SingleOrDefault(o=>o.Name==name&&o.Type=="U"&&o.ParentObjectId==0);
            var cur=actual.Objects.Where(o=>o.Name==name&&o.Type=="U"&&o.ParentObjectId==0).ToArray();
            var key=new ObjectKey(ObjectKind.Table,schema.Name,name);
            if(old is null||cur.Length!=1||!actual.Physical.Objects.TryGetValue(key.Id,out var native)||
                native.Type!="U"||native.ObjectId!=cur[0].ObjectId||native.SchemaId!=actual.SchemaId)return false;
            var expectedChildren=draft.Source.Objects.Where(o=>o.ParentObjectId==old.ObjectId).Select(o=>(o.Name,o.Type)).Order().ToArray();
            var observedChildren=actual.Objects.Where(o=>o.ParentObjectId==cur[0].ObjectId).Select(o=>(o.Name,o.Type)).Order().ToArray();
            if(!expectedChildren.SequenceEqual(observedChildren)||
                !draft.Source.Columns.Where(c=>c.ObjectId==old.ObjectId).Select(c=>(c.Name,c.ColumnId)).Order().SequenceEqual(
                    actual.Columns.Where(c=>c.ObjectId==cur[0].ObjectId&&c.Table==name).Select(c=>(c.Name,c.ColumnId)).Order())||
                !draft.Source.Indexes.Where(x=>x.ObjectId==old.ObjectId).Select(x=>x.Name).Order(StringComparer.Ordinal).SequenceEqual(
                    actual.Indexes.Where(x=>x.ObjectId==cur[0].ObjectId&&x.Table==name&&x.IndexId>0).Select(x=>x.Name).Order(StringComparer.Ordinal))||
                actual.Indexes.Where(x=>x.ObjectId==cur[0].ObjectId).Select(x=>x.IndexId).Distinct().Count()!=actual.Indexes.Count(x=>x.ObjectId==cur[0].ObjectId))return false;
        }
        return true;
    }

    private static bool ValidSid(string? sid)=>!string.IsNullOrWhiteSpace(sid)&&sid.Length%2==0&&sid.All(Uri.IsHexDigit);

    internal static Draft? Bind(ObjectKey schema,Side source,Side target)
    {
        try
        {
            if(source.Physical.Identity is null||target.Physical.Identity is null||!source.Physical.DdlSafe||!target.Physical.DdlSafe||
                !SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity)||
                source.SchemaId is not >0||!ValidSid(source.OwnerSid)||source.OwnerSid!=source.DboSid||!ValidSid(target.DboSid)||target.SchemaId is not null||target.OwnerSid is not null||
                !target.Objects.IsEmpty||!target.Columns.IsEmpty||!target.Indexes.IsEmpty||
                target.Physical.Objects.Values.Any(o=>string.Equals(o.Key.Schema,schema.Name,StringComparison.OrdinalIgnoreCase)))return null;
            var graph=SqlServerSchemaCompositionGraph.Build(source.Catalog,target.Catalog,schema);
            if(graph is null)return null;
            var nodes=graph.Nodes;
            if(nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Table)!=2||
                nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Column)!=4||
                nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.PrimaryKey)!=1||
                nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.UniqueConstraint)!=1||
                nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.BackingIndex)!=2||
                nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Index)!=1||
                nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.ForeignKey)!=1)return null;
            var tables=nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Table).ToArray();
            if(!source.Physical.Objects.TryGetValue(schema.Id,out var sp)||sp.SchemaId!=source.SchemaId||sp.Type!="SCHEMA")return null;
            if(source.Objects.Length!=5||source.Columns.Length!=4||source.Indexes.Length!=3||
                source.Objects.Select(x=>x.ObjectId).Distinct().Count()!=5||source.Objects.Any(x=>x.ObjectId<=0)||
                source.Columns.Any(x=>x.ColumnId<=0)||source.Indexes.Any(x=>x.IndexId<=0))return null;
            foreach(var t in tables)
            {
                var native=source.Objects.SingleOrDefault(o=>o.Type=="U"&&o.Name==t.Key.Name&&o.ParentObjectId==0);
                if(native is null||!source.Physical.Objects.TryGetValue(t.Key.Id,out var phys)||phys.SchemaId!=source.SchemaId||phys.ObjectId!=native.ObjectId||phys.Type!="U")return null;
                var cs=nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Column&&n.Key.Parent==t.Key.Name).ToArray();
                if(cs.Length!=2||source.Columns.Count(c=>c.ObjectId==native.ObjectId&&c.Table==t.Key.Name)!=2||
                    cs.Any(c=>source.Columns.Count(x=>x.ObjectId==native.ObjectId&&x.Table==t.Key.Name&&x.Name==c.Key.Name&&x.ColumnId==JsonNode.Parse(source.Catalog.Objects.Single(o=>o.Id==c.Key.Id).Definition)!["ordinal"]!.GetValue<int>())!=1)||
                    source.Columns.Where(c=>c.ObjectId==native.ObjectId).Select(c=>c.ColumnId).Distinct().Count()!=2)return null;
            }
            foreach(var n in nodes.Where(n=>n.Kind is SqlServerSchemaCompositionGraph.Kind.PrimaryKey or SqlServerSchemaCompositionGraph.Kind.UniqueConstraint or SqlServerSchemaCompositionGraph.Kind.ForeignKey))
            {
                var parent=source.Objects.Single(o=>o.Type=="U"&&o.Name==n.Key.Parent);
                var type=n.Kind switch {SqlServerSchemaCompositionGraph.Kind.PrimaryKey=>"PK",SqlServerSchemaCompositionGraph.Kind.UniqueConstraint=>"UQ",_=>"F"};
                if(source.Objects.Count(o=>o.Type==type&&o.Name==n.Key.Name&&o.ParentObjectId==parent.ObjectId)!=1)return null;
            }
            foreach(var n in nodes.Where(n=>n.Kind is SqlServerSchemaCompositionGraph.Kind.BackingIndex or SqlServerSchemaCompositionGraph.Kind.Index))
            {
                var parent=source.Objects.Single(o=>o.Type=="U"&&o.Name==n.Key.Parent);
                if(source.Indexes.Count(i=>i.Name==n.Key.Name&&i.Table==n.Key.Parent&&i.ObjectId==parent.ObjectId)!=1)return null;
            }
            if(source.Indexes.Select(i=>(i.ObjectId,i.IndexId)).Distinct().Count()!=3)return null;
            // Exactly the observed ordinary reference: one parent PK and UQ on
            // different non-null int columns, one child nullable int FK to the
            // PK and one child index on that FK column. No other shapes inferred.
            var pk=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.PrimaryKey);
            var uq=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.UniqueConstraint);
            var fk=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.ForeignKey);
            var ix=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Index);
            if(pk.Key.Parent!=uq.Key.Parent||fk.Key.Parent==pk.Key.Parent||ix.Key.Parent!=fk.Key.Parent||
                !fk.Dependencies.Contains(pk.Key.Id)||pk.Dependencies.Length!=2||uq.Dependencies.Length!=2||ix.Dependencies.Length!=2)return null;
            var parentColumns=nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Column&&n.Key.Parent==pk.Key.Parent).ToArray();
            var childColumns=nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Column&&n.Key.Parent==fk.Key.Parent).ToArray();
            if(parentColumns.Length!=2||childColumns.Length!=2||
                parentColumns.Count(c=>pk.Dependencies.Contains(c.Key.Id))!=1||parentColumns.Count(c=>uq.Dependencies.Contains(c.Key.Id))!=1||
                parentColumns.Any(c=>pk.Dependencies.Contains(c.Key.Id)&&uq.Dependencies.Contains(c.Key.Id))||
                childColumns.Count(c=>ix.Dependencies.Contains(c.Key.Id)&&fk.Dependencies.Contains(c.Key.Id))!=1)return null;
            foreach(var c in parentColumns.Concat(childColumns))
            {
                var obj=source.Catalog.Objects.Single(o=>o.Id==c.Key.Id);var json=JsonNode.Parse(obj.Definition);
                if(json?["typeName"]?.GetValue<string>()!="int"||json["is_nullable"] is not JsonValue v||!v.TryGetValue<bool>(out var nullable)||
                    nullable!=(c.Key.Parent==fk.Key.Parent&&ix.Dependencies.Contains(c.Key.Id)))return null;
            }
            var selected=source.Catalog.Objects.Where(o=>graph.Closure.Contains(o.Id)).ToArray();
            if(selected.Length!=graph.Closure.Length)return null;
            // Hypothesis only: logical objects plus the untouched target catalog.
            // Coverage limits are not promoted or asserted to be complete.
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Catalog.Objects.Concat(selected),target.Catalog.CoverageLimits);
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Graph=graph.ReviewSha256,SourceIdentity=source.Physical.Identity,TargetIdentity=target.Physical.Identity,
                source.SchemaId,source.OwnerSid,source.DboSid,TargetDboSid=target.DboSid,SourceReader=source.LoginSid,TargetReader=target.LoginSid,source.OrdinaryReader,TargetOrdinaryReader=target.OrdinaryReader,source.Objects,source.Columns,source.Indexes,
                SourcePhysical=source.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),
                TargetPhysical=target.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),
                Target=target.Catalog.Fingerprint,HypotheticalTarget=expected.Fingerprint}));
            return new(graph,source,target,expected,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException or NullReferenceException){return null;}
    }
}
