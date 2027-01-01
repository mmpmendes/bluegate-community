using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Diagnostic, exact manual plan evidence only. No ADD DEFAULT execution
    // authority: the existing writer policies and all admission bits stay closed.
    private static readonly ConditionalWeakTable<ExportPlan,AddDefaultReviewProtection> AddDefaultReviewProtections=new();
    private sealed record AddDefaultReviewSide(ReadOnlyCatalogJournal Journal,PostgreSqlAddDefaultHistory History,AddDefaultRelation Relation,string Principal);
    private sealed class AddDefaultReviewProtection(ExportPlan original,AddDefaultReviewSide source,AddDefaultReviewSide target,
        DateProtectionIdentity left,DateProtectionIdentity right,string physicalHash,string digest)
    {
        internal string Digest=>digest;
        internal AddDefaultReviewSide Source=>source;
        internal AddDefaultReviewSide Target=>target;
        internal bool MatchesPhysical(DateProtectionIdentity a,DateProtectionIdentity b)=>a==left&&b==right;
        internal bool Matches(ExportPlan plan)=>plan.PlanSha256==original.PlanSha256&&plan.ScriptSha256==original.ScriptSha256&&
            plan.SourceFingerprint==source.Journal.Fingerprint&&plan.TargetFingerprint==target.Journal.Fingerprint&&
            plan.SourceEndpoint==source.Journal.Endpoint&&plan.TargetEndpoint==target.Journal.Endpoint&&left.Matches(source.Journal.Physical)&&right.Matches(target.Journal.Physical)&&
            DistinctIdentityDatabases(source.Journal.Physical,target.Journal.Physical)&&IsLowerHex(physicalHash)&&IsLowerHex(Digest);
        internal async Task<bool> MatchesCommitted(ExportPlan plan,string expectedDigest,DateProtectionIdentity a,DateProtectionIdentity b,
            NpgsqlConnection sourceDb,NpgsqlTransaction sourceTx,NpgsqlConnection targetDb,NpgsqlTransaction targetTx,CancellationToken ct)
        {
            if(!Matches(plan)||expectedDigest!=Digest||a!=left||b!=right||ReferenceEquals(sourceDb,targetDb)||sourceTx.Connection!=sourceDb||
                targetTx.Connection!=targetDb||sourceTx.IsolationLevel!=IsolationLevel.RepeatableRead||targetTx.IsolationLevel!=IsolationLevel.RepeatableRead)return false;
            var key=plan.Changes[0].Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent!);
            async Task<bool> Read(AddDefaultReviewSide expected,NpgsqlConnection db,NpgsqlTransaction tx,bool targetSide)
            {
                await using var q=new NpgsqlCommand("SELECT current_user::text=@principal AND current_user=session_user AND current_setting('transaction_read_only')='on' AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on'",db,tx){CommandTimeout=8};
                q.Parameters.AddWithValue("principal",expected.Principal);
                if(await q.ExecuteScalarAsync(ct) is not true||!await expected.Journal.Matches(db,tx,ct))return false;
                var history=targetSide?await ObserveAddDefaultHistoryWithoutDefaults(db,tx,table,ct):await ObserveAddDefaultHistory(db,tx,table,ct);
                return SameAddDefaultHistory(expected.History,history)&&await ReadAddDefaultRelation(db,tx,table,ct)==expected.Relation;
            }
            try{return await Read(source,sourceDb,sourceTx,false)&&await Read(target,targetDb,targetTx,true);}
            catch(Exception e) when(e is NpgsqlException or InvalidOperationException or PlanBlockedException or ArgumentException or System.Text.Json.JsonException){ct.ThrowIfCancellationRequested();return false;}
        }
    }
    // Real fresh reader revalidation of the original committed state; never
    // acquires a lock or executes a mutation itself.
    public static Task<bool> MatchesCommittedAddDefaultReview(ExportPlan plan,string expectedDigest,DateProtectionIdentity source,DateProtectionIdentity target,
        NpgsqlConnection a,NpgsqlTransaction at,NpgsqlConnection b,NpgsqlTransaction bt,CancellationToken ct)=>
        AddDefaultReviewProtections.TryGetValue(plan,out var proof)?
            proof.MatchesCommitted(plan,expectedDigest,source,target,a,at,b,bt,ct):Task.FromResult(false);
    public static string? CapturedAddDefaultReviewDigest(ExportPlan plan)=>
        AddDefaultReviewProtections.TryGetValue(plan,out var proof)&&proof.Matches(plan)?proof.Digest:null;

    public static async Task CaptureAddDefaultReviewProtection(ExportPlan plan,ComparisonReport report,DateProtectionIdentity left,DateProtectionIdentity right,
        string physicalHash,NpgsqlConnection a,NpgsqlTransaction at,NpgsqlConnection b,NpgsqlTransaction bt,CancellationToken ct)
    {
        if(ReferenceEquals(a,b)||at.Connection!=a||bt.Connection!=b||at.IsolationLevel!=IsolationLevel.RepeatableRead||
            bt.IsolationLevel!=IsolationLevel.RepeatableRead||left==right||!IsLowerHex(physicalHash))return;
        var candidate=PrepareNewIntegerDefaultCandidate(plan,report);
        if(candidate is null)return;
        var key=plan.Changes[0].Key;
        async Task<AddDefaultReviewSide?> Read(NpgsqlConnection db,NpgsqlTransaction tx,DateProtectionIdentity physical,string fingerprint,EndpointIdentity? endpoint)
        {
            await using var q=new NpgsqlCommand("""
SELECT current_user::text, current_user=session_user AND current_setting('transaction_read_only')='on'
 AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on'
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
FROM pg_roles r WHERE r.rolname=current_user
""",db,tx){CommandTimeout=8};
            string name;
            await using(var rows=await q.ExecuteReaderAsync(ct)){
                if(!await rows.ReadAsync(ct)||!rows.GetBoolean(1))return null;
                name=rows.GetString(0);if(name==candidate.RequiredOwner||await rows.ReadAsync(ct))return null;
            }
            var journal=await CaptureReadOnlyCatalogJournal(db,tx,ct);
            if(journal is null||journal.Fingerprint!=fingerprint||journal.Endpoint!=endpoint||!physical.Matches(journal.Physical))return null;
            var history=await ObserveAddDefaultHistory(db,tx,candidate.Table,ct);
            var relation=await ReadAddDefaultRelation(db,tx,candidate.Table,ct);
            return history is null||relation is null||relation.Oid!=history.TableOid?null:new(journal,history,relation,name);
        }
        try{
            var l=await Read(a,at,left,plan.SourceFingerprint,plan.SourceEndpoint);
            var r=await Read(b,bt,right,plan.TargetFingerprint,plan.TargetEndpoint);
            if(l is null||r is null||!DistinctIdentityDatabases(l.Journal.Physical,r.Journal.Physical))return;
            var h=PrepareAddDefaultHistoryProof(l.History,r.History,key.Name,candidate.Literal,candidate.RequiredOwner);
            if(h is null||NewIntegerDefaultPreviewMarker(plan.SourceFingerprint,plan.TargetFingerprint,key,h,physicalHash)!=plan.Changes[0].SelectionGranularity)return;
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_add_default_original_review_v2",plan.PlanSha256,plan.ScriptSha256,
                Left=left,Right=right,physicalHash,Source=l.Journal.Digest,Target=r.Journal.Digest,SourcePrincipal=l.Principal,TargetPrincipal=r.Principal,SourceRelation=l.Relation,TargetRelation=r.Relation,History=h}));
            var proof=new AddDefaultReviewProtection(plan,l,r,left,right,physicalHash,digest);
            if(proof.Matches(plan))AddDefaultReviewProtections.TryAdd(plan,proof);
        }catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or FormatException){ct.ThrowIfCancellationRequested();}
    }
}
