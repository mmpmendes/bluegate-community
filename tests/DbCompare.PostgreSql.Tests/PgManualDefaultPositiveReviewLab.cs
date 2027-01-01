using System.Data;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;

// Test-only ordinary compare/export. No writer, Apply, roles or ACL changes.
internal static class PgManualDefaultPositiveReviewLab
{
    private sealed record Request(string Source,string Target,string Nonce,string Case,string? TargetOwner=null);
    private sealed class FixtureFailure(string message):Exception(message);
    private static void Require(bool good,string message){if(!good)throw new FixtureFailure(message);}
    private static NpgsqlConnection Open(string connection)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Port>0&&b.Database=="dbcmp"&&b.Username=="dbcmp_reader"&&string.IsNullOrEmpty(b.Options)&&!string.IsNullOrEmpty(b.Password),"explicit pre-existing disposable reader required");
        b.Pooling=false; b.Timeout=5; b.CommandTimeout=10; return new(b.ConnectionString);
    }
    private static async Task<(string Owner,string Witness)> MarkerAndProfile(string connection,string nonce,string side,CancellationToken ct)
    {
        await using var db=Open(connection);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using(var q=new NpgsqlCommand("SELECT marker FROM public.bg_review_marker",db,tx))
        await using(var r=await q.ExecuteReaderAsync(ct))Require(await r.ReadAsync(ct)&&r.GetString(0)==nonce+":"+side&&!await r.ReadAsync(ct),"fixture marker mismatch");
        string owner;
        await using(var q=new NpgsqlCommand("SELECT current_user=session_user, pg_get_userbyid(c.relowner), r.rolsuper, r.rolcreaterole, r.rolcreatedb, r.rolbypassrls, r.rolreplication, pg_has_role(current_user,c.relowner,'MEMBER'), has_function_privilege('pg_catalog.pg_control_system()','EXECUTE'), has_table_privilege(c.oid,'SELECT') FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_roles r ON r.rolname=current_user WHERE n.nspname='public' AND c.relname='bg_review_case'",db,tx))
        await using(var r=await q.ExecuteReaderAsync(ct)){
            Require(await r.ReadAsync(ct)&&r.GetBoolean(0),"reader session principal unavailable"); owner=r.GetString(1);
            Require(owner!="dbcmp_reader"&&!r.GetBoolean(2)&&!r.GetBoolean(3)&&!r.GetBoolean(4)&&!r.GetBoolean(5)&&!r.GetBoolean(6)&&!r.GetBoolean(7)&&r.GetBoolean(8)&&r.GetBoolean(9),"pre-existing distinct ordinary reader is ineligible");
            Require(!await r.ReadAsync(ct),"ambiguous fixture relation");
        }
        await using var snapshot=new NpgsqlCommand("""
SELECT jsonb_build_array(
 (SELECT jsonb_agg(jsonb_build_array(c.oid,c.relname,c.relowner,c.relacl,c.relfilenode,c.reltype) ORDER BY c.oid)
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public'),
 (SELECT jsonb_agg(jsonb_build_array(c.oid,a.attnum,a.attname,a.atttypid,a.attnotnull,a.attacl,a.atthasmissing,a.attmissingval::text,d.oid,d.adbin::text) ORDER BY c.oid,a.attnum)
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum>0
 LEFT JOIN pg_attrdef d ON d.adrelid=c.oid AND d.adnum=a.attnum WHERE n.nspname='public'),
 (SELECT jsonb_agg(jsonb_build_array(n.oid,n.nspowner,n.nspacl) ORDER BY n.oid) FROM pg_namespace n WHERE n.nspname='public'),
 (SELECT jsonb_agg(jsonb_build_array(r.oid,r.rolname,r.rolsuper,r.rolcreaterole,r.rolcreatedb,r.rolreplication,r.rolbypassrls) ORDER BY r.oid) FROM pg_roles r),
 (SELECT jsonb_agg(jsonb_build_array(id,n) ORDER BY id) FROM public.bg_review_case),
 (SELECT jsonb_agg(n ORDER BY n) FROM public.bg_review_keep),
 (SELECT jsonb_agg(marker) FROM public.bg_review_marker))
""",db,tx);
        var witness=(await snapshot.ExecuteScalarAsync(ct))?.ToString();
        Require(!string.IsNullOrEmpty(witness),"fixture witness unavailable");
        await tx.CommitAsync(ct);return(owner,witness!);
    }
    // Test-only ordinary owner lock, no mutation or product dispatch. The
    // existing marked disposable reader endpoints are checked before this.
    private static async Task TestOriginalLock(Request request,ExportPlan plan,ComparisonReport report,string expectedOwner,CancellationToken ct)
    {
        if(request.TargetOwner is null)return;
        var ownerOptions=new NpgsqlConnectionStringBuilder(request.TargetOwner);
        var target=new NpgsqlConnectionStringBuilder(request.Target);
        Require(ownerOptions.Host=="127.0.0.1"&&ownerOptions.Port==target.Port&&ownerOptions.Database=="dbcmp"&&
            ownerOptions.Username==expectedOwner&&expectedOwner=="dbcmp_owner"&&!string.IsNullOrEmpty(ownerOptions.Password)&&string.IsNullOrEmpty(ownerOptions.Options),
            "ordinary disposable owner endpoint required");
        ownerOptions.Pooling=false;ownerOptions.Timeout=5;ownerOptions.CommandTimeout=10;
        await using var owner=new NpgsqlConnection(ownerOptions.ConnectionString);
        await owner.OpenAsync(ct);
        await using var lockTx=await owner.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try{
            await using(var verify=new NpgsqlCommand("""
SELECT current_user=session_user AND current_user=pg_get_userbyid(c.relowner)
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_roles r ON r.rolname=current_user
WHERE n.nspname='public' AND c.relname='bg_review_case'
""",owner,lockTx))Require(await verify.ExecuteScalarAsync(ct) is true,"actual ordinary table owner required");
            await using(var marker=new NpgsqlCommand("SELECT marker FROM public.bg_review_marker",owner,lockTx))Require(await marker.ExecuteScalarAsync(ct) as string==request.Nonce+":target","owner fixture marker mismatch");
            await using(var acquire=new NpgsqlCommand("SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on; SET LOCAL lock_timeout='3s'; LOCK TABLE ONLY public.bg_review_case IN ACCESS EXCLUSIVE MODE",owner,lockTx))await acquire.ExecuteNonQueryAsync(ct);
            await using(var witness=new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM pg_locks WHERE pid=pg_backend_pid() AND relation='public.bg_review_case'::regclass AND mode='AccessExclusiveLock' AND granted)",owner,lockTx))Require(await witness.ExecuteScalarAsync(ct) is true,"owner lock not observed");
            await using var a=Open(request.Source);await a.OpenAsync(ct);
            await using var b=Open(request.Target);await b.OpenAsync(ct);
            await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            async Task<PostgreSqlAdapter.DateProtectionIdentity> Identity(NpgsqlConnection db,NpgsqlTransaction tx)
            {
                await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))await setup.ExecuteNonQueryAsync(ct);
                await using var q=new NpgsqlCommand("SELECT current_database(),d.oid::text,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0)::text FROM pg_database d CROSS JOIN pg_control_system() c WHERE d.datname=current_database()",db,tx);
                await using var r=await q.ExecuteReaderAsync(ct);
                Require(await r.ReadAsync(ct),"current database identity unavailable");
                var id=new PostgreSqlAdapter.DateProtectionIdentity(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4));
                Require(!await r.ReadAsync(ct),"ambiguous database identity");return id;
            }
            var ai=await Identity(a,at);var bi=await Identity(b,bt);
            Require(ai!=bi,"distinct physical databases required");
            if(request.Case=="set"){
                const string prefix="Existing DEFAULT replacement conditional review; exact writer protection required. Scoped observation SHA-256: ";
                Require(plan.Warnings.Count(x=>x.StartsWith(prefix,StringComparison.Ordinal))==1,"unique SET review hash required");
                var hash=plan.Warnings.Single(x=>x.StartsWith(prefix,StringComparison.Ordinal))[prefix.Length..];
                var protection=PostgreSqlExistingDefaultReplacementExecution.ForClosedManualReview(plan);
                Require(protection is not null&&await protection.MatchesCommittedOriginal(plan,hash,protection.Digest,ai,bi,a,at,b,bt,ct),
                    "SET committed-original protection failed under actual owner lock");
            }else{
                var protection=PostgreSqlAdapter.ForClosedRemoveDefaultManualReview(plan);
                Require(protection is not null&&protection.MatchesExactReview(plan)&&
                    await protection.Protection.MatchesCommittedCatalog(true,a,at,ct)&&
                    await protection.Protection.MatchesCommittedCatalog(false,b,bt,ct),
                    "DROP committed-original protection failed under actual owner lock");
            }
            await at.CommitAsync(ct);await bt.CommitAsync(ct);
            Console.WriteLine("PASS normal review committed-original protection while actual ordinary owner holds exclusive table lock");
            // This is a fixed synthetic native rollback trial, not an Apply path.
            // Reuse the exact product draft contracts and inspect the actual
            // transaction on the ordinary owner without calling closed gates.
            Require(Environment.GetEnvironmentVariable("BLUEGATE_PG_DEFAULT_WRITER_ROLLBACK_TRIAL")=="1","fixed writer trial selector required");
            var key=new ObjectKey(ObjectKind.Column,"public","n","bg_review_case");
            await using var read=Open(request.Source);await read.OpenAsync(ct);
            await using var readTx=await read.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var sourceIdentity=await Identity(read,readTx);Require(sourceIdentity==ai,"source identity changed");
            var sourceBefore=await PostgreSqlAdapter.CatalogInTransaction(read,readTx,ct);
            var targetBefore=await PostgreSqlAdapter.CatalogInTransaction(owner,lockTx,ct);
            Require(sourceBefore.Fingerprint==plan.SourceFingerprint&&targetBefore.Fingerprint==plan.TargetFingerprint,"ordinary writer original catalog changed");
            async Task<(int Count,string Sha256)> Rows(NpgsqlConnection db,NpgsqlTransaction tx)
            {
                await using var q=new NpgsqlCommand("SELECT id,n FROM ONLY public.bg_review_case ORDER BY id NULLS FIRST,n NULLS FIRST LIMIT 100001",db,tx);
                await using var r=await q.ExecuteReaderAsync(ct);
                Require(r.FieldCount==2&&r.GetFieldType(0)==typeof(int)&&r.GetFieldType(1)==typeof(int),"native int4 row shape changed");
                using var proof=new PostgreSqlRemoveDefaultExecution.RowProof(2);
                while(await r.ReadAsync(ct)) proof.Append([r.IsDBNull(0)?null:r.GetInt32(0),r.IsDBNull(1)?null:r.GetInt32(1)]);
                var d=proof.Finish();return(d.Count,d.Sha256);
            }
            var sourceRows=await Rows(read,readTx);var targetRows=await Rows(owner,lockTx);
            Require(sourceRows.Count==2&&targetRows.Count==2,"fixture historical row count changed");
            var product=PostgreSqlAdapter.PrepareDefaultWriterProtectionDraft(plan,report);
            Require(product is not null&&!product.Bind(plan,ai,bi,new string('0',64))&&
                !product.Bind(plan,bi,ai,product.Digest)&&product.Bind(plan,ai,bi,product.Digest),
                "exact native writer product binding required");
            var leftEndpoint=new Endpoint(Engine.PostgreSql,request.Source,true);
            var rightEndpoint=new Endpoint(Engine.PostgreSql,request.Target,true);
            await product!.Verify(false,leftEndpoint,rightEndpoint,owner,lockTx,ct);
            Console.WriteLine("PASS product writer protection before native rollback-only command");
            const string setSql="ALTER TABLE \"public\".\"bg_review_case\" ALTER COLUMN \"n\" SET DEFAULT 7;";
            const string dropSql="ALTER TABLE \"public\".\"bg_review_case\" ALTER COLUMN \"n\" DROP DEFAULT;";
            if(request.Case=="set"){
                var draft=PostgreSqlAdapter.PrepareExistingDefaultReplacementDraftExecution(plan,report);
                Require(draft is not null&&draft.MatchesPlan(plan)&&draft.RequiredOwner==expectedOwner&&draft.Sql==setSql,"exact fixed SET draft unavailable");
                var left=await PostgreSqlAdapter.ReadScopedExistingDefault(read,readTx,key,ct);
                var right=await PostgreSqlAdapter.ReadScopedExistingDefault(owner,lockTx,key,ct);
                Require(right is not null,"actual writer scoped observation unavailable");
                var before=new PostgreSqlExistingDefaultReplacementExecution.DraftRows(right!.Historical.RelationOid,targetRows.Count,targetRows.Sha256);
                Require(draft!.MatchesWriterOriginalInputs(sourceBefore,targetBefore,left,right,before),"actual SET writer original contract rejected");
                // The only SQL executed is the literal fixed fixture statement.
                await using(var alter=new NpgsqlCommand(setSql,owner,lockTx))await alter.ExecuteNonQueryAsync(ct);
                var afterCatalog=await PostgreSqlAdapter.CatalogInTransaction(owner,lockTx,ct);
                var after=await PostgreSqlAdapter.ReadScopedExistingDefault(owner,lockTx,key,ct);
                var afterRows=await Rows(owner,lockTx);
                var afterProof=new PostgreSqlExistingDefaultReplacementExecution.DraftRows(after?.Historical.RelationOid??0,afterRows.Count,afterRows.Sha256);
                Require(draft.MatchesWriterExpectedInputs(sourceBefore,afterCatalog,left,after,before,afterProof),"actual SET writer expected contract rejected");
            }else{
                var draft=PostgreSqlAdapter.PrepareRemoveDefaultExecutionDraft(plan,report);
                const string prefix="Existing DEFAULT removal conditional review; exact writer protection required. Scoped observation SHA-256: ";
                Require(draft is not null&&draft.MatchesPlan(plan)&&draft.RequiredOwner==expectedOwner&&draft.Sql==dropSql&&plan.Warnings[^1].StartsWith(prefix,StringComparison.Ordinal),"exact fixed DROP draft unavailable");
                var left=await PostgreSqlAdapter.ReadScopedRemoveDefault(read,readTx,key,false,ct);
                var right=await PostgreSqlAdapter.ReadScopedRemoveDefault(owner,lockTx,key,true,ct);
                Require(left is not null&&right is not null,"actual DROP scoped observation unavailable");
                var original=plan with{Warnings=plan.Warnings.RemoveAt(plan.Warnings.Length-1)};
                // Reconstructed review uses actual source and writer-observed target
                // only to verify the historical approved digest; cannot authorize Apply.
                var review=PostgreSqlAdapter.PrepareScopedRemoveDefaultReview(original,report,left,right! with{Principal=left!.Principal});
                Require(review is not null&&review.ReviewHash==plan.Warnings[^1][prefix.Length..]&&PostgreSqlAdapter.MatchesScopedRemoveDefaultWriter(review,right),"actual DROP writer original contract rejected");
                await using(var alter=new NpgsqlCommand(dropSql,owner,lockTx))await alter.ExecuteNonQueryAsync(ct);
                var afterCatalog=await PostgreSqlAdapter.CatalogInTransaction(owner,lockTx,ct);
                var after=await PostgreSqlAdapter.ReadScopedRemoveDefault(owner,lockTx,key,false,ct);
                Require(draft!.MatchesPostCatalog(sourceBefore,afterCatalog)&&PostgreSqlAdapter.MatchesScopedRemoveDefaultPostcondition(review!,after)&&await Rows(owner,lockTx)==targetRows,"actual DROP writer expected contract rejected");
            }
            await product.Verify(true,leftEndpoint,rightEndpoint,owner,lockTx,ct);
            Require(!product.Bind(plan,ai,bi,product.Digest),"consumed writer protection must not be rebindable");
            Console.WriteLine("PASS product writer protection after native rollback-only command");
            Require(await Rows(read,readTx)==sourceRows,"source rows changed");
            await readTx.CommitAsync(ct);
            Console.WriteLine("PASS actual ordinary writer catalog, scoped history and row multiset before and after fixed native DDL");
            // Fresh independent readers see the reviewed original committed
            // catalog while the synthetic writer change remains uncommitted.
            await using var freshA=Open(request.Source);await freshA.OpenAsync(ct);
            await using var freshB=Open(request.Target);await freshB.OpenAsync(ct);
            await using var freshAt=await freshA.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var freshBt=await freshB.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var ia=await Identity(freshA,freshAt);var ib=await Identity(freshB,freshBt);
            Require(ia==ai&&ib==bi,"physical database identity changed");
            if(request.Case=="set"){
                const string prefix="Existing DEFAULT replacement conditional review; exact writer protection required. Scoped observation SHA-256: ";
                var protection=PostgreSqlExistingDefaultReplacementExecution.ForClosedManualReview(plan);
                Require(protection is not null&&await protection.MatchesCommittedOriginal(plan,plan.Warnings.Single(x=>x.StartsWith(prefix,StringComparison.Ordinal))[prefix.Length..],protection.Digest,ia,ib,freshA,freshAt,freshB,freshBt,ct),"fresh SET original committed catalog changed");
            }else{
                var protection=PostgreSqlAdapter.ForClosedRemoveDefaultManualReview(plan);
                Require(protection is not null&&await protection.Protection.MatchesCommittedCatalog(true,freshA,freshAt,ct)&&await protection.Protection.MatchesCommittedCatalog(false,freshB,freshBt,ct),"fresh DROP original committed catalog changed");
            }
            await freshAt.CommitAsync(ct);await freshBt.CommitAsync(ct);
            Console.WriteLine("PASS independent fresh original-catalog protection after uncommitted fixed DDL");
        }finally{await lockTx.RollbackAsync(CancellationToken.None);}
        Console.WriteLine("PASS native writer trial rolled back; exclusive lock released");
    }
    internal static async Task<int> Run()
    {
        try{
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_MANUAL_DEFAULT_POSITIVE_REVIEW_ONLY")=="1","dedicated selector required");
            var selectors=Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                .Where(x=>x.Key is string k&&k.StartsWith("BLUEGATE_",StringComparison.Ordinal)&&k.EndsWith("_ONLY",StringComparison.Ordinal)&&x.Value is string v&&v=="1")
                .Select(x=>(string)x.Key).ToArray();
            Require(selectors.Length==1&&selectors[0]=="BLUEGATE_PG_MANUAL_DEFAULT_POSITIVE_REVIEW_ONLY","mixed selectors forbidden");
            var request=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(request is not null&&request.Case is "set" or "drop"&&System.Text.RegularExpressions.Regex.IsMatch(request.Nonce,"^[a-f0-9]{48}$"),"fixture case and nonce required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(150));var ct=timeout.Token;
            Require(new NpgsqlConnectionStringBuilder(request!.Source).Port!=new NpgsqlConnectionStringBuilder(request.Target).Port,"distinct fixture endpoints required");
            var a=await MarkerAndProfile(request!.Source,request.Nonce,"source",ct);var b=await MarkerAndProfile(request.Target,request.Nonce,"target",ct);
            Require(a.Owner==b.Owner,"fixture owners must match");
            Console.WriteLine("PASS distinct ordinary pre-existing reader profile and fixture marker on both endpoints");
            var source=new Endpoint(Engine.PostgreSql,request.Source,true);var target=new Endpoint(Engine.PostgreSql,request.Target,true);
            var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            var key=new ObjectKey(ObjectKind.Column,"public","n","bg_review_case");
            var diff=report.Differences.SingleOrDefault(x=>x.Id==key.Id);
            Require(diff is {Action:ChangeAction.Change},"expected column difference missing");
            Console.WriteLine("PASS manual DEFAULT: normal compare returned selected difference");
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[key.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            ExportPlan plan;
            try{plan=await adapter.ExportAsync(source,target,selection,ct);}
            catch(PlanBlockedException e){Console.WriteLine("REFUSED manual DEFAULT: normal export rejected ("+e.Code+")");return 2;}
            Require(plan.SourceFingerprint==report.SourceFingerprint&&plan.TargetFingerprint==report.TargetFingerprint&&
                plan.Changes.Length==1&&plan.Changes[0].Key==key&&plan.Changes[0].Action==ChangeAction.Change&&plan.Requested.SequenceEqual([key.Id])&&plan.Included.SequenceEqual([key.Id]),"manual export differs from reviewed selection");
            Console.WriteLine("PASS manual DEFAULT: normal export matches comparison and selection");
            if(request.Case=="set"){
                var protection=PostgreSqlExistingDefaultReplacementExecution.ForClosedManualReview(plan);
                if(protection is null){Console.WriteLine("REFUSED manual DEFAULT: SET artifact unavailable; normal read-only protection unavailable");return 2;}
                Require(PostgreSqlAdapter.IsBoundExistingDefaultReplacementPlan(plan)&&protection.MatchesExactReview(plan)&&protection.Digest.Length==64,
                    "SET artifact or exact plan binding unavailable");
                Require(PostgreSqlAdapter.PrepareDefaultWriterProtectionApply(plan,report) is not null,"exact SET qualification unavailable");
            }else{
                var protection=PostgreSqlAdapter.ForClosedRemoveDefaultManualReview(plan);
                if(protection is null){Console.WriteLine("REFUSED manual DEFAULT: DROP artifact unavailable");return 2;}
                Require(PostgreSqlAdapter.IsBoundRemoveDefaultPlan(plan)&&protection.MatchesExactReview(plan)&&protection.Digest.Length==64,
                    "DROP artifact or exact returned plan binding unavailable");
                Require(PostgreSqlAdapter.PrepareDefaultWriterProtectionApply(plan,report) is not null,"exact DROP qualification unavailable");
            }
            await TestOriginalLock(request,plan,report,b.Owner,ct);
            Require(a==await MarkerAndProfile(request.Source,request.Nonce,"source",ct)&&
                b==await MarkerAndProfile(request.Target,request.Nonce,"target",ct),"fixture metadata or data changed");
            Console.WriteLine("PASS source and target fixture catalog, data and ACL unchanged");
            Console.WriteLine(request.Case=="set"
                ? "PASS manual DEFAULT: SET plan artifact binds exact review and native rollback-only trial did not dispatch product Apply"
                : "PASS manual DEFAULT: DROP artifact binds exact returned plan and native rollback-only trial did not dispatch product Apply");
            return 0;
        }catch(Exception e){Console.Error.WriteLine("INDETERMINATE manual DEFAULT: "+(e is FixtureFailure?e.Message:e.GetType().Name));return 3;}
    }
}
