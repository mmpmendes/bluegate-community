using System.Data;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;

internal static class PgAddDefaultWriterRollbackLab
{
    private sealed record Request(string Source,string Target,string Owner,string Nonce);
    private sealed class FixtureFailure(string message):Exception(message);
    private static void Require(bool good,string message){if(!good)throw new FixtureFailure(message);}
    private static void Pass(string message)=>Console.WriteLine("PASS ADD DEFAULT: "+message);
    private static NpgsqlConnection Open(string connection,string username)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Port>0&&b.Database=="dbcmp"&&b.Username==username&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"marked disposable profile required");
        b.Pooling=false;b.Timeout=5;return new(b.ConnectionString);
    }
    private static async Task<NpgsqlTransaction> Tx(NpgsqlConnection db,CancellationToken ct,bool owner=false)
    {
        var tx=await db.BeginTransactionAsync(owner?IsolationLevel.Serializable:IsolationLevel.RepeatableRead,ct);
        await using var q=new NpgsqlCommand((owner?"SET LOCAL lock_timeout='3s';":"SET TRANSACTION READ ONLY;")+" SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx);
        await q.ExecuteNonQueryAsync(ct);return tx;
    }
    private static async Task<PostgreSqlAdapter.DateProtectionIdentity> Physical(NpgsqlConnection db,NpgsqlTransaction tx,string marker,CancellationToken ct)
    {
        await using(var mark=new NpgsqlCommand("SELECT marker FROM public.bg_review_marker",db,tx))Require(await mark.ExecuteScalarAsync(ct) as string==marker,"fixture marker mismatch");
        await using var q=new NpgsqlCommand("SELECT current_database(),d.oid::text,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0)::text FROM pg_database d CROSS JOIN pg_control_system() c WHERE d.datname=current_database()",db,tx);
        await using var r=await q.ExecuteReaderAsync(ct);
        Require(await r.ReadAsync(ct),"physical identity missing");
        var result=new PostgreSqlAdapter.DateProtectionIdentity(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4));
        Require(!await r.ReadAsync(ct),"ambiguous identity");return result;
    }
    private static async Task<PostgreSqlRemoveDefaultExecution.RowDigest> Rows(NpgsqlConnection db,NpgsqlTransaction tx,bool after,CancellationToken ct)
    {
        await using var q=new NpgsqlCommand("SELECT id"+(after?",n":"")+" FROM ONLY public.bg_review_case ORDER BY id NULLS FIRST LIMIT 100001",db,tx);
        await using var r=await q.ExecuteReaderAsync(ct);Require(r.FieldCount==(after?2:1)&&r.GetFieldType(0)==typeof(int)&&(!after||r.GetFieldType(1)==typeof(int)),"native row shape differs");
        using var proof=new PostgreSqlRemoveDefaultExecution.RowProof(1);
        while(await r.ReadAsync(ct)){
            if(after)Require(!r.IsDBNull(1)&&r.GetInt32(1)==7,"new column must have exact selected literal");
            proof.Append([r.IsDBNull(0)?null:r.GetInt32(0)]);
        }
        return proof.Finish();
    }
    internal static async Task<int> Run()
    {
        try{
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_ADD_DEFAULT_WRITER_ROLLBACK_ONLY")=="1"&&
                !PostgreSqlAdapter.NewIntegerDefaultApplyValidated&&!PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed&&!PostgreSqlAdapter.AddDefaultJournalWriterNativeGatePassed,"closed dedicated rollback-only lab required");
            var request=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(request is not null&&System.Text.RegularExpressions.Regex.IsMatch(request.Nonce,"^[a-f0-9]{48}$"),"fixture marker required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(150));var ct=timeout.Token;
            var source=new Endpoint(Engine.PostgreSql,request!.Source,true);var target=new Endpoint(Engine.PostgreSql,request.Target,true);
            var table=new ObjectKey(ObjectKind.Table,"public","bg_review_case");var key=new ObjectKey(ObjectKind.Column,"public","n","bg_review_case");
            var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            Require(PostgreSqlAdapter.NewIntegerDefaultPreviewCandidates(report).SequenceEqual([key]),"exact independent ADD candidate unavailable");
            await using var a=Open(request.Source,"dbcmp_reader");await a.OpenAsync(ct);
            await using var b=Open(request.Target,"dbcmp_reader");await b.OpenAsync(ct);
            await using var at=await Tx(a,ct);await using var bt=await Tx(b,ct);
            var ai=await Physical(a,at,request.Nonce+":source",ct);var bi=await Physical(b,bt,request.Nonce+":target",ct);
            Require(ai!=bi,"distinct physical databases required");
            var ah=await PostgreSqlAdapter.ObserveAddDefaultHistory(a,at,table,ct);
            var bh=await PostgreSqlAdapter.ObserveAddDefaultHistory(b,bt,table,ct);
            var history=PostgreSqlAdapter.PrepareAddDefaultHistoryProof(ah,bh,key.Name,7,"dbcmp_owner");
            Require(history is not null,"native scoped histories unavailable");
            var physicalHash=ModelJson.Hash(ModelJson.Serialize(new{ai,bi,history!.Source.TableOid,TargetTable=history.Target.TableOid}));
            var promoted=PostgreSqlAdapter.WithNewIntegerDefaultPreview(report,key,history,physicalHash);
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[key.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var plan=PostgreSqlAdapter.PlanNewIntegerDefaultPreview(promoted,selection);
            await PostgreSqlAdapter.CaptureAddDefaultReviewProtection(plan,promoted,ai,bi,physicalHash,a,at,b,bt,ct);
            var digest=PostgreSqlAdapter.CapturedAddDefaultReviewDigest(plan);
            Require(digest is {Length:64},"real reviewed catalog protection unavailable");
            var candidate=PostgreSqlAdapter.PrepareNewIntegerDefaultCandidate(plan,promoted);
            const string fixedSql="ALTER TABLE \"public\".\"bg_review_case\" ADD COLUMN \"n\" integer DEFAULT 7 NOT NULL;";
            Require(candidate is not null&&candidate.Sql==fixedSql&&candidate.RequiredOwner=="dbcmp_owner","exact fixed native ADD draft required");
            var contract=PostgreSqlAdapter.PrepareAddDefaultWriterProtectionDraft(plan,promoted);
            Require(contract is not null&&contract.Digest==digest&&contract.Bind(plan,ai,bi,digest!),"actual closed writer contract binding unavailable");
            Require(contract!.QualifiedScope&&contract.MatchesFreshPlan(plan)&&!contract.MatchesAdmittedPlan(plan)&&
                !contract.MatchesFreshPlan(plan with{Script=plan.Script+" "}),"closed exact native fixture scope required");
            Require(!contract!.Bind(plan with{},ai,bi,digest!)&&!contract.Bind(plan,bi,ai,digest!)&&!contract.Bind(plan,ai,bi,ModelJson.Hash("different")),"mismatched plan/physical identity/digest must not bind");
            await at.CommitAsync(ct);await bt.CommitAsync(ct);
            Pass("ordinary reader plan, physical identity and journals captured");
            await using var writer=Open(request.Owner,"dbcmp_owner");await writer.OpenAsync(ct);
            Require(new NpgsqlConnectionStringBuilder(request.Owner).Port==new NpgsqlConnectionStringBuilder(request.Target).Port,"owner must be exact target");
            await using(var ownerRead=Open(request.Owner,"dbcmp_owner"))
            {
                await ownerRead.OpenAsync(ct);await using var ot=await Tx(ownerRead,ct);
                await contract!.CaptureOwnerBaseline(ownerRead,ot,ct);await ot.CommitAsync(ct);
            }
            async Task VerifyOwnerBaseline()
            {
                await using var ownerRead=Open(request.Owner,"dbcmp_owner");await ownerRead.OpenAsync(ct);
                await using var ot=await Tx(ownerRead,ct);
                await contract!.VerifyOwnerBaseline(ownerRead,ot,ct);await ot.CommitAsync(ct);
            }
            await using var wt=await Tx(writer,ct,true);
            try{
                Require(await Physical(writer,wt,request.Nonce+":target",ct)==bi,"writer physical identity mismatch");
                await using(var owner=new NpgsqlCommand("SELECT current_user=session_user AND current_user=pg_get_userbyid(c.relowner) AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls FROM pg_class c JOIN pg_roles r ON r.rolname=current_user WHERE c.oid='public.bg_review_case'::regclass",writer,wt))Require(await owner.ExecuteScalarAsync(ct) is true,"actual ordinary owner required");
                await using(var q=new NpgsqlCommand("LOCK TABLE ONLY public.bg_review_case IN ACCESS EXCLUSIVE MODE",writer,wt))await q.ExecuteNonQueryAsync(ct);
                async Task<bool> Committed()
                {
                    await using var x=Open(request.Source,"dbcmp_reader");await x.OpenAsync(ct);
                    await using var y=Open(request.Target,"dbcmp_reader");await y.OpenAsync(ct);
                    await using var xt=await Tx(x,ct);await using var yt=await Tx(y,ct);
                    var xi=await Physical(x,xt,request.Nonce+":source",ct);var yi=await Physical(y,yt,request.Nonce+":target",ct);
                    var result=await PostgreSqlAdapter.MatchesCommittedAddDefaultReview(plan,digest!,xi,yi,x,xt,y,yt,ct);
                    await xt.CommitAsync(ct);await yt.CommitAsync(ct);return result;
                }
                Require(await Committed(),"original committed ADD catalog and histories failed under owner lock");
                await VerifyOwnerBaseline();
                await contract!.Verify(false,source,target,writer,wt,ct);
                Require(!contract.Bind(plan,ai,bi,digest!),"started proof cannot be rebound");
                Pass("independent reviewed catalog and history and actual closed writer contract match under real owner lock");
                var original=await PostgreSqlAdapter.CatalogInTransaction(writer,wt,ct);
                Require(original.Fingerprint==plan.TargetFingerprint&&PostgreSqlAdapter.SameAddDefaultHistory(history.Target,await PostgreSqlAdapter.ObserveAddDefaultHistory(writer,wt,table,ct)),"writer original typed catalog/history mismatch");
                var rows=await Rows(writer,wt,false,ct);Require(rows.Count==2,"fixture historical count mismatch");
                // Fixed ordinary fixture DDL, rollback obligatory; product Apply remains closed.
                await using(var alter=new NpgsqlCommand(fixedSql,writer,wt))await alter.ExecuteNonQueryAsync(ct);
                var actual=await PostgreSqlAdapter.CatalogInTransaction(writer,wt,ct);
                var expect=CatalogSnapshot.Create(Engine.PostgreSql,original.Objects.Append(candidate!.Expected),original.CoverageLimits.Concat(candidate.ExpectedCoverage));
                Require(actual.Fingerprint==expect.Fingerprint&&PostgreSqlAdapter.MatchesAddDefaultHistoryAfter(history,await PostgreSqlAdapter.ObserveAddDefaultHistory(writer,wt,table,ct),key.Name,7,candidate.RequiredOwner)&&await Rows(writer,wt,true,ct)==rows,"expected ADD writer catalog/data/history mismatch");
                await VerifyOwnerBaseline();
                await contract!.Verify(true,source,target,writer,wt,ct);
                Pass("native writer and actual closed writer contract expected catalog and all existing values preserved, new literal verified");
                Require(await Committed(),"fresh independently committed original ADD catalog changed");
                Pass("fresh original catalog and history still match after uncommitted native DDL");
            }finally{await wt.RollbackAsync(CancellationToken.None);}
            Pass("native writer rollback completed; product gates remain closed");
            return 0;
        }catch(Exception e){Console.Error.WriteLine("ADD rollback trial stopped: "+(e is FixtureFailure?e.Message:e is PlanBlockedException pb?pb.Code:e.GetType().Name));return 1;}
    }
}
