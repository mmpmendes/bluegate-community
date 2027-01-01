using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgEmptyRequiredAppendNativeLab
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
    private static async Task<(BroadAppendScope Native,NativeScalarRowWitness Rows)> RestoreWitness(string ownerConnection,string restoreConnection,ObjectKey table,CancellationToken ct)
    {
        var owner=new NpgsqlConnectionStringBuilder(ownerConnection){Host="127.0.0.1",Port=Port(restoreConnection),Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(owner.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        var native=await ObserveBroadAppendScope(db,tx,table,ct);Require(native is not null,"actual restored ordinary table scope");
        var rows=await ReadBroadAppendRows(db,tx,native!,native!.Columns.Length,ct);Require(rows is not null,"actual restored exact data");
        await tx.CommitAsync(ct);return(native!,rows!);
    }

    static string TableSql(ObjectKey table)=>"\""+table.Schema+"\".\""+table.Name+"\"";
    private static async Task FutureProbes(Request r,ObjectKey table,bool broad,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(r.Owner){Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        var name=TableSql(table);
        await using(var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct))
        {
            await using(var setup=new NpgsqlCommand("SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))await setup.ExecuteNonQueryAsync(ct);
            bool blocked=false;
            try{await using var omit=new NpgsqlCommand("INSERT INTO ONLY "+name+" (id) VALUES (919);",db,tx);await omit.ExecuteNonQueryAsync(ct);}
            catch(PostgresException e) when(e.SqlState=="23502"){blocked=true;}
            finally{await tx.RollbackAsync(CancellationToken.None);}
            Require(blocked,"future omitted required value native NOT NULL rejection");
        }
        await using(var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct))
        {
            try
            {
                await using(var setup=new NpgsqlCommand("SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))await setup.ExecuteNonQueryAsync(ct);
                string cols=broad?"id,tail_numeric,tail_char,tail_varchar,tail_bytes,tail_date,tail_time,tail_stamp,tail_tz,tail_uuid,tail_bool":"id,tail_small,tail_big";
                string values=broad?"919,1.2500,'a  ','abc',pg_catalog.decode('00ff','hex'),DATE '2024-02-29',TIME '12:34:56.123456',TIMESTAMP '2024-02-29 12:34:56.123456',TIMESTAMPTZ '2024-02-29 12:34:56.123456+00','ffffffff-ffff-ffff-ffff-ffffffffffff',true":"919,-32768,9223372036854775807";
                await using var add=new NpgsqlCommand("INSERT INTO ONLY "+name+" ("+cols+") VALUES ("+values+");",db,tx);
                Require(await add.ExecuteNonQueryAsync(ct)==1,"future explicit complete native row accepted");
                var shape=await ObserveBroadAppendScope(db,tx,table,ct);
                var rows=shape is null?null:await ReadBroadAppendRows(db,tx,shape,shape.Columns.Length,ct);
                Require(rows is {RowCount:1},"explicit native row observed before rollback");
            }
            finally{await tx.RollbackAsync(CancellationToken.None);}
        }
    }
    // A late row is committed after observing the writer's real lock WAIT,
    // not by sleep or a simulated flag. The exact writer must refuse before
    // any ALTER and leave the independently inserted row intact.
    private static async Task LateInsert(Request request,ObjectKey table,EmptyRequiredAppendExecutionReview review,
        Func<CancellationToken,Task<EmptyRequiredAppendResult>> apply,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(request.Owner){Pooling=false,Timeout=5};
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var hold=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
        await using(var insert=new NpgsqlCommand("INSERT INTO ONLY "+TableSql(table)+" (id) VALUES (777);",db,hold))
            Require(await insert.ExecuteNonQueryAsync(ct)==1,"late row held uncommitted");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task<EmptyRequiredAppendResult>? pending=null;bool committed=false;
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
            Require(waiting,"deterministic actual AccessExclusiveLock wait not observed");
            await hold.CommitAsync(ct);committed=true;
            var result=await pending;
            Require(result.State=="rejected"&&result.Code=="pg_empty_required_append_preflight:locked_preflight","late row not refused before ALTER: "+result.Code);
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
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_EMPTY_REQUIRED_APPEND_NATIVE_ONLY")=="1"&&
                !EmptyRequiredAppendNativeGatePassed,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table is "bg_empty_req_broad" or "bg_empty_req_ints" or "bg_empty_req_nonempty" or "bg_empty_req_late","fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var table=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();bool broad=r.Table=="bg_empty_req_broad";
            var names=broad?new[]{"tail_numeric","tail_char","tail_varchar","tail_bytes","tail_date","tail_time","tail_stamp","tail_tz","tail_uuid","tail_bool"}:new[]{"tail_small","tail_big"};
            var report=await adapter.CompareAsync(source,target,ct);
            var columns=names.Reverse().Select(name=>new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name).Id).ToImmutableArray();
            Require(report.Differences.Where(d=>columns.Contains(d.Id)).Count()==columns.Length&&report.Differences.Where(d=>columns.Contains(d.Id)).All(d=>!d.ExportSupported),"generic required ADD remains unavailable");
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,columns,false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<EmptyRequiredAppendExecutionReview> Review()=>PrepareEmptyRequiredAppendExecutionReviewAsync(source,target,owner,report,selection,ct);
            EmptyRequiredAppendApproval Approval(EmptyRequiredAppendExecutionReview review)=>new(review.Hash,true,true,true);
            Task<EmptyRequiredAppendResult> Execute(EmptyRequiredAppendExecutionReview rev,EmptyRequiredAppendApproval approved,Endpoint writer,bool rollback)=>ExecuteEmptyRequiredAppendNativeAsync(rev,approved,source,target,writer,rollback,ct);
            async Task<bool> Block(SelectionRequest request){try{_=await PrepareEmptyRequiredAppendExecutionReviewAsync(source,target,owner,report,request,ct);return false;}catch(PlanBlockedException){return true;}}
            var restore=await RestoreWitness(r.Owner,r.Restore,table,ct);
            var targetBefore=await RestoreWitness(r.Owner,r.Target,table,ct);
            var sourceBefore=await RestoreWitness(r.Owner,r.Source,table,ct);
            Require(restore.Native.Environment.Database.Cluster!=targetBefore.Native.Environment.Database.Cluster&&
                restore.Native.Environment.Database.Cluster!=sourceBefore.Native.Environment.Database.Cluster&&
                sourceBefore.Native.Environment.Database.Cluster!=targetBefore.Native.Environment.Database.Cluster&&NativeScalarWitness.SameValues(restore.Rows,targetBefore.Rows)&&
                restore.Native.Columns.Select(c=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Declaration)).SequenceEqual(targetBefore.Native.Columns.Select(c=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Declaration))),"independent physically restored target and typed shape");
            Console.WriteLine("PASS exact actual independently restored baseline and declarations");
            if(r.Table=="bg_empty_req_nonempty")
            {
                Require(targetBefore.Rows.RowCount>0,"native nonempty control requires actual rows");
                bool rejected=false;try{_=await Review();}catch(PlanBlockedException e) when(e.Code=="pg_empty_required_append_nonempty"){rejected=true;}
                Require(rejected,"nonempty target review not rejected");
                Console.WriteLine("PASS actual owner nonempty target rejected before dispatch");
                var same=await RestoreWitness(r.Owner,r.Target,table,ct);var again=await adapter.CompareAsync(source,target,ct);
                var sourceNow=await RestoreWitness(r.Owner,r.Source,table,ct);var restoreNow=await RestoreWitness(r.Owner,r.Restore,table,ct);
                Require(same.Rows==targetBefore.Rows&&ModelJson.Serialize(same.Native)==ModelJson.Serialize(targetBefore.Native)&&
                    sourceNow.Rows==sourceBefore.Rows&&ModelJson.Serialize(sourceNow.Native)==ModelJson.Serialize(sourceBefore.Native)&&
                    restoreNow.Rows==restore.Rows&&ModelJson.Serialize(restoreNow.Native)==ModelJson.Serialize(restore.Native)&&
                    again.SourceFingerprint==report.SourceFingerprint&&again.TargetFingerprint==report.TargetFingerprint,"nonempty negative state unchanged");
                Console.WriteLine("PASS nonempty target original rows and catalogue intact");return 0;
            }
            var reviewed=await Review();var draft=reviewed.Draft;
            Require(draft.Target.Columns.Length==1&&draft.Target.Columns[0].Key.Name=="id"&&!draft.Target.Columns[0].Nullable&&
                draft.TypedColumns.Select(c=>c.Key.Name).SequenceEqual(names)&&draft.TypedColumns.All(c=>!c.Nullable)&&draft.Commands.Length==names.Length&&
                draft.OwnerRowsObserved&&draft.OriginalRows is {RowCount:0,ByteCount:0}&&draft.Digest.Length==64&&!draft.CanApply&&draft.CreatesToast==broad,
                "exact native empty ordered required suffix and TYPE metadata");
            Console.WriteLine("PASS native typed required suffix exact owner zero rows and TOAST expectation");
            if(r.Table=="bg_empty_req_late")
            {
                await LateInsert(r,table,reviewed,token=>ExecuteEmptyRequiredAppendNativeAsync(reviewed,Approval(reviewed),source,target,owner,false,token),ct);
                Console.WriteLine("PASS deterministic late row committed while actual AccessExclusiveLock waits; writer rejects before ALTER");
                var now=await RestoreWitness(r.Owner,r.Target,table,ct);var again=await adapter.CompareAsync(source,target,ct);
                var restoredAfter=await RestoreWitness(r.Owner,r.Restore,table,ct);
                var sourceAfter=await RestoreWitness(r.Owner,r.Source,table,ct);
                var exactLate=NativeScalarWitness.Capture(BroadAppendColumns(targetBefore.Native,1),[[NativeScalarValue.NativeBytes([0,0,3,9])]],mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
                Require(now.Rows==exactLate&&ModelJson.Serialize(now.Native)==ModelJson.Serialize(targetBefore.Native)&&sourceAfter.Rows==sourceBefore.Rows&&ModelJson.Serialize(sourceAfter.Native)==ModelJson.Serialize(sourceBefore.Native)&&again.SourceFingerprint==report.SourceFingerprint&&
                    again.TargetFingerprint==report.TargetFingerprint&&restoredAfter.Rows==restore.Rows&&
                    ModelJson.Serialize(restoredAfter.Native)==ModelJson.Serialize(restore.Native),"late row retained and old target shape/restore unchanged");
                Console.WriteLine("PASS late inserted row retained, original target metadata and restore intact");return 0;
            }
            Require(await Block(selection with{ObjectIds=columns.RemoveAt(0)})&&await Block(selection with{ObjectIds=columns.Add(columns[0])}),"skipped/duplicate suffix rejected");
            Console.WriteLine("PASS skipped/duplicate ordered suffix rejected");
            Require((await Execute(reviewed,Approval(reviewed) with{BackupConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(reviewed,Approval(reviewed),owner,true)).State=="rejected","missing consent and consumed review");
            Console.WriteLine("PASS missing consent rejects and consumes review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","metadata reader cannot write");
            Console.WriteLine("PASS metadata reader denied");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code=="pg_empty_required_append_rollback_verified","rollback: "+rolled.Code);
            Console.WriteLine("PASS native required suffix rollback verifies exact old empty state and raw catalogue");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="pg_empty_required_append_commit_verified","commit: "+committed.Code);
            Console.WriteLine("PASS native required suffix commit verifies ordered columns, no DEFAULT and zero historical rows");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            var committedTarget=await RestoreWitness(r.Owner,r.Target,table,ct);
            await FutureProbes(r,table,broad,ct);
            Console.WriteLine("PASS future omitted native NOT NULL rejects; explicit typed row insert rolled back");
            var after=await adapter.CompareAsync(source,target,ct);var restored=await RestoreWitness(r.Owner,r.Restore,table,ct);
            var final=await RestoreWitness(r.Owner,r.Target,table,ct);var sourceFinal=await RestoreWitness(r.Owner,r.Source,table,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                columns.All(id=>after.Rows.Single(x=>x.Id==id).State==AlignmentState.Equal)&&restore.Rows==restored.Rows&&
                ModelJson.Serialize(restore.Native)==ModelJson.Serialize(restored.Native)&&final.Rows.RowCount==0&&final.Rows==committedTarget.Rows&&
                ModelJson.Serialize(final.Native)==ModelJson.Serialize(committedTarget.Native)&&sourceFinal.Rows==sourceBefore.Rows&&
                ModelJson.Serialize(sourceFinal.Native)==ModelJson.Serialize(sourceBefore.Native),"fresh comparison, target empty and independently restored backup intact");
            Console.WriteLine("PASS fresh exact normal comparison, empty target and independently restored backup unchanged");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL empty required append lab: "+e.GetType().Name);return 1;}
    }
}
