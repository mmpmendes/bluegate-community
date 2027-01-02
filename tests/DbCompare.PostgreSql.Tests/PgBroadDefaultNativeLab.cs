using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

internal static class PgBroadDefaultNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string Owner,string Nonce,string Table);
    private sealed class Failure(string reason):Exception(reason);
    private static void Require(bool condition,string reason){if(!condition)throw new Failure(reason);}
    private static int Port(string connection)=>new NpgsqlConnectionStringBuilder(connection).Port;
    private static async Task Verify(string connection,string user,string marker,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username==user&&b.Port>0&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"disposable marked connection only");
        b.Pooling=false;b.Timeout=5;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using(var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_compound_marker",db,tx){CommandTimeout=8})
        await using(var reader=await cmd.ExecuteReaderAsync(ct))Require(await reader.ReadAsync(ct)&&reader.GetString(0)==marker&&!await reader.ReadAsync(ct),"exact fixture nonce required");
        await tx.CommitAsync(ct);
    }
    private static async Task<(BroadDefaultNativeTable Native,E.Rows Rows)> RestoreWitness(string ownerConnection,string restoreConnection,ObjectKey table,int? future,CancellationToken ct)
    {
        var owner=new NpgsqlConnectionStringBuilder(ownerConnection){Host="127.0.0.1",Port=Port(restoreConnection),Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        var catalog=await CatalogInTransaction(db,tx,ct);
        var native=await ReadBroadDefaultTable(db,tx,table,catalog,null,false,false,future,ct);Require(native is not null,"actual restored ordinary table scope");
        var rows=await ReadBroadDefaultRows(db,tx,native!,ct);Require(rows is not null,"actual restored exact data");
        await tx.CommitAsync(ct);return(native!,rows!);
    }
    private static NativeScalarRowWitness Witness(BroadDefaultNativeTable table,E.Rows rows)=>NativeScalarWitness.Capture(
        table.Effect.Columns.Select(c=>c.Scalar).ToImmutableArray(),rows.Values,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
    private static async Task VerifyLockedReader(Request r,BroadDefaultExecutionReview review,CancellationToken ct)
    {
        var w=new NpgsqlConnectionStringBuilder(r.Owner){Pooling=false};var t=new NpgsqlConnectionStringBuilder(r.Target){Pooling=false};
        var expected=review.Target;var table=expected.Native.Scope.Table;
        Require(expected.Locked is not null&&w.Host=="127.0.0.1"&&t.Host=="127.0.0.1"&&w.Port==t.Port&&w.Database=="dbcmp"&&t.Database=="dbcmp"&&
            w.Username=="dbcmp_writer"&&t.Username=="dbcmp_reader"&&table.Schema=="bg_id_scope","exact marked disposable lock witness");
        static string Q(string name)=>"\""+name.Replace("\"","\"\"")+"\"";
        await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using(var q=new NpgsqlCommand("SET LOCAL lock_timeout='2s'; LOCK TABLE ONLY "+Q(table.Schema)+"."+Q(table.Name)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=5})
            await q.ExecuteNonQueryAsync(ct);
        // Future-only fixture has an existing selected DEFAULT, whereas
        // both ADD fixtures start with no attrdef. Prove the exact original
        // self-block only where the deparser actually has a selected row.
        if(review.Draft.Future is {} future)
        {
            await using var independent=new NpgsqlConnection(t.ConnectionString);await independent.OpenAsync(ct);
            await using var read=await independent.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL lock_timeout='200ms'; SET LOCAL search_path TO pg_catalog;",independent,read){CommandTimeout=5})
                await setup.ExecuteNonQueryAsync(ct);
            bool blocked=false;
            await using(var q=new NpgsqlCommand("""
SELECT pg_catalog.pg_get_expr(d.adbin,d.adrelid,true)
FROM pg_catalog.pg_attrdef d JOIN pg_catalog.pg_class c ON c.oid=d.adrelid
JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=d.adrelid AND a.attnum=d.adnum
WHERE n.nspname=@schema AND c.relname=@table AND a.attname=@column
""",independent,read){CommandTimeout=5})
            {
                q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);q.Parameters.AddWithValue("column",future.Column.Name);
                try{_=await q.ExecuteScalarAsync(ct);}catch(PostgresException e) when(e.SqlState=="55P03"){blocked=true;}
            }
            Require(blocked,"selected existing DEFAULT deparse blocked by owner lock");await read.RollbackAsync(ct);
        }
        Require(await MatchesLockedBroadDefaultTarget(t,expected,ct),"complete independent raw journal/scope replay under owner lock");
        Require(!await MatchesLockedBroadDefaultTarget(t,expected with{Locked=expected.Locked! with{FullRawDigest=ModelJson.Hash("different raw")}},ct)&&
            !await MatchesLockedBroadDefaultTarget(t,expected with{Principal="wrong_reader"},ct),"detached raw and wrong reader refused");
        await tx.RollbackAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY")=="1"&&
                !E.NativeGatePassed,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table is "bg_col_default_broad" or "bg_col_default_future" or "bg_col_default_nullable" or "bg_col_default_ext_required" or "bg_col_default_ext_nullable" or "bg_col_default_ext_integer_required" or "bg_col_default_ext_integer_nullable" or "bg_col_default_ext_varchar_required" or "bg_col_default_ext_varchar_nullable",
                "fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            using var boundedLab=Environment.GetEnvironmentVariable("BLUEGATE_PG_BOUNDED_CHAR_DEFAULT_NATIVE_PROOF")=="1"?BeginBoundedCharacterNativeLab(r.Table,false):null;
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            var op=r.Table=="bg_col_default_future"?E.Operation.SetFutureDefault:r.Table is "bg_col_default_nullable" or "bg_col_default_ext_nullable" or "bg_col_default_ext_integer_nullable" or "bg_col_default_ext_varchar_nullable"?E.Operation.AddNullableDefault:E.Operation.AddRequiredDefault;
            var columns=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Column&&d.Key.Schema==table.Schema&&d.Key.Parent==table.Name&&
                d.Action==(op==E.Operation.SetFutureDefault?ChangeAction.Change:ChangeAction.Add)).Select(d=>d.Id).ToImmutableArray();
            Require(!columns.IsEmpty,"actual selected default differences");
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,columns,false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<BroadDefaultExecutionReview> Review()=>PrepareBroadDefaultExecutionReviewAsync(source,target,owner,report,selection,op,ct);
            BroadDefaultApproval Approval(BroadDefaultExecutionReview review)=>new(review.Hash,true,true,true,review.Draft.RequiresExistingRowsConfirmation);
            Task<BroadDefaultResult> Execute(BroadDefaultExecutionReview rev,BroadDefaultApproval approved,Endpoint writer,bool rollback)=>ExecuteBroadDefaultNativeAsync(rev,approved,source,target,writer,rollback,ct);
            var rejected=await Review();var draft=rejected.Draft;
            if(op==E.Operation.SetFutureDefault)
                Require(draft.Future is {} f&&f.Column.Name=="value"&&f.FutureDefault.Type.Kind==NativeScalarKind.Text&&f.TargetHistory.Present&&
                    f.TargetHistory.BinaryHex!=f.FutureDefault.BinaryHex&&!f.ChangesExistingRows&&!draft.RequiresExistingRowsConfirmation,"exact future-only DEFAULT and independent old history");
            else if(r.Table.StartsWith("bg_col_default_ext_",StringComparison.Ordinal))
            {
                var integer=r.Table is "bg_col_default_ext_integer_required" or "bg_col_default_ext_integer_nullable";
                var varchar=r.Table is "bg_col_default_ext_varchar_required" or "bg_col_default_ext_varchar_nullable";
                NativeScalarKind[] types=integer?[NativeScalarKind.SmallInt,NativeScalarKind.BigInt]:varchar?[NativeScalarKind.VarChar]:
                    [NativeScalarKind.SmallInt,NativeScalarKind.BigInt,NativeScalarKind.Char,NativeScalarKind.VarChar,NativeScalarKind.VarChar];
                int?[] lengths=integer?[null,null]:varchar?[null]:[null,null,4,12,null];
                Require(draft.Append is {} extension&&extension.AddedColumns.Length==types.Length&&extension.AddedColumns.Select(c=>c.Value.Type.Kind).SequenceEqual(types)&&
                    extension.AddedColumns.Select(c=>c.Value.Type.Length).SequenceEqual(lengths)&&
                    extension.AddedColumns.All(c=>c.SourceHistory.Present&&c.SourceHistory.BinaryHex!=c.Value.BinaryHex)&&extension.BeforeRows.RowCount==3&&
                    draft.RequiresExistingRowsConfirmation&&draft.CreatesToast==!integer&&extension.AddedColumns.All(c=>c.Nullable==(op==E.Operation.AddNullableDefault)),
                    "exact separate typed singleton DEFAULT cohort, source history distinct and expected TOAST");
            }
            else
                Require(draft.Append is {} a&&a.AddedColumns.Length==9&&a.AddedColumns.Select(c=>c.Value.Type.Kind).ToHashSet().SetEquals([
                    NativeScalarKind.Boolean,NativeScalarKind.Uuid,NativeScalarKind.Text,NativeScalarKind.Bytea,NativeScalarKind.Numeric,NativeScalarKind.Date,
                    NativeScalarKind.Time,NativeScalarKind.Timestamp,NativeScalarKind.TimestampTz])&&a.AddedColumns.Any(c=>c.SourceHistory.Present&&c.SourceHistory.BinaryHex!=c.Value.BinaryHex)&&
                    a.BeforeRows.RowCount>=2&&draft.RequiresExistingRowsConfirmation&&draft.CreatesToast&&a.AddedColumns.All(c=>c.Nullable==(op==E.Operation.AddNullableDefault)),"exact broad DEFAULT effect, current literal distinct from source history and predicted TOAST");
            Console.WriteLine("PASS native typed DEFAULT scope and independent current versus historical values");
            var restore=await RestoreWitness(r.Owner,r.Restore,table,draft.FutureOrdinal,ct);
            var before=draft.Append?.BeforeRows??draft.Future!.BeforeRows;
            Require(NativeScalarWitness.SameValues(Witness(restore.Native,restore.Rows),before)&&restore.Native.Scope.Environment.Database.Cluster!=draft.Target.Scope.Environment.Database.Cluster&&
                restore.Native.Scope.Environment.Database.Cluster!=draft.Source.Scope.Environment.Database.Cluster&&restore.Native.Scope.Environment.Owner==draft.Owner&&
                restore.Native.Effect.Columns.Select(c=>(c.Scalar,c.CurrentDefault?.Value,c.Native)).SequenceEqual(draft.Target.Effect.Columns.Select(c=>(c.Scalar,c.CurrentDefault?.Value,c.Native))),
                "actual independent restore logical default declaration and old rows (physical fast-default history may materialize)");
            Console.WriteLine("PASS exact actual independently restored target declarations and values");
            await VerifyLockedReader(r,rejected,ct);
            Console.WriteLine("PASS independent raw journal and physical scope under owner lock; selected future DEFAULT deparse 55P03 when present; detached/wrong reader refused");
            if(draft.RequiresExistingRowsConfirmation)
                Require((await Execute(rejected,Approval(rejected) with{ExistingRowsConfirmed=false},owner,true)).State=="rejected"&&
                    (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing historical effect confirmation consumes review");
            else
                Require((await Execute(rejected,Approval(rejected) with{MaintenanceConfirmed=false},owner,true)).State=="rejected"&&
                    (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing maintenance confirmation consumes review");
            Console.WriteLine("PASS required consent rejects and consumes review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","metadata reader cannot write");
            Console.WriteLine("PASS metadata reader denied");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code=="pg_broad_default_rollback_verified","rollback: "+rolled.Code);
            Console.WriteLine("PASS typed rollback verifies old default/history, physical metadata and complete rows");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="pg_broad_default_commit_verified","commit: "+committed.Code);
            Console.WriteLine("PASS typed commit independently verifies exact expected current default, historical rows and metadata");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,draft.FutureOrdinal,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                columns.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal)&&
                NativeScalarWitness.SameValues(Witness(restore.Native,restore.Rows),Witness(restoredAfter.Native,restoredAfter.Rows))&&
                ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restoredAfter.Native),"fresh comparison and independent backup intact");
            Console.WriteLine("PASS fresh normal comparison and actual restored backup unchanged");return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL broad DEFAULT lab: "+e.GetType().Name);return 1;}
    }
}
