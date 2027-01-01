using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Removal has its own independent global witness requirement. The
    // replacement witness cannot be presumed equivalent to DROP DEFAULT.
    public static bool RemoveDefaultFreshGlobalCatalogValidated=>true;
    public static bool IsBoundRemoveDefaultPlan(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&
        plan.Warnings.Any(w=>w.StartsWith(RemoveDefaultDraftWarningPrefix,StringComparison.Ordinal));

    internal static PostgreSqlRemoveDefaultExecution? PrepareRemoveDefaultExecutionDraft(ExportPlan plan,ComparisonReport report)
    {
        var original=UnboundRemoveDefaultDraftPlan(report,plan);
        if(original is null||!RemoveDefaultDraftReviews.TryGetValue(report,out var review))return null;
        var candidate=PrepareRemoveDefaultCandidate(original,report);
        if(candidate is null||candidate.Column.Key!=review.Column||candidate.Owner!=review.Owner||
            report.Target.CoverageLimits.Count(c=>c==candidate.RemovedEvidence)!=1)return null;
        var columns=report.Source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==candidate.Table.Schema&&o.Key.Parent==candidate.Table.Name)
            .Select(o=>(o.Key.Name,Definition:Parse<ColumnDef>(o.Definition))).OrderBy(c=>c.Definition.Position).ToArray();
        if(columns.Length is <1 or >64||columns.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()!=columns.Length||
            !columns.Select(c=>c.Definition.Position).SequenceEqual(Enumerable.Range(1,columns.Length))||
            columns.Any(c=>!OrdinaryDefaultColumn(c.Definition)||c.Definition.Default is not null))return null;
        var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(o=>o.Id==candidate.Column.Id?candidate.Column:o),
            report.Target.CoverageLimits.Where(c=>c!=candidate.RemovedEvidence));
        return new(candidate,review,plan.PlanSha256,plan.ScriptSha256,report.SourceFingerprint,report.TargetFingerprint,expected.Fingerprint,
            columns.Select(c=>c.Name).ToImmutableArray(),GetRemoveDefaultProtectionDraft(report,plan,review));
    }
    public static PostgreSqlRemoveDefaultExecution? PrepareRemoveDefaultApply(ExportPlan plan,ComparisonReport report)
    {
        if(!RemoveDefaultNativeGatePassed||!RemoveDefaultFreshGlobalCatalogValidated)return null;
        // A flag alone can never confer authority. Independent real plan
        // protection and the dedicated Web writer orchestration are required.
        return PrepareDefaultWriterProtectionApply(plan,report) is not null?PrepareRemoveDefaultExecutionDraft(plan,report):null;
    }
}

/// <summary>Draft execution contract; cannot confer mutation authority.</summary>
public sealed class PostgreSqlRemoveDefaultExecution
{
    private readonly PostgreSqlAdapter.RemoveDefaultCandidate candidate;
    private readonly PostgreSqlAdapter.RemoveDefaultReview review;
    private readonly string planHash,scriptHash,sourceFingerprint,targetFingerprint,expectedTargetFingerprint;
    private readonly ImmutableArray<string> columns;
    internal PostgreSqlAdapter.RemoveDefaultProtectionDraft? Protection{get;}
    internal PostgreSqlRemoveDefaultExecution(PostgreSqlAdapter.RemoveDefaultCandidate candidate,PostgreSqlAdapter.RemoveDefaultReview review,
        string planHash,string scriptHash,string sourceFingerprint,string targetFingerprint,string expectedTargetFingerprint,ImmutableArray<string> columns,
        PostgreSqlAdapter.RemoveDefaultProtectionDraft? protection=null)
    {this.candidate=candidate;this.review=review;this.planHash=planHash;this.scriptHash=scriptHash;this.sourceFingerprint=sourceFingerprint;this.targetFingerprint=targetFingerprint;this.expectedTargetFingerprint=expectedTargetFingerprint;this.columns=columns;Protection=protection;}
    public string ReviewSha256=>review.ReviewHash;
    public string SqlSha256=>ModelJson.Hash(candidate.Sql);
    // DROP DEFAULT does not delete existing rows, but it changes future INSERT
    // behavior. The explicit destructive confirmation is independent of the
    // ordinary manual export selection (which is intentionally unchanged).
    public bool RequiresExplicitDestructiveConfirmation=>true;
    public string FutureInsertEffect=>candidate.RequiredColumn?
        "Existing values and historical missing values must stay unchanged. Future omitted/DEFAULT inserts can fail the NOT NULL constraint.":
        "Existing values and historical missing values must stay unchanged. Future omitted/DEFAULT inserts can receive NULL.";
    [JsonIgnore] public string Sql=>candidate.Sql;
    [JsonIgnore] public ObjectKey Table=>candidate.Table;
    [JsonIgnore] public string RequiredOwner=>candidate.Owner;
    [JsonIgnore] public ImmutableArray<CatalogObject> Expected=>[candidate.Column];
    [JsonIgnore] public ImmutableArray<string> ExpectedRemovedCoverage=>[candidate.RemovedEvidence];

