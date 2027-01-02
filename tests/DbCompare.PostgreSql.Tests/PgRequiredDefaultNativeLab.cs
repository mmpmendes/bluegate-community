using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgRequiredDefaultNativeLab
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
    private static async Task VerifyIndependentLockedRead(Request r,RequiredDefaultReview review,CancellationToken ct)
    {
        var owner=new NpgsqlConnectionStringBuilder(r.Owner){Pooling=false,Timeout=5};
        var reader=new NpgsqlConnectionStringBuilder(r.Target){Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using(var q=new NpgsqlCommand("SET LOCAL search_path TO pg_catalog; SET LOCAL lock_timeout='3s'; LOCK TABLE ONLY bg_id_scope.bg_col_required_int4 IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=8})
            await q.ExecuteNonQueryAsync(ct);
        async Task<bool> Held()
        {
            await using var q=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_catalog.pg_locks WHERE pid=pg_backend_pid() AND locktype='relation' AND relation::bigint=@oid AND mode='AccessExclusiveLock' AND granted)",db,tx);
            q.Parameters.AddWithValue("oid",(long)review.Target.Native.Table.RelationOid);
            return await q.ExecuteScalarAsync(ct) is true;
        }
        Require(await Held(),"exact reviewed relation lock held");
        // The failing candidate used pg_get_expr on this same relation in a
        // separate session. Demonstrate the exact native lock timeout in
        // isolation, without sending any DDL or modifying the fixture.
        bool locked=false;
        await using(var read=new NpgsqlConnection(reader.ConnectionString))
        {
            await read.OpenAsync(ct);
            await using var rt=await read.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using(var q=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL lock_timeout='1s';",read,rt))
                await q.ExecuteNonQueryAsync(ct);
            try
            {
                await using var q=new NpgsqlCommand("""
SELECT pg_catalog.pg_get_expr(d.adbin,d.adrelid,true)
FROM pg_catalog.pg_attrdef d JOIN pg_catalog.pg_class c ON c.oid=d.adrelid
JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=c.oid AND a.attnum=d.adnum
WHERE n.nspname='bg_id_scope' AND c.relname='bg_col_required_int4' AND a.attname='b'
""",read,rt){CommandTimeout=8};
                _=await q.ExecuteScalarAsync(ct);
            }
            catch(PostgresException ex) when(ex.SqlState==PostgresErrorCodes.LockNotAvailable){locked=true;}
            await rt.RollbackAsync(ct);
        }
        Require(locked,"native deparse lock hypothesis not demonstrated");
        Require(await MatchesLockedRequiredDefaultTarget(reader,review.Target,ct),"independent full journal and raw native scope must match under actual table lock");
        Require(await Held(),"exact reviewed relation lock retained throughout raw replay");
        await tx.RollbackAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_REQUIRED_DEFAULT_NATIVE_ONLY")=="1"&&
                !RequiredDefaultNativeGatePassed,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table=="bg_col_required_int4","fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var backupOwner=new NpgsqlConnectionStringBuilder(r.Owner){Port=Port(r.Restore),Pooling=false,Timeout=5}.ConnectionString;
            await Verify(backupOwner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);
            var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);
            var restoreOwner=new Endpoint(Engine.PostgreSql,backupOwner,true);
            var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();
            var report=await adapter.CompareAsync(source,target,ct);
            var columns=new[]{"tail_zero","tail_neg","tail_min"}.Select(name=>new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name).Id).ToImmutableArray();
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,columns,false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<RequiredDefaultReview> Review()=>PrepareRequiredDefaultReviewAsync(source,target,owner,restore,restoreOwner,report,selection,ct);
            RequiredDefaultApproval Approval(RequiredDefaultReview rev)=>new(rev.Hash,true,true,true,true);
            Task<RequiredDefaultResult> Execute(RequiredDefaultReview rev,RequiredDefaultApproval approved,Endpoint writer,bool rollback)
                =>ExecuteRequiredDefaultNativeAsync(rev,approved,source,target,writer,restore,restoreOwner,rollback,ct);
            var first=await Review();var effect=first.Effect;
            Require(effect.Target.ColumnCount==2&&effect.Target.Columns.Select(c=>c.Scalar.Key.Name).SequenceEqual(["a","b"])&&
                effect.Target.Columns[1].Missing is {Present:true,Literal:8}&&effect.Target.Columns[1].CurrentDefault?.Literal==9&&
                effect.AddedColumns.Select(c=>c.FutureDefault).SequenceEqual([0,-7,int.MinValue])&&
                effect.AddedColumns.Select(c=>c.Position).SequenceEqual([3,4,5])&&effect.BeforeRows.RowCount>=2&&effect.ExpectedRows.RowCount==effect.BeforeRows.RowCount&&
                effect.RequiresExistingRowsConfirmation&&first.Commands.Length==3&&!first.CanApply,"exact native history, zero/signed int4 suffix and target historical effect");
            Console.WriteLine("PASS exact closed native signed/zero required suffix and historical destination effect");
            Require(first.RestoreOwner.Native.Environment.Database.Cluster!=first.Target.Native.Environment.Database.Cluster&&
                first.RestoreOwner.Native.Environment.Database.Cluster!=first.Source.Native.Environment.Database.Cluster,"independent physical restore");
            Console.WriteLine("PASS actual independent restored destination shape and logical rows");
            await VerifyIndependentLockedRead(r,first,ct);
            Console.WriteLine("PASS native deparse lock timeout proven; independent full raw catalog and physical identity match under writer lock");
            bool blocked=false;try{_=await PrepareRequiredDefaultReviewAsync(source,target,owner,restore,restoreOwner,report,selection with{ObjectIds=columns.RemoveAt(1)},ct);}catch(PlanBlockedException){blocked=true;}
            Require(blocked,"partial suffix must be rejected");Console.WriteLine("PASS partial required suffix rejected");
            Require((await Execute(first,Approval(first) with{ExistingRowsConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(first,Approval(first),owner,true)).State=="rejected","existing rows consent and consumed review");
            Console.WriteLine("PASS missing existing-row consent consumes review");
            var missingBackup=await Review();
            Require((await Execute(missingBackup,Approval(missingBackup) with{BackupConfirmed=false},owner,true)).State=="rejected","missing independent backup consent");
            Console.WriteLine("PASS separate backup consent required");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot write");
            Console.WriteLine("PASS metadata reader denied as writer");
            var rollback=await Review();var rb=await Execute(rollback,Approval(rollback),owner,true);
            Require(rb.State=="rolled_back"&&rb.Code=="pg_required_default_rollback_verified","rollback: "+rb.Code);
            Console.WriteLine("PASS entire typed fast-default suffix rollback verified against target history and rows");
            var commit=await Review();var result=await Execute(commit,Approval(commit),owner,false);
            Require(result.State=="committed"&&result.Code=="pg_required_default_commit_verified","commit: "+result.Code);
            Console.WriteLine("PASS typed commit exact native history, full expanded tuples, unselected metadata and source/restore");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","replay forbidden");
            Console.WriteLine("PASS consumed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.ExpectedTarget.Fingerprint&&
                columns.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal),"fresh comparison exact destination");
            Console.WriteLine("PASS fresh normal comparison verifies all selected columns");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL required default native SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL required default native lab: "+e.GetType().Name);return 1;}
    }
}
