using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using K=DbCompare.SqlServer.SqlServerSchemaCompositionGraph.Kind;

namespace DbCompare.SqlServer;

// Variable ordinary schema graph qualification. The earlier fixed seven-batch
// route is unchanged. Inventory, typed statements and native observations are
// distinct evidence; no public writer is admitted by this class.
internal static class SqlServerOrdinarySchemaComposition
{
    internal sealed record Command(K Kind,ObjectKey Key,string Sql);
    internal sealed record Proposal(ObjectKey Schema,string Owner,SqlServerSchemaCompositionGraph.Proposal Graph,
        ImmutableArray<Command> Commands,ImmutableArray<string> Absent,bool ExistingNamespace,string Digest)
    {
        internal bool CanApply=>false;
        internal ImmutableArray<ObjectKey> ExistingTables=>Graph.Nodes.Where(n=>n.Kind==K.Table&&!Absent.Contains(n.Key.Id)).Select(n=>n.Key).ToImmutableArray();
        internal string Script=>"-- Ordinary schema proposal (closed qualification); use a separately approved typed review.\n"+
            string.Join("\n",Commands.Select(c=>"-- "+c.Sql));
    }
    private static string? S(JsonNode? o,string k)=>o?[k]?.GetValue<string>();
    private static bool Safe(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=128&&
        !name.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
    private static string Q(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string Name(ObjectKey k)=>Q(k.Schema)+"."+Q(k.Parent??k.Name);
    internal static Proposal? Build(CatalogSnapshot source,CatalogSnapshot target,ObjectKey schema)
    {
        try
        {
            var item=source.Objects.SingleOrDefault(x=>x.Key==schema);
            var owner=item is null?null:S(JsonNode.Parse(item.Definition),"owner");
            if(!Safe(owner)||owner!.Equals("guest",StringComparison.OrdinalIgnoreCase)||owner.Equals("public",StringComparison.OrdinalIgnoreCase)||
               owner.Equals("dbo",StringComparison.OrdinalIgnoreCase)&&owner!="dbo"||
               schema.Name.Equals("dbo",StringComparison.OrdinalIgnoreCase)||schema.Name.Equals("sys",StringComparison.OrdinalIgnoreCase)||
               schema.Name.Equals("INFORMATION_SCHEMA",StringComparison.OrdinalIgnoreCase))return null;
            var existingNamespace=target.Objects.Any(o=>o.Key==schema);
            var graph=SqlServerSchemaCompositionGraph.BuildForOwner(source,target,schema,owner,existingNamespace);
            if(graph is null||graph.Nodes.Any(n=>!Safe(n.Key.Schema)||!Safe(n.Key.Name)||n.Key.Parent is not null&&!Safe(n.Key.Parent)))return null;
            var selected=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(graph.Nodes.Any(n=>!selected.TryGetValue(n.Key.Id,out var o)||ModelJson.Hash(o.Definition)!=n.DefinitionHash))return null;
            JsonObject Def(ObjectKey k)=>JsonNode.Parse(selected[k.Id].Definition)!.AsObject();
            var present=target.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            var absent=graph.Closure.Where(id=>!present.Contains(id)).ToImmutableArray();
            bool Missing(ObjectKey k)=>!present.Contains(k.Id);
            var commands=ImmutableArray.CreateBuilder<Command>();
            if(!existingNamespace)commands.Add(new(K.Schema,schema,"CREATE SCHEMA "+Q(schema.Name)+" AUTHORIZATION "+Q(owner)+";"));
            foreach(var t in graph.Nodes.Where(n=>n.Kind==K.Table&&Missing(n.Key)))
            {
                var cols=graph.Nodes.Where(n=>n.Kind==K.Column&&n.Key.Parent==t.Key.Name).OrderBy(n=>Def(n.Key)["ordinal"]!.GetValue<int>()).ToArray();
                if(cols.Length is <1 or >1024)return null;
                var sql=cols.Select(c=>Q(c.Key.Name)+" "+S(Def(c.Key),"typeName")+" "+(Def(c.Key)["is_nullable"]!.GetValue<bool>()?"NULL":"NOT NULL"));
                commands.Add(new(K.Table,t.Key,"CREATE TABLE "+Name(t.Key)+" ("+string.Join(", ",sql)+");"));
            }
            static string Columns(JsonObject j)
            {
                var keys=SqlServerConstraintExport.OrderedKeys(j)??throw new InvalidOperationException("missing index keys");
                return string.Join(", ",keys.Select(c=>Q(S(c,"name")!)+(c["is_descending_key"]!.GetValue<bool>()?" DESC":" ASC")));
            }
            foreach(var key in graph.Nodes.Where(n=>(n.Kind is K.PrimaryKey or K.UniqueConstraint)&&Missing(n.Key)))
            {
                var ix=graph.Nodes.Single(n=>n.Kind==K.BackingIndex&&n.Dependencies.Contains(key.Key.Id));
                commands.Add(new(key.Kind,key.Key,"ALTER TABLE "+Name(key.Key)+" ADD CONSTRAINT "+Q(key.Key.Name)+" "+
                    (key.Kind==K.PrimaryKey?"PRIMARY KEY":"UNIQUE")+" NONCLUSTERED ("+Columns(Def(ix.Key))+");"));
            }
            foreach(var ix in graph.Nodes.Where(n=>n.Kind==K.Index&&Missing(n.Key)))
            {
                var j=Def(ix.Key);
                commands.Add(new(K.Index,ix.Key,"CREATE "+(j["is_unique"]!.GetValue<bool>()?"UNIQUE ":"")+"NONCLUSTERED INDEX "+
                    Q(ix.Key.Name)+" ON "+Name(ix.Key)+" ("+Columns(j)+");"));
            }
            foreach(var fk in graph.Nodes.Where(n=>n.Kind==K.ForeignKey&&Missing(n.Key)))
            {
                var j=Def(fk.Key);var rs=S(j,"referenceSchema");var rt=S(j,"referenceTable");
                if(rs!=schema.Name||!Safe(rt)||j["fkColumns"] is not JsonArray pairs||pairs.Count==0)return null;
                var referred=pairs.Select(p=>S(p,"referenceColumn")!).ToArray();
                // The FK native grammar cannot select a named supporting index.
                // If another unique candidate has the same column set, native
                // binding is ambiguous; do not claim exact index equivalence.
                var candidates=graph.Nodes.Where(n=>(n.Kind is K.BackingIndex or K.Index)&&n.Key.Parent==rt)
                    .Where(n=>Def(n.Key)["is_unique"]!.GetValue<bool>())
                    .Where(n=>SqlServerConstraintExport.OrderedKeys(Def(n.Key)) is {} cols&&cols.Length==referred.Length&&
                        cols.Select(c=>S(c,"name")!).ToHashSet(StringComparer.Ordinal).SetEquals(referred)).ToArray();
                if(candidates.Length!=1||candidates[0].Key.Name!=S(j,"referenceIndex"))return null;
                commands.Add(new(K.ForeignKey,fk.Key,"ALTER TABLE "+Name(fk.Key)+" WITH CHECK ADD CONSTRAINT "+Q(fk.Key.Name)+
                    " FOREIGN KEY ("+string.Join(", ",pairs.Select(p=>Q(S(p,"parentColumn")!)))+") REFERENCES "+
                    Q(rs)+"."+Q(rt!)+" ("+string.Join(", ",referred.Select(Q))+") ON DELETE NO ACTION ON UPDATE NO ACTION;"));
            }
            var order=commands.ToImmutable();
            if(order.Length==0||order.Length!=graph.Nodes.Count(n=>n.Kind is not(K.Column or K.BackingIndex)&&Missing(n.Key)))return null;
            return new(schema,owner,graph,order,absent,existingNamespace,ModelJson.Hash(ModelJson.Serialize(new{graph.ReviewSha256,owner,Commands=order,absent,existingNamespace})));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException or NullReferenceException){return null;}
    }

    internal sealed record Owner(string Name,string Sid,int PrincipalId);
    internal sealed record RowWitness(ObjectKey Table,int Count,string Digest);
    internal sealed record Side(SqlServerSchemaCompositionObservation.Side Native,Owner Owner,string LoginSid,bool WriterAuthorized,
        ImmutableArray<RowWitness> ExistingRows);
    internal sealed record Draft(Proposal Proposal,Side Source,Side Target,CatalogSnapshot Expected,string ReviewSha256)
    {
        internal bool CanApply=>false;
    }
    private static bool Sid(string s)=>s.Length is >0 and <=170&&s.Length%2==0&&s.All(Uri.IsHexDigit);
    private static JsonNode? Principal(CatalogSnapshot snapshot,string owner)
    {
        var obj=snapshot.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Principal&&o.Key.Name=="database_principals");
        if(obj is null||JsonNode.Parse(obj.Definition) is not JsonArray list)return null;
        return list.SingleOrDefault(x=>S(x,"name")==owner);
    }
    // Exact native objects and index ownership independent of textual catalog.
    private static bool MatchesGraph(Proposal p,Side a,bool initialTarget=false)
    {
        var s=a.Native;var nodes=initialTarget?p.Graph.Nodes.Where(n=>!p.Absent.Contains(n.Key.Id)).ToImmutableArray():p.Graph.Nodes;
        if(s.SchemaId is not >0||!s.Physical.Objects.TryGetValue(p.Schema.Id,out var schema)||schema.Type!="SCHEMA"||schema.SchemaId!=s.SchemaId||
            s.Objects.Length!=nodes.Count(n=>n.Kind is K.Table or K.PrimaryKey or K.UniqueConstraint or K.ForeignKey)||
            s.Columns.Length!=nodes.Count(n=>n.Kind==K.Column)||s.Indexes.Length!=nodes.Count(n=>n.Kind is K.BackingIndex or K.Index)||
            s.Objects.Any(n=>n.ObjectId<=0)||s.Objects.Select(o=>o.ObjectId).Distinct().Count()!=s.Objects.Length||
            s.Columns.Any(c=>c.ColumnId<=0)||s.Columns.Select(c=>(c.ObjectId,c.ColumnId)).Distinct().Count()!=s.Columns.Length||
            s.Indexes.Any(i=>i.IndexId<=0)||s.Indexes.Select(i=>(i.ObjectId,i.IndexId)).Distinct().Count()!=s.Indexes.Length)return false;
        foreach(var t in nodes.Where(n=>n.Kind==K.Table))
        {
            var table=s.Objects.SingleOrDefault(x=>x.Name==t.Key.Name&&x.Type=="U"&&x.ParentObjectId==0);
            if(table is null||!s.Physical.Objects.TryGetValue(t.Key.Id,out var id)||id.Type!="U"||id.SchemaId!=s.SchemaId||id.ObjectId!=table.ObjectId)return false;
            foreach(var col in nodes.Where(n=>n.Kind==K.Column&&n.Key.Parent==t.Key.Name))
            {
                var c=s.Catalog.Objects.Single(x=>x.Key==col.Key);
                if(s.Columns.Count(x=>x.ObjectId==table.ObjectId&&x.Table==t.Key.Name&&x.Name==col.Key.Name&&x.ColumnId==JsonNode.Parse(c.Definition)!["ordinal"]!.GetValue<int>())!=1)return false;
            }
            foreach(var con in nodes.Where(n=>(n.Kind is K.PrimaryKey or K.UniqueConstraint or K.ForeignKey)&&n.Key.Parent==t.Key.Name))
            {
                var type=con.Kind switch{K.PrimaryKey=>"PK",K.UniqueConstraint=>"UQ",_=>"F"};
                if(s.Objects.Count(x=>x.ParentObjectId==table.ObjectId&&x.Name==con.Key.Name&&x.Type==type)!=1)return false;
            }
            foreach(var ix in nodes.Where(n=>(n.Kind is K.BackingIndex or K.Index)&&n.Key.Parent==t.Key.Name))
                if(s.Indexes.Count(x=>x.ObjectId==table.ObjectId&&x.Table==t.Key.Name&&x.Name==ix.Key.Name)!=1)return false;
        }
        return true;
    }
    internal static Draft? Bind(ObjectKey schema,Side source,Side target)
    {
        try
        {
            var a=source.Native;var b=target.Native;
            if(!a.OrdinaryReader||!b.OrdinaryReader||source.WriterAuthorized||target.WriterAuthorized||
               !a.Physical.DdlSafe||!b.Physical.DdlSafe||a.Physical.Identity is null||b.Physical.Identity is null||
               !SqlServerDropExport.Distinct(a.Physical.Identity,b.Physical.Identity)||a.SchemaId is not >0||
               !Sid(source.LoginSid)||!Sid(target.LoginSid)||
               !Sid(source.Owner.Sid)||!Sid(target.Owner.Sid)||source.Owner.PrincipalId<=0||target.Owner.PrincipalId<=0||
               source.LoginSid==source.Owner.Sid||target.LoginSid==target.Owner.Sid||
               source.Owner.Name!=target.Owner.Name)return null;
            var p=Build(a.Catalog,b.Catalog,schema);
            if(p is null||p.Owner!=source.Owner.Name||!MatchesGraph(p,source)||
               target.ExistingRows.IsDefault||!target.ExistingRows.Select(w=>w.Table).SequenceEqual(p.ExistingTables)||
               target.ExistingRows.Any(w=>w.Count is <0 or >4096||w.Digest.Length!=64)||
               p.ExistingNamespace!=b.SchemaId.HasValue||
               (p.ExistingNamespace?!MatchesGraph(p,target,true):
                !b.Objects.IsEmpty||!b.Columns.IsEmpty||!b.Indexes.IsEmpty||b.Physical.Objects.Values.Any(o=>o.Key.Schema.Equals(schema.Name,StringComparison.OrdinalIgnoreCase))))return null;
            var ap=Principal(a.Catalog,p.Owner);var bp=Principal(b.Catalog,p.Owner);
            if(ap is null||bp is null||!JsonNode.DeepEquals(ap,bp)||S(ap,"type_desc")!="SQL_USER"||S(ap,"authentication_type_desc")!="INSTANCE"||
                ap["is_fixed_role"]?.GetValue<bool>()!=false)return null;
            var ac=a.Catalog.CoverageLimits.Where(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal)).ToArray();
            var bc=b.Catalog.CoverageLimits.Where(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal)).ToArray();
            if(ac.Length!=1||!ac.SequenceEqual(bc))return null;
            var context=JsonNode.Parse(ac[0][SqlServerExtendedTableExport.ContextPrefix.Length..]);
            if(context?["compatibilityLevel"]?.GetValue<int>()!=160||context["serverDefaultFillFactor"]?.GetValue<int>()!=0||
                S(context,"defaultTableFilegroup")!="PRIMARY"||string.IsNullOrEmpty(S(context,"databaseCollation")))return null;
            // Coverage markers are projected only for the qualified newly
            // created tables when their exact source native marker is present;
            // other coverage differences are never ignored.
            var markers=p.Graph.Nodes.Where(n=>n.Kind==K.Table&&p.Absent.Contains(n.Key.Id)).Select(n=>SqlServerSimpleIndexApply.UniqueTableEvidence(n.Key))
                .Where(m=>a.Catalog.CoverageLimits.Contains(m)&&!b.Catalog.CoverageLimits.Contains(m));
            var added=a.Catalog.Objects.Where(o=>p.Absent.Contains(o.Id));
            var coverage=b.Catalog.CoverageLimits.Where(x=>x!=SqlServerEmptySchemaApply.Evidence(schema.Id)&&
                x!=SqlServerEmptySchemaApply.DboIndependenceEvidence(schema.Id)).Concat(markers);
            var expected=CatalogSnapshot.Create(Engine.SqlServer,b.Catalog.Objects.Concat(added),coverage);
            var digest=ModelJson.Hash(ModelJson.Serialize(new{p.Digest,Source=a.Physical.Identity,Target=b.Physical.Identity,
                SourceOwner=source.Owner,TargetOwner=target.Owner,SourceReader=source.LoginSid,TargetReader=target.LoginSid,
                SchemaId=a.SchemaId,a.Objects,a.Columns,a.Indexes,SourceNative=a.Physical.Objects.OrderBy(x=>x.Key).Select(x=>x.Value).ToArray(),
                TargetNative=b.Physical.Objects.OrderBy(x=>x.Key).Select(x=>x.Value).ToArray(),target.ExistingRows,Expected=expected.Fingerprint}));
            return new(p,source,target,expected,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or NullReferenceException){return null;}
    }
    internal static bool MatchesAfter(Draft d,Side? actual,ImmutableDictionary<string,DropPhysicalObject>? physicalBaseline=null)
    {
        try
        {
            if(actual is null||!actual.Native.Physical.DdlSafe||actual.Native.Physical.Identity!=d.Target.Native.Physical.Identity||
                actual.Owner!=d.Target.Owner||!actual.ExistingRows.SequenceEqual(d.Target.ExistingRows)||
                actual.Native.Catalog.Fingerprint!=d.Expected.Fingerprint||!MatchesGraph(d.Proposal,actual)||
                (physicalBaseline??d.Target.Native.Physical.Objects).Any(x=>!actual.Native.Physical.Objects.TryGetValue(x.Key,out var v)||x.Value!=v)||
                actual.Native.Physical.Objects.Any(x=>!d.Target.Native.Physical.Objects.ContainsKey(x.Key)&&!d.Proposal.Graph.Closure.Contains(x.Key)))return false;
            return true;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or NullReferenceException){return false;}
    }