    public bool MatchesPlan(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&plan.PlanSha256==planHash&&plan.ScriptSha256==scriptHash&&
        plan.SourceFingerprint==sourceFingerprint&&plan.TargetFingerprint==targetFingerprint&&plan.Changes.Length==1&&plan.Changes[0].Key==review.Column&&
        plan.Changes[0].Action==ChangeAction.Change&&plan.Requested.SequenceEqual([review.Column.Id])&&plan.Included.SequenceEqual([review.Column.Id])&&
        !plan.DestructiveAllowed&&plan.AddedDependencies.IsEmpty;
    public void RequireExecutionAvailable()
    {
        if(!PostgreSqlAdapter.RemoveDefaultNativeGatePassed)
            throw new PlanBlockedException("pg_remove_default_not_validated","DEFAULT removal requires independently admitted native validation.");
        if(!PostgreSqlAdapter.RemoveDefaultFreshGlobalCatalogValidated)
            throw new PlanBlockedException("pg_remove_default_global_freshness","DEFAULT removal lacks an admitted fresh global catalog witness.");
        RequireIndependentGlobalWitnessUnderLock();
    }
    private static void RequireIndependentGlobalWitnessUnderLock()=>
        throw new PlanBlockedException("pg_remove_default_global_freshness","Complete independent global freshness under the original writer lock is not implemented.");

    // Only internal draft observations below; the normal dispatcher has no
    // writer hooks for them until global freshness has been admitted.
    internal sealed record RowDigest(int Count,string Sha256);
    internal sealed class RowsWitness(NpgsqlTransaction writer,RowDigest source,RowDigest target)
    {
        internal readonly NpgsqlTransaction Writer=writer;
        internal readonly RowDigest Source=source,Target=target;
    }
    private const int MaximumRows=100000;
    private static string Q(string value)=>"\""+value.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";
    private static void BoundTransactions(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx)
    {
        if(ReferenceEquals(source,writer)||!ReferenceEquals(sourceTx.Connection,source)||!ReferenceEquals(writerTx.Connection,writer)||
            sourceTx.IsolationLevel!=IsolationLevel.RepeatableRead||writerTx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("pg_remove_default_transaction","Distinct source reader and serializable writer transactions required.");
    }
    private async Task RequireWriterLockAndSourceReadOnly(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CancellationToken token)
    {
        await using(var read=source.CreateCommand())
        {
            read.Transaction=sourceTx;read.CommandTimeout=5;read.CommandText="SELECT current_setting('transaction_read_only')='on' AND current_user=session_user";
            if(await read.ExecuteScalarAsync(token) is not true)throw new PlanBlockedException("pg_remove_default_transaction","Source reader transaction must be read-only.");
        }
        await using var q=writer.CreateCommand();q.Transaction=writerTx;q.CommandTimeout=5;
        q.CommandText="""
SELECT current_setting('transaction_read_only')='off' AND current_user=session_user
AND EXISTS(SELECT 1 FROM pg_catalog.pg_locks l
 WHERE l.pid=pg_catalog.pg_backend_pid() AND l.locktype='relation' AND l.mode='AccessExclusiveLock' AND l.granted
 AND l.relation::bigint=@relation AND l.database::bigint=@database)
""";
        q.Parameters.AddWithValue("relation",review.Target.Historical.RelationOid);
        q.Parameters.AddWithValue("database",review.Target.DatabaseOid);
        if(await q.ExecuteScalarAsync(token) is not true)throw new PlanBlockedException("pg_remove_default_lock","Exact destination relation lock not established.");
    }

    // Fixed-width per-cell serialization; NULL and zero are different, rows
    // are ordered lexicographically using native integer NULLS FIRST, and
    // duplicates are retained. Only count/digest remains in memory.
    internal sealed class RowProof(int width):IDisposable
    {
        private readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int count;
        internal void Append(ReadOnlySpan<int?> values)
        {
            if(width is <1 or >64||values.Length!=width||++count>MaximumRows)
                throw new PlanBlockedException("pg_remove_default_row_bound","Complete bounded int4 row proof unavailable.");
            Span<byte> b=stackalloc byte[5];
            foreach(var value in values)
            {
                b[0]=(byte)(value.HasValue?1:0);
                BinaryPrimitives.WriteInt32BigEndian(b[1..],value.GetValueOrDefault());hash.AppendData(b);
            }
        }
        internal RowDigest Finish()=>new(count,Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
        public void Dispose()=>hash.Dispose();
    }

    private async Task<RowDigest> ReadRows(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        if(columns.IsDefaultOrEmpty||columns.Length>64||columns.Distinct(StringComparer.Ordinal).Count()!=columns.Length)
            throw new PlanBlockedException("pg_remove_default_rows_scope","Reviewed native integer row shape unavailable.");
        var projection=columns.Select(Q).ToArray();
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="SELECT "+string.Join(",",projection)+" FROM "+Q(Table.Schema)+"."+Q(Table.Name)+
            " ORDER BY "+string.Join(",",projection.Select(x=>x+" NULLS FIRST"))+" LIMIT "+(MaximumRows+1).ToString(CultureInfo.InvariantCulture);
        await using var reader=await q.ExecuteReaderAsync(token);
        if(reader.FieldCount!=columns.Length||Enumerable.Range(0,reader.FieldCount).Any(i=>reader.GetFieldType(i)!=typeof(int)||reader.GetDataTypeName(i) is not("integer" or "int4")))
            throw new PlanBlockedException("pg_remove_default_rows_scope","Native integer row shape changed.");
        using var proof=new RowProof(columns.Length);var values=new int?[columns.Length];
        while(await reader.ReadAsync(token))
        {
            for(int i=0;i<values.Length;i++)values[i]=reader.IsDBNull(i)?null:reader.GetInt32(i);
            proof.Append(values);
        }
        return proof.Finish();
    }
    internal async Task<RowsWitness> VerifyBefore(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,
        CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,CancellationToken token)
    {
        RequireExecutionAvailable();
        BoundTransactions(source,sourceTx,writer,writerTx);
        if(sourceCatalog.Engine!=Engine.PostgreSql||targetCatalog.Engine!=Engine.PostgreSql||sourceCatalog.Fingerprint!=sourceFingerprint||targetCatalog.Fingerprint!=targetFingerprint)
            throw new PlanBlockedException("pg_remove_default_stale","Reviewed catalog changed.");
        await RequireWriterLockAndSourceReadOnly(source,sourceTx,writer,writerTx,token);
        var a=await PostgreSqlAdapter.ReadScopedRemoveDefault(source,sourceTx,review.Column,false,token);
        var b=await PostgreSqlAdapter.ReadScopedRemoveDefault(writer,writerTx,review.Column,true,token);
        if(a!=review.Source||!PostgreSqlAdapter.MatchesScopedRemoveDefaultWriter(review,b))
            throw new PlanBlockedException("pg_remove_default_stale","Scoped source absence, writer identity or destination default changed.");
        var rows=new RowsWitness(writerTx,await ReadRows(source,sourceTx,token),await ReadRows(writer,writerTx,token));
        RequireIndependentGlobalWitnessUnderLock();return rows;
    }
    internal async Task VerifyAfter(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,
        CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,RowsWitness before,CancellationToken token)
    {
        RequireExecutionAvailable();
        BoundTransactions(source,sourceTx,writer,writerTx);
        if(!ReferenceEquals(before.Writer,writerTx)||!MatchesPostCatalog(sourceCatalog,targetCatalog))
            throw new PlanBlockedException("pg_remove_default_postcondition","Selected/unselected catalog, coverage or writer transaction differs.");
        await RequireWriterLockAndSourceReadOnly(source,sourceTx,writer,writerTx,token);
        var a=await PostgreSqlAdapter.ReadScopedRemoveDefault(source,sourceTx,review.Column,false,token);
        var b=await PostgreSqlAdapter.ReadScopedRemoveDefault(writer,writerTx,review.Column,false,token);
        if(a!=review.Source||!PostgreSqlAdapter.MatchesScopedRemoveDefaultPostcondition(review,b))
            throw new PlanBlockedException("pg_remove_default_postcondition","Scoped removal identity, absence or historical value changed.");
        if(await ReadRows(source,sourceTx,token)!=before.Source||await ReadRows(writer,writerTx,token)!=before.Target)
            throw new PlanBlockedException("pg_remove_default_rows","Reviewed source or existing destination row multiset changed.");
        RequireIndependentGlobalWitnessUnderLock();
    }
    internal bool MatchesPostCatalog(CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog)=>
        sourceCatalog.Engine==Engine.PostgreSql&&targetCatalog.Engine==Engine.PostgreSql&&
        sourceCatalog.Fingerprint==sourceFingerprint&&targetCatalog.Fingerprint==expectedTargetFingerprint;
}
