using System.Data;
using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Identify date DEFAULT additions only. The dedicated path is never a
    // fallback for existing DEFAULT replacement/removal or other column changes.
    private const string DateCreateScopeWarning="PostgreSQL ordinary new date DEFAULT review";
    private static bool IsDateCreateDifference(Difference c)
    {
        if(c.Key.Kind!=ObjectKind.Column||c.Action!=ChangeAction.Change||
            c.SourceDefinition is null||c.TargetDefinition is null)return false;
        try
        {
            var a=Parse<ColumnDef>(c.SourceDefinition);var b=Parse<ColumnDef>(c.TargetDefinition);
            return a.Type=="date"&&a.TypeSchema=="pg_catalog"&&b.Type=="date"&&b.TypeSchema=="pg_catalog"&&
                a.Default is not null&&b.Default is null;
        }
        catch(JsonException){return false;}
    }
    public static bool IsDateCreateScope(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&
        !plan.Warnings.IsDefault&&plan.Warnings.Contains(DateCreateScopeWarning,StringComparer.Ordinal);

    public static DateCreateExecution? PrepareDateCreateExecution(ExportPlan plan,ComparisonReport report)
    {
        if(!DateFunctionDefaultValidated||!IsDateCreateScope(plan)||
            BindDateFunctionDefaultCatalogDraft(plan,report) is not { } draft||!MatchesColumnSql(plan,draft.Sql))return null;
        return new(draft,report.Source.Objects.Single(o=>o.Id==draft.Column.Id),
            draft.AddedCoverage);
    }

    // Bound to the physical identity already observed by DatabaseGuard in
    // the web review. Values are from the server, not from client requests.
    public sealed record DateProtectionIdentity(string Database,string DatabaseId,string ClusterId,string Address,string Port)
    {
        internal bool Matches(IdentityDatabase observed)=>ValidIdentityDatabase(observed)&&
            Database==observed.Name&&DatabaseId==observed.Oid.ToString(System.Globalization.CultureInfo.InvariantCulture)&&
            ClusterId==observed.Cluster&&Address==observed.Address&&Port==observed.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public sealed class DateCreateExecution
    {
        private readonly DateFunctionDefaultCatalogDraft draft;
        private NpgsqlTransaction? pending;
        private bool started;
        private ImmutableArray<string?> baseline;
        private ReadOnlyCatalogJournal? sourceJournal,targetJournal;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;
        internal DateCreateExecution(DateFunctionDefaultCatalogDraft draft,CatalogObject expected,ImmutableArray<string> coverage)
        {this.draft=draft;Expected=expected;ExpectedCoverage=coverage;}
        public CatalogObject Expected{get;}
        public ImmutableArray<string> ExpectedCoverage{get;}
        public ObjectKey Table=>draft.Table;
        public string Owner=>draft.Owner;
        public string Sql=>draft.Sql;
        public bool MatchesPlan(ExportPlan plan)=>DateFunctionDefaultValidated&&IsDateCreateScope(plan)&&draft.MatchesPlan(plan);

        // Additional defensive observation on the already admitted date
        // creation operation only. No expansion of the typed plan scope.
        // Capture while building the review, before operator confirmation;
        // the independent committed snapshots are checked again before and
        // after the existing mutation while the original writer holds its lock.
        public string? ProtectionSha256=>sourceJournal is null||targetJournal is null||sourcePhysical is null||targetPhysical is null?null:
            ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_date_protection_v1",draft.PlanHash,draft.SqlHash,
                Source=sourcePhysical,Target=targetPhysical,SourceJournal=sourceJournal.Digest,TargetJournal=targetJournal.Digest}));
        public bool MatchesProtection(DateProtectionIdentity source,DateProtectionIdentity target,string? digest)=>
            digest is not null&&sourcePhysical==source&&targetPhysical==target&&ProtectionSha256==digest;

        public async Task<string> CaptureProtection(Endpoint source,Endpoint target,DateProtectionIdentity approvedSource,DateProtectionIdentity approvedTarget,CancellationToken token)
        {
            static void Require(bool good)
            {if(!good)throw new PlanBlockedException("pg_date_create_catalog_journal","Exact read-only date DEFAULT catalog journal unavailable.");}
            Require(DateFunctionDefaultValidated&&!started&&sourceJournal is null&&targetJournal is null&&approvedSource!=approvedTarget);
            async Task<ReadOnlyCatalogJournal> Capture(Endpoint endpoint,bool isSource)
            {
                await using var db=new NpgsqlConnection(SecretConnection(endpoint));
                await db.OpenAsync(token);
                await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
                await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))
                    await setup.ExecuteNonQueryAsync(token);
                var snapshot=await CatalogInTransaction(db,tx,token);
                var identity=new EndpointIdentity(db.Host+":"+db.Port,db.Database);
                Require(isSource?draft.MatchesFreshSource(identity,snapshot):draft.MatchesFreshCommittedTarget(identity,snapshot));
                var journal=await CaptureReadOnlyCatalogJournal(db,tx,token);
                Require(journal is not null&&journal.Fingerprint==snapshot.Fingerprint&&(isSource?approvedSource:approvedTarget).Matches(journal.Physical));
                await tx.CommitAsync(token);
                return journal!;
            }
            var left=await Capture(source,true);
            var right=await Capture(target,false);
            Require(DistinctIdentityDatabases(left.Physical,right.Physical));
            sourceJournal=left;targetJournal=right;
            sourcePhysical=approvedSource;targetPhysical=approvedTarget;
            return ProtectionSha256!;
        }

        public async Task Verify(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken token)
        {
            static void Require(bool good)
            {if(!good)throw new PlanBlockedException("pg_date_create_transaction","Exact ordinary date DEFAULT catalogue or data evidence unavailable.");}
            Require(DateFunctionDefaultValidated&&tx.Connection==writer&&tx.IsolationLevel==IsolationLevel.Serializable&&
                (after?ReferenceEquals(pending,tx):!started));
            if(sourceJournal is null||targetJournal is null||sourcePhysical is null||targetPhysical is null||ProtectionSha256 is null)
                throw new PlanBlockedException("pg_date_create_catalog_journal","Read-only journal must be captured and bound to the approved revision.");
            started=true;pending=null;
            await using var q=new NpgsqlCommand("""
SELECT current_user::text=@owner AND session_user::text=@owner AND current_setting('search_path')='pg_catalog'
 AND EXISTS(SELECT FROM pg_catalog.pg_locks l JOIN pg_catalog.pg_class c ON c.oid=l.relation
 JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
 WHERE l.pid=pg_backend_pid() AND l.locktype='relation' AND l.mode='AccessExclusiveLock' AND l.granted
 AND n.nspname::text=@schema AND c.relname::text=@table)
""",writer,tx);
            q.Parameters.AddWithValue("owner",Owner);
            q.Parameters.AddWithValue("schema",Table.Schema);
            q.Parameters.AddWithValue("table",Table.Name);
            Require(await q.ExecuteScalarAsync(token) is true);
            await using(var identity=new NpgsqlCommand("SELECT current_database(),d.oid::bigint,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0) FROM pg_database d CROSS JOIN pg_control_system() c WHERE d.datname=current_database()",writer,tx){CommandTimeout=8})
            await using(var r=await identity.ExecuteReaderAsync(token)){
                Require(await r.ReadAsync(token));
                Require(targetPhysical.Matches(new IdentityDatabase(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetInt32(4)))&&!await r.ReadAsync(token));
            }
            await using var a=new NpgsqlConnection(SecretConnection(source));
            await using var b=new NpgsqlConnection(SecretConnection(target));
            await a.OpenAsync(token);await b.OpenAsync(token);
            static EndpointIdentity Ep(NpgsqlConnection c)=>new(c.Host+":"+c.Port,c.Database);
            await using var left=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var right=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            static async Task<CatalogSnapshot> Read(NpgsqlConnection db,NpgsqlTransaction t,CancellationToken ct)
            {
                await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,t);
                await setup.ExecuteNonQueryAsync(ct);
                return await CatalogInTransaction(db,t,ct);
            }
            var src=await Read(a,left,token);
            var dst=await Read(b,right,token);
            Require(draft.MatchesFreshSource(Ep(a),src)&&draft.MatchesFreshCommittedTarget(Ep(b),dst));
            if(!await sourceJournal.Matches(a,left,token)||!await targetJournal.Matches(b,right,token))
                throw new PlanBlockedException("pg_date_create_catalog_journal","Independent read-only catalog changed or could not be revalidated under the writer lock.");
            var actual=await CatalogInTransaction(writer,tx,token);
            Require(after?draft.MatchesWriterTargetAfter(Ep(writer),actual):draft.MatchesFreshCommittedTarget(Ep(writer),actual));
            // Same locked writer and stable local date formatting in both observations.
            await using var values=new NpgsqlCommand("SELECT "+Q(draft.Column.Name)+"::text FROM ONLY "+Name(draft.Table)+" LIMIT 10001",writer,tx);
            await using var rows=await values.ExecuteReaderAsync(token);
            var builder=ImmutableArray.CreateBuilder<string?>();
            while(await rows.ReadAsync(token))
            {
                Require(builder.Count<10000);
                builder.Add(rows.IsDBNull(0)?null:rows.GetString(0));
            }
            var ordered=builder.ToImmutable().OrderBy(x=>x,StringComparer.Ordinal).ToImmutableArray();
            if(after)Require(ordered.SequenceEqual(baseline));
            else{baseline=ordered;pending=tx;}
        }
    }
}
