using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    public sealed partial class NullFillReview
    {
        const string Prefix = "pg17-fill-int4-v1:";
        readonly FillDefaults? witness;
        readonly ComparisonReport comparison;
        readonly SelectionRequest selection;
        public ObjectKey Key => draft.Column;
        public string Owner => draft.Owner;
        public string Expected => comparison.Source.Objects.Single(o => o.Key == Key).Definition;
        public string Effect => $"Substituir apenas os NULL de {Key.DisplayName} pelo DEFAULT {draft.Literal} " +
            $"em {Affected} linhas do destino e impor NOT NULL. Os restantes valores serão preservados.";
        public string Update => $"UPDATE ONLY {Parent(Key)} SET {Q(Key.Name)} = DEFAULT WHERE {Q(Key.Name)} IS NULL;";
        public string Tighten => $"ALTER TABLE ONLY {Parent(Key)} ALTER COLUMN {Q(Key.Name)} SET NOT NULL;";
        public static bool Marked(string? marker) => marker?.StartsWith(Prefix,StringComparison.Ordinal) == true;
        static string Marker(string identity, FillDefaults proof) =>
            Prefix + ModelJson.Hash(ModelJson.Serialize(new { identity, proof }));

        internal static ComparisonReport Classify(ComparisonReport report, SelectionRequest request,
            string identity, FillDefaults proof)
        {
            if (string.IsNullOrWhiteSpace(identity) || MatchFillDefaults(report,request,proof.Source,proof.Target) != proof ||
                request.ObjectIds is not [var id]) return report;
            var d = report.Differences.Single(x => x.Id == id);
            if (d.ExportSupported || d.SelectionGranularity is not null ||
                d.Risks.Any(r => r is not (Risk.Unsupported or Risk.Locking or Risk.Dependency))) return report;
            var promoted = report with { Differences = report.Differences.Replace(d, d with {
                ExportSupported = true, UnsupportedReason = null, Risks = d.Risks.Remove(Risk.Unsupported),
                SelectionGranularity = Marker(identity,proof) }) };
            try { return Planning.CloseSelection(promoted,request) is [_] ? promoted : report; }
            catch (PlanBlockedException) { return report; }
        }

        public static async Task<ComparisonReport> Qualify(ComparisonReport report, SelectionRequest request,
            string identity, NpgsqlTransaction left, NpgsqlTransaction right, CancellationToken token)
        {
            if (right.Connection is not { } db || Candidate(report,request) is not { } key) return report;
            await using var q = new NpgsqlCommand("""
                SELECT has_function_privilege(c.relowner,'pg_catalog.pg_control_system()','EXECUTE')
                 AND has_schema_privilege(n.oid,'USAGE') AND has_column_privilege(c.oid,a.attnum,'SELECT')
                 AND has_schema_privilege(c.relowner,n.oid,'USAGE')
                 AND has_column_privilege(c.relowner,c.oid,a.attnum,'UPDATE')
                 AND has_column_privilege(c.relowner,c.oid,a.attnum,'SELECT')
                FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                JOIN pg_attribute a ON a.attrelid=c.oid
                WHERE n.nspname=@schema AND c.relname=@table AND a.attname=@column AND a.attnum=1
                """,db,right);
            q.Parameters.AddWithValue("schema",key.Schema);
            q.Parameters.AddWithValue("table",key.Parent!);
            q.Parameters.AddWithValue("column",key.Name);
            if (await q.ExecuteScalarAsync(token) is not true) return report;
            var proof = await ObserveFillDefaults(report,request,left,right,token);
            return proof is null ? report : Classify(report,request,identity,proof);
        }

        public ExportPlan Plan()
        {
            if (witness is null || MatchFillDefaults(comparison,selection,witness.Source,witness.Target) != witness ||
                comparison.Differences.Single(d=>d.Id==Key.Id).SelectionGranularity != Marker(physical,witness))
                throw new PlanBlockedException("pg_fill_review","Native evidence differs from selection.");
            return Planning.CreatePlan(comparison,selection,Planning.CloseSelection(comparison,selection),
                "-- Bluegate PostgreSQL NULL fill review only\n-- " +
                Commands.Replace("\r", "\n", StringComparison.Ordinal).Replace("\n", "\n-- ", StringComparison.Ordinal) +
                "\n", [Effect, "Revisão dos dados: " + Digest]);
        }

        // The server owns the witness. Neither an ordinary draft nor a client
        // supplied summary can qualify a plan for dispatch.
        public bool Accepts(ExportPlan plan, string? approvedEffect, bool confirmed) =>
            witness is not null && confirmed && approvedEffect == Effect &&
            plan.PlanSha256 == Plan().PlanSha256;

        static async Task<string> Snapshot(NpgsqlTransaction tx, CancellationToken token)
        {
            await using var q = new NpgsqlCommand("SELECT pg_catalog.pg_current_snapshot()::text",tx.Connection!,tx);
            return (string?)await q.ExecuteScalarAsync(token) ?? throw new PlanBlockedException("pg_fill_snapshot","Snapshot unavailable.");
        }

        public async Task VerifyBoundary(NpgsqlTransaction left, NpgsqlTransaction right, NpgsqlTransaction writer,
            string identity, int? updated, CancellationToken token)
        {
            static void Require(bool ok)
            {
                if (!ok) throw new PlanBlockedException("pg_fill_boundary","Reviewed DEFAULT, identity, catalog or rows changed.");
            }
            if (witness is null || writer.Connection is not { } db || db == left.Connection || db == right.Connection ||
                writer.IsolationLevel != System.Data.IsolationLevel.Serializable || physical != identity)
                throw new PlanBlockedException("pg_fill_transaction","Independent read and writer transactions required.");
            await using var check = new NpgsqlCommand("""
                SELECT current_user=session_user AND current_user::text=@owner AND EXISTS
                  (SELECT FROM pg_catalog.pg_locks WHERE pid=pg_backend_pid() AND locktype='relation'
                   AND relation::bigint=@oid AND mode='AccessExclusiveLock' AND granted)
                """,db,writer);
            check.Parameters.AddWithValue("owner",Owner);
            check.Parameters.AddWithValue("oid",witness.Target.Historical.RelationOid);
            Require(await check.ExecuteScalarAsync(token) is true);
            // The writer's serializable snapshot predates the lock. Refuse even
            // unrelated changes to the visible transaction set before the UPDATE.
            if (updated is null && await Snapshot(writer,token) != await Snapshot(right,token))
                throw new PlanBlockedException("pg_fill_snapshot","Writer snapshot differs from the independent observation.");
            Require(await ObserveFillDefaults(comparison,selection,left,right,token) == witness);
            var native = await ReadDefaultCore(db,writer,Key,true,false,token);
            var expected = witness.Target with { Principal = Owner };
            if (updated is null)
            {
                Require(native == expected);
                var rows = await Read(Key,writer,token);
                Require(PreviewNullFill(comparison,selection,rows) == draft);
            }
            else
            {
                Require(native is not null && native == (expected with {
                    AttributeMetadata = expected.AttributeMetadata with { InternalVersionOption = native.AttributeMetadata.InternalVersionOption } }));
                Require(await VerifyAfter(writer,identity,comparison.Source,updated.Value,token));
            }
        }
    }
}
