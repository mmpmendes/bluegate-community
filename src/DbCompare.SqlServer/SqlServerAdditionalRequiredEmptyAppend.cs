using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using P=DbCompare.SqlServer.SqlServerAdditionalNullableAppend;
using G=DbCompare.SqlServer.SqlServerAppendNullableColumns;
using N=DbCompare.SqlServer.SqlServerAdditionalNullableAppendNative;

namespace DbCompare.SqlServer;

// Closed native additional required-empty suffix. Neither the finite nor
// additional nullable product route may consume this review. A separate
// normal Web contract and actual native/Web receipts are prerequisites.
internal static class SqlServerAdditionalRequiredEmptyAppend
{
    internal static bool NativeGatePassed=>true;
    internal sealed record Scope(P.Proposal Proposal,CatalogSnapshot Source,CatalogSnapshot Target,DropObservation SourcePhysical,DropObservation TargetPhysical)
    { internal bool CanApply=>false; }
    internal sealed record Unit(long Id,int Type,long Container,int Filegroup);
    internal sealed record Layout(G.NativePartition Heap,int Filegroup,ImmutableArray<Unit> Units,int LobFilegroup=0)
    {
        internal bool Valid=>Heap is {IndexId:0,Number:1,PartitionId:>0,HobtId:>0,Compression:0}&&Filegroup>0&&
            !Units.IsDefaultOrEmpty&&Units.Select(x=>x.Id).Distinct().Count()==Units.Length&&Units.Select(x=>x.Type).Distinct().Count()==Units.Length&&
            Units.SequenceEqual(Units.OrderBy(x=>x.Id))&&Units.Any(x=>x.Type==1)&&Units.All(x=>x.Id>0&&x.Filegroup==Filegroup&&x.Type is >=1 and <=3&&
                x.Container==(x.Type==2?Heap.PartitionId:Heap.HobtId))&&LobFilegroup==(Units.Any(x=>x.Type==2)?Filegroup:0);
        internal bool Same(Layout? other)=>other is not null&&Valid&&other.Valid&&Heap==other.Heap&&Filegroup==other.Filegroup&&LobFilegroup==other.LobFilegroup&&Units.SequenceEqual(other.Units);
        // Observed only for the exact triple MAX suffix described below:
        // original IN_ROW retained; one new LOB + one new ROW_OVERFLOW,
        // native containers/filegroup and old heap/partition stay identical.
        // One-LOB-only, replacement, extra unit or any other effect refuses.
        internal bool EmptyAfter(Layout? other,bool max)=>other is not null&&Valid&&other.Valid&&Heap==other.Heap&&Filegroup==other.Filegroup&&
            Units.Length==1&&Units[0].Type==1&&LobFilegroup==0&&
            (max?other.Units.Length==3&&other.Units.Contains(Units[0])&&other.LobFilegroup==Filegroup&&
                other.Units.Select(x=>x.Type).ToHashSet().SetEquals([1,2,3])&&other.Units.Where(x=>x.Type is 2 or 3).All(x=>x.Id!=Units[0].Id):Same(other));
    }
    internal sealed record Side(G.Side Graph,Layout Layout,ImmutableArray<A.NativeMetadata> Added,long? EmptyRows);
    internal sealed record Review(Scope Scope,P.Bound Bound,Side Source,Side Target);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx)
    {
        internal Review Review{get;}=review;
        internal SqlConnection Writer{get;}=writer;
        internal SqlTransaction Transaction{get;}=tx;
        internal Side? After{get;set;}
        private int dispatched;
        internal bool Dispatched=>Volatile.Read(ref dispatched)==1;
        internal bool Begin()=>Interlocked.CompareExchange(ref dispatched,1,0)==0;
    }
    static void Need(bool b,string code){if(!b)throw new PlanBlockedException(code,"Exact native empty additional required append unavailable.");}
    internal static bool Empty(long? count)=>count==0;
    // Reference on actual SQL Server 16 proves only this complete ordered
    // triple MAX suffix on an independent two-column int heap. Do not infer
    // the same layout for one MAX, mixed finite/MAX, another order/collation,
    // a different old prefix, or other physical components.
    internal static bool ObservedMaxEffectScope(P.Proposal p)=>p is not null&&
        p.Old is [var first,var second]&&first.Ordinal==1&&second.Ordinal==2&&
        first.Type.Kind==NativeScalarKind.Int&&second.Type.Kind==NativeScalarKind.Int&&!first.Nullable&&second.Nullable&&p.OldComponents.IsEmpty&&
        p.Added is [var v,var nv,var bytes]&&v is {Kind:A.Kind.VarCharMax,Ordinal:3,Nullable:false,Collation:"Latin1_General_100_CI_AS_SC"}&&
        nv is {Kind:A.Kind.NVarCharMax,Ordinal:4,Nullable:false,Collation:"Latin1_General_100_CI_AS_SC"}&&
        bytes is {Kind:A.Kind.VarBinaryMax,Ordinal:5,Nullable:false,Collation:null};
    internal static bool ExactMaxNativeLayout(P.Proposal p,Layout layout,ImmutableArray<A.NativeMetadata> meta)=>
        ObservedMaxEffectScope(p)&&layout.Valid&&layout.Units.Length==3&&layout.LobFilegroup==layout.Filegroup&&
        layout.Units.Select(x=>x.Type).ToHashSet().SetEquals([1,2,3])&&
        !meta.IsDefaultOrEmpty&&meta is [{CodePage:1252},{CodePage:1252},{CodePage:null}];

    internal static Scope? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,DropObservation? left,DropObservation? right)
    {
        if(left is not {DdlSafe:true,Identity:not null}||right is not {DdlSafe:true,Identity:not null}||!SqlServerDropExport.Distinct(left.Identity,right.Identity)||
            P.ProjectRequiredEmpty(source,target,table,selection) is not {} p||
            p.Added.IsDefaultOrEmpty||p.Added.Any(c=>c.Nullable)||!p.OldComponents.IsEmpty||
            p.Old.IsDefaultOrEmpty||p.Old.Any(c=>c.Type.Kind is not (NativeScalarKind.Int or NativeScalarKind.BigInt))||
            source.Objects.Count(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==table.Schema&&o.Key.Parent==table.Name)!=p.Old.Length+p.Added.Length)
            return null;
        return new(p,source,target,left,right);
    }

    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    static async Task<Layout?> ReadLayout(SqlConnection db,SqlTransaction tx,G.NativeTable n,CancellationToken ct)
    {
        if(n.Partitions is not [var heap]||n.Indexes.Length!=1||n.Statistics.Length!=0)return null;
        await using var q=Query(db,tx,"""
SELECT a.allocation_unit_id,CONVERT(int,a.type),a.container_id,a.data_space_id,t.lob_data_space_id
FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=@oid AND p.index_id=0 AND p.partition_number=1
 AND HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1
ORDER BY a.allocation_unit_id;
""");
        q.Parameters.Add("@oid",SqlDbType.Int).Value=n.Id;
        var units=ImmutableArray.CreateBuilder<Unit>();int? lobFilegroup=null;
        await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            if(units.Count>=3||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
            int lob=r.GetInt32(4);if(lobFilegroup is not null&&lobFilegroup!=lob)return null;lobFilegroup=lob;
            units.Add(new(r.GetInt64(0),r.GetInt32(1),r.GetInt64(2),r.GetInt32(3)));
        }
        if(lobFilegroup is null)return null;
        var layout=new Layout(heap,n.Filegroup,units.ToImmutable(),lobFilegroup.Value);
        return layout.Valid?layout:null;
    }

    static async Task<ImmutableArray<A.NativeMetadata>> Metadata(SqlConnection db,SqlTransaction tx,P.Proposal p,G.Side side,CancellationToken ct)
    {
        await using var q=Query(db,tx,"SELECT c.column_id,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage')),c.rule_object_id FROM sys.columns c WHERE c.object_id=@id AND c.column_id>@old ORDER BY c.column_id;");
        q.Parameters.Add("@id",SqlDbType.Int).Value=side.Native.Id;q.Parameters.Add("@old",SqlDbType.Int).Value=p.Old.Length;
        var result=ImmutableArray.CreateBuilder<A.NativeMetadata>();await using var r=await q.ExecuteReaderAsync(ct);
        while(await r.ReadAsync(ct))
        {
            int i=result.Count;if(i>=p.Added.Length||r.IsDBNull(0)||r.IsDBNull(2)||r.GetInt32(2)!=0||r.GetInt32(0)!=p.Added[i].Ordinal)return default;
            var c=side.Native.Columns[p.Old.Length+i];
            if(c.Id!=p.Added[i].Ordinal||c.Name!=p.Added[i].Key.Name||c.Nullable||c.Identity||c.DefaultId!=0||
                c.IdentitySeed is not null||c.IdentityIncrement is not null||c.IdentityLast is not null||c.NotForReplication is not null)return default;
            result.Add(new(16,c.Id,c.SystemType,c.UserType,c.Bytes,c.Precision,c.Scale,c.Nullable,c.Collation,r.IsDBNull(1)?null:r.GetInt32(1)));
        }
        return result.Count==p.Added.Length?result.ToImmutable():default;
    }

    static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,Scope s,bool source,bool after,bool writer,CancellationToken ct)
    {
        if(tx.Connection!=db||source&&after||source&&writer)return null;
        // Hold the complete COUNT_BIG zero-row proof in the same transaction
        // as graph & allocation metadata. Source needs no row copying/witness.
        long? count=source?null:await SqlServerRequiredEmptyAppend.Count(db,tx,s.Proposal.Table,writer,ct);
        if(!source&&!Empty(count))return null;
        var p=s.Proposal;bool full=source||after;var expected=source?s.Source:after?p.ExpectedTarget:s.Target;
        if(await N.ReadGraph(db,tx,p.Table,expected,ct) is not {} side)return null;
        var n=side.Native;int width=p.Old.Length+(full?p.Added.Length:0);
        if(n.MaxColumnId!=width||n.Columns.Length!=width||!n.Columns.Select(c=>c.Id).SequenceEqual(Enumerable.Range(1,width))||
            n.Columns.Any(c=>c.Identity||c.DefaultId!=0)||!n.Children.IsEmpty||!n.Statistics.IsEmpty)return null;
        var prefix=side with{Native=n with{Columns=n.Columns.Take(p.Old.Length).ToImmutableArray(),MaxColumnId=p.Old.Length}};
        if(!G.GraphMatches(p.Table,prefix,expected,p.Old,p.OldComponents)||await ReadLayout(db,tx,n,ct) is not {} layout)return null;
        var meta=full?await Metadata(db,tx,p,side,ct):ImmutableArray<A.NativeMetadata>.Empty;
        if(full&&(meta.IsDefault||P.BindRequiredEmpty(p,meta) is null))return null;
        if(!full&&(layout.Units.Length!=1||layout.Units[0].Type!=1))return null;
        if(full&&(p.Added.Any(c=>c.IsMax)!=layout.Units.Any(x=>x.Type==2)||
            p.Added.Any(c=>c.IsMax)&&!ExactMaxNativeLayout(p,layout,meta)))return null;
        return new(side,layout,meta,count);
    }
    static bool Same(Side a,Side? b)=>b is not null&&a.Graph.Catalog.Fingerprint==b.Graph.Catalog.Fingerprint&&
        SqlServerDropExport.SameObservation(a.Graph.Physical,b.Graph.Physical)&&ModelJson.Hash(ModelJson.Serialize(a.Graph.Native))==ModelJson.Hash(ModelJson.Serialize(b.Graph.Native))&&
        a.Layout.Same(b.Layout)&&a.Added.SequenceEqual(b.Added)&&a.EmptyRows==b.EmptyRows;
    internal static async Task<Review?> Capture(Scope scope,SqlConnection source,SqlTransaction st,SqlConnection target,SqlTransaction tt,CancellationToken ct)
    {
        if(source==target||st.Connection!=source||tt.Connection!=target||
            scope.Proposal.Added.Any(c=>c.IsMax)&&!ObservedMaxEffectScope(scope.Proposal)||
            Describe(scope.Source,scope.Target,scope.Proposal.Table,scope.Proposal.Added.Select(c=>c.Key.Id).ToImmutableArray(),scope.SourcePhysical,scope.TargetPhysical) is not {} fresh||
            fresh.Proposal.ReviewSha256!=scope.Proposal.ReviewSha256)return null;
        var a=await Read(source,st,scope,true,false,false,ct);var b=await Read(target,tt,scope,false,false,false,ct);
        if(a is null||b is null||!SqlServerDropExport.SameObservation(scope.SourcePhysical,a.Graph.Physical)||!SqlServerDropExport.SameObservation(scope.TargetPhysical,b.Graph.Physical)||
            P.BindRequiredEmpty(scope.Proposal,a.Added) is not {} bound)return null;
        return new(scope,bound,a,b);
    }
    internal static string Digest(Review r)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_additional_required_empty_v1",r.Bound.BoundSha256,
        Source=r.Source.Graph.Native,Target=r.Target.Graph.Native,r.Source.Layout,TargetLayout=r.Target.Layout,r.Target.EmptyRows,
        SourcePhysical=r.Source.Graph.Physical,TargetPhysical=r.Target.Graph.Physical}));
    static bool After(Review r,Side? a)
    {
        if(a is null||!Empty(a.EmptyRows)||a.Graph.Catalog.Fingerprint!=r.Scope.Proposal.ExpectedTarget.Fingerprint||
            !a.Added.SequenceEqual(r.Bound.NativeAdded.Select(c=>c.Native))||!a.Graph.Physical.DdlSafe||
            a.Graph.Physical.Identity!=r.Target.Graph.Physical.Identity||a.Graph.Physical.Objects.Count!=r.Target.Graph.Physical.Objects.Count)return false;
        foreach(var o in r.Target.Graph.Physical.Objects)
        {
            if(!a.Graph.Physical.Objects.TryGetValue(o.Key,out var x))return false;
            if(o.Key==r.Scope.Proposal.Table.Id){if(string.IsNullOrEmpty(x.Modified)||string.CompareOrdinal(x.Modified,o.Value.Modified)<0||(x with{Modified=o.Value.Modified})!=o.Value)return false;}
            else if(x!=o.Value)return false;
        }
        var b=r.Target.Graph.Native;var n=a.Graph.Native;
        return b.Id==n.Id&&b.SchemaId==n.SchemaId&&b.Created==n.Created&&b.Filegroup==n.Filegroup&&
            n.MaxColumnId==b.MaxColumnId+r.Scope.Proposal.Added.Length&&n.Columns.Take(b.Columns.Length).SequenceEqual(b.Columns)&&
            n.Children.SequenceEqual(b.Children)&&n.Indexes.SequenceEqual(b.Indexes)&&n.Partitions.SequenceEqual(b.Partitions)&&
            n.Keys.SequenceEqual(b.Keys)&&n.Statistics.SequenceEqual(b.Statistics)&&r.Target.Layout.EmptyAfter(a.Layout,r.Scope.Proposal.Added.Any(c=>c.IsMax));
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        var p=r.Scope.Proposal;
        Need(source!=writer&&st.Connection==source&&Empty(r.Target.EmptyRows)&&
            (!p.Added.Any(c=>c.IsMax)||ExactMaxNativeLayout(p,r.Source.Layout,r.Source.Added))&&
            Describe(r.Scope.Source,r.Scope.Target,p.Table,p.Added.Select(c=>c.Key.Id).ToImmutableArray(),r.Scope.SourcePhysical,r.Scope.TargetPhysical) is {} fresh&&
            fresh.Proposal.ReviewSha256==p.ReviewSha256&&P.BindRequiredEmpty(p,r.Source.Added)?.BoundSha256==r.Bound.BoundSha256,"additional_required_empty_binding");
        await G.Writer(writer,wt,p.Table,ct);
        Need(Empty(await SqlServerRequiredEmptyAppend.Count(writer,wt,p.Table,true,ct)),"required_empty_nonempty");
        Need(Same(r.Source,await Read(source,st,r.Scope,true,false,false,ct))&&Same(r.Target,await Read(writer,wt,r.Scope,false,false,true,ct)),"additional_required_empty_stale");
        return new(r,writer,wt);
    }
    internal static async Task<string> BeginDispatch(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&!w.Dispatched,"additional_required_empty_witness");
        await G.Writer(writer,wt,r.Scope.Proposal.Table,ct);
        Need(Empty(await SqlServerRequiredEmptyAppend.Count(writer,wt,r.Scope.Proposal.Table,true,ct)),"required_empty_nonempty");
        Need(Same(r.Source,await Read(source,st,r.Scope,true,false,false,ct))&&Same(r.Target,await Read(writer,wt,r.Scope,false,false,true,ct))&&w.Begin(),"additional_required_empty_stale");
        return r.Scope.Proposal.Sql;
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&w.Dispatched&&w.After is null,"additional_required_empty_witness");
        await G.Writer(writer,wt,r.Scope.Proposal.Table,ct);
        var a=await Read(source,st,r.Scope,true,false,false,ct);var b=await Read(writer,wt,r.Scope,false,true,true,ct);
        Need(Same(r.Source,a)&&After(r,b),"additional_required_empty_postcondition");w.After=b;
    }
    internal static async Task VerifyRollbackAfterFailure(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Dispatched&&reader!=w.Writer&&Same(r.Target,await Read(reader,tx,r.Scope,false,false,false,ct)),"additional_required_empty_rollback");
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {Need(w.After is not null,"additional_required_empty_rollback_witness");await VerifyRollbackAfterFailure(r,w,reader,tx,ct);}
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Dispatched&&w.After is not null&&reader!=w.Writer,"additional_required_empty_commit_witness");
        var a=await Read(reader,tx,r.Scope,false,true,false,ct);
        Need(Same(w.After!,a)&&After(r,a),"additional_required_empty_committed");
    }
}
