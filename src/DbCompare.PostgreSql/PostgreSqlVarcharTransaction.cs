using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Private to the review workflow. Never feed this preview to generic column dispatch.
    internal static ExportPlan? VarcharPreview(ComparisonReport report,SelectionRequest selection,VarcharWideningDraft draft)
    {
        if(!VarcharSelection(report,selection,out var key)||key!=draft.Column||
           report.SourceFingerprint!=draft.InitialSource.Fingerprint||report.TargetFingerprint!=draft.InitialTarget.Fingerprint||
           DescribeVarcharWideningDraft(report,selection,[],draft.SourceNative,draft.TargetNative) is not { } shape||
           (shape with {DestinationCount=draft.DestinationCount,DestinationDigest=draft.DestinationDigest}).EvidenceSha256!=draft.EvidenceSha256)
            return null;
        return Planning.CreatePlan(report,selection,[key.Id],DdlExportHeader+draft.Sql+"\nCOMMIT;\n",
            [VarcharPrefix+draft.EvidenceSha256,"Review the exclusive lock, owner, backup and maintenance window."]);
    }

    internal static bool MatchesVarcharReview(ComparisonReport report,SelectionRequest selection,VarcharWideningDraft draft,
        ExportPlan reviewed,string confirmedPlanSha256)=>
        VarcharPreview(report,selection,draft) is { } plan&&plan.PlanSha256==reviewed.PlanSha256&&
        plan.PlanSha256==confirmedPlanSha256&&plan.Script==reviewed.Script;

    // The standard executor owns the lock, single approved statement, rollback and commit.
    internal sealed class VarcharTransaction
    {
        private readonly VarcharWideningDraft draft;
        private VarcharTransaction(VarcharWideningDraft reviewed)=>draft=reviewed;
        internal static VarcharTransaction? Prepare(ComparisonReport report,SelectionRequest selection,
            VarcharWideningDraft draft,ExportPlan reviewed,string confirmedPlanSha256)=>
            VarcharWideningValidated&&MatchesVarcharReview(report,selection,draft,reviewed,confirmedPlanSha256)?new(draft):null;

        internal string Sql=>draft.Sql;
        private NpgsqlTransaction? pending;
        private bool started;
        private ImmutableArray<string?> baseline;
        internal ObjectKey Table=>draft.Table;
        internal string RequiredOwner=>draft.Owner;

        // Both readers must be independent, open and idle. Start fresh snapshots at each phase.
        internal async Task Verify(bool after,NpgsqlConnection source,NpgsqlConnection committed,
            NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken token)
        {
            static void Require(bool ok)
            {
                if(!ok)throw new PlanBlockedException("pg_varchar_transaction","VARCHAR transaction evidence unavailable or changed.");
            }
            Require(VarcharWideningValidated&&tx.Connection==writer&&tx.IsolationLevel==IsolationLevel.Serializable&&
                (after?ReferenceEquals(pending,tx):!started));
            started=true;
            pending=null;
            await using var check=new NpgsqlCommand("""
SELECT current_user::text=@owner AND session_user::text=@owner AND current_setting('search_path')='pg_catalog'
 AND EXISTS(SELECT FROM pg_catalog.pg_locks WHERE pid=pg_backend_pid() AND locktype='relation'
 AND relation=@relation AND mode='AccessExclusiveLock' AND granted)
""",writer,tx);
            check.Parameters.AddWithValue("owner",RequiredOwner);
            check.Parameters.AddWithValue("relation",NpgsqlTypes.NpgsqlDbType.Oid,draft.TargetNative.RelationOid);
            Require(await check.ExecuteScalarAsync(token) is true);
            await using var left=await source.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var right=await committed.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            static async Task<CatalogSnapshot> Read(NpgsqlConnection db,NpgsqlTransaction transaction,CancellationToken ct)
            {
                await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,transaction);
                await setup.ExecuteNonQueryAsync(ct);
                return await CatalogInTransaction(db,transaction,ct);
            }
            var src=await Read(source,left,token);
            var dst=await Read(committed,right,token);
            var independent=await VarcharPair(source,left,committed,right,draft.Column,token);
            Require(src.Fingerprint==draft.InitialSource.Fingerprint&&dst.Fingerprint==draft.InitialTarget.Fingerprint&&
                independent.Source==draft.SourceNative&&independent.Target==draft.TargetNative);
            var actual=await CatalogInTransaction(writer,tx,token);
            var pair=await VarcharPair(source,left,writer,tx,draft.Column,token);
            Require(pair.Source==draft.SourceNative&&pair.Target is { } target&&
                actual.Fingerprint==(after?draft.ExpectedTarget:draft.InitialTarget).Fingerprint&&
                target==(after?draft.TargetNative with {Typmod=draft.SourceNative.Typmod,AttributeVersion=target.AttributeVersion}:draft.TargetNative));
            var rows=await VarcharValues(writer,tx,draft,token);
            if(after)Require(draft.MatchesAfter(src,actual,pair.Source!,pair.Target!,baseline,rows));
            else
            {
                Require(draft.MatchesBefore(src,actual,pair.Source!,pair.Target!,rows));
                baseline=rows;
                pending=tx;
            }
        }
    }
}
