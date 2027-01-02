using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

internal static class PgAdditionalDefaultNativeLab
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
    private static async Task<(AdditionalDefaultTable Native,AdditionalDefaultRows Rows)> RestoreWitness(string ownerConnection,string restoreConnection,ObjectKey table,CancellationToken ct)
    {
        var owner=new NpgsqlConnectionStringBuilder(ownerConnection){Host="127.0.0.1",Port=Port(restoreConnection),Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        var catalog=await CatalogInTransaction(db,tx,ct);
        var native=await ReadAdditionalDefaultTable(db,tx,table,catalog,null,false,ct);Require(native is not null,"actual restored ordinary table scope");
        var rows=await ReadAdditionalDefaultRows(db,tx,native!,ct);Require(rows is not null,"actual restored exact data");
        await tx.CommitAsync(ct);return(native!,rows!);
    }
    private static async Task VerifyLockedReader(Request r,AdditionalDefaultReview review,CancellationToken ct)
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
        Require(await MatchesLockedAdditionalDefaultTarget(t,expected,ct),"complete independent raw journal/scope replay under owner lock");
        Require(!await MatchesLockedAdditionalDefaultTarget(t,expected with{Locked=expected.Locked! with{Raw=ModelJson.Hash("different raw")}},ct)&&
            !await MatchesLockedAdditionalDefaultTarget(t,expected with{Principal="wrong_reader"},ct),"detached raw and wrong reader refused");
        await tx.RollbackAsync(ct);
    }
    private static async Task VerifyMixedLockedReader(Request r,MixedDefaultRead expected,CancellationToken ct)
    {
        var w=new NpgsqlConnectionStringBuilder(r.Owner){Pooling=false};var t=new NpgsqlConnectionStringBuilder(r.Target){Pooling=false};
        var table=expected.Native.Scope.Table;
        Require(expected.Read.Locked is not null&&w.Host=="127.0.0.1"&&t.Host=="127.0.0.1"&&w.Port==t.Port&&w.Database=="dbcmp"&&t.Database=="dbcmp"&&
            w.Username=="dbcmp_writer"&&t.Username=="dbcmp_reader"&&table.Schema=="bg_id_scope","exact marked disposable mixed lock witness");
        await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using(var q=new NpgsqlCommand("SET LOCAL lock_timeout='2s'; LOCK TABLE ONLY bg_id_scope."+table.Name+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=5})await q.ExecuteNonQueryAsync(ct);
        Require(await MatchesLockedMixedDefaultTarget(t,expected,ct),"complete independent mixed raw journal, revisions and scope replay under owner lock");
        Require(!await MatchesLockedMixedDefaultTarget(t,expected with{Revisions=expected.Revisions.RemoveAt(0)},ct)&&
            !await MatchesLockedMixedDefaultTarget(t,expected with{Read=expected.Read with{Locked=expected.Read.Locked! with{Raw=ModelJson.Hash("wrong raw")}}},ct),"detached mixed revisions/raw proof refused");
        await tx.RollbackAsync(ct);
    }
    private static async Task MixedLateInsert(Request r,ObjectKey table,long relationOid,string expectedCode,Func<CancellationToken,Task<AdditionalDefaultResult>> apply,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(r.Owner){Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var hold=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
        await using(var insert=new NpgsqlCommand("INSERT INTO bg_id_scope."+table.Name+"(id,old_real) VALUES(777,NULL)",db,hold))
            Require(await insert.ExecuteNonQueryAsync(ct)==1,"actual late mixed row held uncommitted");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);Task<AdditionalDefaultResult>? pending=null;bool committed=false;
        try
        {
            await using var observer=new NpgsqlConnection(b.ConnectionString);await observer.OpenAsync(ct);
            pending=apply(cancel.Token);bool waiting=false;var end=DateTimeOffset.UtcNow.AddSeconds(45);
            while(!pending.IsCompleted&&DateTimeOffset.UtcNow<end)
            {
                await using var q=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_catalog.pg_locks WHERE relation::bigint=@oid AND database=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database()) AND mode='AccessExclusiveLock' AND NOT granted)",observer);
                q.Parameters.AddWithValue("oid",relationOid);
                if(await q.ExecuteScalarAsync(ct)is true){waiting=true;break;}await Task.Delay(25,ct);
            }
            Require(waiting,"actual AccessExclusiveLock wait not observed for mixed suffix");await hold.CommitAsync(ct);committed=true;
            var result=await pending;Require(result.State=="rejected"&&result.Code==expectedCode,"late mixed row not refused before ALTER: "+result.Code);
        }
        finally
        {
            if(!committed){cancel.Cancel();if(hold.Connection is not null)await hold.RollbackAsync(CancellationToken.None);}
            if(pending is not null&&!pending.IsCompleted)try{await pending;}catch{}
        }
    }
    internal static async Task<int> RunMixed()
    {
        string stage="initial";
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_MIXED_ADDITIONAL_DEFAULT_NATIVE_ONLY")=="1"&&!MixedAdditionalDefaultNativeQualified,"closed mixed qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table is "bg_mixed_default_populated" or "bg_mixed_default_empty" or "bg_mixed_default_nonempty" or "bg_mixed_default_late" or "bg_mixed_default_toast","exact disposable mixed fixture only");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(7));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            stage="comparison";var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            bool empty=r.Table is "bg_mixed_default_empty" or "bg_mixed_default_late" or "bg_mixed_default_nonempty";
            bool toast=r.Table=="bg_mixed_default_toast";
            var ids=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Column&&d.Key.Schema==table.Schema&&d.Key.Parent==table.Name&&d.Action==ChangeAction.Add).Select(d=>d.Id).Reverse().ToImmutableArray();
            Require(ids.Length==4,"exact four mixed additions");var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,ids,false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<MixedAdditionalDefaultReview> Review()=>PrepareMixedAdditionalDefaultReviewAsync(source,target,owner,report,selection,ct);
            AdditionalDefaultApproval Approval(MixedAdditionalDefaultReview rev)=>new(rev.Hash,true,true,true,true);
            Task<AdditionalDefaultResult> Execute(MixedAdditionalDefaultReview rev,AdditionalDefaultApproval approval,Endpoint writer,bool rollback)=>ExecuteMixedAdditionalDefaultNativeAsync(rev,approval,source,target,writer,rollback,ct);
            if(r.Table=="bg_mixed_default_nonempty")
            {
                stage="nonempty_negative";bool blocked=false;try{_=await Review();}catch(PlanBlockedException e) when(e.Code=="pg_mixed_default_scope"){blocked=true;}
                Require(blocked,"required no-default member rejects populated mixed target");Console.WriteLine("PASS nonempty mixed required no-default refused before dispatch");
                var compared=await adapter.CompareAsync(source,target,ct);Require(compared.SourceFingerprint==report.SourceFingerprint&&compared.TargetFingerprint==report.TargetFingerprint,"original nonempty catalog intact");
                Console.WriteLine("PASS nonempty original mixed catalog intact");return 0;
            }
            stage="prepare";var first=await Review();var d=first.Draft;
            Require(d.Cells.Select(c=>c.Key.Name).SequenceEqual(new[]{"new_int","new_real","new_bigint","new_flag"})&&
                d.Cells.Select(c=>c.BinaryHex).SequenceEqual(new string?[]{"00000007","40200000","0000000000000008",null})&&
                d.Cells.Select(c=>c.Nullable).SequenceEqual(new[]{true,false,false,!empty})&&d.NeedsEmpty==empty&&d.HasHistoricalEffect==!empty&&d.OldRows.RowCount==(empty?0:3)&&
                d.Source.Columns.Skip(d.Target.Columns.Length).Take(2).All(c=>c.Missing.Present&&c.Missing.BinaryHex!=c.BinaryHex)&&
                (d.Target.Scope.Toast is not null)==toast&&(d.Source.Scope.Toast is not null)==toast&&!d.CanApply,"exact ordered mixed current literals, historical source distinction, complete owner rows and existing TOAST");
            Console.WriteLine("PASS exact mixed native ordinal, effect, historical source and owner complete row projection");
            stage="restore";var restore=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(restore.Rows.Witness==d.OldRows&&restore.Native.Scope.Environment.Database.Cluster!=d.Target.Scope.Environment.Database.Cluster&&restore.Native.Scope.Environment.Database.Cluster!=d.Source.Scope.Environment.Database.Cluster&&
                restore.Native.Columns.Select(c=>(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.BinaryHex)).SequenceEqual(d.Target.Columns.Select(c=>(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.BinaryHex))),"actual independent mixed restored target shape and exact rows");
            Console.WriteLine("PASS actual independent mixed restore exact declarations and rows");
            if(r.Table=="bg_mixed_default_late")
            {
                stage="late_negative";await MixedLateInsert(r,table,first.Draft.Target.Scope.RelationOid,"pg_mixed_default_preflight:locked_catalog",token=>ExecuteMixedAdditionalDefaultNativeAsync(first,Approval(first),source,target,owner,false,token),ct);
                Console.WriteLine("PASS real lock wait and late committed row rejected before any mixed ALTER");
                var compared=await adapter.CompareAsync(source,target,ct);var laterRestore=await RestoreWitness(r.Owner,r.Restore,table,ct);
                Require(compared.SourceFingerprint==report.SourceFingerprint&&compared.TargetFingerprint==report.TargetFingerprint&&restore.Rows.Witness==laterRestore.Rows.Witness&&ModelJson.Serialize(restore.Native)==ModelJson.Serialize(laterRestore.Native),"late original schema and restored backup intact");
                Console.WriteLine("PASS late mixed original catalog and actual restore unchanged");return 0;
            }
            stage="partial";bool partial=false;try{_=await PrepareMixedAdditionalDefaultReviewAsync(source,target,owner,report,selection with{ObjectIds=ids.RemoveAt(0)},ct);}catch(PlanBlockedException){partial=true;}
            Require(partial,"partial mixed suffix refused");Console.WriteLine("PASS partial mixed suffix refused");
            stage="locked_reader";await VerifyMixedLockedReader(r,first.Target,ct);Console.WriteLine("PASS raw journal and actual native tuple revisions revalidated under lock; detached proof refused");
            stage="consent";Require((await Execute(first,Approval(first) with{ExistingRowsConfirmed=false},owner,true)).State=="rejected"&&(await Execute(first,Approval(first),owner,true)).State=="rejected","missing effect consent consumes mixed review");
            Console.WriteLine("PASS missing effect consent and replay refused");
            stage="reader_denial";var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","separate owner required");Console.WriteLine("PASS wrong reader denied");
            stage="rollback";var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);Require(rolled.State=="rolled_back"&&rolled.Code=="pg_mixed_default_rollback_verified","mixed rollback: "+rolled.Code);Console.WriteLine("PASS exact mixed suffix rollback catalog, raw revisions and rows");
            stage="commit";var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);Require(committed.State=="committed"&&committed.Code=="pg_mixed_default_commit_verified","mixed commit: "+committed.Code);Console.WriteLine("PASS atomic mixed suffix commit with exact coverage, native history, full rows and revisions");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","mixed committed review consumed");Console.WriteLine("PASS mixed commit replay refused");
            stage="recompare";var after=await adapter.CompareAsync(source,target,ct);var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Expected.Fingerprint&&ids.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal)&&restore.Rows.Witness==restoredAfter.Rows.Witness&&ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restoredAfter.Native),"fresh mixed comparison and real restored target intact");
            Console.WriteLine("PASS fresh mixed comparison and independent restored backup unchanged");return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL mixed additional DEFAULT lab "+stage+": "+e.GetType().Name);return 1;}
    }
    internal static async Task<int> RunPreserve()
    {
        string stage="initial";const string intent=PreserveNewNullableHistoryIntent;
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_PRESERVE_NULL_DEFAULT_NATIVE_ONLY")=="1"&&!PreserveNewNullableHistoryNativeQualified,"closed explicit preserve history qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table is "bg_preserve_hist_int4" or "bg_preserve_hist_mixed" or "bg_preserve_hist_empty" or "bg_preserve_hist_toast" or "bg_preserve_hist_required" or "bg_preserve_hist_late","fixed disposable preserve history fixture only");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(7));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            stage="comparison";var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            bool empty=r.Table is "bg_preserve_hist_empty" or "bg_preserve_hist_late";bool single=r.Table=="bg_preserve_hist_int4";bool toast=r.Table=="bg_preserve_hist_toast";
            var ids=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Column&&d.Key.Schema==table.Schema&&d.Key.Parent==table.Name&&d.Action==ChangeAction.Add).Select(d=>d.Id).Reverse().ToImmutableArray();
            Require(ids.Length==(single?1:4),"actual exact complete preserve-history selected additions");
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,ids,false,false,report.SourceEndpoint,report.TargetEndpoint){HistoricalDefaultIntent=intent};
            Task<PreserveHistoryDefaultReview> Review()=>PreparePreserveHistoryDefaultReviewAsync(source,target,owner,report,selection,intent,ct);
            AdditionalDefaultApproval Approval(PreserveHistoryDefaultReview rev)=>new(rev.Hash,true,true,true,true);
            Task<AdditionalDefaultResult> Execute(PreserveHistoryDefaultReview rev,AdditionalDefaultApproval approval,Endpoint writer,bool rollback)=>ExecutePreserveHistoryDefaultNativeAsync(rev,approval,intent,source,target,writer,rollback,ct);
            if(r.Table=="bg_preserve_hist_required")
            {
                stage="required_negative";bool blocked=false;try{_=await Review();}catch(PlanBlockedException e) when(e.Code=="pg_preserve_history_default_scope"){blocked=true;}
                Require(blocked,"required member cannot preserve historical NULLs");Console.WriteLine("PASS required member rejected before dispatch, no implicit historical effect");
                var compared=await adapter.CompareAsync(source,target,ct);Require(compared.SourceFingerprint==report.SourceFingerprint&&compared.TargetFingerprint==report.TargetFingerprint,"original required-negative catalog intact");
                Console.WriteLine("PASS required negative original catalog intact");return 0;
            }
            stage="prepare";var first=await Review();var d=first.Draft;
            var expectedNames=single?new[]{"p_int"}:new[]{"p_int","p_real","p_bigint","p_bool"};var expectedWires=single?new[]{"00000007"}:new[]{"00000007","40200000","0000000000000008","01"};
            Require(d.Intent==intent&&d.Cells.Select(c=>c.Key.Name).SequenceEqual(expectedNames)&&d.Cells.Select(c=>c.BinaryHex).SequenceEqual(expectedWires)&&d.Cells.All(c=>c.AddSql.EndsWith(" NULL;",StringComparison.Ordinal)&&!c.AddSql.Contains("DEFAULT",StringComparison.Ordinal)&&c.SetSql.Contains(" SET DEFAULT ",StringComparison.Ordinal))&&
                d.OldRows.RowCount==(empty?0:3)&&d.ExpectedRows.RowCount==d.OldRows.RowCount&&d.Source.Columns.Skip(d.Target.Columns.Length).All(c=>c.Column.Nullable&&c.Missing.Present&&c.Missing.BinaryHex!=c.BinaryHex)&&
                (d.Target.Scope.Toast is not null)==toast&&(d.Source.Scope.Toast is not null)==toast&&!d.CanApply,"explicit preserve-history scope, native current vs distinct source missing and exact owner rows");
            Console.WriteLine("PASS explicit preserve NULL mode, exact ordered native literal suffix and old owner binary rows");
            stage="restore";var restore=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(restore.Rows.Witness==d.OldRows&&restore.Native.Scope.Environment.Database.Cluster!=d.Target.Scope.Environment.Database.Cluster&&restore.Native.Scope.Environment.Database.Cluster!=d.Source.Scope.Environment.Database.Cluster&&
                restore.Native.Columns.Select(c=>(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.BinaryHex)).SequenceEqual(d.Target.Columns.Select(c=>(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.BinaryHex))),"actual independent preserve-history restored target shape and exact rows");
            Console.WriteLine("PASS actual independent restored original declarations and complete rows");
            if(r.Table=="bg_preserve_hist_late")
            {
                stage="late_negative";await MixedLateInsert(r,table,d.Target.Scope.RelationOid,"pg_preserve_history_default_preflight:locked_catalog",token=>ExecutePreserveHistoryDefaultNativeAsync(first,Approval(first),intent,source,target,owner,false,token),ct);
                Console.WriteLine("PASS observed real lock wait and late committed row rejected before ADD");
                var compared=await adapter.CompareAsync(source,target,ct);var laterRestore=await RestoreWitness(r.Owner,r.Restore,table,ct);
                Require(compared.SourceFingerprint==report.SourceFingerprint&&compared.TargetFingerprint==report.TargetFingerprint&&restore.Rows.Witness==laterRestore.Rows.Witness&&ModelJson.Serialize(restore.Native)==ModelJson.Serialize(laterRestore.Native),"late original schema and restored backup intact");
                Console.WriteLine("PASS late preserve-history original catalog and actual restore unchanged");return 0;
            }
            stage="intent";bool blockedWrong=false;try{_=await PreparePreserveHistoryDefaultReviewAsync(source,target,owner,report,selection,"fill_new_nullable_rows_with_default",ct);}catch(PlanBlockedException e) when(e.Code=="pg_preserve_history_default_gate_or_intent"){blockedWrong=true;}
            Require(blockedWrong&&(await ExecutePreserveHistoryDefaultNativeAsync(first,Approval(first),"fill_new_nullable_rows_with_default",source,target,owner,true,ct)).Code=="pg_preserve_history_default_gate_or_intent"&&
                (await Execute(first,Approval(first),owner,true)).State=="rejected","wrong mode cannot dispatch and consumes review");Console.WriteLine("PASS absent/other historical effect mode refused, mismatched review consumed");
            stage="partial";bool partial=false;try{_=await PreparePreserveHistoryDefaultReviewAsync(source,target,owner,report,selection with{ObjectIds=ids.RemoveAt(0)},intent,ct);}catch(PlanBlockedException){partial=true;}
            Require(partial,"partial preserve suffix refused");Console.WriteLine("PASS partial preserve-history suffix refused");
            stage="locked_reader";var locked=await Review();await VerifyMixedLockedReader(r,locked.Target,ct);Console.WriteLine("PASS independent raw journal and actual native tuple revisions under lock; detached proof refused");
            stage="consent";Require((await Execute(locked,Approval(locked) with{ExistingRowsConfirmed=false},owner,true)).State=="rejected"&&(await Execute(locked,Approval(locked),owner,true)).State=="rejected","missing preserve consent consumes review");
            Console.WriteLine("PASS explicit preserve historical effect consent required and replay refused");
            stage="reader_denial";var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","independent actual owner required");Console.WriteLine("PASS wrong comparison reader denied");
            stage="rollback";var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);Require(rolled.State=="rolled_back"&&rolled.Code=="pg_preserve_history_default_rollback_verified","preserve rollback: "+rolled.Code);Console.WriteLine("PASS two-phase native ADD/SET rollback, exact original catalog revisions and rows");
            stage="commit";var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);Require(committed.State=="committed"&&committed.Code=="pg_preserve_history_default_commit_verified","preserve commit: "+committed.Code);Console.WriteLine("PASS atomic two-phase native commit, historical NULLs, no missing values and exact current DEFAULT");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","preserve committed review consumed");Console.WriteLine("PASS committed preserve review replay refused");
            stage="recompare";var after=await adapter.CompareAsync(source,target,ct);var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&ids.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal)&&restore.Rows.Witness==restoredAfter.Rows.Witness&&ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restoredAfter.Native),"fresh comparison and real independent restored target unchanged");
            Console.WriteLine("PASS fresh preserve comparison and independent restored backup unchanged");return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL preserve historical NULL lab "+stage+": "+e.GetType().Name);return 1;}
    }
    internal static async Task<int> Run()
    {
        string stage="initial";
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_DEFAULT_NATIVE_ONLY")=="1"&&
                !AdditionalDefaultNativeQualified,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table is "bg_col_default_extra_required" or "bg_col_default_extra_nullable",
                "fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));var ct=timeout.Token;
            stage="marked_endpoints";await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            stage="comparison";var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            var required=r.Table=="bg_col_default_extra_required";
            var columns=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Column&&d.Key.Schema==table.Schema&&d.Key.Parent==table.Name&&d.Action==ChangeAction.Add).Select(d=>d.Id).ToImmutableArray();
            Require(columns.Length==4,"actual selected additional default differences");
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,columns,false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<AdditionalDefaultReview> Review()=>PrepareAdditionalDefaultReviewAsync(source,target,owner,report,selection,required,ct);
            AdditionalDefaultApproval Approval(AdditionalDefaultReview review)=>new(review.Hash,true,true,true,true);
            Task<AdditionalDefaultResult> Execute(AdditionalDefaultReview rev,AdditionalDefaultApproval approved,Endpoint writer,bool rollback)=>ExecuteAdditionalDefaultNativeAsync(rev,approved,source,target,writer,rollback,ct);
            stage="prepare_native_review";var rejected=await Review();var draft=rejected.Draft;
            var suffix=draft.Source.Columns.Skip(draft.Target.Columns.Length).ToArray();
            Require(suffix.Length==4&&suffix.Select(c=>c.Column.Extra!.Kind).ToHashSet().SetEquals([S.Kind.Real,S.Kind.DoublePrecision,S.Kind.TimeWithZone,S.Kind.Interval])&&
                suffix.All(c=>c.Column.Nullable!=required&&c.Current is not null&&c.Missing.Present)&&suffix.Any(c=>c.Missing.BinaryHex!=c.BinaryHex)&&draft.OldRows.RowCount>=2,"exact typed additional current literals, independent source history and full rows");
            Console.WriteLine("PASS native typed additional DEFAULT scope and independent current versus historical values");
            stage="restore_witness";var restore=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(restore.Rows.Witness==draft.OldRows&&restore.Native.Scope.Environment.Database.Cluster!=draft.Target.Scope.Environment.Database.Cluster&&
                restore.Native.Scope.Environment.Database.Cluster!=draft.Source.Scope.Environment.Database.Cluster&&restore.Native.Scope.Environment.Owner==draft.Owner&&
                restore.Native.Columns.Select(c=>(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.BinaryHex)).SequenceEqual(
                    draft.Target.Columns.Select(c=>(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.BinaryHex))),
                "actual independent restore logical default declaration and old rows");
            Console.WriteLine("PASS exact actual independently restored target declarations and values");
            stage="locked_reader";await VerifyLockedReader(r,rejected,ct);
            Console.WriteLine("PASS independent raw journal and physical scope under owner lock; detached/wrong reader refused");
            stage="consent";Require((await Execute(rejected,Approval(rejected) with{ExistingRowsConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing historical effect confirmation consumes review");
            Console.WriteLine("PASS required consent rejects and consumes review");
            stage="wrong_reader";var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","metadata reader cannot write");
            Console.WriteLine("PASS metadata reader denied");
            stage="rollback";var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code=="pg_additional_default_rollback_verified","rollback: "+rolled.Code);
            Console.WriteLine("PASS typed rollback verifies old default/history, physical metadata and complete rows");
            stage="commit";var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="pg_additional_default_commit_verified","commit: "+committed.Code);
            Console.WriteLine("PASS typed commit independently verifies exact expected current default, historical rows and metadata");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            stage="recompare";var after=await adapter.CompareAsync(source,target,ct);var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                columns.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal)&&
                restore.Rows.Witness==restoredAfter.Rows.Witness&&
                ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restoredAfter.Native),"fresh comparison and independent backup intact");
            Console.WriteLine("PASS fresh normal comparison and actual restored backup unchanged");return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL additional DEFAULT lab "+stage+": "+e.GetType().Name);return 1;}
    }
}
