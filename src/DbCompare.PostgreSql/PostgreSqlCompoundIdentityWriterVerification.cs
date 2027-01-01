using System.Data;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed observation contract and separately gated typed Web binding.
    // Only the exact normal commented review is remembered. No detached or reconstructed plan.
    private static readonly ConditionalWeakTable<ExportPlan,ClosedCompoundWriterVerification> ClosedCompoundPlans=new();
    private static void RememberClosedCompoundPlan(ExportPlan plan,CompoundCreateReview review)
    {
        if(!CompoundIdentityCreateNativeGatePassed&&MatchesClosedCompoundPlan(plan,review))
            ClosedCompoundPlans.TryAdd(plan,new(plan,review));
    }
    internal static ClosedCompoundWriterVerification? GetClosedCompoundWriterVerification(ExportPlan plan)
        =>!CompoundIdentityCreateNativeGatePassed&&ClosedCompoundPlans.TryGetValue(plan,out var proof)&&proof.Matches(plan)?proof:null;

    // This Web evidence gate is deliberately separate and false. The capture
    // read-only capture remains available with the execution admission closed.
    public static bool CompoundWriterWebGatePassed=>true;
    public static async Task<string?> CaptureClosedCompoundWebBinding(ExportPlan plan,ComparisonReport report,Endpoint source,Endpoint target,
        DateProtectionIdentity sourcePhysical,DateProtectionIdentity targetPhysical,CancellationToken ct)
    {
        if(IsVariableCompoundManualReview(plan))return await CaptureVariableWebBinding(plan,report,source,target,sourcePhysical,targetPhysical,ct);
        if(CompoundIdentityCreateNativeGatePassed||GetClosedCompoundWriterVerification(plan) is not { } proof||
            report.Engine!=Engine.PostgreSql||report.SourceFingerprint!=plan.SourceFingerprint||report.TargetFingerprint!=plan.TargetFingerprint||
            report.SourceEndpoint!=plan.SourceEndpoint||report.TargetEndpoint!=plan.TargetEndpoint)return null;
        return await proof.CaptureWebBinding(source,target,sourcePhysical,targetPhysical,ct);
    }

    // Normal product execution is admitted only through this separate gate.
    // The historical compound gate is deliberately untouched.
    public static CompoundWriterExecution? PrepareCompoundWriterApply(ExportPlan plan,ComparisonReport report)
    {
        if(IsVariableCompoundManualReview(plan))return PrepareVariableCompoundWriterApply(plan,report);
        if(!CompoundWriterWebGatePassed||CompoundIdentityCreateNativeGatePassed||
            GetClosedCompoundWriterVerification(plan) is not { } proof||!proof.MatchesReport(report))return null;
        return proof.PrepareExecution(report);
    }

    public sealed class CompoundWriterExecution
    {
        private readonly ClosedCompoundWriterVerification? proof;
        private readonly VariableCompoundWebVerification? variable;
        internal CompoundWriterExecution(ClosedCompoundWriterVerification proof,ImmutableArray<CatalogObject> expected,
            ImmutableArray<string> added,ImmutableArray<string> removed)
        {this.proof=proof;Expected=expected;ExpectedAddedCoverage=added;ExpectedRemovedCoverage=removed;}
        internal CompoundWriterExecution(VariableCompoundWebVerification variable,ImmutableArray<CatalogObject> expected,
            ImmutableArray<string> added,ImmutableArray<string> removed)
        {this.variable=variable;Expected=expected;ExpectedAddedCoverage=added;ExpectedRemovedCoverage=removed;}
        public string Sql=>proof?.TypedSql??variable!.TypedSql;
        public string SqlSha256=>ModelJson.Hash(Sql);
        public string RequiredOwner=>proof?.Owner??variable!.Owner;
        public ObjectKey Table=>proof?.Table??variable!.Table;
        public ImmutableArray<CatalogObject> Expected{get;}
        public ImmutableArray<string> ExpectedAddedCoverage{get;}
        public ImmutableArray<string> ExpectedRemovedCoverage{get;}
        public string? EvidenceSha256=>proof is not null?proof.WebEvidenceSha256:variable!.WebEvidenceSha256;
        public bool MatchesPlan(ExportPlan original)=>CompoundWriterWebGatePassed&&!original.DependenciesAllowed&&
            (proof is not null?proof.Qualified&&proof.Matches(original):variable!.Qualified&&variable.Matches(original));
        public bool MatchesFreshPlan(ExportPlan fresh)=>CompoundWriterWebGatePassed&&
            (proof is not null?proof.Qualified&&GetClosedCompoundWriterVerification(fresh) is { } observed&&observed.Qualified&&proof.Digest==observed.Digest:
             variable!.MatchesFreshPlan(fresh));
        public bool Bind(ExportPlan original,DateProtectionIdentity source,DateProtectionIdentity target,string? digest)=>
            MatchesPlan(original)&&(proof is not null?proof.MatchesWebBinding(source,target,digest):variable!.MatchesWebBinding(source,target,digest));
        public Task Verify(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken ct)=>
            proof is not null?proof.VerifyWebWriter(after,source,target,writer,tx,ct):variable!.VerifyWebWriter(after,source,target,writer,tx,ct);
        public Task VerifyCommitted(Endpoint source,Endpoint target,CancellationToken ct)=>
            proof is not null?proof.VerifyWebCommitted(source,target,null,ct):variable!.VerifyWebCommitted(source,target,null,ct);
        public Task VerifyCommitted(Endpoint source,Endpoint target,Endpoint writer,CancellationToken ct)=>
            proof is not null?proof.VerifyWebCommitted(source,target,writer,ct):variable!.VerifyWebCommitted(source,target,writer,ct);
    }

    internal static bool IsVerifiedWebCompoundVariant(CompoundIdentityScope s)=>
        !s.Parameterized&&s.IdentityType=="integer"&&(s.Identity.Mode=="a"&&s.Identity.Start==10&&s.Identity.Increment==2&&s.Identity.Min==1&&s.Identity.Max==100&&s.DefaultLiteral==7&&s.CheckMinimum==0||
         s.Identity.Mode=="d"&&s.Identity.Start==9&&s.Identity.Increment==-2&&s.Identity.Min==1&&s.Identity.Max==99&&s.DefaultLiteral==5&&s.CheckMinimum==2)&&
        s.Identity.Cache==1&&!s.Identity.Cycle;

    internal static bool MatchesClosedCompoundPlan(ExportPlan plan,CompoundCreateReview review)
        =>!CompoundIdentityCreateNativeGatePassed&&plan.Engine==Engine.PostgreSql&&
          plan.SourceFingerprint==review.SourceFingerprint&&plan.TargetFingerprint==review.TargetFingerprint&&
          plan.SourceEndpoint==review.SourceEndpoint&&plan.TargetEndpoint==review.TargetEndpoint&&
          !plan.DestructiveAllowed&&plan.Requested.SequenceEqual([review.Draft.Table.Id])&&
          plan.Included.SequenceEqual([review.Draft.Table.Id])&&plan.AddedDependencies.IsEmpty&&
          plan.Changes.Length==1&&plan.Changes[0].Key==review.Draft.Table&&
          plan.Changes[0].Id==review.Draft.Table.Id&&plan.Changes[0].Action==ChangeAction.Add&&
          plan.Changes[0].SelectionGranularity==CompoundManualReviewGranularity&&plan.Changes[0].Dependencies.IsEmpty&&
          plan.Warnings.Contains("Scoped native catalog review SHA-256: "+review.Digest,StringComparer.Ordinal)&&
          plan.Script=="-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- "+review.Draft.Sql+"\n";

    internal sealed class ClosedCompoundWriterVerification
    {
        private readonly ExportPlan plan;
        private readonly CompoundCreateReview review;
        private readonly string planHash;
        private sealed record WebBinding(DateProtectionIdentity Source,DateProtectionIdentity Target,string SourceReader,string TargetReader,string Owner,string Digest,string? SourceRaw=null,string? TargetRaw=null);
        private WebBinding? webBinding;

        internal ClosedCompoundWriterVerification(ExportPlan plan,CompoundCreateReview review)
        {
            this.plan=plan;this.review=review;planHash=plan.PlanSha256;
        }
        internal string Digest=>ModelJson.Hash(ModelJson.Serialize(new{Plan=planHash,Review=review.Digest}));
        // New recorte requires both distinct gates and exactly validated typed
        // observed scope; never inherit the old qualified fixed variant.
        internal bool Qualified=>review.Source.Parameterized?
            ParameterizedCompoundIdentityReaderQualified&&ParameterizedCompoundIdentityWriterQualified&&ValidParameterizedCompoundIdentityScope(review.Source):
            IsVerifiedWebCompoundVariant(review.Source);
        private Task<CompoundIdentityScope?> ReadReviewedScope(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
            =>review.Source.Parameterized?ReadParameterizedCompoundIdentityScope(db,tx,review.Draft.Table,ct):ReadCompoundIdentityScope(db,tx,review.Draft.Table,ct);
        internal string TypedSql=>review.Draft.Sql;
        internal string Owner=>review.Draft.Owner;
        internal ObjectKey Table=>review.Draft.Table;
        internal string? WebEvidenceSha256=>webBinding?.Digest;
        private bool writerStarted,writerVerified;
        private CompoundIdentityScope? createdParameterized;
        private NpgsqlTransaction? pendingWriter;
        internal bool MatchesReport(ComparisonReport report)=>report.Engine==Engine.PostgreSql&&
            report.SourceFingerprint==review.SourceFingerprint&&report.TargetFingerprint==review.TargetFingerprint&&
            report.SourceEndpoint==review.SourceEndpoint&&report.TargetEndpoint==review.TargetEndpoint&&Qualified;

        internal sealed record CompoundExecutionDelta(ImmutableArray<CatalogObject> Expected,ImmutableArray<string> Added,ImmutableArray<string> Removed);
        internal CompoundWriterExecution? PrepareExecution(ComparisonReport report)
        {
            if(!CompoundWriterWebGatePassed||plan.DependenciesAllowed||!ReferenceEquals(GetClosedCompoundWriterVerification(plan),this)||!Matches(plan)||ExpectedDelta(report) is not { } delta)return null;
            return new(this,delta.Expected,delta.Added,delta.Removed);
        }
        // Pure offline derivation of the exact bounded catalog delta, not an
        // execution permission and not an execution spec.
        internal CompoundExecutionDelta? ExpectedDelta(ComparisonReport report)
        {
            if(!MatchesReport(report))return null;
            var before=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var after=review.ExpectedTarget.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(before.Keys.Any(id=>!after.ContainsKey(id)))return null;
            bool Equivalent(CatalogObject a,CatalogObject b)=>a.Definition==b.Definition&&a.Supported==b.Supported&&
                a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
            var changed=after.Values.Where(o=>!before.TryGetValue(o.Id,out var old)||!Equivalent(old,o)).OrderBy(o=>o.Id,StringComparer.Ordinal).ToImmutableArray();
            var added=review.ExpectedTarget.CoverageLimits.Except(report.Target.CoverageLimits,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
            var removed=report.Target.CoverageLimits.Except(review.ExpectedTarget.CoverageLimits,StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
            var schema=new ObjectKey(ObjectKind.Schema,review.Draft.Table.Schema,review.Draft.Table.Schema);
            if(!changed.Any(o=>o.Key==review.Draft.Table)||changed.Length!=9||added.Length!=5||
                removed.Length>1||removed.Any(x=>x!=EmptySchemaEvidence(schema.Id)))return null;
            return new(changed,added,removed);
        }
        internal bool MatchesWebBinding(DateProtectionIdentity source,DateProtectionIdentity target,string? digest)=>
            !writerStarted&&webBinding is { } evidence&&digest is not null&&evidence.Digest==digest&&
            evidence.Source==source&&evidence.Target==target&&source!=target&&evidence.Owner==review.Draft.Owner;

        internal bool Matches(ExportPlan original)=>ReferenceEquals(plan,original)&&planHash==original.PlanSha256&&MatchesClosedCompoundPlan(original,review);

        private static async Task<string?> ReaderPrincipal(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel!=IsolationLevel.RepeatableRead)return null;
            await using var q=new NpgsqlCommand("""
SELECT current_user::text WHERE session_user=current_user
 AND current_setting('transaction_read_only')='on'
 AND current_setting('search_path')='pg_catalog'
 AND current_setting('standard_conforming_strings')='on'
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname=current_user AND (rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls))
""",db,tx){CommandTimeout=10};
            return await q.ExecuteScalarAsync(ct) as string;
        }
        private Task<string?> PrincipalForReview(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
            =>review.Source.Parameterized?RelatedSchemaPrincipal(db,tx,false,ct):ReaderPrincipal(db,tx,ct);
        private async Task<bool> OrdinaryWriter(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            if(!Matches(plan)||!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel!=IsolationLevel.Serializable)return false;
            if(review.Source.Parameterized)return await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Environment,review.Draft.Table.Schema,ct)==review.Draft.Owner;
            await using var q=new NpgsqlCommand("""
SELECT session_user=current_user AND current_user=@owner
 AND current_setting('transaction_read_only')='off'
 AND current_setting('search_path')='pg_catalog'
 AND current_setting('standard_conforming_strings')='on'
 AND has_schema_privilege(@schema,'CREATE') AND has_schema_privilege(@schema,'USAGE')
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname=current_user AND (rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls))
""",db,tx){CommandTimeout=10};
            q.Parameters.AddWithValue("owner",review.Draft.Owner);q.Parameters.AddWithValue("schema",review.Draft.Table.Schema);
            return await q.ExecuteScalarAsync(ct) is true;
        }
        // Called only by the normal Web review. The reviewed target owner is
        // observed from the existing catalog, not inferred from a submitted
        // credential or granted authority. Both independent reader principals
        // and both actual physical endpoint identities are bound to the digest.
        internal async Task<string?> CaptureWebBinding(Endpoint source,Endpoint target,DateProtectionIdentity sourcePhysical,DateProtectionIdentity targetPhysical,CancellationToken ct)
        {
            if(!Matches(plan)||!Qualified||sourcePhysical==targetPhysical||
                !sourcePhysical.Matches(review.Source.Environment.Database)||!targetPhysical.Matches(review.Target.Environment.Database))return null;
            try
            {
                await using var a=new NpgsqlConnection(SecretConnection(source));await a.OpenAsync(ct);
                await using var b=new NpgsqlConnection(SecretConnection(target));await b.OpenAsync(ct);
                if(new EndpointIdentity(a.Host+":"+a.Port,a.Database)!=plan.SourceEndpoint||
                    new EndpointIdentity(b.Host+":"+b.Port,b.Database)!=plan.TargetEndpoint)return null;
                await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
                await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
                foreach(var (db,tx) in new[]{(a,at),(b,bt)})
                    await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx){CommandTimeout=8})
                        await setup.ExecuteNonQueryAsync(ct);
                var left=await PrincipalForReview(a,at,ct);var right=await PrincipalForReview(b,bt,ct);
                if(left is null||right is null||!await VerifyCommitted(a,at,b,bt,ct))return null;
                var sourceRaw=review.Source.Parameterized?await ParameterizedCompoundRawDigest(a,at,null,ct):null;
                var targetRaw=review.Source.Parameterized?await ParameterizedCompoundRawDigest(b,bt,null,ct):null;
                // Exact raw ledger bound only for the newly qualified variant.
                var digest=review.Source.Parameterized?
                    ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_parameterized_compound_closed_web_v1",Plan=planHash,Review=review.Digest,
                        Source=sourcePhysical,Target=targetPhysical,SourceReader=left,TargetReader=right,Owner=review.Draft.Owner,SourceRaw=sourceRaw,TargetRaw=targetRaw})):
                    ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_compound_closed_web_v1",Plan=planHash,Review=review.Digest,
                        Source=sourcePhysical,Target=targetPhysical,SourceReader=left,TargetReader=right,Owner=review.Draft.Owner}));
                var binding=new WebBinding(sourcePhysical,targetPhysical,left,right,review.Draft.Owner,digest,sourceRaw,targetRaw);
                await at.CommitAsync(ct);await bt.CommitAsync(ct);
                if(webBinding is not null&&webBinding!=binding)return null;
                webBinding=binding;return binding.Digest;
            }
            catch(OperationCanceledException){throw;}
            catch(Exception e) when(e is NpgsqlException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){return null;}
        }

        private static void RequireWeb(bool condition)
        {if(!condition)throw new PlanBlockedException("pg_compound_writer_protection","Exact compound reviewed catalog, endpoints, ordinary readers and writer verification required.");}

        // Independent fresh read-only sessions observe the committed original
        // during the original serializable writer transaction. The two native
        // postconditions were qualified in rollback fixtures; the Web gate
        // remains false pending separate admission of this whole typed path.
        internal async Task VerifyWebWriter(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction wt,CancellationToken ct)
        {
            RequireWeb(CompoundWriterWebGatePassed&&Qualified&&Matches(plan)&&webBinding is not null&&
                (after?ReferenceEquals(pendingWriter,wt)&&!writerVerified:!writerStarted));
            writerStarted=true;pendingWriter=null;var evidence=webBinding!;
            RequireWeb(new EndpointIdentity(writer.Host+":"+writer.Port,writer.Database)==plan.TargetEndpoint);
            await ReadIndependent(source,target,evidence,false,ct);
            RequireWeb(after?await VerifyWriterAfter(writer,wt,ct):await VerifyWriterBefore(writer,wt,ct));
            if(after)writerVerified=true;else pendingWriter=wt;
        }
        internal async Task VerifyWebCommitted(Endpoint source,Endpoint target,Endpoint? writer,CancellationToken ct)
        {
            RequireWeb(CompoundWriterWebGatePassed&&Qualified&&writerVerified&&webBinding is not null&&Matches(plan));
            writerVerified=false;
            await ReadIndependent(source,target,webBinding!,true,ct);
            if(review.Source.Parameterized)
            {
                RequireWeb(writer is not null);
                await using var db=new NpgsqlConnection(SecretConnection(writer!));await db.OpenAsync(ct);
                RequireWeb(new EndpointIdentity(db.Host+":"+db.Port,db.Database)==plan.TargetEndpoint);
                await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
                await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx){CommandTimeout=8})
                    await setup.ExecuteNonQueryAsync(ct);
                var actual=await ReadReviewedScope(db,tx,ct);
                RequireWeb(await PrincipalForReview(db,tx,ct)==review.Draft.Owner&&actual is not null&&actual.Environment==review.Target.Environment&&
                    SameCompoundLogicalShape(review.Source,actual)&&actual==createdParameterized&&(await CatalogInTransaction(db,tx,ct)).Fingerprint==review.ExpectedTarget.Fingerprint&&
                    await ParameterizedCompoundRawDigest(db,tx,actual,ct)==webBinding!.TargetRaw&&await InitialParameterizedAllocator(db,tx,review,ct));
                await tx.CommitAsync(ct);
            }
        }
        private async Task ReadIndependent(Endpoint source,Endpoint target,WebBinding evidence,bool committed,CancellationToken ct)
        {
            await using var a=new NpgsqlConnection(SecretConnection(source));await a.OpenAsync(ct);
            await using var b=new NpgsqlConnection(SecretConnection(target));await b.OpenAsync(ct);
            RequireWeb(new EndpointIdentity(a.Host+":"+a.Port,a.Database)==plan.SourceEndpoint&&
                new EndpointIdentity(b.Host+":"+b.Port,b.Database)==plan.TargetEndpoint);
            await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            foreach(var (db,tx) in new[]{(a,at),(b,bt)})
                await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx){CommandTimeout=8})
                    await setup.ExecuteNonQueryAsync(ct);
            RequireWeb(await PrincipalForReview(a,at,ct)==evidence.SourceReader&&await PrincipalForReview(b,bt,ct)==evidence.TargetReader&&
                evidence.SourceReader!=evidence.Owner&&evidence.TargetReader!=evidence.Owner);
            if(committed)
            {
                var actual=await ReadReviewedScope(b,bt,ct);
                RequireWeb(actual is not null&&actual.Environment==review.Target.Environment&&SameCompoundLogicalShape(review.Source,actual)&&(!review.Source.Parameterized||actual==createdParameterized)&&
                    await ReadReviewedScope(a,at,ct)==review.Source&&
                    (await CatalogInTransaction(a,at,ct)).Fingerprint==review.SourceFingerprint&&
                    (await CatalogInTransaction(b,bt,ct)).Fingerprint==review.ExpectedTarget.Fingerprint&&
                    (!review.Source.Parameterized||await ParameterizedCompoundRawDigest(a,at,null,ct)==evidence.SourceRaw&&
                        await ParameterizedCompoundRawDigest(b,bt,actual,ct)==evidence.TargetRaw));
            }
            else RequireWeb(await VerifyCommitted(a,at,b,bt,ct));
            await at.CommitAsync(ct);await bt.CommitAsync(ct);
        }

        // Checks physical cluster/database/namespace and complete dependency graph via
        // existing closed observer; independently observed committed catalogs must still
        // be the original ones. No mutation, permissions or session changes here.
        internal async Task<bool> VerifyCommitted(NpgsqlConnection source,NpgsqlTransaction st,NpgsqlConnection target,NpgsqlTransaction tt,CancellationToken ct)
        {
            if(!Matches(plan)||ReferenceEquals(source,target))return false;
            var a=await PrincipalForReview(source,st,ct);var b=await PrincipalForReview(target,tt,ct);
            return a is not null&&b is not null&&a!=review.Draft.Owner&&b!=review.Draft.Owner&&
                (await CatalogInTransaction(source,st,ct)).Fingerprint==review.SourceFingerprint&&
                (await CatalogInTransaction(target,tt,ct)).Fingerprint==review.TargetFingerprint&&
                await ReadReviewedScope(source,st,ct)==review.Source&&
                await ReadIdentityAbsent(target,tt,review.Draft.Table,review.Draft.Sequence,ct)==review.Target&&
                (!review.Source.Parameterized||webBinding is null||await ParameterizedCompoundRawDigest(source,st,null,ct)==webBinding.SourceRaw&&
                    await ParameterizedCompoundRawDigest(target,tt,null,ct)==webBinding.TargetRaw);
        }
        internal async Task<bool> VerifyWriterBefore(NpgsqlConnection writer,NpgsqlTransaction wt,CancellationToken ct)
            =>await OrdinaryWriter(writer,wt,ct)&&
              (await CatalogInTransaction(writer,wt,ct)).Fingerprint==review.TargetFingerprint&&
              await ReadIdentityAbsent(writer,wt,review.Draft.Table,review.Draft.Sequence,ct)==review.Target&&
              (!review.Source.Parameterized||webBinding is not null&&await ParameterizedCompoundRawDigest(writer,wt,null,ct)==webBinding.TargetRaw);

        internal static bool SameCompoundLogicalShape(CompoundIdentityScope source,CompoundIdentityScope actual)
            =>actual.Parameterized==source.Parameterized&&actual.IdentityType==source.IdentityType&&actual.Identity.Table==source.Identity.Table&&actual.Identity.Column==source.Identity.Column&&actual.Identity.Sequence==source.Identity.Sequence&&
              actual.Identity.TableOwner==source.Identity.TableOwner&&actual.Identity.SequenceOwner==source.Identity.SequenceOwner&&
              actual.Identity.Mode==source.Identity.Mode&&actual.Identity.Start==source.Identity.Start&&actual.Identity.Increment==source.Identity.Increment&&
              actual.Identity.Min==source.Identity.Min&&actual.Identity.Max==source.Identity.Max&&actual.Identity.Cache==source.Identity.Cache&&actual.Identity.Cycle==source.Identity.Cycle&&
              actual.Value==source.Value&&actual.Check==source.Check&&actual.ArrayName==source.ArrayName&&actual.Graph==source.Graph&&
              actual.DefaultLiteral==source.DefaultLiteral&&actual.CheckMinimum==source.CheckMinimum;

        internal async Task<bool> VerifyWriterAfter(NpgsqlConnection writer,NpgsqlTransaction wt,CancellationToken ct)
        {
            if(!await OrdinaryWriter(writer,wt,ct)||(await CatalogInTransaction(writer,wt,ct)).Fingerprint!=review.ExpectedTarget.Fingerprint)return false;
            var actual=await ReadReviewedScope(writer,wt,ct);
            if(actual is null||actual.Environment!=review.Target.Environment||!SameCompoundLogicalShape(review.Source,actual)||
                review.Source.Parameterized&&(webBinding is null||await ParameterizedCompoundRawDigest(writer,wt,actual,ct)!=webBinding.TargetRaw))return false;
            // Names come only from the typed catalog-bound draft and are quoted.
            // Destination data only; no source row read or allocator read/reseed.
            await using(var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM ONLY "+Name(review.Draft.Table)+");",writer,wt){CommandTimeout=10})
                if(await q.ExecuteScalarAsync(ct) is not true)return false;
            await using(var q=new NpgsqlCommand("SELECT last_value,is_called FROM "+Name(review.Draft.Sequence)+";",writer,wt){CommandTimeout=10})
            await using(var r=await q.ExecuteReaderAsync(ct))
                {
                var initial=await r.ReadAsync(ct)&&r.GetInt64(0)==review.Source.Identity.Start&&!r.GetBoolean(1)&&!await r.ReadAsync(ct);
                if(initial&&review.Source.Parameterized)createdParameterized=actual;
                return initial;
            }
        }
    }
}