    // All observations are read-only and transaction-bound. Independently
    // verify the intended native SQL user and namespace ownership in each DB;
    // no source/target SID equality is inferred across independent servers.
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,ObjectKey schema,string owner,bool present,CancellationToken token,ImmutableArray<ObjectKey> witnessTables=default)
    {
        if(!Safe(schema.Name)||!Safe(owner)||tx.Connection!=db)return null;
        try
        {
            var native=await SqlServerSchemaCompositionObservation.Read(db,tx,schema,token);
            if(native is null||native.Physical.Identity is null||!native.Physical.DdlSafe||(native.SchemaId.HasValue!=present))return null;
            await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
            q.CommandText="""
SELECT p.name,CONVERT(varchar(170),p.sid,2),p.principal_id,CONVERT(varchar(170),SUSER_SID(),2),
 CASE WHEN SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND SUSER_SNAME()=ORIGINAL_LOGIN()
  AND IS_SRVROLEMEMBER('sysadmin')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0
  AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1
  AND p.sid=SUSER_SID() AND USER_ID()=p.principal_id AND USER_NAME()=p.name
  AND EXISTS(SELECT 1 FROM sys.server_principals sp WHERE sp.sid=SUSER_SID() AND sp.type='S' AND sp.is_disabled=0)
  AND ((p.principal_id=1 AND p.name=N'dbo' AND EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=p.sid))
   OR (p.principal_id>4 AND p.name<>N'dbo' AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=0))
 THEN 1 ELSE 0 END
FROM sys.database_principals p
WHERE CONVERT(varbinary(256),p.name)=CONVERT(varbinary(256),@owner)
 AND p.type='S' AND p.authentication_type=1 AND p.is_fixed_role=0
 AND (p.principal_id=1 OR p.principal_id>4)
 AND XACT_STATE()=1 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND HAS_PERMS_BY_NAME('sys.schemas','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_key_columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.key_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.xml_schema_collections','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_principals','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND ((@present=0 AND NOT EXISTS(SELECT 1 FROM sys.schemas WHERE name=@schema))
 OR (@present=1 AND EXISTS(SELECT 1 FROM sys.schemas WHERE schema_id=@sid
    AND CONVERT(varbinary(256),name)=CONVERT(varbinary(256),@schema) AND principal_id=p.principal_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.database_principals WHERE default_schema_name=@schema)
 AND NOT EXISTS(SELECT 1 FROM sys.types WHERE schema_id=@sid)
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id=@sid)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p2 WHERE (p2.class=3 AND p2.major_id=@sid)
    OR (p2.class=1 AND EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=@sid AND o.object_id=p2.major_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties p2 WHERE (p2.class=3 AND p2.major_id=@sid)
    OR (p2.class=1 AND EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=@sid AND o.object_id=p2.major_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE schema_id=@sid
    OR PARSENAME(base_object_name,2)=@schema OR PARSENAME(base_object_name,1) IS NULL)
 AND NOT EXISTS(
    SELECT 1 FROM sys.foreign_keys fk JOIN sys.objects a ON a.object_id=fk.parent_object_id JOIN sys.objects b ON b.object_id=fk.referenced_object_id
    WHERE (a.schema_id=@sid AND b.schema_id<>@sid) OR (b.schema_id=@sid AND a.schema_id<>@sid))
 AND NOT EXISTS(
    SELECT 1 FROM sys.sql_expression_dependencies d LEFT JOIN sys.objects a ON a.object_id=d.referencing_id
    LEFT JOIN sys.objects b ON b.object_id=d.referenced_id
    WHERE ((a.schema_id=@sid) AND (b.schema_id IS NULL OR b.schema_id<>@sid
      OR d.referenced_database_name IS NOT NULL OR d.referenced_server_name IS NOT NULL))
      OR ((b.schema_id=@sid OR d.referenced_schema_name=@schema) AND (a.schema_id IS NULL OR a.schema_id<>@sid)));
""";
            q.Parameters.Add("@schema",SqlDbType.NVarChar,128).Value=schema.Name;
            q.Parameters.Add("@owner",SqlDbType.NVarChar,128).Value=owner;
            q.Parameters.Add("@present",SqlDbType.Bit).Value=present;
            q.Parameters.Add("@sid",SqlDbType.Int).Value=native.SchemaId??0;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
            var principal=new Owner(r.GetString(0),r.GetString(1),r.GetInt32(2));var login=r.GetString(3);var writer=r.GetInt32(4)==1;
            if(await r.ReadAsync(token)||await r.NextResultAsync(token)||!Sid(principal.Sid)||!Sid(login))return null;
            await r.DisposeAsync();
            var witnesses=ImmutableArray.CreateBuilder<RowWitness>();
            foreach(var key in witnessTables.IsDefault?ImmutableArray<ObjectKey>.Empty:witnessTables)
            {
                if(key.Kind!=ObjectKind.Table||key.Schema!=schema.Name||!Safe(key.Name)||
                    native.Catalog.Objects.SingleOrDefault(o=>o.Key==key&&o.Supported) is not {} table||
                    JsonNode.Parse(table.Definition)?["columns"] is not JsonArray cols||cols.Count==0)return null;
                var names=new List<string>();
                foreach(var c in cols)
                {
                    if(c is not JsonObject column||S(column,"name") is not {} name||!Safe(name)||
                       S(column,"typeName") is not {} type||!SqlServerSchemaCompositionDraft.ColumnShape(column,type))return null;
                    names.Add(name);
                }
                await using var values=db.CreateCommand();values.Transaction=tx;values.CommandTimeout=30;
                values.CommandText="SELECT TOP (4097) "+string.Join(", ",names.Select(Q))+" FROM "+Name(key)+";";
                var hashes=new List<string>();
                await using var rows=await values.ExecuteReaderAsync(token);
                while(await rows.ReadAsync(token))
                {
                    if(hashes.Count>=4096)return null;
                    var data=new long?[names.Count];
                    for(int i=0;i<data.Length;i++)
                    {
                        var v=rows.GetValue(i);
                        data[i]=v switch{DBNull=>null,byte n=>n,short n=>n,int n=>n,long n=>n,_=>throw new InvalidOperationException("non_integer_witness")};
                    }
                    hashes.Add(ModelJson.Hash(ModelJson.Serialize(data)));
                }
                witnesses.Add(new(key,hashes.Count,ModelJson.Hash(ModelJson.Serialize(hashes.Order(StringComparer.Ordinal).ToArray()))));
            }
            return new(native,principal,login,writer,witnesses.ToImmutable());
        }
        catch(SqlException e) when(e.Number is 207 or 208 or 229 or 297 or 300 or 1222 or 40515){token.ThrowIfCancellationRequested();return null;}
        catch(PlanBlockedException){token.ThrowIfCancellationRequested();return null;}
    }
    internal static bool Same(Side baseline,Side? actual,bool reader)
    {
        if(actual is null||baseline.Owner!=actual.Owner||baseline.Native.SchemaId!=actual.Native.SchemaId||
            baseline.Native.Catalog.Fingerprint!=actual.Native.Catalog.Fingerprint||!baseline.ExistingRows.SequenceEqual(actual.ExistingRows)||
            !SqlServerDropExport.SameObservation(baseline.Native.Physical,actual.Native.Physical)||
            !baseline.Native.Objects.SequenceEqual(actual.Native.Objects)||!baseline.Native.Columns.SequenceEqual(actual.Native.Columns)||
            !baseline.Native.Indexes.SequenceEqual(actual.Native.Indexes))return false;
        return !reader||(baseline.LoginSid==actual.LoginSid&&actual.Native.OrdinaryReader&&!actual.WriterAuthorized);
    }
    internal static async Task<Side?> ReadIndependent(string connection,ObjectKey schema,string owner,bool present,CancellationToken token,ImmutableArray<ObjectKey> witnessTables=default)
    {
        await using var db=new SqlConnection(new SqlConnectionStringBuilder(connection){Pooling=false}.ConnectionString);
        await db.OpenAsync(token);
        await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        var s=await Read(db,tx,schema,owner,present,token,witnessTables);
        await tx.CommitAsync(token);
        return s is {Native.OrdinaryReader:true,WriterAuthorized:false}?s:null;
    }

    internal static bool Boundary(Draft d,Side? actual,bool schemaExists)=>BoundaryFailure(d,actual,schemaExists) is null;
    internal static string? BoundaryFailure(Draft d,Side? actual,bool schemaExists,
        ImmutableDictionary<string,DropPhysicalObject>? physicalBaseline=null,string? acknowledgedParent=null)
    {
        if(actual is null)return "unavailable";
        if(!actual.WriterAuthorized||actual.Owner!=d.Target.Owner||actual.LoginSid!=d.Target.Owner.Sid||
            actual.LoginSid==d.Target.LoginSid)return "principal";
        if(actual.Native.Physical.Identity!=d.Target.Native.Physical.Identity||!actual.Native.Physical.DdlSafe)return "identity";
        if(actual.Native.SchemaId.HasValue!=schemaExists)return "namespace";
        if(!actual.ExistingRows.SequenceEqual(d.Target.ExistingRows))return "rows";
        var ids=d.Proposal.Absent.ToHashSet(StringComparer.Ordinal);
        var a=d.Target.Native.Catalog.Objects.Where(x=>!ids.Contains(x.Id)).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var b=actual.Native.Catalog.Objects.Where(x=>!ids.Contains(x.Id)).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(a.Count!=b.Count)return "catalog_count";
        foreach(var x in a)
        {
            if(!b.TryGetValue(x.Key,out var v))return "catalog_missing_"+x.Value.Key.Kind;
            if(x.Value.Definition!=v.Definition)return "catalog_definition_"+x.Value.Key.Kind;
            if(x.Value.Supported!=v.Supported||x.Value.UnsupportedReason!=v.UnsupportedReason)return "catalog_support_"+x.Value.Key.Kind;
            if(!x.Value.Dependencies.SequenceEqual(v.Dependencies))return "catalog_dependencies_"+x.Value.Key.Kind;
        }
        var originalPhysical=physicalBaseline??d.Target.Native.Physical.Objects;
        // Existing native identities (including child constraints, column and
        // index allocator identifiers) remain exact throughout the transaction.
        if(d.Target.Native.Objects.Any(o=>!actual.Native.Objects.Contains(o))||
            d.Target.Native.Columns.Any(o=>!actual.Native.Columns.Contains(o))||
            d.Target.Native.Indexes.Any(o=>!actual.Native.Indexes.Contains(o)))return "existing_native_members";
        foreach(var x in originalPhysical)
        {
            if(!actual.Native.Physical.Objects.TryGetValue(x.Key,out var v))return "physical_missing_"+x.Value.Key.Kind;
            if(v!=x.Value)
            {
                bool onlyDate=(v with {Modified=x.Value.Modified})==x.Value;
                // SQL Server 2022 advances the referenced table modify_date
                // when a selected trusted inbound FK is created. Accept this
                // single metadata effect only immediately after that exact FK,
                // never before, and never accept a decreasing date or new ID.
                if(onlyDate&&x.Key==acknowledgedParent&&x.Value.Key.Kind==ObjectKind.Table&&
                    d.Proposal.ExistingTables.Contains(x.Value.Key)&&!string.IsNullOrEmpty(v.Modified)&&
                    !string.IsNullOrEmpty(x.Value.Modified)&&string.CompareOrdinal(v.Modified,x.Value.Modified)>=0)continue;
                return onlyDate?"physical_modified_"+x.Value.Key.Kind:"physical_identity_"+x.Value.Key.Kind;
            }
        }
        return actual.Native.Physical.Objects.All(x=>d.Target.Native.Physical.Objects.ContainsKey(x.Key)||ids.Contains(x.Key))?null:"physical_extra";
    }
    internal static string? ExistingInboundParent(Proposal p,Command command)
    {
        if(command.Kind!=K.ForeignKey)return null;
        var node=p.Graph.Nodes.SingleOrDefault(n=>n.Kind==K.ForeignKey&&n.Key==command.Key);
        if(node is null)return null;
        // A partial existing child is already excluded by Build; only its
        // reviewed distinct referenced table can be an existing table here.
        var existing=p.ExistingTables.Where(t=>node.Dependencies.Contains(t.Id)&&t.Name!=command.Key.Parent).ToArray();
        return existing.Length==1?existing[0].Id:null;
    }
    internal sealed record Receipt(string State,string Code,int Acknowledged);
    // Internal qualification only. Review is generated by actual independent
    // native readers, and SQL is regenerated from the bound original graph.
    // There is no endpoint, generic Apply or authorization gate here.
    internal sealed class RecoveryReview
    {
        private int used;
        internal Draft Draft{get;}
        internal Side Restored{get;}
        internal string ReviewSha256{get;}
        internal RecoveryReview(Draft draft,Side restored)
        {
            Draft=draft;Restored=restored;
            ReviewSha256=ModelJson.Hash(ModelJson.Serialize(new{Scope="ordinary_sql_schema_recovery_v1",draft.ReviewSha256,
                restored.Native.Physical.Identity,restored.Native.SchemaId,RestoredFingerprint=restored.Native.Catalog.Fingerprint,
                restored.Owner,RestoredReader=restored.LoginSid,restored.Native.Objects,restored.Native.Columns,restored.Native.Indexes,restored.ExistingRows,
                Physical=restored.Native.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()}));
        }
        internal bool Consume()=>Interlocked.CompareExchange(ref used,1,0)==0;
    }
    internal static RecoveryReview? BindRecovery(Draft draft,Side restored)
    {
        if(!restored.Native.OrdinaryReader||restored.WriterAuthorized||!restored.Native.Physical.DdlSafe||
           restored.Owner.Name!=draft.Target.Owner.Name||restored.Owner.Sid!=draft.Target.Owner.Sid||
           restored.Native.Catalog.Fingerprint!=draft.Target.Native.Catalog.Fingerprint||
           !restored.ExistingRows.SequenceEqual(draft.Target.ExistingRows)||
           !SqlServerDropExport.Distinct(restored.Native.Physical.Identity,draft.Target.Native.Physical.Identity)||
           !SqlServerDropExport.Distinct(restored.Native.Physical.Identity,draft.Source.Native.Physical.Identity)||
           restored.Native.SchemaId.HasValue!=draft.Proposal.ExistingNamespace||
           (draft.Proposal.ExistingNamespace?!MatchesGraph(draft.Proposal,restored,true):
             !restored.Native.Objects.IsEmpty||!restored.Native.Columns.IsEmpty||!restored.Native.Indexes.IsEmpty))return null;
        return new(draft,restored);
    }
    internal static Task<Receipt> QualifyWithRecovery(RecoveryReview review,string confirmationHash,bool reviewed,bool backupConfirmed,
        bool maintenanceConfirmed,string sourceReader,string targetReader,string restoredReader,string writer,bool rollback,CancellationToken token)
    {
        if(!review.Consume()||confirmationHash!=review.ReviewSha256||!reviewed||!backupConfirmed||!maintenanceConfirmed||
            BindRecovery(review.Draft,review.Restored)?.ReviewSha256!=review.ReviewSha256)
            return Task.FromResult(new Receipt("rejected","ordinary_schema_approval_or_consumed",0));
        var d=review.Draft;
        return QualifyCore(d,sourceReader,targetReader,writer,rollback,token,async ct=>Same(review.Restored,
            await ReadIndependent(restoredReader,d.Proposal.Schema,d.Proposal.Owner,d.Proposal.ExistingNamespace,ct,d.Proposal.ExistingTables),true));
    }
    internal static Task<Receipt> Qualify(Draft d,string sourceReader,string targetReader,string writer,bool rollback,CancellationToken token)=>
        QualifyCore(d,sourceReader,targetReader,writer,rollback,token,null);
    private static async Task<Receipt> QualifyCore(Draft d,string sourceReader,string targetReader,string writer,bool rollback,CancellationToken token,
        Func<CancellationToken,Task<bool>>? restore)
    {
        var p=d.Proposal;var schema=p.Schema;var owner=p.Owner;
        if(Bind(schema,d.Source,d.Target) is not {} rebuilt||rebuilt.ReviewSha256!=d.ReviewSha256||
            !rebuilt.Proposal.Commands.SequenceEqual(p.Commands))return new("rejected","ordinary_schema_review",0);
        async Task<bool> OtherEndpoints(CancellationToken ct)=>Same(d.Source,await ReadIndependent(sourceReader,schema,owner,true,ct),true)&&
            (restore is null||await restore(ct));
        async Task<bool> OriginalTarget(CancellationToken ct)=>Same(d.Target,await ReadIndependent(targetReader,schema,owner,p.ExistingNamespace,ct,p.ExistingTables),true);
        int count=0;bool sent=false,commitStarted=false;string stage="preflight";
        var physicalBaseline=d.Target.Native.Physical.Objects;Side? committedBoundary=null;
        try
        {
            if(!await OtherEndpoints(token)||!await OriginalTarget(token))return new("rejected","ordinary_schema_stale",0);
            await using var db=new SqlConnection(new SqlConnectionStringBuilder(writer){Pooling=false}.ConnectionString);
            await db.OpenAsync(token);await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable,token);
            try
            {
                var before=await Read(db,tx,schema,owner,p.ExistingNamespace,token,p.ExistingTables);
                if(!Same(d.Target,before,false)||!Boundary(d,before,p.ExistingNamespace)||!await OtherEndpoints(token))
                    throw new PlanBlockedException("ordinary_schema_writer","Ordinary owner or reviewed identity changed.");
                foreach(var command in rebuilt.Proposal.Commands)
                {
                    stage="boundary_"+command.Kind;
                    if(BoundaryFailure(d,await Read(db,tx,schema,owner,p.ExistingNamespace||count>0,token,p.ExistingTables),p.ExistingNamespace||count>0,physicalBaseline) is not null||
                        (restore is not null&&!await OtherEndpoints(token)))
                        throw new PlanBlockedException("ordinary_schema_boundary","Reviewed scope changed.");
                    // Separate batches; never run a concatenated script or
                    // accept identifiers/SQL supplied by a caller.
                    await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=60;q.CommandText=command.Sql;
                    stage="dispatch_"+command.Kind;sent=true;await q.ExecuteNonQueryAsync(token);count++;
                    if(ExistingInboundParent(p,command) is {} parent)
                    {
                        stage="acknowledged_inbound_fk";
                        var observed=await Read(db,tx,schema,owner,true,token,p.ExistingTables);
                        if(BoundaryFailure(d,observed,true,physicalBaseline,parent) is {} inboundFailure)
                            throw new PlanBlockedException("ordinary_schema_inbound_boundary_"+inboundFailure,"Reviewed inbound FK changed other existing metadata.");
                        // Bind the engine's exact observed new version; later
                        // observations/commit must match this, not a wildcard.
                        physicalBaseline=physicalBaseline.SetItem(parent,observed!.Native.Physical.Objects[parent]);
                    }
                }
                stage="postcondition";
                var after=await Read(db,tx,schema,owner,true,token,p.ExistingTables);
                if(BoundaryFailure(d,after,true,physicalBaseline) is {} failed)throw new PlanBlockedException("ordinary_schema_post_boundary_"+failed,"New schema boundary differs.");
                if(after is null||after.Native.Catalog.Fingerprint!=d.Expected.Fingerprint)
                    throw new PlanBlockedException("ordinary_schema_post_catalog","New schema catalog differs.");
                if(!MatchesAfter(d,after,physicalBaseline))throw new PlanBlockedException("ordinary_schema_post_physical","New schema metadata differs from exact review.");
                if(!await OtherEndpoints(token))throw new PlanBlockedException("ordinary_schema_post_other","Other endpoints changed.");
                stage="new_rows";await VerifyEmpty(db,tx,p,token);
                committedBoundary=after;
                if(rollback)await tx.RollbackAsync(CancellationToken.None);
                else{commitStarted=true;await tx.CommitAsync(token);}
            }
            catch(Exception e)
            {
                var cause=e is PlanBlockedException block?block.Code:e is SqlException sql?"sql_"+sql.Number:e.GetType().Name;
                if(commitStarted)return new("unknown","ordinary_schema_commit_unconfirmed",count);
                try{await tx.RollbackAsync(CancellationToken.None);}catch{return new("unknown","ordinary_schema_rollback_unconfirmed",count);}
                using var verify=new CancellationTokenSource(TimeSpan.FromSeconds(90));
                if(!await OtherEndpoints(verify.Token)||!await OriginalTarget(verify.Token))return new("unknown","ordinary_schema_readback",count);
                // A failed operation may roll back safely, but that is never a
                // successful qualification trial. Preserve the distinction.
                return new(sent?"rolled_back":"rejected",sent?"ordinary_schema_failed_rollback_verified:"+stage+":"+cause:"ordinary_schema_preflight",count);
            }
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=deadline.Token;
            if(!await OtherEndpoints(ct))return new("unknown","ordinary_schema_source_readback",count);
            if(rollback)return await OriginalTarget(ct)?new("rolled_back","ordinary_schema_rollback_verified",count):new("unknown","ordinary_schema_rollback_readback",count);
            var committed=await ReadIndependent(targetReader,schema,owner,true,ct,p.ExistingTables);
            if(!MatchesAfter(d,committed,physicalBaseline)||committed!.LoginSid!=d.Target.LoginSid||committedBoundary is null||!Same(committedBoundary,committed,false))return new("unknown","ordinary_schema_commit_readback",count);
            await using var readDb=new SqlConnection(new SqlConnectionStringBuilder(targetReader){Pooling=false}.ConnectionString);await readDb.OpenAsync(ct);
            await using var readTx=(SqlTransaction)await readDb.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            if(!Same(committed,await Read(readDb,readTx,schema,owner,true,ct,p.ExistingTables),true))return new("unknown","ordinary_schema_commit_readback",count);
            await VerifyEmpty(readDb,readTx,p,ct);await readTx.CommitAsync(ct);
            return new("committed","ordinary_schema_commit_verified",count);
        }
        catch{return new(sent||commitStarted?"unknown":"rejected",sent||commitStarted?"ordinary_schema_completion_unconfirmed":"ordinary_schema_preflight",count);}
    }
    private static async Task VerifyEmpty(SqlConnection db,SqlTransaction tx,Proposal p,CancellationToken token)
    {
        foreach(var table in p.Graph.Nodes.Where(n=>n.Kind==K.Table&&p.Absent.Contains(n.Key.Id)))
        {
            await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
            q.CommandText="SELECT COUNT_BIG(*) FROM "+Name(table.Key)+";";
            if(await q.ExecuteScalarAsync(token) is not long count||count!=0)
                throw new PlanBlockedException("ordinary_schema_not_empty","New table is not empty.");
        }
    }
}
