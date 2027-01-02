using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

public static class SqlServerRemoveDefaultApply
{
    // No runtime or environment override. Enable only in a separately reviewed
    // change after native/product validation.
    public static bool NativeGatePassed=>true;
    // Independently proven ordinary int NULL removal and future effect,
    // not a request-controlled bypass of the existing physical review.
    internal static bool IntNativeGatePassed=>true;
    internal static bool Qualified(RemoveDefaultValueType type)=>NativeGatePassed&&type switch
    {
        RemoveDefaultValueType.Int64=>true,
        RemoveDefaultValueType.Int32=>IntNativeGatePassed,
        _=>false
    };
    internal const string Granularity="Independent reviewed named DEFAULT removal (application only)";
    internal static void Remember(ComparisonReport report,SqlServerRemoveDefaultCandidate candidate)=>SqlServerScopedLegacyReview.Remember(report,candidate.Proposal.Constraint.Id,candidate);
    internal static SqlServerRemoveDefaultCandidate? For(ComparisonReport report,string id)=>SqlServerScopedLegacyReview.For<SqlServerRemoveDefaultCandidate>(report,id);
    internal static string Artifact(SqlServerRemoveDefaultCandidate c)=>
        "-- Bluegate application-only SQL Server DEFAULT removal; NOT a standalone executable export.\n-- Review SHA-256: "+c.ReviewSha256+
        "\n-- Actual command SHA-256: "+c.SqlSha256+"\nTHROW 50000, 'Application-only review: use the approved Bluegate transaction', 1;\n"+c.Proposal.Sql+"\n";
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,SqlServerRemoveDefaultCandidate candidate)
    {
        Planning.ValidateFingerprints(report,request);var id=candidate.Proposal.Constraint.Id;
        if(!Qualified(candidate.Proposal.ValueType)||report.Engine!=Engine.SqlServer||selected.Length!=1||request.ObjectIds.Length!=1||selected[0]!=id||request.ObjectIds[0]!=id||
            !request.AllowDestructive||request.IncludeDependencies||!ReferenceEquals(For(report,candidate.Proposal.Constraint.Id),candidate))
            throw new PlanBlockedException("remove_default_selection","Review a single DEFAULT removal with explicit destructive approval; no mixed operation.");
        var d=report.Differences.SingleOrDefault(x=>x.Id==id);
        if(d is not {Action:ChangeAction.Remove,ExportSupported:true}||d.SelectionGranularity!=Granularity||!d.Dependencies.IsEmpty||
            !d.Risks.Contains(Risk.PossibleDataLoss)||d.SourceDefinition is not null)
            throw new PlanBlockedException("remove_default_review","The exact typed DEFAULT removal review is unavailable.");
        return Planning.CreatePlan(report,request,selected,Artifact(candidate),[
            "Application-only review; the standalone artifact stops without mutation.",
            candidate.Proposal.ValueType==RemoveDefaultValueType.Int32?
                "Removes ONE explicitly named positive integer DEFAULT "+candidate.Proposal.Definition+" from an independent SQL Server 2022 int NULL column. Existing values remain unchanged; future omitted inserts may yield NULL instead of the old literal. Review external callers.":
                "Removes ONE explicitly named positive integer DEFAULT from an independent SQL Server 2022 bigint NULL column. Existing values remain unchanged; future omitted inserts may yield NULL instead of the old literal. Review external callers.",
            "Distinct ordinary writer with existing SELECT and ALTER, exclusive maintenance approval and table lock, complete metadata, no enabled DDL triggers, fresh native identity, and catalog/row multiset postconditions. No permissions are granted. Scan is limited to 100000 existing rows."]);
    }
    public static SqlServerRemoveDefaultExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!NativeGatePassed||SqlServerScopedLegacyReview.ForSelection<SqlServerRemoveDefaultCandidate>(report,plan) is not { } c||!Qualified(c.Proposal.ValueType)||plan.Engine!=Engine.SqlServer||plan.Changes.Length!=1||
            plan.Changes[0].Key!=c.Proposal.Constraint||plan.Changes[0].Action!=ChangeAction.Remove||!plan.AddedDependencies.IsEmpty)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var rebuilt=Plan(report,request,plan.Included,c);
            return rebuilt.PlanSha256==plan.PlanSha256&&rebuilt.Script==plan.Script?new(c):null;
        }
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
}
public sealed class SqlServerRemoveDefaultExecution
{
    private readonly SqlServerRemoveDefaultCandidate candidate;
    internal SqlServerRemoveDefaultExecution(SqlServerRemoveDefaultCandidate candidate)=>this.candidate=candidate;
    public string ReviewSha256=>candidate.ReviewSha256;
    public string SqlSha256=>candidate.SqlSha256;
    [JsonIgnore] public bool ExecutionQualified=>SqlServerRemoveDefaultApply.Qualified(candidate.Proposal.ValueType);
    [JsonIgnore] public string Sql=>candidate.Proposal.Sql;
    [JsonIgnore] public ObjectKey Table=>candidate.Proposal.Table;
    [JsonIgnore] public ObjectKey Removed=>candidate.Proposal.Constraint;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>candidate.Proposal.ExpectedSelected;
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static void Transaction(SqlConnection db,SqlTransaction tx)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("remove_default_transaction","DEFAULT removal requires the reviewed serializable writer transaction.");
    }
    public async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Transaction(db,tx);
        if(!ExecutionQualified)throw new PlanBlockedException("remove_default_not_validated","The exact native DEFAULT removal type is not qualified.");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 THEN 1 ELSE 0 END;";
        q.Parameters.AddWithValue("@table",Q(Table.Schema)+"."+Q(Table.Name));
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)
            throw new PlanBlockedException("remove_default_writer","Distinct ordinary writer with already effective ALTER and SELECT required.");
    }
    // Complete bounded canonical multiset of the sole native integer NULL column. Only
    // a digest stays in memory; no row content is returned or logged.
    private async Task<string> Rows(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Transaction(db,tx);
        var col=Q(candidate.Proposal.Column.Name);
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="SELECT TOP (100001) "+col+" FROM "+Q(Table.Schema)+"."+Q(Table.Name)+" ORDER BY "+col+";";
        await using var r=await q.ExecuteReaderAsync(token);
        // Native type is witnessed by the typed proposal, the exact bound
        // catalog, and this reader; never infer the getter from numeric values.
        var isInt=candidate.Proposal.ValueType==RemoveDefaultValueType.Int32;
        if(!ExecutionQualified||r.GetFieldType(0)!=(isInt?typeof(int):typeof(long)))
            throw new PlanBlockedException("remove_default_rows","Native integer row type does not match the reviewed column.");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes=new byte[9];int rows=0;
        while(await r.ReadAsync(token))
        {
            if(++rows>100000)throw new PlanBlockedException("remove_default_row_limit","Row proof limit exceeded; no mutation may be committed.");
            Array.Clear(bytes);if(!r.IsDBNull(0)){bytes[0]=1;BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(1),isInt?r.GetInt32(0):r.GetInt64(0));}
            hash.AppendData(bytes);
        }
        return rows.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+Convert.ToHexString(hash.GetHashAndReset());
    }
    private async Task<(SqlServerRemoveDefaultEvidence.Bound?,SqlServerRemoveDefaultEvidence.Bound?)> Observe(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,bool after,CancellationToken token)
    {
        Transaction(writer,writerTx);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("remove_default_identity","Distinct active source and writer observations required.");
        var p=candidate.Proposal;
        var a=await SqlServerRemoveDefaultEvidence.Read(source,sourceTx,p.Constraint,p.Column,false,token);
        var b=await SqlServerRemoveDefaultEvidence.Read(writer,writerTx,p.Constraint,p.Column,!after,token);
        return(a,b);
    }
    public async Task<string> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        var (a,b)=await Observe(source,sourceTx,writer,writerTx,false,token);
        if(!SqlServerRemoveDefaultEvidence.MatchesBefore(candidate.Evidence,a,b))throw new PlanBlockedException("stale_remove_default_review","Catalog or physical identity changed before removal.");
        return await Rows(writer,writerTx,token);
    }
    public async Task VerifyAfter(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,string reviewedRows,CancellationToken token)
    {
        if(await Rows(writer,writerTx,token)!=reviewedRows)throw new PlanBlockedException("remove_default_rows","Existing row multiset changed.");
        var (a,b)=await Observe(source,sourceTx,writer,writerTx,true,token);
        if(!SqlServerRemoveDefaultEvidence.MatchesAfter(candidate.Evidence,a,b))throw new PlanBlockedException("remove_default_postcondition","Catalog or native identity differs after DEFAULT removal.");
    }
}
