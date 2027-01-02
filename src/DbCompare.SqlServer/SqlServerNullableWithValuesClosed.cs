using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using N=DbCompare.SqlServer.SqlServerTypedDefaultNative;
using T=DbCompare.SqlServer.SqlServerTypedLiteralDefault;

namespace DbCompare.SqlServer;

// Explicit native-only WITH VALUES on a new nullable finite column. A
// comparison's ordinary nullable DEFAULT candidate stays future-only.
// No Web/Apply route until a separate reviewed operator-intent model exists.
internal static class SqlServerNullableWithValuesClosed
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Layout(int ObjectId,int Filegroup,long Partition,long Hobt,long Allocation)
    {
        internal bool Valid=>ObjectId>0&&Filegroup>0&&Partition>0&&Hobt>0&&Allocation>0;
    }
    internal sealed record Side(N.Observation Native,Layout Physical);
    internal sealed record Review(N.Review Native,Side Source,Side Target,string HistoricalFillConfirmationSha256)
    {
        internal bool CanApply=>false;
        internal int HistoricalRows=>Native.Historical.Before.RowCount;
    }
    internal sealed class Witness(Review review,N.Witness native)
    {
        internal Review Review{get;}=review;
        internal N.Witness Native{get;}=native;
        private int dispatched;
        internal bool Dispatched=>Volatile.Read(ref dispatched)==1;
        internal bool Begin()=>Interlocked.CompareExchange(ref dispatched,1,0)==0;
        internal Side? After{get;set;}
    }
    static void Need(bool b,string code){if(!b)throw new PlanBlockedException(code,"Exact explicit new nullable historical DEFAULT fill evidence unavailable.");}
    internal static bool Scope(N.Proposal proposal)=>N.WithValuesNativeScope(proposal);
    static string Confirmation(N.Review r,Layout a,Layout b)=>
        ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_nullable_append_with_values_closed_v1",r.ReviewSha256,
            Effect=r.Proposal.Effect.EffectIdentitySha256,Historical=r.Historical.ConfirmationSha256,r.Historical.Before.RowCount,
            r.Historical.Before.ValueSha256,Source=a,Target=b,PhysicalEffect="retain_original_in_row_allocation_no_no_rewrite_claim"}));
    internal static bool Consent(Review r,string? hash,bool confirmed)=>
        confirmed&&hash is not null&&hash==r.HistoricalFillConfirmationSha256&&r.HistoricalRows>0&&
        Scope(r.Native.Proposal)&&r.Source.Physical.Valid&&r.Target.Physical.Valid&&
        r.Source.Physical.ObjectId==r.Native.Source.Bound.Shape.TableId&&r.Target.Physical.ObjectId==r.Native.Target.Bound.Shape.TableId&&
        N.Same(r.Native.Source,r.Source.Native,r.Native.Proposal.Effect.Table)&&N.Same(r.Native.Target,r.Target.Native,r.Native.Proposal.Effect.Table)&&
        T.Consent(r.Native.Historical,r.Native.Historical.ConfirmationSha256,true)&&
        hash==Confirmation(r.Native,r.Source.Physical,r.Target.Physical);
    static async Task<Layout?> ReadLayout(SqlConnection db,SqlTransaction tx,int id,CancellationToken ct)
    {
        if(tx.Connection!=db||id<=0)return null;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText="""
SELECT i.data_space_id,p.partition_id,p.hobt_id,a.allocation_unit_id,CONVERT(int,a.type),a.container_id,a.data_space_id
FROM sys.indexes i JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id
 JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
 JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR(a.type=2 AND a.container_id=p.partition_id)
WHERE i.object_id=@oid AND i.index_id=0 AND i.type=0 AND p.partition_number=1 AND p.data_compression=0
 AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.indexes i2 WHERE i2.object_id=@oid AND i2.index_id<>0)
 AND NOT EXISTS(SELECT 1 FROM sys.partitions p2 WHERE p2.object_id=@oid AND (p2.index_id<>0 OR p2.partition_number<>1))
ORDER BY a.allocation_unit_id;
""";
        q.Parameters.Add("@oid",SqlDbType.Int).Value=id;
        await using var r=await q.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct)||Enumerable.Range(0,7).Any(r.IsDBNull))return null;
        var layout=new Layout(id,r.GetInt32(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3));
        if(!layout.Valid||r.GetInt32(4)!=1||r.GetInt64(5)!=layout.Hobt||r.GetInt32(6)!=layout.Filegroup||await r.ReadAsync(ct))return null;
        return layout;
    }
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,N.Proposal p,bool present,bool locked,CancellationToken ct)
    {
        if(!Scope(p)||await N.Read(db,tx,p,present,locked,ct) is not {} native||
            await ReadLayout(db,tx,native.Bound.Shape.TableId,ct) is not {} layout)return null;
        return new(native,layout);
    }
    internal static Review? Bind(ComparisonReport report,SelectionRequest request,N.Proposal p,Side? source,Side? target)
    {
        if(source is null||target is null||!Scope(p)||!source.Physical.Valid||!target.Physical.Valid||
            source.Physical.ObjectId!=source.Native.Bound.Shape.TableId||target.Physical.ObjectId!=target.Native.Bound.Shape.TableId||
            N.BindWithValues(report,request,p,source.Native,target.Native) is not {} native||native.Historical.Before.RowCount<=0)return null;
        var review=new Review(native,source,target,Confirmation(native,source.Physical,target.Physical));
        return Consent(review,review.HistoricalFillConfirmationSha256,true)?review:null;
    }
    static bool Same(Side old,Side? current,ObjectKey table)=>current is not null&&old.Physical==current.Physical&&N.Same(old.Native,current.Native,table);
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,string? digest,bool confirmed,CancellationToken ct)
    {
        Need(Consent(r,digest,confirmed),"nullable_with_values_consent");
        // Base verify acquires and retains TABLOCKX/HOLDLOCK and proves
        // existing UPDATE/ALTER/SELECT, complete target tuples and exact
        // source. The chosen lawfully authorized writer is never escalated.
        var witness=await N.VerifyBefore(r.Native,source,st,writer,wt,r.Native.Historical.ConfirmationSha256,true,ct);
        Need(await ReadLayout(source,st,r.Source.Physical.ObjectId,ct)==r.Source.Physical&&
            await ReadLayout(writer,wt,r.Target.Physical.ObjectId,ct)==r.Target.Physical,"nullable_with_values_layout_stale");
        return new(r,witness);
    }
    internal static async Task<string> BeginDispatch(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Native.Writer==writer&&w.Native.Transaction==wt&&w.After is null&&!w.Dispatched,
            "nullable_with_values_witness");
        // Same immutable historical effect again immediately before dispatch.
        await VerifyBefore(r,source,st,writer,wt,r.HistoricalFillConfirmationSha256,true,ct);
        Need(w.Begin(),"nullable_with_values_consumed");
        return r.Native.Proposal.Effect.Commands.Single();
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Native.Writer==writer&&w.Native.Transaction==wt&&w.Dispatched&&w.After is null,"nullable_with_values_witness");
        await N.VerifyAfter(r.Native,w.Native,source,st,writer,wt,ct);
        var a=await Read(source,st,r.Native.Proposal,true,false,ct);var b=await Read(writer,wt,r.Native.Proposal,true,true,ct);
        Need(Same(r.Source,a,r.Native.Proposal.Effect.Table)&&b is not null&&N.After(r.Native,b.Native)&&b.Physical==r.Target.Physical,
            "nullable_with_values_postcondition");
        w.After=b;
    }
    internal static async Task VerifiedRollback(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Dispatched&&reader!=w.Native.Writer&&
            Same(r.Target,await Read(reader,tx,r.Native.Proposal,false,false,ct),r.Native.Proposal.Effect.Table),"nullable_with_values_rollback");
    }
    internal static async Task VerifiedCommit(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Dispatched&&w.After is not null&&reader!=w.Native.Writer,"nullable_with_values_witness");
        var a=await Read(reader,tx,r.Native.Proposal,true,false,ct);
        Need(Same(w.After!,a,r.Native.Proposal.Effect.Table)&&a is not null&&N.After(r.Native,a.Native)&&a.Physical==r.Target.Physical,
            "nullable_with_values_committed");
    }
}
