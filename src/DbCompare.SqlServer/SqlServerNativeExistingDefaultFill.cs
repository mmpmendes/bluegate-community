using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Distinct closed historical-data operation. Never a fallback from direct
// NOT NULL, ADD DEFAULT, or reconstruction. Exact user effect and complete
// destination tuple witness are bound before any UPDATE is allowed.
internal static class SqlServerNativeExistingDefaultFill
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Proposal(SqlServerDirectNullabilityContract.Proposal Direct,ObjectKey Constraint,string Definition,
        SqlServerIntegerDefaultContract.Literal Literal,string Update)
    {
        internal bool CanApply=>false;
        internal string Tighten=>Direct.Sql;
    }
    internal sealed record Association(int ObjectId,int TableId,int Ordinal,string Name,string Definition,string Created,string Modified);
    internal sealed record Effect(int Rows,int NullCount,string ValuesSha256,string ExpectedSha256);
    internal sealed class Review(Proposal proposal,SqlServerNativeDirectNullability.Review native,Association source,Association target,
        ImmutableArray<ImmutableArray<NativeScalarValue>> rows,Effect effect,string digest)
    {
        internal Proposal Proposal{get;}=proposal;internal SqlServerNativeDirectNullability.Review Native{get;}=native;
        internal Association Source{get;}=source;internal Association Target{get;}=target;
        internal ImmutableArray<ImmutableArray<NativeScalarValue>> Rows{get;}=rows;internal Effect Effect{get;}=effect;
        internal string Digest{get;}=digest;
        int used;internal bool Consume()=>Interlocked.Exchange(ref used,1)==0;
    }
    internal sealed record Consent(string Digest,int NullCount,bool Reviewed,bool HistoricalEffectConfirmed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction transaction)
    {
        internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=transaction;
        internal bool Updated{get;set;}internal string? UpdatedPhysicalInventory{get;set;}internal SqlServerNativeDirectNullability.Side? Verified{get;set;}
    }
    static string Q(string x)=>"["+x.Replace("]","]]",StringComparison.Ordinal)+"]";
    static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact confirmed existing DEFAULT fill evidence unavailable.");}
    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        try
        {
            var p=SqlServerDirectNullabilityContract.AnalyzeForFill(source,target,column);
            if(p is not {Direction:SqlServerDirectNullabilityContract.Direction.Tighten})return null;
            var old=p.Before.Single(c=>c.Key==column);
            var type=old.Type.Kind switch{NativeScalarKind.Int=>OrdinaryIntegerType.Int,NativeScalarKind.BigInt=>OrdinaryIntegerType.BigInt,_=>(OrdinaryIntegerType?)null};
            if(type is null)return null;
            var col=target.Objects.Single(o=>o.Key==column);
            var definition=S(JsonNode.Parse(col.Definition),"defaultDefinition");
            if(definition is null||SqlServerIntegerDefaultContract.Parse(definition,type.Value) is not {} literal)return null;
            var constraint=target.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Constraint&&o.Key.Schema==p.Table.Schema&&o.Key.Parent==p.Table.Name&&
                S(JsonNode.Parse(o.Definition),"type_desc")=="DEFAULT_CONSTRAINT"&&S(JsonNode.Parse(o.Definition),"constraintColumn")==column.Name);
            if(constraint is not {Supported:true}||!p.PreservedComponents.Contains(constraint.Key)||S(JsonNode.Parse(constraint.Definition),"definition")!=definition)return null;
            return new(p,constraint.Key,definition,literal,"UPDATE "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+" SET "+Q(column.Name)+" = DEFAULT WHERE "+Q(column.Name)+" IS NULL;");
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return null;}
    }
    internal static ImmutableArray<ImmutableArray<NativeScalarValue>> Filled(Proposal p,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        if(rows.IsDefault)return default;
        int ix=p.Direct.Before.Single(c=>c.Key==p.Direct.Column).Ordinal-1;
        return rows.Select(row=>row.IsDefault||row.Length!=p.Direct.Before.Length?throw new PlanBlockedException("native_fill_rows","Exact tuple required."):
            row[ix].Kind==NativeScalarValueKind.Null?row.SetItem(ix,NativeScalarValue.Integer(p.Literal.Value)):row).ToImmutableArray();
    }
    internal static Effect? DescribeEffect(Proposal p,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        try
        {
            if(rows.IsDefaultOrEmpty||rows.Length>10000)return null;
            int ix=p.Direct.Before.Single(c=>c.Key==p.Direct.Column).Ordinal-1;
            if(rows.Any(r=>r.IsDefault||r.Length!=p.Direct.Before.Length||r.Any(v=>v is null)))return null;
            var missing=rows.Count(r=>r[ix].Kind==NativeScalarValueKind.Null);if(missing==0)return null;
            var bound=new NativeScalarWitnessLimits(10000,8L*1024*1024);
            var old=NativeScalarWitness.Capture(p.Direct.Before,rows,bound,projection:"sql_existing_default_fill_before_v1");
            var expected=NativeScalarWitness.Capture(p.Direct.After,Filled(p,rows),bound,projection:"sql_existing_default_fill_after_v1");
            return new(rows.Length,missing,old.ValueSha256,expected.ValueSha256);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }
    internal static bool Accepts(Review r,Consent c)=>c.Reviewed&&c.HistoricalEffectConfirmed&&c.BackupConfirmed&&c.MaintenanceConfirmed&&
        c.Digest==r.Digest&&c.NullCount==r.Effect.NullCount&&c.NullCount>0;
    static async Task<Association?> ReadDefault(SqlConnection db,SqlTransaction tx,Proposal p,SqlServerNativeDirectNullability.Side side,CancellationToken token)
    {
        if(tx.Connection!=db||!side.Acl.Physical.Objects.TryGetValue(p.Direct.Table.Id,out var table))return null;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;q.CommandText="""
SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,CONVERT(varchar(30),o.create_date,126),CONVERT(varchar(30),o.modify_date,126)
FROM sys.default_constraints d JOIN sys.objects o ON o.object_id=d.object_id JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
WHERE d.parent_object_id=@table AND CONVERT(varbinary(256),d.name)=CONVERT(varbinary(256),@name) AND c.default_object_id=d.object_id
 AND CONVERT(varbinary(256),c.name)=CONVERT(varbinary(256),@column) AND d.is_system_named=0
 AND HAS_PERMS_BY_NAME('sys.default_constraints','OBJECT','SELECT')=1;
""";
        q.Parameters.Add("@table",SqlDbType.Int).Value=table.ObjectId;q.Parameters.Add("@name",SqlDbType.NVarChar,128).Value=p.Constraint.Name;
        q.Parameters.Add("@column",SqlDbType.NVarChar,128).Value=p.Direct.Column.Name;
        await using var rd=await q.ExecuteReaderAsync(token);
        if(!await rd.ReadAsync(token)||Enumerable.Range(0,7).Any(rd.IsDBNull))return null;
        var a=new Association(rd.GetInt32(0),rd.GetInt32(1),rd.GetInt32(2),rd.GetString(3),rd.GetString(4),rd.GetString(5),rd.GetString(6));
        return !await rd.ReadAsync(token)&&a.ObjectId>0&&a.TableId==table.ObjectId&&a.Ordinal==p.Direct.Before.Single(c=>c.Key==p.Direct.Column).Ordinal&&
            a.Name==p.Constraint.Name&&a.Definition==p.Definition?a:null;
    }
    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey column,SqlConnection src,SqlTransaction st,
        SqlConnection dst,SqlTransaction dt,CancellationToken token)
    {
        var p=Analyze(report.Source,report.Target,column);if(p is null||src==dst)return null;
        var a=await SqlServerNativeDirectNullability.Read(src,st,p.Direct,report.Source,p.Direct.After,token,fillStatistics:true);
        var b=await SqlServerNativeDirectNullability.Read(dst,dt,p.Direct,report.Target,p.Direct.Before,token,fillStatistics:true);
        var contract=SqlServerDirectNullabilityContract.BindForFill(report,request,column,a?.Acl,b?.Acl);
        if(contract is null||a is null||b is null)return null;
        var se=await ReadDefault(src,st,p,a,token);var te=await ReadDefault(dst,dt,p,b,token);if(se is null||te is null)return null;
        var rows=await SqlServerNativeDirectNullability.Rows(dst,dt,p.Direct,false,false,token);var effect=DescribeEffect(p,rows);
        if(effect is null||!SqlServerNativeDirectNullability.Same(b,await SqlServerNativeDirectNullability.Read(dst,dt,p.Direct,report.Target,p.Direct.Before,token,fillStatistics:true)))return null;
        var native=new SqlServerNativeDirectNullability.Review(contract,a,b,report.Source,report.Target);
        var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_existing_default_fill_native_v1",Native=SqlServerNativeDirectNullability.Digest(native),
            Source=se,Target=te,p.Literal,p.Update,p.Tighten,Effect=effect}));
        return new(p,native,se,te,rows,effect,digest);
    }
    static async Task<SqlServerNativeDirectNullability.Side> Boundary(Review r,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,bool post,CancellationToken token,bool updated=false)
    {
        var p=r.Proposal.Direct;
        Need(src!=writer&&st.Connection==src&&wt.Connection==writer&&wt.IsolationLevel==IsolationLevel.Serializable,"native_fill_transaction");
        var a=await SqlServerNativeDirectNullability.Read(src,st,p,r.Native.SourceCatalog,p.After,token,fillStatistics:true);
        var b=await SqlServerNativeDirectNullability.Read(writer,wt,p,post?p.ExpectedTarget:r.Native.TargetCatalog,post?p.After:p.Before,token,fillStatistics:true);
        // Distinguish the failed proof without logging any catalogue data.
        Need(a is not null,"native_fill_boundary_source_unobserved");
        Need(b is not null,"native_fill_boundary_target_unobserved");
        Need(SqlServerNativeDirectNullability.Same(r.Native.Source,a),"native_fill_boundary_source_changed");
        Need(SqlServerDirectNullabilityContract.WriterMatches(r.Native.Contract,b!.Acl,post),"native_fill_boundary_writer_mismatch");
        Need(post?SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,r.Native.Target.PhysicalInventory,b.PhysicalInventory):
            updated?SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(p,r.Native.Target.PhysicalInventory,b.PhysicalInventory):r.Native.Target.PhysicalInventory==b.PhysicalInventory,
            post?"native_fill_boundary_post_physical_"+SqlServerNativeDirectNullability.PhysicalAfterMismatch(p,r.Native.Target.PhysicalInventory,b.PhysicalInventory):"native_fill_boundary_pre_physical");
        Need(await ReadDefault(src,st,r.Proposal,a!,token)==r.Source&&await ReadDefault(writer,wt,r.Proposal,b!,token)==r.Target,"native_fill_association");return b!;
    }
    internal static async Task<Witness> VerifyBefore(Review r,Consent consent,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(Accepts(r,consent)&&r.Consume(),"native_fill_consent");
        var p=r.Proposal.Direct;var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,p,false,true,token);
        Need(DescribeEffect(r.Proposal,rows)==r.Effect&&SqlServerNativeDirectNullability.SameRows(p.Before,r.Rows,rows),"native_fill_stale_rows");
        await Boundary(r,src,st,writer,wt,false,token);return new(r,writer,wt);
    }
    internal static async Task VerifyUpdated(Review r,Witness w,int affected,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&!w.Updated&&affected==r.Effect.NullCount,"native_fill_count");
        var p=r.Proposal.Direct;var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,p,false,true,token);
        Need(SqlServerNativeDirectNullability.SameRows(p.Before,Filled(r.Proposal,r.Rows),rows),"native_fill_values");
        w.UpdatedPhysicalInventory=(await Boundary(r,src,st,writer,wt,false,token,updated:true)).PhysicalInventory;w.Updated=true;
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Updated&&w.Verified is null,"native_fill_witness");
        var p=r.Proposal.Direct;var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,p,true,true,token);
        Need(SqlServerNativeDirectNullability.SameRows(p.After,Filled(r.Proposal,r.Rows),rows),"native_fill_values");
        var verified=await Boundary(r,src,st,writer,wt,true,token);
        Need(w.UpdatedPhysicalInventory is not null&&SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,w.UpdatedPhysicalInventory,verified.PhysicalInventory),"native_fill_statistics_after_update");
        w.Verified=verified;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Proposal.Direct;var side=await SqlServerNativeDirectNullability.Read(read,tx,p,r.Native.TargetCatalog,p.Before,token,fillStatistics:true);
        Need(w.Review==r&&w.Verified is not null&&side is not null&&w.UpdatedPhysicalInventory is not null&&
            SqlServerNativeDirectNullability.PhysicalAfterExistingFillRollback(p,r.Native.Target.PhysicalInventory,w.UpdatedPhysicalInventory,side.PhysicalInventory)&&
            SqlServerNativeDirectNullability.Same(r.Native.Target,side with{PhysicalInventory=r.Native.Target.PhysicalInventory})&&
            await ReadDefault(read,tx,r.Proposal,side!,token)==r.Target&&SqlServerNativeDirectNullability.SameRows(p.Before,r.Rows,
                await SqlServerNativeDirectNullability.Rows(read,tx,p,false,false,token)),"native_fill_rollback");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Proposal.Direct;var side=await SqlServerNativeDirectNullability.Read(read,tx,p,p.ExpectedTarget,p.After,token,fillStatistics:true);
        Need(w.Review==r&&w.Verified is not null&&side is not null&&w.Verified.PhysicalInventory==side.PhysicalInventory&&
            side.Acl.SecurityInventorySha256==r.Native.Target.Acl.SecurityInventorySha256&&side.Acl.PrincipalIdentitySha256==r.Native.Target.Acl.PrincipalIdentitySha256&&
            SqlServerDropExport.SameObservation(w.Verified.Acl.Physical,side.Acl.Physical)&&await ReadDefault(read,tx,r.Proposal,side!,token)==r.Target&&
            SqlServerNativeDirectNullability.SameRows(p.After,Filled(r.Proposal,r.Rows),await SqlServerNativeDirectNullability.Rows(read,tx,p,true,false,token)),
            "native_fill_commit");
    }
}
