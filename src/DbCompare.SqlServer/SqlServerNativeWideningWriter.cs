using System.Collections.Immutable;
using System.Data;
using System.Data.SqlTypes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Closed native execution contract for independently bounded ordinary heaps.
// A partition/allocation identity match is not a proof that no pages were
// rewritten. The typed historical values and exact catalog remain separate.
internal static class SqlServerNativeWideningWriter
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Heap(int ObjectId,int SchemaId,string Created,int HighWater,int ColumnId,string Name,
        int SystemType,int UserType,int Bytes,int Precision,int Scale,string? Collation,bool Nullable,
        int Filegroup,long Partition,long Hobt,int Compression,long Allocation);
    internal sealed record Side(CatalogSnapshot Catalog,SqlServerWideningStatisticsReview.Bound Bound,Heap Native,string AllocationInventory="");
    internal sealed record Review(SqlServerClosedWideningContract.Review Contract,Side Source,Side Target);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx,ImmutableArray<object?> rows)
    {
        internal Review Review{get;}=review;
        internal SqlConnection Writer{get;}=writer;
        internal SqlTransaction Transaction{get;}=tx;
        internal ImmutableArray<object?> Rows{get;}=rows;
        internal Side? Verified{get;set;}
    }
    static string Q(string x)=>"["+x.Replace("]","]]",StringComparison.Ordinal)+"]";
    static int TypeId(NativeScalarKind kind)=>kind switch
    {
        NativeScalarKind.TinyInt=>48,NativeScalarKind.SmallInt=>52,NativeScalarKind.Int=>56,NativeScalarKind.BigInt=>127,
        NativeScalarKind.VarChar=>167,NativeScalarKind.NVarChar=>231,NativeScalarKind.VarBinary=>165,
        NativeScalarKind.Decimal=>106,NativeScalarKind.Numeric=>108,NativeScalarKind.Time=>41,NativeScalarKind.DateTime2=>42,NativeScalarKind.DateTimeOffset=>43,_=>0
    };
    internal static bool Scope(SqlServerClosedWideningContract.Proposal p)=>p.Table.Schema=="dbo"&&
        p.Before.RowFormat==p.After.RowFormat&&NativeScalarContract.IsWidening(p.Before.Column.Type,p.After.Column.Type)&&
        TypeId(p.Before.Column.Type.Kind)>0&&TypeId(p.After.Column.Type.Kind)>0;
    static bool Shape(Heap h,SqlServerClosedWideningContract.Shape s)=>h.ObjectId>0&&h.SchemaId>0&&h.Created.Length>0&&
        h.HighWater==1&&h.ColumnId==1&&h.Name==s.Column.Key.Name&&h.SystemType==TypeId(s.Column.Type.Kind)&&h.UserType==h.SystemType&&
        h.Bytes==s.StorageBytes&&h.Precision==s.NativePrecision&&h.Scale==s.NativeScale&&h.Collation==s.Column.Type.Collation?.Name&&
        h.Nullable==s.Column.Nullable&&h.Filegroup>0&&h.Partition>0&&h.Hobt>0&&h.Compression==0&&h.Allocation>0;
    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,SqlServerClosedWideningContract.Proposal p,
        CatalogSnapshot expected,SqlServerClosedWideningContract.Shape shape,CancellationToken token)
    {
        if(tx.Connection!=db||!Scope(p))return null;
        var a=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(a.Snapshot.Fingerprint!=expected.Fingerprint)return null;
        var bound=await SqlServerWideningStatisticsReview.Capture(db,tx,p.Table,SqlServerAdapter.Kind,token,a.Drop);
        if(bound is null)return null;
        await using var q=Query(db,tx,"""
SELECT t.object_id,t.schema_id,CONVERT(varchar(30),t.create_date,126), t.max_column_id_used,c.column_id,c.name,
 CONVERT(int,c.system_type_id),c.user_type_id,CONVERT(int,c.max_length),CONVERT(int,c.precision),CONVERT(int,c.scale),c.collation_name,c.is_nullable,
 i.data_space_id,p.partition_id,p.hobt_id,CONVERT(int,p.data_compression),a.allocation_unit_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
 JOIN sys.columns c ON c.object_id=t.object_id JOIN sys.indexes i ON i.object_id=t.object_id AND i.index_id=0 AND i.type=0
 JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id AND p.partition_number=1
 JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
 JOIN sys.allocation_units a ON a.container_id=p.hobt_id AND a.type=1
WHERE s.name=N'dbo' AND CONVERT(varbinary(256),t.name)=CONVERT(varbinary(256),@table) AND t.principal_id IS NULL
 AND s.principal_id=1 AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.indexes x WHERE x.object_id=t.object_id AND x.index_id<>0)
 AND NOT EXISTS(SELECT 1 FROM sys.partitions x WHERE x.object_id=t.object_id AND (x.index_id<>0 OR x.partition_number<>1))
 AND NOT EXISTS(SELECT 1 FROM sys.objects x WHERE x.parent_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions a WHERE (a.class=3 AND a.major_id=t.schema_id) OR (a.class=1 AND a.major_id=t.object_id))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties a WHERE (a.class=3 AND a.major_id=t.schema_id) OR (a.class IN(1,7) AND a.major_id=t.object_id))
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys x WHERE x.parent_object_id=t.object_id OR x.referenced_object_id=t.object_id)
 AND c.default_object_id=0 AND c.rule_object_id=0 AND c.is_identity=0 AND c.is_computed=0;
""");
        q.Parameters.Add("@table",SqlDbType.NVarChar,128).Value=p.Table.Name;
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||Enumerable.Range(0,18).Where(i=>i!=11).Any(r.IsDBNull))return null;
        var heap=new Heap(r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3),r.GetInt32(4),r.GetString(5),
            r.GetInt32(6),r.GetInt32(7),r.GetInt32(8),r.GetInt32(9),r.GetInt32(10),r.IsDBNull(11)?null:r.GetString(11),r.GetBoolean(12),
            r.GetInt32(13),r.GetInt64(14),r.GetInt64(15),r.GetInt32(16),r.GetInt64(17));
        if(await r.ReadAsync(token)||!Shape(heap,shape)||heap.ObjectId!=bound.Statistics.ObjectId||
            !a.Drop.Objects.TryGetValue(p.Table.Id,out var physical)||physical.ObjectId!=heap.ObjectId||physical.SchemaId!=heap.SchemaId)return null;
        await r.DisposeAsync();
        await using var all=Query(db,tx,"""
SELECT a.allocation_unit_id,CONVERT(int,a.type),a.container_id,a.data_space_id
FROM sys.partitions p JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=@oid AND p.index_id=0 AND p.partition_number=1 ORDER BY a.allocation_unit_id;
""");
        all.Parameters.Add("@oid",SqlDbType.Int).Value=heap.ObjectId;
        await using var units=await all.ExecuteReaderAsync(token);
        var storage=ImmutableArray.CreateBuilder<(long Id,int Type,long Container,int DataSpace)>();
        while(await units.ReadAsync(token))
        {
            if(storage.Count>=3||Enumerable.Range(0,4).Any(units.IsDBNull))return null;
            storage.Add((units.GetInt64(0),units.GetInt32(1),units.GetInt64(2),units.GetInt32(3)));
        }
        if(storage.Count==0||storage.Any(x=>x.Id<=0||x.DataSpace!=heap.Filegroup||x.Type is <1 or >3||
            x.Container!=(x.Type==2?heap.Partition:heap.Hobt))||storage.Select(x=>x.Type).Distinct().Count()!=storage.Count||
            !storage.Any(x=>x.Type==1&&x.Id==heap.Allocation))return null;
        var inventory=ModelJson.Serialize(storage.Select(x=>new{x.Id,x.Type,x.Container,x.DataSpace}));
        return new(a.Snapshot,bound,heap,inventory);
    }
    internal static bool Same(Side? a,Side? b)=>a is not null&&b is not null&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&
        a.Native==b.Native&&a.AllocationInventory==b.AllocationInventory&&SqlServerWideningStatisticsReview.SameBefore(a.Bound,b.Bound);
    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey column,
        SqlConnection src,SqlTransaction st,SqlConnection dst,SqlTransaction dt,CancellationToken token)
    {
        var p=SqlServerClosedWideningContract.Analyze(report.Source,report.Target,column);
        if(p is null||!Scope(p)||src==dst)return null;
        var a=await Read(src,st,p,report.Source,p.After,token);var b=await Read(dst,dt,p,report.Target,p.Before,token);
        var stats=SqlServerWideningStatisticsReview.Make(a?.Bound,b?.Bound);
        var reviewed=SqlServerClosedWideningContract.Bind(report,request,column,stats);
        return reviewed is null||a is null||b is null?null:new(reviewed,a,b);
    }
    internal static string Digest(Review r)=>ModelJson.Hash(ModelJson.Serialize(new{r.Contract.ReviewSha256,Source=r.Source.Native,Target=r.Target.Native,SourceAllocation=r.Source.AllocationInventory,TargetAllocation=r.Target.AllocationInventory}));
    internal static bool After(Review r,Side? next)
    {
        var p=r.Contract.Proposal;var b=r.Target.Native;
        if(next is null||next.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||!Shape(next.Native,p.After)||
            next.AllocationInventory!=r.Target.AllocationInventory||
            !SqlServerWideningStatisticsReview.WriterAfter(new(r.Source.Bound,r.Target.Bound),r.Target.Bound,next.Bound))return false;
        var n=next.Native;
        if(!r.Target.Bound.Physical.Objects.TryGetValue(p.Table.Id,out var oldObject)||
            !next.Bound.Physical.Objects.TryGetValue(p.Table.Id,out var newObject)||string.CompareOrdinal(newObject.Modified,oldObject.Modified)<0)return false;
        // Strict ordinary heap identity and allocation. Only the declared native
        // type dimensions may differ; storage changes unsupported by this exact
        // witness are refused, even if historical logical values match.
        return (n with{SystemType=b.SystemType,UserType=b.UserType,Bytes=b.Bytes,Precision=b.Precision,Scale=b.Scale})==b;
    }
    static async Task Writer(SqlConnection db,SqlTransaction tx,SqlServerClosedWideningContract.Proposal p,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("native_widen_transaction","Active serializable writer required.");
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1"+
            " AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@name,'OBJECT','ALTER')=1"+
            " AND HAS_PERMS_BY_NAME(@name,'OBJECT','SELECT')=1"+(p.Rewrite==SqlServerClosedWideningContract.RewriteClass.MayRewrite?
            " AND HAS_PERMS_BY_NAME(@name,'OBJECT','UPDATE')=1":"")+" THEN 1 ELSE 0 END;");
        q.Parameters.Add("@name",SqlDbType.NVarChar,517).Value=Q(p.Table.Schema)+"."+Q(p.Table.Name);
        if(await q.ExecuteScalarAsync(token) is not int n||n!=1)throw new PlanBlockedException("native_widen_writer","Existing required ordinary privileges and complete metadata required.");
    }
    static async Task<ImmutableArray<object?>> Rows(SqlConnection db,SqlTransaction tx,SqlServerClosedWideningContract.Proposal p,bool after,bool writer,CancellationToken token)
    {
        if(tx.Connection!=db||writer&&tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("native_widen_transaction","Exact transaction required.");
        var s=after?p.After:p.Before;var col=Q(s.Column.Key.Name);var raw=s.RowFormat==SqlServerClosedWideningContract.RowFormat.ExactBytes;
        await using var q=Query(db,tx,"SELECT TOP (10001) "+(raw?"CONVERT(varbinary(8000),"+col+")":col)+" FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+
            (writer?" WITH (TABLOCKX,HOLDLOCK)":"")+";");
        await using var rd=await q.ExecuteReaderAsync(token);var result=ImmutableArray.CreateBuilder<object?>();long bytes=0;
        var type=raw?typeof(byte[]):s.Column.Type.Kind switch{NativeScalarKind.TinyInt=>typeof(byte),NativeScalarKind.SmallInt=>typeof(short),
            NativeScalarKind.Int=>typeof(int),NativeScalarKind.BigInt=>typeof(long),
            NativeScalarKind.Time=>typeof(TimeSpan),NativeScalarKind.DateTime2=>typeof(DateTime),NativeScalarKind.DateTimeOffset=>typeof(DateTimeOffset),
            NativeScalarKind.Decimal or NativeScalarKind.Numeric=>typeof(SqlDecimal),_=>typeof(void)};
        bool sqlDecimal=type==typeof(SqlDecimal);
        // SqlClient may advertise CLR Decimal as GetFieldType; require its
        // actual provider-specific SqlDecimal and never call GetValue for
        // this family, which would overflow or discard 38-digit precision.
        if(sqlDecimal?rd.GetProviderSpecificFieldType(0)!=typeof(SqlDecimal):rd.GetFieldType(0)!=type)
            throw new PlanBlockedException("native_widen_row_type","Native exact selected value type unavailable.");
        while(await rd.ReadAsync(token))
        {
            if(result.Count>=10000)throw new PlanBlockedException("native_widen_row_limit","No sampling: full row bound exceeded.");
            object? v=rd.IsDBNull(0)?null:sqlDecimal?(object)rd.GetSqlDecimal(0):s.RowFormat switch
            {
                SqlServerClosedWideningContract.RowFormat.NativeTime=>rd.GetTimeSpan(0),
                SqlServerClosedWideningContract.RowFormat.NativeLocalDateTime=>rd.GetDateTime(0),
                SqlServerClosedWideningContract.RowFormat.NativeOffsetDateTime=>rd.GetDateTimeOffset(0),
                _=>rd.GetValue(0)
            };
            bytes+=v is byte[] b?b.Length+5:sqlDecimal?48:40;
            if(bytes>8L*1024*1024)throw new PlanBlockedException("native_widen_row_limit","No sampling: full byte bound exceeded.");
            result.Add(v);
        }
        return result.ToImmutable();
    }
    static void Ensure(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact independently reviewed widening witness unavailable.");}
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        bool rewriteConfirmed,CancellationToken token)
    {
        var p=r.Contract.Proposal;
        Ensure(src!=writer&&st.Connection==src&&(p.Rewrite!=SqlServerClosedWideningContract.RewriteClass.MayRewrite||rewriteConfirmed),"native_widen_consent");
        await Writer(writer,wt,p,token);
        var rows=await Rows(writer,wt,p,false,true,token);
        var a=await Read(src,st,p,r.Source.Catalog,p.After,token);
        var b=await Read(writer,wt,p,r.Target.Catalog,p.Before,token);
        Ensure(Same(r.Source,a)&&Same(r.Target,b),"native_widen_stale");
        Ensure(SameNarrowRows(p,rows,rows),"native_widen_rows");
        return new(r,writer,wt,rows);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var p=r.Contract.Proposal;
        Ensure(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Verified is null,"native_widen_witness");
        await Writer(writer,wt,p,token);
        Ensure(SqlServerClosedWideningContract.HistoricalRows(p,w.Rows,await Rows(writer,wt,p,true,true,token)) is not null,"native_widen_rows");
        var a=await Read(src,st,p,r.Source.Catalog,p.After,token);
        var b=await Read(writer,wt,p,p.ExpectedTarget,p.After,token);
        Ensure(Same(r.Source,a)&&After(r,b),"native_widen_postcondition");w.Verified=b;
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Contract.Proposal;
        Ensure(w.Review==r&&w.Verified is not null,"native_widen_witness");
        Ensure(Same(w.Verified,await Read(reader,tx,p,p.ExpectedTarget,p.After,token))&&After(r,w.Verified)&&
            SqlServerClosedWideningContract.HistoricalRows(p,w.Rows,await Rows(reader,tx,p,true,false,token)) is not null,"native_widen_commit");
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Contract.Proposal;
        Ensure(w.Review==r&&w.Verified is not null,"native_widen_witness");
        // Identical narrow shape for independently confirmed rollback.
        Ensure(Same(r.Target,await Read(reader,tx,p,r.Target.Catalog,p.Before,token))&&
            SameNarrowRows(p,w.Rows,await Rows(reader,tx,p,false,false,token)),"native_widen_rollback");
    }
    internal static bool SameNarrowRows(SqlServerClosedWideningContract.Proposal p,ImmutableArray<object?> a,ImmutableArray<object?> b)
    {
        if(p.Before.RowFormat is SqlServerClosedWideningContract.RowFormat.SqlDecimal or SqlServerClosedWideningContract.RowFormat.NativeTime or
            SqlServerClosedWideningContract.RowFormat.NativeLocalDateTime or SqlServerClosedWideningContract.RowFormat.NativeOffsetDateTime)
            return !a.IsDefault&&!b.IsDefault&&SqlServerClosedWideningContract.SameDeclaredRows(p.Before,a,b);
        // Lift only to the known lossless admitted shape before using the
        // common full-value witness (never a string/CLR decimal conversion).
        object? Lift(object? v)
        {
            if(v is null||p.Before.RowFormat==SqlServerClosedWideningContract.RowFormat.ExactBytes)return v;
            return p.After.Column.Type.Kind switch
            {
                NativeScalarKind.SmallInt when v is byte x=>(object)(short)x,
                NativeScalarKind.Int when v is byte x=>(object)(int)x,
                NativeScalarKind.Int when v is short x=>(object)(int)x,
                NativeScalarKind.BigInt when v is byte x=>(object)(long)x,
                NativeScalarKind.BigInt when v is short x=>(object)(long)x,
                NativeScalarKind.BigInt when v is int x=>(object)(long)x,_=>v
            };
        }
        bool Narrow(object? v)=>v is null||p.Before.Column.Type.Kind switch
        {
            NativeScalarKind.TinyInt=>v is byte,NativeScalarKind.SmallInt=>v is short,NativeScalarKind.Int=>v is int,NativeScalarKind.BigInt=>v is long,
            NativeScalarKind.VarChar or NativeScalarKind.NVarChar or NativeScalarKind.VarBinary=>v is byte[],_=>false
        };
        return !a.IsDefault&&!b.IsDefault&&a.All(Narrow)&&b.All(Narrow)&&
            SqlServerClosedWideningContract.HistoricalRows(p,a,b.Select(Lift)) is not null;
    }
}
