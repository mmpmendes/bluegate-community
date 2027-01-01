using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Only the private SET DEFAULT research contract uses this helper. It opens
    // a separate read-only transaction and never executes a mutation.
    internal static async Task<(ReadOnlyCatalogJournal Journal,string Principal,EndpointIdentity Endpoint,ExistingDefaultObservation Scoped)?>
        CaptureReplacementJournalSide(Endpoint endpoint,ObjectKey column,CancellationToken token)
    {
        try
        {
            await using var db=new NpgsqlConnection(SecretConnection(endpoint));await db.OpenAsync(token);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))
                await setup.ExecuteNonQueryAsync(token);
            string principal;
            await using(var q=new NpgsqlCommand("SELECT current_user::text,session_user::text",db,tx))
            await using(var r=await q.ExecuteReaderAsync(token)){
                if(!await r.ReadAsync(token)||r.GetString(0)!=r.GetString(1))return null;
                principal=r.GetString(0);if(await r.ReadAsync(token))return null;
            }
            var journal=await CaptureReadOnlyCatalogJournal(db,tx,token);
            if(journal is null)return null;
            // Scoped history and journal must be from this same read-only snapshot.
            var scoped=await ReadScopedExistingDefault(db,tx,column,token);
            if(scoped is null||scoped.Principal!=principal)return null;
            var identity=new EndpointIdentity(db.Host+":"+db.Port,db.Database);
            await tx.CommitAsync(token);return(journal,principal,identity,scoped);
        }
        catch(NpgsqlException){token.ThrowIfCancellationRequested();return null;}
        catch(PlanBlockedException){return null;}
        catch(InvalidOperationException){return null;}
    }
    internal static bool DistinctReplacementProtectionDatabases(IdentityDatabase left,IdentityDatabase right)=>DistinctIdentityDatabases(left,right);
}

