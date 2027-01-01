using System.Collections.Immutable;
using System.Data.Common;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Server-side evidence only. Never include row values in a plan, warning or response.
    public sealed partial class NullFillReview
    {
        readonly NullFillDraft draft;
        readonly string physical;
        readonly string reviewedSource;
        readonly string expectedRows;
        public string Commands { get; }
        public string Digest { get; }
        public static ObjectKey? Candidate(ComparisonReport report, SelectionRequest request) =>
            FillScope(report, request)?.Context.Source.Key;
        // The whole comparison can contain unrelated unsupported changes.
        // Choose bounded actual legacy fill candidates, not a singleton of
        // all unsupported column deltas. Every candidate still requires its
        // exact original FillScope and independent native qualification.
        public static ImmutableArray<SelectionRequest> CandidateRequests(ComparisonReport report)
        {
            if(report.Engine!=Engine.PostgreSql)return [];
            // Preserve existing comparison-keyed native observations. Their
            // report identity cannot safely be replaced by a presentation
            // copy, so independently resolve that already-captured operation
            // first, just as the existing compound review pipeline does.
            if(IdentityReviews.TryGetValue(report,out _)||ManualCompoundReviews.TryGetValue(report,out _)||
                VariableManualReviews.TryGetValue(report,out _)||SingleTableSchemaReviews.TryGetValue(report,out _)||
                ExistingDefaultDraftReviews.TryGetValue(report,out _)||RemoveDefaultDraftReviews.TryGetValue(report,out _)||
                RemoveDefaultProtections.TryGetValue(report,out _))return [];
            var requests=ImmutableArray.CreateBuilder<SelectionRequest>();
            foreach(var d in report.Differences.Where(d=>!d.ExportSupported&&d.Key.Kind==ObjectKind.Column&&
                d.Action==ChangeAction.Change&&d.SelectionGranularity is null).OrderBy(d=>d.Id,StringComparer.Ordinal))
            {
                // Cheap typed shape filter avoids repeated structural
                // comparison for unrelated unsupported changes.
                try
                {
                    if(!ChangesNullability(d)||Parse<ColumnDef>(d.SourceDefinition!) is not {Type:"integer",NotNull:true,Default:not null} col||
                        !int.TryParse(col.Default,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out _))continue;
                }
                catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){continue;}
                var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[d.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
                if(Candidate(report,request)!=d.Key)continue;
                requests.Add(request);
                if(requests.Count==32)break;
            }
            return requests.ToImmutable();
        }

        public int Affected => draft.EstimatedRows;

        private NullFillReview(NullFillDraft proposal, string identity, ComparisonReport report, SelectionRequest request, ImmutableArray<int?> rows, FillDefaults? defaults = null)
        {
            draft = proposal;
            physical = identity;
            reviewedSource = report.SourceFingerprint;
            comparison = report;
            selection = request;
            witness = defaults;
            Commands = Update + "\n" + Tighten;
            expectedRows = ModelJson.Hash(ModelJson.Serialize(rows.Select(n => n ?? draft.Literal).Order().ToArray()));
            Digest = ModelJson.Hash(ModelJson.Serialize(new { draft.ReviewHash, physical, Commands, expectedRows, defaults }));
        }

        internal static NullFillReview? Bind(ComparisonReport report, SelectionRequest request,
            string physical, ImmutableArray<int?> rows, FillDefaults? defaults = null) =>
            !string.IsNullOrWhiteSpace(physical) && PreviewNullFill(report, request, rows) is { } proposal
                ? new(proposal, physical, report, request, rows, defaults) : null;

        public bool MatchesConfirmation(string approvedDigest, bool confirmedDataChange) =>
            confirmedDataChange && approvedDigest == Digest;

        internal bool Preserved(string identity, CatalogSnapshot source, CatalogSnapshot target,
            int updated, ImmutableArray<int?> after) =>
            identity == physical && updated == Affected && source.Fingerprint == reviewedSource &&
            target.Fingerprint == draft.ExpectedTargetFingerprint && !after.IsDefaultOrEmpty &&
            after.Length <= 10000 && !after.Contains(null) &&
            ModelJson.Hash(ModelJson.Serialize(after.Order().ToArray())) == expectedRows;

        // For the existing writer transaction only. The caller must verify the same
        // physical relations and obtain a fresh source snapshot before commit.
        public async Task<bool> VerifyAfter(NpgsqlTransaction tx, string identity, CatalogSnapshot freshSource,
            int updated, CancellationToken token)
        {
            if (tx.Connection is null || tx.IsolationLevel != System.Data.IsolationLevel.Serializable ||
                identity != physical || updated != Affected) return false;
            var target = await CatalogInTransaction(tx.Connection, tx, token);
            if (target.Fingerprint != draft.ExpectedTargetFingerprint) return false;
            return Preserved(identity, freshSource, target, updated, await Read(draft.Column, tx, token));
        }

        internal static async Task<ImmutableArray<int?>> Collect(DbDataReader reader, string column, CancellationToken token)
        {
            if (reader.FieldCount != 1 || reader.GetName(0) != column || reader.GetFieldType(0) != typeof(int))
                return default;
            var values = ImmutableArray.CreateBuilder<int?>();
            while (await reader.ReadAsync(token))
            {
                if (values.Count == 10000) return default;
                values.Add(reader.IsDBNull(0) ? null : reader.GetInt32(0));
            }
            return values.ToImmutable();
        }

        static async Task<ImmutableArray<int?>> Read(ObjectKey key, NpgsqlTransaction tx, CancellationToken token)
        {
            await using var q = new NpgsqlCommand(
                $"SELECT {Q(key.Name)} FROM ONLY {Parent(key)} LIMIT 10001", tx.Connection!, tx) { CommandTimeout = 10 };
            await using var reader = await q.ExecuteReaderAsync(token);
            if (reader.GetDataTypeName(0) is not ("integer" or "int4")) return default;
            return await Collect(reader, key.Name, token);
        }

        public static async Task<NullFillReview?> Capture(ComparisonReport report, SelectionRequest request,
            string physical, NpgsqlTransaction sourceTx, NpgsqlTransaction tx, CancellationToken token)
        {
            if (FillScope(report, request) is not { } scope ||
                Planning.CloseSelection(report, request) is not [var id] || id != scope.Context.Source.Id ||
                tx.Connection is null || tx.IsolationLevel != System.Data.IsolationLevel.RepeatableRead) return null;
            await using var check = new NpgsqlCommand("SELECT current_setting('transaction_read_only') = 'on'",
                tx.Connection, tx) { CommandTimeout = 10 };
            if (await check.ExecuteScalarAsync(token) is not true) return null;
            var defaults = await ObserveFillDefaults(report, request, sourceTx, tx, token);
            if (defaults is null || string.IsNullOrWhiteSpace(physical)) return null;
            var rows = await Read(scope.Context.Source.Key, tx, token);
            return Bind(report, request, physical, rows, defaults);
        }
    }
}
