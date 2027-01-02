using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAppendNullableColumns;
namespace DbCompare.SqlServer;

// Distinct native required suffix. No DEFAULT, data copying, filling,
// reconstruction, generic fallback or permission grants. Admission also requires the bound review.
internal static class SqlServerRequiredEmptyAppend
{
    internal static bool NativeGatePassed=>true;
    internal sealed record Scope(A.Scope Structure);
    internal sealed class Review(A.Review shape,long exactRows)
    {
        internal A.Review Shape{get;}=shape;
        internal long ExactRows{get;}=exactRows;
        internal bool CanApply=>false;
    }
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction transaction)
    {
        internal Review Review{get;}=review;
        internal SqlConnection Writer{get;}=writer;
        internal SqlTransaction Transaction{get;}=transaction;
        private int dispatched;
        internal bool Dispatched=>Volatile.Read(ref dispatched)==1;
        internal bool Begin()=>Interlocked.CompareExchange(ref dispatched,1,0)==0;
        internal A.Side? After{get;set;}
    }
    static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    static void Need(bool b,string code){if(!b)throw new PlanBlockedException(code,"Exact empty table required for direct NOT NULL append; no historical rows are changed.");}
    internal static bool CompleteEmpty(long? exactCount)=>exactCount==0;
    internal static Scope? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,DropObservation? left,DropObservation? right)
    {
        if(left is not {DdlSafe:true,Identity:not null}||right is not {DdlSafe:true,Identity:not null}||
            !SqlServerDropExport.Distinct(left.Identity,right.Identity)||!left.Objects.TryGetValue(table.Id,out var lp)||
            !right.Objects.TryGetValue(table.Id,out var rp)||lp.Type!="U"||rp.Type!="U"||
            lp.ObjectId<=0||rp.ObjectId<=0||lp.SchemaId<=0||rp.SchemaId<=0||
            A.ProjectRequiredEmpty(source,target,table,selection) is not {} p||
            p.Added.IsDefaultOrEmpty||p.Added.Any(c=>c.Nullable))return null;
        return new(new(p,source,target,left,right));
    }
    // COUNT_BIG is native and complete, not a metadata estimate, TOP sample,
    // masked filter or SUM of partitions. Ordinary scope independently bars
    // security policies. TABLOCKX/HOLDLOCK in SERIALIZABLE excludes inserts
    // until transaction completion. Readers also hold the table for this read.
    internal static async Task<long?> Count(SqlConnection db,SqlTransaction tx,ObjectKey table,bool writer,CancellationToken token)
    {
        if(tx.Connection!=db||writer&&tx.IsolationLevel!=IsolationLevel.Serializable)return null;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="SELECT COUNT_BIG(*) FROM "+Q(table.Schema)+"."+Q(table.Name)+(writer?" WITH (TABLOCKX,HOLDLOCK);":" WITH (TABLOCK,HOLDLOCK);");
        await using var r=await q.ExecuteReaderAsync(token);
        if(r.FieldCount!=1||!await r.ReadAsync(token)||r.IsDBNull(0)||r.GetFieldType(0)!=typeof(long))return null;
        long n=r.GetInt64(0);
        return n>=0&&!await r.ReadAsync(token)&&!await r.NextResultAsync(token)?n:null;
    }
    internal static async Task<Review?> Capture(Scope scope,SqlConnection source,SqlTransaction st,SqlConnection target,SqlTransaction tt,CancellationToken token)
    {
        var s=scope.Structure;
        if(source==target||st.Connection!=source||tt.Connection!=target||s.Proposal.Added.IsDefaultOrEmpty||s.Proposal.Added.Any(c=>c.Nullable))return null;
        if(await Count(target,tt,s.Proposal.Table,false,token) is not long exactRows||!CompleteEmpty(exactRows))return null;
        var a=await A.Read(source,st,s,true,false,token);var b=await A.Read(target,tt,s,false,false,token);
        if(a is null||b is null)return null;
        var shape=new A.Review(s,a,b);
        return A.SameReview(shape,a,b)?new(shape,exactRows):null;
    }
    internal static string Digest(Review r)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_append_required_empty_v1",Shape=A.Digest(r.Shape),HistoricalRows=r.ExactRows}));
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var s=r.Shape.Scope;
        Need(source!=writer&&st.Connection==source&&s.Proposal.Added.Length>0&&s.Proposal.Added.All(c=>!c.Nullable)&&CompleteEmpty(r.ExactRows),"required_empty_transaction");
        await A.Writer(writer,wt,s.Proposal.Table,token);
        Need(CompleteEmpty(await Count(writer,wt,s.Proposal.Table,true,token)),"required_empty_nonempty");
        var a=await A.Read(source,st,s,true,false,token);var b=await A.Read(writer,wt,s,false,false,token);
        Need(A.SameReview(r.Shape,a,b),"required_empty_stale");
        return new(r,writer,wt);
    }
    internal static async Task<string> BeginDispatch(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var s=r.Shape.Scope;
        Need(ReferenceEquals(r,w.Review)&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&!w.Dispatched,"required_empty_witness");
        await A.Writer(writer,wt,s.Proposal.Table,token);
        Need(CompleteEmpty(await Count(writer,wt,s.Proposal.Table,true,token)),"required_empty_nonempty");
        var a=await A.Read(source,st,s,true,false,token);var b=await A.Read(writer,wt,s,false,false,token);
        Need(A.SameReview(r.Shape,a,b)&&w.Begin(),"required_empty_stale");
        return s.Proposal.Sql;
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var s=r.Shape.Scope;
        Need(ReferenceEquals(r,w.Review)&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&w.Dispatched&&w.After is null,"required_empty_witness");
        await A.Writer(writer,wt,s.Proposal.Table,token);
        Need(CompleteEmpty(await Count(writer,wt,s.Proposal.Table,true,token)),"required_empty_post_rows");
        var a=await A.Read(source,st,s,true,false,token);var b=await A.Read(writer,wt,s,false,true,token);
        Need(A.SameReview(r.Shape,a,r.Shape.Before)&&A.MatchesAfter(r.Shape,b),"required_empty_postcondition");
        w.After=b;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        Need(w.After is not null,"required_empty_rollback");
        await VerifyRollbackAfterFailure(r,w,reader,tx,token);
    }
    // A confirmed rollback after any dispatched failure must be re-observed;
    // it need not have reached the successful VerifyAfter stage.
    internal static async Task VerifyRollbackAfterFailure(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        Need(ReferenceEquals(r,w.Review)&&w.Dispatched&&CompleteEmpty(await Count(reader,tx,r.Shape.Scope.Proposal.Table,false,token)),"required_empty_rollback");
        var b=await A.Read(reader,tx,r.Shape.Scope,false,false,token);
        Need(A.SameReview(r.Shape,r.Shape.Source,b),"required_empty_rollback");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        Need(ReferenceEquals(r,w.Review)&&w.After is not null&&w.Dispatched&&CompleteEmpty(await Count(reader,tx,r.Shape.Scope.Proposal.Table,false,token)),"required_empty_committed");
        var b=await A.Read(reader,tx,r.Shape.Scope,false,true,token);
        Need(A.MatchesAfter(r.Shape,b)&&b is not null&&SqlServerDropExport.SameObservation(w.After!.Physical,b.Physical)&&
            ModelJson.Hash(ModelJson.Serialize(b.Native))==ModelJson.Hash(ModelJson.Serialize(w.After.Native)),"required_empty_committed");
    }
}