// This addition is deliberately unconnected to Apply, its gates, or its
// unconditional global-freshness refusal. A match is read-only evidence only.
public sealed partial class PostgreSqlExistingDefaultReplacementExecution
{
    internal sealed record JournalDescriptor(PostgreSqlAdapter.IdentityDatabase Physical,EndpointIdentity Endpoint,
        string CatalogFingerprint,string JournalDigest,string Principal);
    // A caller-supplied digest is not a native row witness or a lock proof.
    internal sealed record DraftRows(long RelationOid,int Count,string MultisetDigest);
    private static bool Sha256(string? s)=>s is {Length:64}&&s.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool ReviewIdentity(PostgreSqlAdapter.ExistingDefaultObservation observed,JournalDescriptor journal)=>
        observed.ClusterId==journal.Physical.Cluster&&observed.DatabaseOid==journal.Physical.Oid&&observed.Database==journal.Physical.Name&&
        observed.Principal==journal.Principal;
    // Pure binding logic, also exercised with synthetic inputs offline. Actual
    // journal objects are only stored by CaptureReadOnlyProtection below.
    internal string? ProtectionDigestForReview(ExportPlan plan,string? approvedReview,
        PostgreSqlAdapter.DateProtectionIdentity source,PostgreSqlAdapter.DateProtectionIdentity target,
        JournalDescriptor? left,JournalDescriptor? right)
    {
        if(plan is null||source is null||target is null||left is null||right is null||!MatchesPlan(plan)||!Sha256(approvedReview)||approvedReview!=review.ReviewHash||
           !Sha256(review.PlanHash)||!Sha256(review.SqlHash)||review.SqlHash!=plan.ScriptSha256||
           !Sha256(left.JournalDigest)||!Sha256(right.JournalDigest)||left.CatalogFingerprint!=sourceFingerprint||right.CatalogFingerprint!=targetFingerprint||
           left.Endpoint!=plan.SourceEndpoint||right.Endpoint!=plan.TargetEndpoint||source==target||
           !source.Matches(left.Physical)||!target.Matches(right.Physical)||
           !PostgreSqlAdapter.DistinctReplacementProtectionDatabases(left.Physical,right.Physical)||
           !ReviewIdentity(review.Source,left)||!ReviewIdentity(review.Target,right))return null;
        return ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_existing_default_readonly_protection_v1",Plan=plan.PlanSha256,
            Script=plan.ScriptSha256,review.PlanHash,ScopedReview=review.ReviewHash,ExpectedWriter=expectedTargetFingerprint,
            ApprovedSource=source,ApprovedTarget=target,Source=left,Target=right}));
    }
    internal bool MatchesProtectionDigestForReview(ExportPlan plan,string? approvedReview,string? expectedDigest,
        PostgreSqlAdapter.DateProtectionIdentity source,PostgreSqlAdapter.DateProtectionIdentity target,JournalDescriptor? left,JournalDescriptor? right)=>
        expectedDigest is not null&&ProtectionDigestForReview(plan,approvedReview,source,target,left,right)==expectedDigest;
    // A weak key retains the captured journal only while the exact returned
    // manual plan exists. It is not exported and never grants execution.
    private sealed class ManualProtectionSlot {internal long Generation;internal ReadOnlyProtection? Value;}
    private static readonly ConditionalWeakTable<ExportPlan,ManualProtectionSlot> ManualProtections=new();
    internal static long ClearClosedManualProtection(ExportPlan plan)
    {
        var slot=ManualProtections.GetValue(plan,_=>new());
        lock(slot){slot.Value=null;return ++slot.Generation;}
    }
    internal static bool RememberClosedManualProtection(ExportPlan plan,long generation,ReadOnlyProtection? protection)
    {
        var slot=ManualProtections.GetValue(plan,_=>new());
        lock(slot)
        {
            if(slot.Generation!=generation||protection is null||!protection.MatchesExactReview(plan))return false;
            slot.Value=protection;return true;
        }
    }
    internal static ReadOnlyProtection? ForClosedManualReview(ExportPlan plan)
    {
        if(!ManualProtections.TryGetValue(plan,out var slot))return null;
        lock(slot)return slot.Value is { } protection&&protection.MatchesExactReview(plan)?protection:null;
    }
    internal sealed class ReadOnlyProtection
    {
        private readonly PostgreSqlExistingDefaultReplacementExecution owner;
        private readonly PostgreSqlAdapter.ReadOnlyCatalogJournal sourceJournal,targetJournal;
        private readonly JournalDescriptor source,target;
        private readonly PostgreSqlAdapter.DateProtectionIdentity approvedSource,approvedTarget;
        private readonly string reviewHash;
        internal string Digest{get;}
        private ReadOnlyProtection(PostgreSqlExistingDefaultReplacementExecution owner,
            PostgreSqlAdapter.ReadOnlyCatalogJournal sourceJournal,PostgreSqlAdapter.ReadOnlyCatalogJournal targetJournal,
            JournalDescriptor source,JournalDescriptor target,PostgreSqlAdapter.DateProtectionIdentity approvedSource,
            PostgreSqlAdapter.DateProtectionIdentity approvedTarget,string reviewHash,string digest)
        {this.owner=owner;this.sourceJournal=sourceJournal;this.targetJournal=targetJournal;this.source=source;this.target=target;
         this.approvedSource=approvedSource;this.approvedTarget=approvedTarget;this.reviewHash=reviewHash;Digest=digest;}
        internal static ReadOnlyProtection? Create(PostgreSqlExistingDefaultReplacementExecution owner,ExportPlan plan,string? reviewHash,
            PostgreSqlAdapter.DateProtectionIdentity approvedSource,PostgreSqlAdapter.DateProtectionIdentity approvedTarget,
            PostgreSqlAdapter.ReadOnlyCatalogJournal? left,PostgreSqlAdapter.ReadOnlyCatalogJournal? right,
            string sourcePrincipal,string targetPrincipal,EndpointIdentity sourceEndpoint,EndpointIdentity targetEndpoint,
            PostgreSqlAdapter.ExistingDefaultObservation? sourceScoped,PostgreSqlAdapter.ExistingDefaultObservation? targetScoped)
        {
            if(left is null||right is null||left.Endpoint!=sourceEndpoint||right.Endpoint!=targetEndpoint||
               !PostgreSqlAdapter.MatchesScopedExistingDefaultReader(owner.review,sourceScoped,targetScoped))return null;
            var source=new JournalDescriptor(left.Physical,sourceEndpoint,left.Fingerprint,left.Digest,sourcePrincipal);
            var target=new JournalDescriptor(right.Physical,targetEndpoint,right.Fingerprint,right.Digest,targetPrincipal);
            var digest=owner.ProtectionDigestForReview(plan,reviewHash,approvedSource,approvedTarget,source,target);
            return digest is null?null:new(owner,left,right,source,target,approvedSource,approvedTarget,reviewHash!,digest);
        }
        internal bool MatchesBinding(ExportPlan plan,string? approvedReview,string? expectedDigest,
            PostgreSqlAdapter.DateProtectionIdentity currentSource,PostgreSqlAdapter.DateProtectionIdentity currentTarget)=>
            expectedDigest is not null&&approvedReview==reviewHash&&currentSource==approvedSource&&currentTarget==approvedTarget&&
            owner.MatchesProtectionDigestForReview(plan,approvedReview,expectedDigest,currentSource,currentTarget,source,target)&&Digest==expectedDigest;
        // The stored binding is historical evidence only. A caller must still
        // perform separate fresh checks; this does not authorize an operation.
        internal bool MatchesExactReview(ExportPlan plan)=>MatchesBinding(plan,reviewHash,Digest,approvedSource,approvedTarget);
        // Both readers must be independent and their transactions already set
        // to canonical read-only by the caller. Never reads the writer state.
        internal async Task<bool> MatchesCommittedOriginal(ExportPlan plan,string? approvedReview,string? expectedDigest,
            PostgreSqlAdapter.DateProtectionIdentity currentSource,PostgreSqlAdapter.DateProtectionIdentity currentTarget,
            NpgsqlConnection a,NpgsqlTransaction at,NpgsqlConnection b,NpgsqlTransaction bt,CancellationToken token)
        {
            if(!MatchesBinding(plan,approvedReview,expectedDigest,currentSource,currentTarget)||ReferenceEquals(a,b)||
               !ReferenceEquals(at.Connection,a)||!ReferenceEquals(bt.Connection,b))return false;
            async Task<bool> Principal(NpgsqlConnection db,NpgsqlTransaction tx,string expected)
            {
                await using var q=new NpgsqlCommand("SELECT current_user::text,session_user::text",db,tx);
                await using var r=await q.ExecuteReaderAsync(token);
                return await r.ReadAsync(token)&&r.GetString(0)==expected&&r.GetString(1)==expected&&!await r.ReadAsync(token);
            }
            try{return await Principal(a,at,source.Principal)&&await Principal(b,bt,target.Principal)&&
                       await sourceJournal.Matches(a,at,token)&&await targetJournal.Matches(b,bt,token);}
            catch(NpgsqlException){token.ThrowIfCancellationRequested();return false;}
            catch(InvalidOperationException){return false;}
        }
        // Synthetic comparisons only; they cannot obtain rows or authorize a write.
        internal bool MatchesWriterOriginalDraft(ExportPlan plan,string? approvedReview,string? expectedDigest,
            PostgreSqlAdapter.DateProtectionIdentity currentSource,PostgreSqlAdapter.DateProtectionIdentity currentTarget,
            CatalogSnapshot sourceBefore,CatalogSnapshot writerBefore,PostgreSqlAdapter.ExistingDefaultObservation? originalSource,
            PostgreSqlAdapter.ExistingDefaultObservation? writerObservation,DraftRows? rows)=>
            MatchesBinding(plan,approvedReview,expectedDigest,currentSource,currentTarget)&&
            owner.MatchesWriterOriginalInputs(sourceBefore,writerBefore,originalSource,writerObservation,rows);
        internal bool MatchesWriterExpectedDraft(ExportPlan plan,string? approvedReview,string? expectedDigest,
            PostgreSqlAdapter.DateProtectionIdentity currentSource,PostgreSqlAdapter.DateProtectionIdentity currentTarget,
            CatalogSnapshot sourceAfter,CatalogSnapshot writerAfter,PostgreSqlAdapter.ExistingDefaultObservation? originalSource,
            PostgreSqlAdapter.ExistingDefaultObservation? writerObservation,DraftRows? before,DraftRows? after)=>
            MatchesBinding(plan,approvedReview,expectedDigest,currentSource,currentTarget)&&
            owner.MatchesWriterExpectedInputs(sourceAfter,writerAfter,originalSource,writerObservation,before,after);
    }
    internal static bool MatchesRowDraft(DraftRows? before,DraftRows? after,long relationOid)=>
        before is not null&&after is not null&&before==after&&before.RelationOid==relationOid&&relationOid>0&&
        before.Count is >=0 and <=100000&&Sha256(before.MultisetDigest);
    internal bool MatchesWriterOriginalInputs(CatalogSnapshot sourceBefore,CatalogSnapshot writerBefore,
        PostgreSqlAdapter.ExistingDefaultObservation? originalSource,PostgreSqlAdapter.ExistingDefaultObservation? writerObservation,DraftRows? rows)=>
        sourceBefore is not null&&writerBefore is not null&&sourceBefore.Engine==Engine.PostgreSql&&writerBefore.Engine==Engine.PostgreSql&&
        sourceBefore.Fingerprint==sourceFingerprint&&writerBefore.Fingerprint==targetFingerprint&&originalSource==review.Source&&
        PostgreSqlAdapter.MatchesScopedExistingDefaultWriter(review,writerObservation)&&
        MatchesRowDraft(rows,rows,review.Target.Historical.RelationOid);
    internal bool MatchesWriterExpectedInputs(CatalogSnapshot sourceAfter,CatalogSnapshot writerAfter,
        PostgreSqlAdapter.ExistingDefaultObservation? originalSource,PostgreSqlAdapter.ExistingDefaultObservation? writerObservation,
        DraftRows? before,DraftRows? after)=>
        sourceAfter is not null&&writerAfter is not null&&sourceAfter.Engine==Engine.PostgreSql&&writerAfter.Engine==Engine.PostgreSql&&
        sourceAfter.Fingerprint==sourceFingerprint&&writerAfter.Fingerprint==expectedTargetFingerprint&&originalSource==review.Source&&
        PostgreSqlAdapter.MatchesScopedExistingDefaultPostcondition(review,writerObservation)&&
        MatchesRowDraft(before,after,review.Target.Historical.RelationOid);
    // Manual review has no operator approval yet. Physical identities are
    // derived only from the actual captured journals and cross-checked against
    // the already reviewed scoped observations by ReadOnlyProtection.Create.
    internal async Task<ReadOnlyProtection?> CaptureManualReviewProtection(ExportPlan plan,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(plan is null||!MatchesPlan(plan)||!Sha256(review.ReviewHash))return null;
        var left=await PostgreSqlAdapter.CaptureReplacementJournalSide(source,review.Column,token);
        if(left is null)return null;
        var right=await PostgreSqlAdapter.CaptureReplacementJournalSide(target,review.Column,token);
        if(right is null)return null;
        static PostgreSqlAdapter.DateProtectionIdentity Observed(PostgreSqlAdapter.IdentityDatabase p)=>
            new(p.Name,p.Oid.ToString(System.Globalization.CultureInfo.InvariantCulture),p.Cluster,p.Address,p.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return ReadOnlyProtection.Create(this,plan,review.ReviewHash,Observed(left.Value.Journal.Physical),Observed(right.Value.Journal.Physical),
            left.Value.Journal,right.Value.Journal,left.Value.Principal,right.Value.Principal,left.Value.Endpoint,right.Value.Endpoint,
            left.Value.Scoped,right.Value.Scoped);
    }
    internal async Task<ReadOnlyProtection?> CaptureReadOnlyProtection(ExportPlan plan,string? approvedReview,
        Endpoint source,Endpoint target,PostgreSqlAdapter.DateProtectionIdentity approvedSource,
        PostgreSqlAdapter.DateProtectionIdentity approvedTarget,CancellationToken token)
    {
        // No endpoint is contacted for a mismatching plan or review.
        if(plan is null||approvedSource is null||approvedTarget is null||approvedSource==approvedTarget||!MatchesPlan(plan)||
           approvedReview!=review.ReviewHash||!Sha256(approvedReview)||
           approvedSource.Database!=review.Source.Database||approvedSource.DatabaseId!=review.Source.DatabaseOid.ToString(System.Globalization.CultureInfo.InvariantCulture)||approvedSource.ClusterId!=review.Source.ClusterId||
           approvedTarget.Database!=review.Target.Database||approvedTarget.DatabaseId!=review.Target.DatabaseOid.ToString(System.Globalization.CultureInfo.InvariantCulture)||approvedTarget.ClusterId!=review.Target.ClusterId)return null;
        var left=await PostgreSqlAdapter.CaptureReplacementJournalSide(source,review.Column,token);
        var right=await PostgreSqlAdapter.CaptureReplacementJournalSide(target,review.Column,token);
        if(left is null||right is null)return null;
        return ReadOnlyProtection.Create(this,plan,approvedReview,approvedSource,approvedTarget,
            left.Value.Journal,right.Value.Journal,left.Value.Principal,right.Value.Principal,left.Value.Endpoint,right.Value.Endpoint,
            left.Value.Scoped,right.Value.Scoped);
    }
}
