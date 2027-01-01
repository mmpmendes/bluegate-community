using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Supplemental evidence for the CLOSED DROP DEFAULT review. This is not
    // an admission bit, approval token, writer witness or execution route.
    private static readonly ConditionalWeakTable<ComparisonReport,RemoveDefaultProtectionDraft> RemoveDefaultProtections=new();
    // Values must not retain their weak key. This registry is diagnostic only.
    internal sealed class WeakPlanEvidence<T> where T:class
    {
        private readonly ConditionalWeakTable<ExportPlan,T> entries=new();
        internal bool Remember(ExportPlan plan,T value)=>entries.TryAdd(plan,value);
        internal T? Find(ExportPlan plan)=>entries.TryGetValue(plan,out var value)?value:null;
    }
    private static readonly WeakPlanEvidence<RemoveDefaultPlanProtection> RemoveDefaultPlanProtections=new();
    internal sealed class RemoveDefaultPlanProtection
    {
        private readonly ExportPlan original;
        private readonly RemoveDefaultReview review;
        internal RemoveDefaultProtectionDraft Protection{get;}
        internal string Digest=>Protection.Digest;
        internal RemoveDefaultReview Review=>review;
        internal bool MatchesPhysical(DateProtectionIdentity source,DateProtectionIdentity target)=>Protection.MatchesPhysical(source,target);
        private RemoveDefaultPlanProtection(ExportPlan original,RemoveDefaultReview review,RemoveDefaultProtectionDraft protection)
        {this.original=original;this.review=review;Protection=protection;}
        internal static RemoveDefaultPlanProtection? Create(ComparisonReport report,ExportPlan plan)
        {
            var original=UnboundRemoveDefaultDraftPlan(report,plan);
            if(original is null||!RemoveDefaultDraftReviews.TryGetValue(report,out var review))return null;
            var protection=GetRemoveDefaultProtectionDraft(report,plan,review);
            return protection is not null&&protection.MatchesExactPlan(original,plan,review)?new(original,review,protection):null;
        }
        internal bool MatchesExactReview(ExportPlan plan)=>Protection.MatchesExactPlan(original,plan,review);
    }
    // Transfer only after normal export revalidation, with the original report
    // and already captured journals. No new evidence or authorization is created.
    private static void RememberRemoveDefaultPlanProtection(ComparisonReport report,ExportPlan plan)
    {
        var protection=RemoveDefaultPlanProtection.Create(report,plan);
        if(protection is not null)RemoveDefaultPlanProtections.Remember(plan,protection);
    }
    internal static RemoveDefaultPlanProtection? ForClosedRemoveDefaultManualReview(ExportPlan plan)=>
        RemoveDefaultPlanProtections.Find(plan) is { } protection&&protection.MatchesExactReview(plan)?protection:null;

    internal sealed record DropHistoryColumn(ObjectKey Column,int Position);
    internal sealed record DropHistoryMember(MissingValueEvidence Evidence,DefaultAttributeMetadata Metadata);
    internal sealed record DropProtectionSide(IdentityDatabase Physical,EndpointIdentity Endpoint,string Fingerprint,string JournalDigest,
        RemoveDefaultObservation Scoped,ImmutableArray<DropHistoryMember> History);

    private static bool IsDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static ImmutableArray<DropHistoryColumn> DropHistoryScope(CatalogSnapshot snapshot,ObjectKey selected)
    {
        if(snapshot.Engine!=Engine.PostgreSql||selected.Kind!=ObjectKind.Column||selected.Parent is null)return default;
        try
        {
            var rows=snapshot.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==selected.Schema&&o.Key.Parent==selected.Parent)
                .Take(65).Select(o=>(o.Key,Def:Parse<ColumnDef>(o.Definition),o.Supported)).ToArray();
            if(rows.Length is <1 or >64||rows.Any(x=>!x.Supported||!OrdinaryDefaultColumn(x.Def))||
                rows.Count(x=>x.Key==selected)!=1||rows.Select(x=>x.Key).Distinct().Count()!=rows.Length)return default;
            var result=rows.OrderBy(x=>x.Def.Position).Select(x=>new DropHistoryColumn(x.Key,x.Def.Position)).ToImmutableArray();
            return result.Select(x=>x.Position).SequenceEqual(Enumerable.Range(1,result.Length))?result:default;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or NullReferenceException){return default;}
    }

    // Pure shape and correspondence checks; supplied synthetic values cannot
    // establish provenance or grant any authority. The actual collector
    // constructs these summaries only within the same read-only transaction.
    internal static bool DropHistoryMatches(ImmutableArray<DropHistoryColumn> scope,ObjectKey selected,
        RemoveDefaultObservation scoped,ImmutableArray<DropHistoryMember> history)
    {
        if(scope.IsDefault||history.IsDefault||scope.Length is <1 or >64||history.Length!=scope.Length||
            scope.Count(x=>x.Column==selected)!=1||scope.Select(x=>x.Column).Distinct().Count()!=scope.Length||
            !scope.Select(x=>x.Position).SequenceEqual(Enumerable.Range(1,scope.Length)))return false;
        for(var i=0;i<scope.Length;i++)
        {
            var h=history[i];var s=scope[i];
            if(h is null||!DeterminateRemoveDefaultHistory(h.Evidence,s.Column)||!ValidDefaultAttributeMetadata(h.Metadata)||
                h.Evidence.RelationOid!=scoped.Historical.RelationOid||h.Evidence.AttributeNumber!=s.Position||
                (s.Column==selected&&(h.Evidence!=scoped.Historical||h.Metadata!=scoped.AttributeMetadata)))return false;
        }
        return true;
    }

    internal static string? DropProtectionDigest(ExportPlan original,ExportPlan bound,RemoveDefaultReview review,
        ImmutableArray<DropHistoryColumn> sourceScope,ImmutableArray<DropHistoryColumn> targetScope,
        DropProtectionSide? source,DropProtectionSide? target)
    {
        if(source is null||target is null||original.Engine!=Engine.PostgreSql||original.DestructiveAllowed||
            original.SourceEndpoint is null||original.TargetEndpoint is null||original.SourceEndpoint==original.TargetEndpoint||
            original.Changes.Length!=1||original.Changes[0].Key!=review.Column||original.Changes[0].Action!=ChangeAction.Change||
            !original.Requested.SequenceEqual([review.Column.Id])||!original.Included.SequenceEqual([review.Column.Id])||
            !original.AddedDependencies.IsEmpty||!IsDigest(original.SourceFingerprint)||!IsDigest(original.TargetFingerprint)||
            original.PlanSha256!=review.PlanHash||original.ScriptSha256!=review.SqlHash||
            bound.PlanSha256!=(original with{Warnings=original.Warnings.Add(RemoveDefaultDraftWarning(review))}).PlanSha256||
            !ValidRemoveDefaultObservation(review.Source,review.Column,false)||!ValidRemoveDefaultObservation(review.Target,review.Column,true)||
            review.Owner!=review.Source.Owner||review.Owner!=review.Target.Owner||
            review.Source.Principal==review.Owner||review.Target.Principal==review.Owner||
            review.ReviewHash!=ModelJson.Hash(ModelJson.Serialize(new{original.PlanSha256,original.ScriptSha256,column=review.Column,review.Owner,Source=review.Source,Target=review.Target}))||
            source.Scoped!=review.Source||target.Scoped!=review.Target||
            !DistinctIdentityDatabases(source.Physical,target.Physical)||
            !SideMatches(source,original.SourceEndpoint,original.SourceFingerprint,sourceScope,review.Column)||
            !SideMatches(target,original.TargetEndpoint,original.TargetFingerprint,targetScope,review.Column))return null;
        return ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_drop_default_closed_protection_v1",ReviewHash=review.ReviewHash,
            OriginalPlan=original.PlanSha256,BoundPlan=bound.PlanSha256,Sql=original.ScriptSha256,
            original.SourceFingerprint,original.TargetFingerprint,Source=source,Target=target}));
    }

    private static bool SideMatches(DropProtectionSide side,EndpointIdentity endpoint,string fingerprint,
        ImmutableArray<DropHistoryColumn> scope,ObjectKey selected)=>
        side.Endpoint==endpoint&&side.Fingerprint==fingerprint&&IsDigest(side.JournalDigest)&&
        side.Physical.Name==endpoint.Database&&side.Physical.Name==side.Scoped.Database&&
        side.Physical.Oid==side.Scoped.DatabaseOid&&side.Physical.Cluster==side.Scoped.ClusterId&&
        DropHistoryMatches(scope,selected,side.Scoped,side.History);

    internal sealed class RemoveDefaultProtectionDraft
    {
        private readonly DropProtectionSide source,target;
        private readonly ImmutableArray<DropHistoryColumn> sourceScope,targetScope;
        private readonly ReadOnlyCatalogJournal sourceJournal,targetJournal;
        internal string Digest{get;}
        private RemoveDefaultProtectionDraft(DropProtectionSide source,DropProtectionSide target,
            ReadOnlyCatalogJournal sourceJournal,ReadOnlyCatalogJournal targetJournal,ImmutableArray<DropHistoryColumn> sourceScope,ImmutableArray<DropHistoryColumn> targetScope,string digest)
        {this.source=source;this.target=target;this.sourceJournal=sourceJournal;this.targetJournal=targetJournal;this.sourceScope=sourceScope;this.targetScope=targetScope;Digest=digest;}

        // Internal diagnostic retrieval only: exact stored digest or absent.
        internal bool Matches(ExportPlan original,ExportPlan bound,ComparisonReport report,RemoveDefaultReview review)=>
            DropProtectionDigest(original,bound,review,DropHistoryScope(report.Source,review.Column),DropHistoryScope(report.Target,review.Column),source,target)==Digest;

        internal bool MatchesPhysical(DateProtectionIdentity a,DateProtectionIdentity b)=>
            a!=b&&a.Matches(source.Physical)&&b.Matches(target.Physical);
        internal bool MatchesExactPlan(ExportPlan original,ExportPlan bound,RemoveDefaultReview review)=>
            DropProtectionDigest(original,bound,review,sourceScope,targetScope,source,target)==Digest;

        // Independent reader sees the committed baseline, not a writer's
        // uncommitted postcondition. No writer or lock orchestration here.
        internal async Task<bool> MatchesCommittedCatalog(bool isSource,NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            var expected=isSource?source:target;
            if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.RepeatableRead||
                new EndpointIdentity(db.Host+":"+db.Port,db.Database)!=expected.Endpoint)return false;
            await using var check=new NpgsqlCommand("SELECT current_setting('transaction_read_only')='on' AND current_user=session_user AND current_user::text=@principal AND current_setting('search_path')='pg_catalog'",db,tx){CommandTimeout=5};
            check.Parameters.AddWithValue("principal",expected.Scoped.Principal);
            if(await check.ExecuteScalarAsync(ct) is not true||!await (isSource?sourceJournal:targetJournal).Matches(db,tx,ct))return false;
            var scope=isSource?sourceScope:targetScope;
            for(var i=0;i<scope.Length;i++)
            {
                var row=await ReadScopedMissingValueMetadata(db,tx,scope[i].Column,true,ct);
                if(row is null||row.Evidence!=expected.History[i].Evidence||row.Metadata!=expected.History[i].Metadata)return false;
            }
            return true;
        }

        internal static async Task<RemoveDefaultProtectionDraft?> Capture(ComparisonReport report,ExportPlan original,ExportPlan bound,
            RemoveDefaultReview review,string source,string target,CancellationToken token)
        {
            var aScope=DropHistoryScope(report.Source,review.Column);var bScope=DropHistoryScope(report.Target,review.Column);
            if(aScope.IsDefault||bScope.IsDefault||original.SourceEndpoint is null||original.TargetEndpoint is null)return null;
            var a=await CaptureSide(source,original.SourceEndpoint,report.SourceFingerprint,aScope,review.Source,review.Column,false,token);
            if(a is null)return null;
            var b=await CaptureSide(target,original.TargetEndpoint,report.TargetFingerprint,bScope,review.Target,review.Column,true,token);
            if(b is null)return null;
            var digest=DropProtectionDigest(original,bound,review,aScope,bScope,a.Value.Side,b.Value.Side);
            return digest is null?null:new(a.Value.Side,b.Value.Side,a.Value.Journal,b.Value.Journal,aScope,bScope,digest);
        }
    }

    private static async Task<(DropProtectionSide Side,ReadOnlyCatalogJournal Journal)?> CaptureSide(
        string connection,EndpointIdentity endpoint,string fingerprint,ImmutableArray<DropHistoryColumn> scope,
        RemoveDefaultObservation expected,ObjectKey selected,bool present,CancellationToken token)
    {
        var options=new NpgsqlConnectionStringBuilder(connection){Pooling=false};
        if(options.Host is null||options.Host.Contains(','))return null;
        await using var db=new NpgsqlConnection(options.ConnectionString);await db.OpenAsync(token);
        if(new EndpointIdentity(db.Host+":"+db.Port,db.Database)!=endpoint)return null;
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx){CommandTimeout=5})
            await setup.ExecuteNonQueryAsync(token);
        var scoped=await ReadScopedRemoveDefault(db,tx,selected,present,token);
        if(scoped is null||scoped!=expected)return null;
        var journal=await CaptureReadOnlyCatalogJournal(db,tx,token);
        if(journal is null||journal.Fingerprint!=fingerprint||journal.Physical.Name!=expected.Database||
            journal.Physical.Oid!=expected.DatabaseOid||journal.Physical.Cluster!=expected.ClusterId)return null;
        var history=ImmutableArray.CreateBuilder<DropHistoryMember>(scope.Length);
        foreach(var item in scope)
        {
            var row=await ReadScopedMissingValueMetadata(db,tx,item.Column,true,token);
            if(row is null)return null;
            history.Add(new(row.Evidence,row.Metadata));
        }
        var side=new DropProtectionSide(journal.Physical,endpoint,journal.Fingerprint,journal.Digest,scoped,history.MoveToImmutable());
        if(!SideMatches(side,endpoint,fingerprint,scope,selected))return null;
        await tx.CommitAsync(token);
        return(side,journal);
    }

    private static async Task CaptureRemoveDefaultProtectionDraft(ComparisonReport report,ExportPlan original,string source,string target,CancellationToken token)
    {
        // Optional diagnostic: failure never changes existing manual review or
        // grants eligibility. No recapture from a writer or client digest.
        if(!RemoveDefaultDraftReviews.TryGetValue(report,out var review))return;
        var bound=BindRemoveDefaultDraftPlan(report,original);
        if(UnboundRemoveDefaultDraftPlan(report,bound) is null)return;
        try
        {
            var protection=await RemoveDefaultProtectionDraft.Capture(report,original,bound,review,source,target,token);
            if(protection is not null)RemoveDefaultProtections.TryAdd(report,protection);
        }
        catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException or FormatException)
        {token.ThrowIfCancellationRequested();}
    }

    internal static RemoveDefaultProtectionDraft? GetRemoveDefaultProtectionDraft(ComparisonReport report,ExportPlan bound,RemoveDefaultReview review)=>
        UnboundRemoveDefaultDraftPlan(report,bound) is { } original&&RemoveDefaultProtections.TryGetValue(report,out var protection)&&
        protection.Matches(original,bound,report,review)?protection:null;
}
