using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

internal static class PgAdditionalAppendNativeLab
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
    private static async Task<(AdditionalAppendScope Native,S.RowWitness Rows)> RestoreWitness(string ownerConnection,string restoreConnection,ObjectKey table,AdditionalAppendScope desired,CancellationToken ct,bool emptyRequired=false)
    {
        var owner=new NpgsqlConnectionStringBuilder(ownerConnection){Host="127.0.0.1",Port=Port(restoreConnection),Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        var native=await ObserveAdditionalAppendScope(db,tx,table,ct);Require(native is not null,"actual restored ordinary table scope");
        var rows=await ReadAdditionalAppendRows(db,tx,native!,desired,native!.Columns.Length,ct,emptyRequired);Require(rows is not null,"actual restored exact data");
        await tx.CommitAsync(ct);return(native!,rows!);
    }
    private static async Task LateInsert(Request request,ObjectKey table,AdditionalAppendExecutionReview review,Func<CancellationToken,Task<AdditionalAppendResult>> apply,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(request.Owner){Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var hold=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
        await using(var insert=new NpgsqlCommand("INSERT INTO bg_id_scope."+table.Name+" (sentinel) VALUES (777)",db,hold))
            Require(await insert.ExecuteNonQueryAsync(ct)==1,"actual late row held uncommitted");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task<AdditionalAppendResult>? pending=null;bool committed=false;
        try
        {
            await using var observer=new NpgsqlConnection(b.ConnectionString);await observer.OpenAsync(ct);
            pending=apply(cancel.Token);bool waiting=false;var end=DateTimeOffset.UtcNow.AddSeconds(45);
            while(!pending.IsCompleted&&DateTimeOffset.UtcNow<end)
            {
                await using var q=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_catalog.pg_locks WHERE relation::bigint=@oid AND database=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database()) AND mode='AccessExclusiveLock' AND NOT granted)",observer);
                q.Parameters.AddWithValue("oid",review.Draft.Target.RelationOid);
                if(await q.ExecuteScalarAsync(ct)is true){waiting=true;break;}
                await Task.Delay(25,ct);
            }
            Require(waiting,"actual AccessExclusiveLock wait not observed");
            await hold.CommitAsync(ct);committed=true;
            var result=await pending;
            Require(result.State=="rejected"&&result.Code=="pg_additional_nullable_append_preflight:locked_preflight","late row was not refused before ALTER: "+result.Code);
        }
        finally
        {
            if(!committed){cancel.Cancel();if(hold.Connection is not null)await hold.RollbackAsync(CancellationToken.None);}
            if(pending is not null&&!pending.IsCompleted)try{await pending;}catch{}
        }
    }
    internal static async Task<int> Run()
    {
        try
        {
            bool required=Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_EMPTY_REQUIRED_APPEND_ONLY")=="1";
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&
                (required?!AdditionalEmptyRequiredAppendNativeGatePassed:Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_APPEND_NATIVE_ONLY")=="1"&&!AdditionalNullableAppendNativeGatePassed),
                "closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&(required?r.Table is "bg_extra_req" or "bg_extra_req_toast" or "bg_extra_req_nonempty" or "bg_extra_req_late":r.Table is "bg_col_append_additional" or "bg_col_append_additional_toast"),"fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();
            var report=await adapter.CompareAsync(source,target,ct);
            var toastCase=r.Table.EndsWith("_toast",StringComparison.Ordinal);
            var names=new[]{"tail_real","tail_double","tail_timetz3","tail_interval_ds","tail_interval_ym"};if(toastCase)names=[..names,"tail_text"];
            var columns=names.Select(name=>new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name).Id).ToImmutableArray();
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,columns,false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<AdditionalAppendExecutionReview> Review()=>PrepareAdditionalAppendExecutionReviewAsync(source,target,owner,report,selection,ct,required);
            AdditionalAppendApproval Approval(AdditionalAppendExecutionReview review)=>new(review.Hash,true,true,true);
            Task<AdditionalAppendResult> Execute(AdditionalAppendExecutionReview rev,AdditionalAppendApproval approved,Endpoint writer,bool rollback)=>ExecuteAdditionalAppendNativeAsync(rev,approved,source,target,writer,rollback,ct);
            async Task<bool> Block(SelectionRequest request){try{_=await PrepareAdditionalAppendExecutionReviewAsync(source,target,owner,report,request,ct,required);return false;}catch(PlanBlockedException){return true;}}
            if(r.Table=="bg_extra_req_nonempty")
            {
                bool denied=false;try{_=await Review();}catch(PlanBlockedException e) when(e.Code=="pg_additional_nullable_append_row_witness"){denied=true;}
                Require(denied,"actual owner nonempty row witness must reject before dispatch");
                Console.WriteLine("PASS nonempty target refuses required append before dispatch");
                var unchanged=await adapter.CompareAsync(source,target,ct);
                Require(unchanged.SourceFingerprint==report.SourceFingerprint&&unchanged.TargetFingerprint==report.TargetFingerprint,"original nonempty catalog intact");
                Console.WriteLine("PASS nonempty original schema intact");return 0;
            }
            var rejected=await Review();var draft=rejected.Draft;
            Require(draft.Target.Columns.Length==5&&draft.Target.Columns.Select(c=>c.Key.Name).SequenceEqual(new[]{"r","d","tz","i","sentinel"})&&
                draft.TypedColumns.Select(c=>c.Key.Name).SequenceEqual(names)&&draft.Source.Columns.Skip(5).Take(5).Select(c=>c.Extra!.Kind).SequenceEqual(
                    new[]{S.Kind.Real,S.Kind.DoublePrecision,S.Kind.TimeWithZone,S.Kind.Interval,S.Kind.Interval})&&draft.Source.Columns.Skip(5).All(c=>c.Nullable!=required)&&
                draft.Commands.Length==names.Length&&draft.OriginalRows.RowCount==(required?0:5)&&draft.EmptyRequired==required&&draft.Digest.Length==64&&!draft.CanApply&&draft.CreatesToast==toastCase,
                "exact additional typed ordered append, existing extra binary rows and predicted toast");
            Console.WriteLine("PASS native exact additional ordered types and complete existing native binary row witness");
            var restore=await RestoreWitness(r.Owner,r.Restore,table,draft.Source,ct,required);
            Require(S.SameValues(restore.Rows,draft.OriginalRows)&&restore.Native.Environment.Database.Cluster!=draft.Target.Environment.Database.Cluster&&
                restore.Native.Environment.Database.Cluster!=draft.Source.Environment.Database.Cluster&&restore.Native.Environment.Owner==draft.Owner&&
                restore.Native.Columns.Select(c=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Common,c.Extra)).SequenceEqual(draft.Target.Columns.Select(c=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Common,c.Extra))),
                "independent physically restored old row and typed shape");
            Console.WriteLine("PASS exact actual independently restored target values and declarations");
            if(r.Table=="bg_extra_req_late")
            {
                await LateInsert(r,table,rejected,token=>ExecuteAdditionalAppendNativeAsync(rejected,Approval(rejected),source,target,owner,false,token),ct);
                Console.WriteLine("PASS deterministic late committed row rejected before ALTER");
                var again=await adapter.CompareAsync(source,target,ct);var lateRestoredAfter=await RestoreWitness(r.Owner,r.Restore,table,draft.Source,ct,required);
                Require(again.SourceFingerprint==report.SourceFingerprint&&again.TargetFingerprint==report.TargetFingerprint&&restore.Rows==lateRestoredAfter.Rows&&
                    ModelJson.Serialize(restore.Native)==ModelJson.Serialize(lateRestoredAfter.Native),"late original shape and independently restored backup unchanged");
                Console.WriteLine("PASS late row original catalogue and backup intact");return 0;
            }
            Require(await Block(selection with{ObjectIds=columns.RemoveAt(1)})&&await Block(selection with{ObjectIds=columns.Add(columns[0])}),"skipped/duplicate suffix rejected");
            Console.WriteLine("PASS skipped/duplicate additional ordinal scopes rejected");
            Require((await Execute(rejected,Approval(rejected) with{BackupConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing consent and consumed review");
            Console.WriteLine("PASS missing consent rejects and consumes review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","metadata reader cannot write");
            Console.WriteLine("PASS metadata reader denied");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code==(required?"pg_additional_empty_required_append_rollback_verified":"pg_additional_nullable_append_rollback_verified"),"rollback: "+rolled.Code);
            Console.WriteLine("PASS typed rollback verifies exact original rows and raw catalogue");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code==(required?"pg_additional_empty_required_append_commit_verified":"pg_additional_nullable_append_commit_verified"),"commit: "+committed.Code);
            Console.WriteLine(required?"PASS typed commit verifies ordered required columns and exact zero rows":"PASS typed commit verifies ordered columns, original rows and all new NULL");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,draft.Source,ct,required);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                columns.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal)&&restore.Rows==restoredAfter.Rows&&
                ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restoredAfter.Native),"fresh comparison and independent backup intact");
            Console.WriteLine("PASS fresh normal comparison and actual restored backup unchanged");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL additional nullable append lab: "+e.GetType().Name);return 1;}
    }
}
