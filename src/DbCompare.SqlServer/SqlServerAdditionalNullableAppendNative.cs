using System.Collections.Immutable;
using System.Data;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using P=DbCompare.SqlServer.SqlServerAdditionalNullableAppend;
using static DbCompare.SqlServer.SqlServerAppendNullableColumns;

namespace DbCompare.SqlServer;

// Closed native additional-suffix executor. Only the explicit native test
// driver calls it; finite append and public apply gates are not modified.
internal static class SqlServerAdditionalNullableAppendNative
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Scope(P.Proposal Proposal,CatalogSnapshot Source,CatalogSnapshot Target,DropObservation SourcePhysical,DropObservation TargetPhysical);
    internal sealed record Observation(Side Side,ImmutableArray<A.NativeMetadata> Added,RowWitness Rows,ImmutableArray<ImmutableArray<byte[]?>> Values);
    internal sealed record Review(Scope Scope,P.Bound Bound,Observation Source,Observation Target);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx,Observation before)
    {
        internal Review Review{get;}=review;
        internal SqlConnection Writer{get;}=writer;
        internal SqlTransaction Transaction{get;}=tx;
        internal Observation Before{get;}=before;
        internal bool Dispatched{get;set;}
        internal Observation? After{get;set;}
    }
    private static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    private static void Need(bool b,string code){if(!b)throw new PlanBlockedException(code,"Exact additional nullable append native proof unavailable.");}
    private static string NativeDigest(NativeTable t)=>ModelJson.Hash(ModelJson.Serialize(t));

    internal static Scope? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,DropObservation? left,DropObservation? right)
    {
        if(left is not {DdlSafe:true,Identity:not null}||right is not {DdlSafe:true,Identity:not null}||!SqlServerDropExport.Distinct(left.Identity,right.Identity)||
            P.Project(source,target,table,selection) is not {} proposal)return null;
        // First native scope selects the complete missing suffix. No
        // unselected additional source columns can escape observation.
        if(source.Objects.Count(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Schema&&o.Key.Parent==table.Name)!=proposal.Old.Length+proposal.Added.Length)return null;
        return new(proposal,source,target,left,right);
    }

    internal static async Task<Side?> ReadGraph(SqlConnection db,SqlTransaction tx,ObjectKey table,CatalogSnapshot expected,CancellationToken token)
    {
        if(tx.Connection!=db)return null;
        var catalog=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(!catalog.Drop.DdlSafe||catalog.Drop.Identity is null)return null;
        if(catalog.Snapshot.Fingerprint!=expected.Fingerprint)return null;
        await using var q=Query(db,tx,"""
DECLARE @oid int=(SELECT object_id FROM sys.tables WHERE schema_id=SCHEMA_ID(N'dbo') AND CONVERT(varbinary(256),name)=CONVERT(varbinary(256),@table));
SELECT t.object_id,t.schema_id,CONVERT(varchar(30),t.create_date,126),t.max_column_id_used,f.data_space_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
 JOIN sys.database_principals p ON p.principal_id=s.principal_id JOIN sys.databases db ON db.database_id=DB_ID() AND db.owner_sid=p.sid
 JOIN sys.indexes h ON h.object_id=t.object_id AND h.index_id=0 AND h.type=0
 JOIN sys.filegroups f ON f.data_space_id=h.data_space_id
WHERE t.object_id=@oid AND t.principal_id IS NULL AND p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN(2,3,4)
 AND db.compatibility_level=160 AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.identity_columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.index_columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.key_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.default_constraints','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.check_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=@oid OR referenced_object_id=@oid)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions a WHERE (a.class=3 AND a.major_id=t.schema_id) OR (a.class=1 AND
   (a.major_id=@oid OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@oid AND o.object_id=a.major_id))))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties a WHERE (a.class=3 AND a.major_id=t.schema_id) OR (a.class IN(1,7) AND
   (a.major_id=@oid OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@oid AND o.object_id=a.major_id))))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE PARSENAME(base_object_name,1) IS NULL OR
   (PARSENAME(base_object_name,1)=@table AND (PARSENAME(base_object_name,2) IS NULL OR PARSENAME(base_object_name,2)=N'dbo')))
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x
   WHERE (x.referencing_id IN(SELECT object_id FROM sys.objects WHERE object_id=@oid OR parent_object_id=@oid)
    OR x.referenced_id IN(SELECT object_id FROM sys.objects WHERE object_id=@oid OR parent_object_id=@oid)
    OR (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name=@table) AND
     (x.referenced_schema_name IS NULL OR x.referenced_schema_name=N'dbo')))
   AND NOT(x.referenced_id=@oid AND EXISTS(SELECT 1 FROM sys.check_constraints k WHERE k.object_id=x.referencing_id AND k.parent_object_id=@oid)));
SELECT c.column_id,c.name,CONVERT(int,c.system_type_id),c.user_type_id,CONVERT(int,c.max_length),CONVERT(int,c.precision),
 CONVERT(int,c.scale),c.collation_name,c.is_nullable,c.is_identity,c.default_object_id,CONVERT(bigint,i.seed_value),
 CONVERT(bigint,i.increment_value),CONVERT(varchar(40),i.last_value),i.is_not_for_replication
FROM sys.columns c LEFT JOIN sys.identity_columns i ON i.object_id=c.object_id AND i.column_id=c.column_id
WHERE c.object_id=@oid ORDER BY c.column_id;
SELECT o.object_id,o.name,RTRIM(o.type),o.parent_object_id,CONVERT(varchar(30),o.create_date,126),CONVERT(varchar(30),o.modify_date,126),
 COALESCE(d.parent_column_id,k.parent_column_id),kc.unique_index_id
FROM sys.objects o LEFT JOIN sys.default_constraints d ON d.object_id=o.object_id
 LEFT JOIN sys.check_constraints k ON k.object_id=o.object_id LEFT JOIN sys.key_constraints kc ON kc.object_id=o.object_id
WHERE o.parent_object_id=@oid ORDER BY o.object_id;
SELECT index_id,name,CONVERT(int,type),is_unique,is_primary_key,is_unique_constraint,data_space_id FROM sys.indexes WHERE object_id=@oid ORDER BY index_id;
SELECT index_id,partition_number,partition_id,hobt_id,CONVERT(int,data_compression) FROM sys.partitions WHERE object_id=@oid ORDER BY index_id,partition_number;
SELECT index_id,column_id,CONVERT(int,key_ordinal),is_descending_key,is_included_column,CONVERT(int,partition_ordinal)
FROM sys.index_columns WHERE object_id=@oid AND index_id>0 ORDER BY index_id,index_column_id;
SELECT stats_id,name,user_created,auto_created,no_recompute,is_incremental FROM sys.stats WHERE object_id=@oid ORDER BY stats_id;
""");
        q.Parameters.Add("@table",SqlDbType.NVarChar,128).Value=table.Name;
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
        var id=r.GetInt32(0);var schema=r.GetInt32(1);var created=r.GetString(2);var high=r.GetInt32(3);var fg=r.GetInt32(4);
        if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return null;
        var cols=ImmutableArray.CreateBuilder<NativeColumn>();
        while(await r.ReadAsync(token))
        {
            if(cols.Count>=1024||Enumerable.Range(0,11).Where(i=>i!=7).Any(r.IsDBNull))return null;
            cols.Add(new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetInt32(6),
                r.IsDBNull(7)?null:r.GetString(7),r.GetBoolean(8),r.GetBoolean(9),r.GetInt32(10),r.IsDBNull(11)?null:r.GetInt64(11),
                r.IsDBNull(12)?null:r.GetInt64(12),r.IsDBNull(13)?null:r.GetString(13),r.IsDBNull(14)?null:r.GetBoolean(14)));
        }
        if(!await r.NextResultAsync(token))return null;
        var children=ImmutableArray.CreateBuilder<NativeChild>();
        while(await r.ReadAsync(token))
        {
            if(children.Count>=512||Enumerable.Range(0,6).Any(r.IsDBNull))return null;
            children.Add(new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt32(6),r.IsDBNull(7)?null:r.GetInt32(7)));
        }
        if(!await r.NextResultAsync(token))return null;
        var indexes=ImmutableArray.CreateBuilder<NativeIndex>();
        while(await r.ReadAsync(token))
        {
            if(indexes.Count>=257||Enumerable.Range(0,7).Where(i=>i!=1).Any(r.IsDBNull))return null;
            indexes.Add(new(r.GetInt32(0),r.IsDBNull(1)?null:r.GetString(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),r.GetInt32(6)));
        }
        if(!await r.NextResultAsync(token))return null;
        var partitions=ImmutableArray.CreateBuilder<NativePartition>();
        while(await r.ReadAsync(token))
        {
            if(partitions.Count>=257||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
            partitions.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt64(2),r.GetInt64(3),r.GetInt32(4)));
        }
        if(!await r.NextResultAsync(token))return null;
        var keys=ImmutableArray.CreateBuilder<NativeKey>();
        while(await r.ReadAsync(token))
        {
            if(keys.Count>=8192||Enumerable.Range(0,6).Any(r.IsDBNull))return null;
            keys.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetInt32(5)));
        }
        if(!await r.NextResultAsync(token))return null;
        var stats=ImmutableArray.CreateBuilder<NativeStats>();
        while(await r.ReadAsync(token))
        {
            if(stats.Count>=257||Enumerable.Range(0,6).Any(r.IsDBNull))return null;
            stats.Add(new(r.GetInt32(0),r.GetString(1),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5)));
        }
        if(await r.NextResultAsync(token))return null;
        var native=new NativeTable(id,schema,created,high,fg,cols.ToImmutable(),children.ToImmutable(),indexes.ToImmutable(),partitions.ToImmutable(),keys.ToImmutable(),stats.ToImmutable());
        var side=new Side(catalog.Snapshot,catalog.Drop,native);
        return side;
    }

    private static async Task Writer(SqlConnection db,SqlTransaction tx,ObjectKey table,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("append_nullable_transaction","Active serializable writer required.");
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1"+
            " AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@name,'OBJECT','ALTER')=1"+
            " AND HAS_PERMS_BY_NAME(@name,'OBJECT','SELECT')=1 THEN 1 ELSE 0 END;");
        q.Parameters.Add("@name",SqlDbType.NVarChar,517).Value=Q(table.Schema)+"."+Q(table.Name);
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)
            throw new PlanBlockedException("append_nullable_writer","Existing ordinary ALTER and SELECT privileges plus complete metadata required.");
    }

    private static async Task<ImmutableArray<A.NativeMetadata>> Metadata(SqlConnection db,SqlTransaction tx,Scope scope,Side side,CancellationToken ct)
    {
        var p=scope.Proposal;var result=ImmutableArray.CreateBuilder<A.NativeMetadata>();
        await using var q=Query(db,tx,"SELECT c.column_id,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage')) FROM sys.columns c WHERE c.object_id=@id AND c.column_id>@old ORDER BY c.column_id");
        q.Parameters.Add("@id",SqlDbType.Int).Value=side.Native.Id;q.Parameters.Add("@old",SqlDbType.Int).Value=p.Old.Length;
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            int i=result.Count;if(i>=p.Added.Length||r.GetInt32(0)!=p.Added[i].Ordinal)return default;
            var c=side.Native.Columns[p.Old.Length+i];
            if(c.Id!=p.Added[i].Ordinal||c.Name!=p.Added[i].Key.Name||c.Identity||c.DefaultId!=0||c.IdentitySeed is not null||c.IdentityIncrement is not null||c.IdentityLast is not null||c.NotForReplication is not null)return default;
            result.Add(new(16,c.Id,c.SystemType,c.UserType,c.Bytes,c.Precision,c.Scale,c.Nullable,c.Collation,r.IsDBNull(1)?null:r.GetInt32(1)));
        }
        return result.Count==p.Added.Length?result.ToImmutable():default;
    }
    private static bool Graph(Scope scope,Side side,CatalogSnapshot expected,bool full)
    {
        var p=scope.Proposal;var n=side.Native;int count=p.Old.Length+(full?p.Added.Length:0);
        if(n.MaxColumnId!=count||n.Columns.Length!=count||!n.Columns.Select(c=>c.Id).SequenceEqual(Enumerable.Range(1,count)))return false;
        if(!full)return GraphMatches(p.Table,side,expected,p.Old,p.OldComponents);
        // Validate the actual complete count/ordinal above and every added
        // native metadata separately. Reuse the old graph verifier on the
        // explicit old-prefix view only; no projected prefix is full proof.
        var prefix=side with{Native=n with{Columns=n.Columns.Take(p.Old.Length).ToImmutableArray(),MaxColumnId=p.Old.Length}};
        return GraphMatches(p.Table,prefix,expected,p.Old,p.OldComponents);
    }
    private static async Task<(RowWitness Witness,ImmutableArray<ImmutableArray<byte[]?>> Values)> Rows(SqlConnection db,SqlTransaction tx,Scope scope,bool full,bool writer,CancellationToken ct)
    {
        Need(tx.Connection==db&&(!writer||tx.IsolationLevel==IsolationLevel.Serializable),"additional_append_tx");
        var p=scope.Proposal;var names=p.Old.Select(c=>c.Key.Name).Concat(full?p.Added.Select(c=>c.Key.Name):[]).ToArray();
        var expressions=names.Select(c=>"DATALENGTH("+Q(c)+"),CONVERT(varbinary(max),"+Q(c)+")");
        await using var q=Query(db,tx,"SELECT TOP (@limit) "+string.Join(",",expressions)+" FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+(writer?" WITH (TABLOCKX,HOLDLOCK)":" WITH (TABLOCK,HOLDLOCK)")+";");
        q.Parameters.Add("@limit",SqlDbType.Int).Value=MaximumRows+1;
        var values=ImmutableArray.CreateBuilder<ImmutableArray<byte[]?>>();long bytes=0;
        await using(var r=await q.ExecuteReaderAsync(CommandBehavior.SequentialAccess,ct))
        while(await r.ReadAsync(ct))
        {
            Need(values.Count<MaximumRows,"additional_append_rows_bound");var row=ImmutableArray.CreateBuilder<byte[]?>();
            for(int i=0;i<names.Length;i++)
            {
                Need(++bytes<=MaximumBytes,"additional_append_bytes_bound");
                if(r.IsDBNull(i*2)){Need(r.IsDBNull(i*2+1),"additional_append_null_projection");row.Add(null);continue;}
                long len=Convert.ToInt64(r.GetValue(i*2));Need(len>=0&&len<=MaximumBytes-bytes,"additional_append_bytes_bound");
                var value=r.GetFieldValue<byte[]>(i*2+1);Need(value.LongLength==len,"additional_append_native_length");bytes+=len;row.Add(value);
            }
            values.Add(row.ToImmutable());
        }
        var v=values.ToImmutable();var w=CanonicalRows(v.Select(x=>(IReadOnlyList<byte[]?>)x),names.Length);
        Need(w is {Valid:true}&&w.Bytes==bytes,"additional_append_witness");return (w!,v);
    }
    private static async Task<Observation?> Read(SqlConnection db,SqlTransaction tx,Scope scope,bool source,bool after,bool writer,CancellationToken ct)
    {
        if(source&&after)return null;
        var expected=source?scope.Source:after?scope.Proposal.ExpectedTarget:scope.Target;bool full=source||after;
        var (rows,values)=await Rows(db,tx,scope,full,writer,ct);
        var side=await ReadGraph(db,tx,scope.Proposal.Table,expected,ct);
        if(side is null||!Graph(scope,side,expected,full))return null;
        var meta=full?await Metadata(db,tx,scope,side,ct):ImmutableArray<A.NativeMetadata>.Empty;
        if(full&&(meta.IsDefault||P.Bind(scope.Proposal,meta) is null))return null;
        return new(side,meta,rows,values);
    }
    private static bool Same(Observation a,Observation? b)=>b is not null&&a.Side.Catalog.Fingerprint==b.Side.Catalog.Fingerprint&&
        SqlServerDropExport.SameObservation(a.Side.Physical,b.Side.Physical)&&NativeDigest(a.Side.Native)==NativeDigest(b.Side.Native)&&
        a.Added.SequenceEqual(b.Added)&&SameRows(a.Rows,b.Rows);

    internal static async Task<Review?> CaptureReview(Scope scope,string source,string target,CancellationToken ct)
    {
        async Task<Observation?> Observe(string cs,bool src)
        {
            await using var db=new SqlConnection(new SqlConnectionStringBuilder(cs){Pooling=false}.ConnectionString);await db.OpenAsync(ct);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var o=await Read(db,tx,scope,src,false,false,ct);await tx.CommitAsync(ct);return o;
        }
        var a=await Observe(source,true);var b=await Observe(target,false);
        if(a is null||b is null||!SqlServerDropExport.SameObservation(scope.SourcePhysical,a.Side.Physical)||!SqlServerDropExport.SameObservation(scope.TargetPhysical,b.Side.Physical)||
            P.Bind(scope.Proposal,a.Added) is not {} bound)return null;
        return new(scope,bound,a,b);
    }
    private static bool After(Review r,Observation? a)
    {
        if(a is null||a.Side.Catalog.Fingerprint!=r.Scope.Proposal.ExpectedTarget.Fingerprint||
            !a.Added.SequenceEqual(r.Bound.NativeAdded.Select(c=>c.Native))||!a.Side.Physical.DdlSafe||
            a.Side.Physical.Identity!=r.Target.Side.Physical.Identity||a.Side.Physical.Objects.Count!=r.Target.Side.Physical.Objects.Count)return false;
        foreach(var o in r.Target.Side.Physical.Objects)
        {
            if(!a.Side.Physical.Objects.TryGetValue(o.Key,out var x))return false;
            if(o.Key==r.Scope.Proposal.Table.Id)
            {if(string.IsNullOrEmpty(x.Modified)||string.IsNullOrEmpty(o.Value.Modified)||string.CompareOrdinal(x.Modified,o.Value.Modified)<0||(x with{Modified=o.Value.Modified})!=o.Value)return false;}
            else if(x!=o.Value)return false;
        }
        var b=r.Target.Side.Native;var n=a.Side.Native;
        return b.Id==n.Id&&b.SchemaId==n.SchemaId&&b.Created==n.Created&&b.Filegroup==n.Filegroup&&
            n.MaxColumnId==b.MaxColumnId+r.Scope.Proposal.Added.Length&&n.Columns.Take(b.Columns.Length).SequenceEqual(b.Columns)&&
            n.Children.SequenceEqual(b.Children)&&n.Indexes.SequenceEqual(b.Indexes)&&n.Partitions.SequenceEqual(b.Partitions)&&
            n.Keys.SequenceEqual(b.Keys)&&n.Statistics.SequenceEqual(b.Statistics)&&
            P.PreservesHistoricalRows(r.Bound,r.Target.Values.Select(x=>(IReadOnlyList<byte[]?>)x),a.Values.Select(x=>(IReadOnlyList<byte[]?>)x));
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken ct)
    {
        Need(source!=writer&&sourceTx.Connection==source,"additional_append_tx");
        var p=r.Scope.Proposal;
        Need(P.Project(r.Scope.Source,r.Scope.Target,p.Table,p.Added.Select(c=>c.Key.Id).ToImmutableArray()) is {} fresh&&
            fresh.ReviewSha256==p.ReviewSha256&&P.Bind(p,r.Source.Added) is {} bound&&bound.BoundSha256==r.Bound.BoundSha256,
            "additional_append_review_binding");
        await Writer(writer,writerTx,r.Scope.Proposal.Table,ct);
        var b=await Read(writer,writerTx,r.Scope,false,false,true,ct);var a=await Read(source,sourceTx,r.Scope,true,false,false,ct);
        Need(Same(r.Source,a)&&Same(r.Target,b),"additional_append_stale");
        return new(r,writer,writerTx,b!);
    }
    internal static async Task CheckBoundary(Witness w,SqlConnection source,SqlTransaction sourceTx,CancellationToken ct)
    {
        Need(!w.Dispatched&&w.After is null&&w.Transaction.Connection==w.Writer&&source!=w.Writer&&sourceTx.Connection==source,"additional_append_tx");
        await Writer(w.Writer,w.Transaction,w.Review.Scope.Proposal.Table,ct);
        var a=await Read(source,sourceTx,w.Review.Scope,true,false,false,ct);var b=await Read(w.Writer,w.Transaction,w.Review.Scope,false,false,true,ct);
        Need(Same(w.Review.Source,a)&&Same(w.Before,b),"additional_append_stale");
    }
    internal static string BeginDispatch(Witness w)
    {
        Need(!w.Dispatched&&w.After is null&&w.Transaction.Connection==w.Writer&&
            P.Bind(w.Review.Scope.Proposal,w.Review.Source.Added) is {} bound&&bound.BoundSha256==w.Review.Bound.BoundSha256,
            "additional_append_single_dispatch");
        w.Dispatched=true;return w.Review.Scope.Proposal.Sql;
    }
    internal static async Task Execute(Witness w,CancellationToken ct)
    {
        await using var q=Query(w.Writer,w.Transaction,BeginDispatch(w));await q.ExecuteNonQueryAsync(ct);
    }
    internal static async Task VerifyAfter(Witness w,SqlConnection source,SqlTransaction sourceTx,CancellationToken ct)
    {
        Need(w.Dispatched&&w.After is null&&w.Transaction.Connection==w.Writer&&source!=w.Writer&&sourceTx.Connection==source,"additional_append_tx");
        await Writer(w.Writer,w.Transaction,w.Review.Scope.Proposal.Table,ct);
        var a=await Read(source,sourceTx,w.Review.Scope,true,false,false,ct);var b=await Read(w.Writer,w.Transaction,w.Review.Scope,false,true,true,ct);
        Need(Same(w.Review.Source,a)&&After(w.Review,b),"additional_append_postcondition");w.After=b;
    }
    internal static async Task VerifyRolledBack(Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(w.After is not null&&reader!=w.Writer,"additional_append_rollback_witness");
        Need(Same(w.Review.Target,await Read(reader,tx,w.Review.Scope,false,false,false,ct)),"additional_append_rollback");
    }
    internal static async Task VerifyCommitted(Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(w.After is not null&&reader!=w.Writer,"additional_append_commit_witness");
        var a=await Read(reader,tx,w.Review.Scope,false,true,false,ct);
        Need(Same(w.After!,a)&&After(w.Review,a),"additional_append_commit");
    }
}
