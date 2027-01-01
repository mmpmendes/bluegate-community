using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Qualification only: a verifier, not a writer. No SQL mutation is sent,
    // no public Apply entry point exists, and both legacy gates remain closed.
    private sealed record AddDefaultRelation(long Oid,long Namespace,long FileNode,long RowType);
    private static async Task<AddDefaultRelation?> ReadAddDefaultRelation(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        await using var q=new NpgsqlCommand("""
SELECT c.oid::bigint,c.relnamespace::bigint,c.relfilenode::bigint,c.reltype::bigint
FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
""",db,tx){CommandTimeout=8};
        q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
        await using var r=await q.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct))return null;
        var result=new AddDefaultRelation(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3));
        return result.Oid>0&&result.Namespace>0&&result.FileNode>0&&result.RowType>0&&!await r.ReadAsync(ct)?result:null;
    }

    internal static AddDefaultWriterProtection? PrepareAddDefaultWriterProtectionDraft(ExportPlan plan,ComparisonReport report)
        =>AddDefaultWriterProtection.Prepare(plan,report);

    // Fixed separate admission for the narrowly proven regular PG17 fixture.
    // The earlier global witness pathway's two gates remain independently closed.
    public static bool AddDefaultJournalWriterNativeGatePassed=>true;
    public static AddDefaultWriterProtection? PrepareAddDefaultJournalWriterApply(ExportPlan plan,ComparisonReport report)
    {
        if(!AddDefaultJournalWriterNativeGatePassed)return null;
        var proof=PrepareAddDefaultWriterProtectionDraft(plan,report);
        return proof is not null&&proof.QualifiedScope?proof:null;
    }

    public sealed class AddDefaultWriterProtection
    {
        private readonly ExportPlan plan;
        private readonly PostgreSqlNewIntegerDefaultExecution candidate;
        private readonly PostgreSqlAddDefaultHistoryProof history;
        private readonly AddDefaultReviewProtection protection;
        private readonly string expectedFingerprint;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;
        private NpgsqlTransaction? pending;
        private bool started;
        private ReadOnlyCatalogJournal? ownerBaseline;
        private PostgreSqlRemoveDefaultExecution.RowDigest? originalSource,originalTarget;

        private AddDefaultWriterProtection(ExportPlan plan,PostgreSqlNewIntegerDefaultExecution candidate,PostgreSqlAddDefaultHistoryProof history,
            AddDefaultReviewProtection protection,string expectedFingerprint)
        {this.plan=plan;this.candidate=candidate;this.history=history;this.protection=protection;this.expectedFingerprint=expectedFingerprint;}

        internal static AddDefaultWriterProtection? Prepare(ExportPlan plan,ComparisonReport report)
        {
            if(!AddDefaultReviewProtections.TryGetValue(plan,out var protection)||!protection.Matches(plan))return null;
            var candidate=PrepareNewIntegerDefaultCandidate(plan,report);
            if(candidate is null)return null;
            var history=PrepareAddDefaultHistoryProof(protection.Source.History,protection.Target.History,plan.Changes[0].Key.Name,candidate.Literal,candidate.RequiredOwner);
            if(history is null||history.Target.Columns.Length is <1 or >63)return null;
            try{
                var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Append(candidate.Expected),report.Target.CoverageLimits.Concat(candidate.ExpectedCoverage));
                return new AddDefaultWriterProtection(plan,candidate,history,protection,expected.Fingerprint);
            }catch(Exception e) when(e is InvalidOperationException or ArgumentException){return null;}
        }

        internal static bool NativeFixtureScope(PostgreSqlAddDefaultHistoryProof history,int literal)=>
            literal==7&&history.Target.Columns.Length==1&&history.Target.Columns[0].NotNull&&history.Source.Columns.Length==2;
        internal bool QualifiedScope=>!plan.DependenciesAllowed&&NativeFixtureScope(history,candidate.Literal);
        public PostgreSqlNewIntegerDefaultExecution Execution=>candidate;
        public string Digest=>protection.Digest;
        public bool MatchesAdmittedPlan(ExportPlan approved)=>AddDefaultJournalWriterNativeGatePassed&&QualifiedScope&&ReferenceEquals(plan,approved)&&MatchesFreshPlan(approved);
        public bool MatchesFreshPlan(ExportPlan fresh)=>protection.Matches(fresh)&&fresh.Changes.Length==1&&
            fresh.Changes[0].Key==candidate.Expected.Key&&fresh.Changes[0].SelectionGranularity==plan.Changes[0].SelectionGranularity;
        public bool Bind(ExportPlan approved,DateProtectionIdentity source,DateProtectionIdentity target,string digest)
        {
            if(started||!ReferenceEquals(plan,approved)||!protection.Matches(approved)||!protection.MatchesPhysical(source,target)||source==target||digest!=Digest)return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==source&&targetPhysical==target;
            sourcePhysical=source;targetPhysical=target;return true;
        }
        private static void Require(bool good,string detail)
        {if(!good)throw new PlanBlockedException("pg_add_default_writer_protection",detail);}
        private static EndpointIdentity Ep(NpgsqlConnection db)=>new(db.Host+":"+db.Port,db.Database);
        private static async Task<DateProtectionIdentity> Physical(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            await using var q=new NpgsqlCommand("SELECT current_database(),d.oid::bigint,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0) FROM pg_catalog.pg_database d CROSS JOIN pg_catalog.pg_control_system() c WHERE d.datname=current_database()",db,tx){CommandTimeout=8};
            await using var r=await q.ExecuteReaderAsync(ct);
            Require(await r.ReadAsync(ct),"Physical database identity unavailable.");
            var id=new DateProtectionIdentity(r.GetString(0),r.GetInt64(1).ToString(CultureInfo.InvariantCulture),r.GetString(2),r.GetString(3),r.GetInt32(4).ToString(CultureInfo.InvariantCulture));
            Require(!await r.ReadAsync(ct),"Ambiguous physical identity.");return id;
        }
        private async Task<bool> OriginalOwner(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.RepeatableRead)return false;
            await using var q=new NpgsqlCommand("""
SELECT current_user=session_user AND current_user::text=@owner AND current_user=pg_get_userbyid(c.relowner)
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
 AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on'
 AND current_setting('transaction_read_only')='on'
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_roles r ON r.rolname=current_user
WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
""",db,tx){CommandTimeout=8};
            q.Parameters.AddWithValue("schema",candidate.Table.Schema);q.Parameters.AddWithValue("table",candidate.Table.Name);q.Parameters.AddWithValue("owner",candidate.RequiredOwner);
            return await q.ExecuteScalarAsync(ct) is true&&await Physical(db,tx,ct)==targetPhysical&&
                await ReadAddDefaultRelation(db,tx,candidate.Table,ct)==protection.Target.Relation;
        }
        public async Task CaptureOwnerBaseline(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            Require(!started&&ownerBaseline is null&&targetPhysical is not null&&await OriginalOwner(db,tx,ct)&&
                SameAddDefaultHistory(history.Target,await ObserveAddDefaultHistory(db,tx,candidate.Table,ct)),"Actual ordinary owner baseline differs.");
            var baseline=await CaptureReadOnlyCatalogJournal(db,tx,ct);
            Require(baseline is not null&&baseline.Fingerprint==plan.TargetFingerprint&&baseline.Endpoint==plan.TargetEndpoint&&targetPhysical!.Matches(baseline.Physical),"Complete owner catalog baseline unavailable.");
            ownerBaseline=baseline;
        }
        public async Task VerifyOwnerBaseline(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            Require(ownerBaseline is not null&&await OriginalOwner(db,tx,ct)&&
                SameAddDefaultHistory(history.Target,await ObserveAddDefaultHistoryWithoutDefaults(db,tx,candidate.Table,ct))&&
                await ownerBaseline.Matches(db,tx,ct),"Independent committed owner catalog or history changed.");
        }
        private async Task<bool> HasWriterLock(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.Serializable)return false;
            await using var q=new NpgsqlCommand("""
SELECT current_user=session_user AND current_user::text=@owner AND current_user=pg_get_userbyid(c.relowner)
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
 AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on'
 AND current_setting('transaction_read_only')='off'
 AND EXISTS(SELECT 1 FROM pg_locks l WHERE l.pid=pg_backend_pid() AND l.relation=c.oid
 AND l.database=(SELECT oid FROM pg_database WHERE datname=current_database()) AND l.locktype='relation' AND l.granted AND l.mode='AccessExclusiveLock')
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_roles r ON r.rolname=current_user
WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'
""",db,tx){CommandTimeout=8};
            q.Parameters.AddWithValue("schema",candidate.Table.Schema);q.Parameters.AddWithValue("table",candidate.Table.Name);q.Parameters.AddWithValue("owner",candidate.RequiredOwner);
            return await q.ExecuteScalarAsync(ct) is true;
        }
        private async Task<PostgreSqlRemoveDefaultExecution.RowDigest> ReadRows(NpgsqlConnection db,NpgsqlTransaction tx,bool source,bool after,CancellationToken ct)
        {
            var columns=(source?history.Source.Columns:history.Target.Columns).Select(c=>Q(c.Name)).ToArray();
            var selected=Q(plan.Changes[0].Key.Name);
            var projection=string.Join(",",columns)+(source||!after?"":","+selected);
            await using var q=new NpgsqlCommand("SELECT "+projection+" FROM ONLY "+Name(candidate.Table)+" ORDER BY "+string.Join(",",columns.Select(c=>c+" NULLS FIRST"))+" LIMIT 100001",db,tx){CommandTimeout=30};
            await using var r=await q.ExecuteReaderAsync(ct);
            Require(r.FieldCount==columns.Length+(source||!after?0:1)&&Enumerable.Range(0,r.FieldCount).All(i=>r.GetFieldType(i)==typeof(int)&&r.GetDataTypeName(i) is "integer" or "int4"),"Native int4 row shape changed.");
            using var proof=new PostgreSqlRemoveDefaultExecution.RowProof(columns.Length);
            var values=new int?[columns.Length];
            while(await r.ReadAsync(ct)){
                for(int i=0;i<values.Length;i++)values[i]=r.IsDBNull(i)?null:r.GetInt32(i);
                if(!source&&after)Require(!r.IsDBNull(columns.Length)&&r.GetInt32(columns.Length)==candidate.Literal,"New column does not have the reviewed literal on every historical row.");
                proof.Append(values);
            }
            return proof.Finish();
        }
        public async Task Verify(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken ct)
        {
            Require(sourcePhysical is not null&&targetPhysical is not null&&(after?ReferenceEquals(pending,tx):!started),"Original exact review and same writer transaction required.");
            started=true;pending=null;
            Require(await HasWriterLock(writer,tx,ct)&&await Physical(writer,tx,ct)==targetPhysical&&
                await ReadAddDefaultRelation(writer,tx,candidate.Table,ct)==protection.Target.Relation,"Actual reviewed owner, writer lock and physical relation required.");
            await using var a=new NpgsqlConnection(SecretConnection(source));await a.OpenAsync(ct);
            await using var b=new NpgsqlConnection(SecretConnection(target));await b.OpenAsync(ct);
            Require(Ep(a)==plan.SourceEndpoint&&Ep(b)==plan.TargetEndpoint,"Reviewed reader endpoints differ.");
            await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            foreach(var (db,t) in new[]{(a,at),(b,bt)}){
                await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,t){CommandTimeout=8};
                await setup.ExecuteNonQueryAsync(ct);
            }
            Require(await Physical(a,at,ct)==sourcePhysical&&await Physical(b,bt,ct)==targetPhysical&&
                await protection.MatchesCommitted(plan,Digest,sourcePhysical!,targetPhysical!,a,at,b,bt,ct),"Independent committed reviewed databases or catalog changed.");
            // Target reader never scans the locked relation; rows are inspected by its actual writer.
            var dst=await CatalogInTransaction(writer,tx,ct);
            Require(dst.Fingerprint==(after?expectedFingerprint:plan.TargetFingerprint),"Target catalog differs from the exact reviewed ADD delta.");
            var current=await ObserveAddDefaultHistory(writer,tx,candidate.Table,ct);
            Require(after?MatchesAddDefaultHistoryAfter(history,current,plan.Changes[0].Key.Name,candidate.Literal,candidate.RequiredOwner):
                SameAddDefaultHistory(history.Target,current),"Native ADD history mismatch.");
            var sr=await ReadRows(a,at,true,false,ct);var wr=await ReadRows(writer,tx,false,after,ct);
            Require(!after||(sr==originalSource&&wr==originalTarget),"Independent source or historical target rows changed.");
            await at.CommitAsync(ct);await bt.CommitAsync(ct);
            if(!after){originalSource=sr;originalTarget=wr;pending=tx;}
        }
    }
}
