using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Test executable only. This is not a product endpoint or a writer policy.
// The caller must be the labelled disposable lab, with a fresh marker in both
// databases. Only fixed synthetic table/column/constraint names are accepted.
internal static class ExistingDefaultTypedLab
{
    private static readonly ObjectKey Constraint=new(ObjectKind.Constraint,"dbo","DF_bg_df_gate","bg_df_gate");
    private static readonly TableRef Table=new("dbo","bg_df_gate");
    private sealed record Observation(PhysicalDatabase Database,SqlServerAdapter.ObservedCatalog Catalog,string Rows);
    private sealed class FixtureFailure(string label):Exception(label);
    private enum End { AfterDrop, AfterAdd, Commit }
    private sealed class ExpectedRollback(End point):Exception{internal End Point{get;}=point;}
    private static void Require(bool ok,string label){if(!ok)throw new FixtureFailure(label);}
    private static void Pass(string label)=>Console.WriteLine("PASS typed-default "+label);

    private static Endpoint EndpointFor(string variable,string principal)
    {
        var raw=Environment.GetEnvironmentVariable(variable)??throw new FixtureFailure("fixture connection missing");
        var b=new SqlConnectionStringBuilder(raw);
        Require(Regex.IsMatch(b.DataSource,@"^127\.0\.0\.1,[0-9]{1,5}$",RegexOptions.CultureInvariant)&&
            b.InitialCatalog=="dbcmp"&&b.UserID==principal&&!b.IntegratedSecurity&&string.IsNullOrEmpty(b.AttachDBFilename),"loopback disposable endpoint required");
        return new(Engine.SqlServer,raw,true);
    }
    private static SqlCommand Query(DataSession s,string sql)
    {
        var q=((SqlConnection)s.Connection).CreateCommand();q.Transaction=(SqlTransaction)s.Transaction;q.CommandText=sql;q.CommandTimeout=10;return q;
    }
    private static async Task Marker(DataSession s,string expected,CancellationToken token)
    {
        await using var q=Query(s,"SELECT marker FROM dbo.bg_df_typed_lab;");
        await using var r=await q.ExecuteReaderAsync(token);
        Require(await r.ReadAsync(token)&&!r.IsDBNull(0)&&r.GetString(0)==expected&&!await r.ReadAsync(token),"fresh disposable marker mismatch");
    }
    private static async Task<string> Rows(DataSession s,CancellationToken token)
    {
        var values=new List<string>();
        await using(var q=Query(s,"SELECT n FROM dbo.bg_df_gate ORDER BY n;"))
        await using(var r=await q.ExecuteReaderAsync(token))
            while(await r.ReadAsync(token)){Require(values.Count<10,"unexpected fixture row count");values.Add(r.IsDBNull(0)?"NULL":r.GetInt64(0).ToString(CultureInfo.InvariantCulture));}
        var sentinel=new List<string>();
        await using(var q=Query(s,"SELECT n FROM dbo.bg_df_sentinel ORDER BY n;"))
        await using(var r=await q.ExecuteReaderAsync(token))
            while(await r.ReadAsync(token)){Require(sentinel.Count<10,"unexpected sentinel count");sentinel.Add(r.GetInt32(0).ToString(CultureInfo.InvariantCulture));}
        Require(values.SequenceEqual(["NULL","123"])&&sentinel.SequenceEqual(["77"]),"fixture rows changed");
        return ModelJson.Hash(ModelJson.Serialize(new{values,sentinel}));
    }
    private static async Task<Observation> Observe(DataSession s,string marker,CancellationToken token)
    {
        await Marker(s,marker,token);
        var id=await s.ActualIdentity(token);
        var catalog=await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token,Constraint);
        var rows=await Rows(s,token);
        return new(id,catalog,rows);
    }
    private static async Task<Observation> Read(Endpoint endpoint,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(endpoint,true,token);
        await s.CheckDdlTriggerSafety(token);
        return await Observe(s,marker,token);
    }
    private static ExistingDefaultReviewEvidence Evidence(Observation a,Observation b)
    {
        Require(a.Catalog.DefaultEvidence is not null&&b.Catalog.DefaultEvidence is not null,"complete DEFAULT evidence required");
        return new(a.Catalog.Snapshot.Fingerprint,b.Catalog.Snapshot.Fingerprint,a.Catalog.Drop,b.Catalog.Drop,a.Catalog.DefaultEvidence!,b.Catalog.DefaultEvidence!);
    }
    private static bool Same(Observation a,Observation b)=>a.Database==b.Database&&a.Rows==b.Rows&&
        a.Catalog.Snapshot.Fingerprint==b.Catalog.Snapshot.Fingerprint&&a.Catalog.DefaultEvidence==b.Catalog.DefaultEvidence&&
        SqlServerDropExport.SameObservation(a.Catalog.Drop,b.Catalog.Drop);

    private static async Task WriterBoundary(DataSession writer,PhysicalDatabase source,PhysicalDatabase target,string principal,string marker,CancellationToken token)
    {
        DatabaseGuard.Check(source,target,await writer.ActualIdentity(token));
        Require(await writer.ActualPrincipal(token)==principal&&await writer.ActualDatabasePrincipal(token)=="dbcmp_writer","writer login and effective user required");
        await Marker(writer,marker,token);
        await writer.CheckDdlTriggerSafety(token); // same SQL Server guard used at product boundaries
    }
    private static async Task CheckWriterPermissions(DataSession writer,CancellationToken token)
    {
        await using var q=Query(writer,"""
SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0
 AND HAS_PERMS_BY_NAME('dbo.bg_df_gate','OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME('dbo.bg_df_gate','OBJECT','SELECT')=1
 THEN 1 ELSE 0 END;
""");
        Require(await q.ExecuteScalarAsync(token) is int value&&value==1,"ordinary fixture writer must have existing ALTER and SELECT");
    }
    private static async Task CheckCompetingLock(Endpoint writer,string marker,CancellationToken token)
    {
        await using var contender=await DataSession.Open(writer,true,token,write:true);
        await contender.PrepareWrite(token);
        await Marker(contender,marker,token);
        try
        {
            await contender.LockTable(Table,token);
            throw new FixtureFailure("second writer unexpectedly acquired exclusive table lock");
        }
        catch(SqlException e) when(e.Number==1222){/* native bounded lock timeout */}
        finally {if(contender.Transaction.Connection is not null)await contender.Rollback(CancellationToken.None);}
    }

    private static async Task Attempt(End end,Endpoint source,Endpoint target,Endpoint writer,string sourceMarker,string targetMarker,
        Observation sourceBefore,Observation targetBefore,SqlServerExistingDefaultReplacementCandidate draft,string reviewHash,string sqlHash,string principal,CancellationToken token)
    {
        var completed=false;var commitStarted=false;
        await using var actual=await DataSession.Open(writer,true,token,write:true);
        try
        {
            Require(actual.Transaction.IsolationLevel==IsolationLevel.Serializable,"serializable writer required");
            await actual.PrepareWrite(token);
            await WriterBoundary(actual,sourceBefore.Database,targetBefore.Database,principal,targetMarker,token);
            await CheckWriterPermissions(actual,token);
            await actual.LockTable(Table,token);
            await WriterBoundary(actual,sourceBefore.Database,targetBefore.Database,principal,targetMarker,token);
            if(end==End.AfterDrop)await CheckCompetingLock(writer,targetMarker,token);
            var locked=await Observe(actual,targetMarker,token);
            var currentSource=await Read(source,sourceMarker,token);
            Require(Same(sourceBefore,currentSource)&&locked.Rows==targetBefore.Rows&&
                draft.MatchesBefore(currentSource.Catalog.Snapshot,locked.Catalog.Snapshot,Evidence(currentSource,locked)),"after-lock observations differ from reviewed source or destination");
            // Exactly the server-derived reviewed commands, not caller SQL.
            var commands=draft.ReviewedCommands;
            Require(commands.Length==2&&string.Join("\n",commands)==draft.ReviewedSql&&draft.MatchesReview(reviewHash,sqlHash),"typed command pair differs from review");
            await WriterBoundary(actual,sourceBefore.Database,targetBefore.Database,principal,targetMarker,token);
            await actual.ExecuteApproved(commands[0],[],token);
            await using(var q=Query(actual,"SELECT COUNT(*) FROM sys.default_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.bg_df_gate');"))
                Require(await q.ExecuteScalarAsync(token) is int count&&count==0,"DROP did not remove exact fixture DEFAULT");
            Require(await Rows(actual,token)==targetBefore.Rows,"rows changed during DROP");
            if(end!=End.AfterDrop)
            {
                await actual.ExecuteApproved(commands[1],[],token);
                var changed=await Observe(actual,targetMarker,token);
                var sourceAfter=await Read(source,sourceMarker,token);
                Require(Same(sourceBefore,sourceAfter)&&changed.Rows==targetBefore.Rows&&
                    draft.MatchesAfter(sourceAfter.Catalog.Snapshot,changed.Catalog.Snapshot,Evidence(sourceAfter,changed)),"typed postcondition failed inside transaction");
                await WriterBoundary(actual,sourceBefore.Database,targetBefore.Database,principal,targetMarker,token);
            }
            if(end!=End.Commit)throw new ExpectedRollback(end); // test-only failure point, no product hook
            commitStarted=true;await actual.Commit(CancellationToken.None);
            completed=true;
        }
        catch(ExpectedRollback e) when(e.Point==end&&end!=End.Commit)
        {
            await actual.Rollback(CancellationToken.None);completed=true;
        }
        finally
        {
            // Unacknowledged commit is a failed/inconclusive fixture, never a
            // success or automatic retry; any active precommit work is rolled back.
            if(!completed&&!commitStarted)await actual.Rollback(CancellationToken.None);
        }
    }

    private static async Task RejectStaleAfterLock(Endpoint source,Endpoint writer,string sourceMarker,string targetMarker,
        Observation sourceBefore,Observation targetAfter,SqlServerExistingDefaultReplacementCandidate draft,string principal,CancellationToken token)
    {
        await using var actual=await DataSession.Open(writer,true,token,write:true);
        try
        {
            await actual.PrepareWrite(token);
            await WriterBoundary(actual,sourceBefore.Database,targetAfter.Database,principal,targetMarker,token);
            await actual.LockTable(Table,token);
            await WriterBoundary(actual,sourceBefore.Database,targetAfter.Database,principal,targetMarker,token);
            var current=await Observe(actual,targetMarker,token);var currentSource=await Read(source,sourceMarker,token);
            Require(Same(targetAfter,current)&&Same(sourceBefore,currentSource)&&
                !draft.MatchesBefore(currentSource.Catalog.Snapshot,current.Catalog.Snapshot,Evidence(currentSource,current)),"stale reviewed replacement accepted after reacquiring lock");
            // No mutation is dispatched when comparison rejects the review.
        }
        finally {await actual.Rollback(CancellationToken.None);}
    }

    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&
                Environment.GetEnvironmentVariable("BLUEGATE_SQL_EXISTING_DEFAULT_TYPED_ONLY")=="1","explicit disposable lab selector required");
            var nonce=Environment.GetEnvironmentVariable("DB_SECURITY_TYPED_DEFAULT_NONCE")??"";
            Require(Regex.IsMatch(nonce,@"^[0-9a-f]{48}$",RegexOptions.CultureInvariant),"fresh fixture nonce required");
            var source=EndpointFor("DB_SECURITY_SOURCE","dbcmp_reader");var target=EndpointFor("DB_SECURITY_TARGET","dbcmp_reader");
            var writer=EndpointFor("DB_SECURITY_WRITER","dbcmp_writer");
            var sourceMarker=nonce+":source";var targetMarker=nonce+":target";
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(150));var token=timeout.Token;
            var sourceBefore=await Read(source,sourceMarker,token);var targetBefore=await Read(target,targetMarker,token);
            DatabaseGuard.Check(sourceBefore.Database,targetBefore.Database,await DatabaseGuard.Read(writer,token));
            Pass("distinct physical endpoints and matching fresh fixture markers");
            try{await DatabaseGuard.CheckWriterPrincipal(source,target,target,token);throw new FixtureFailure("reader reused as writer");}
            catch(PlanBlockedException e) when(e.Code=="separate_writer"){Pass("reader cannot be reused as writer");}
            try{DatabaseGuard.Check(sourceBefore.Database,targetBefore.Database,sourceBefore.Database);throw new FixtureFailure("source accepted as writer");}
            catch(PlanBlockedException e) when(e.Code=="same_database"||e.Code=="destination_identity"){Pass("source cannot be destination writer");}
            var principal=await DatabaseGuard.CheckWriterPrincipal(source,target,writer,token);
            var evidence=Evidence(sourceBefore,targetBefore);
            var report=SqlServerAdapter.CatalogOnly(sourceBefore.Catalog.Snapshot,targetBefore.Catalog.Snapshot,
                source.GetConnectionString(),target.GetConnectionString(),sourceBefore.Catalog.Drop,targetBefore.Catalog.Drop,evidence).Report;
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[Constraint.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var draft=SqlServerExistingDefaultReplacementCandidate.Prepare(report,request,evidence);
            Require(draft is not null&&!report.Rows.Single(x=>x.Id==Constraint.Id).Selectable&&draft.ReviewedSql==
                "ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\nALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT (2) FOR [n];"&&
                draft.MatchesReview(draft.ReviewSha256,ModelJson.Hash(draft.ReviewedSql)),"reviewed typed command or blocked product row mismatch");
            Pass("exact typed review and nonselectable product row");
            var reviewHash=draft!.ReviewSha256;var sqlHash=draft.SqlSha256;
            foreach(var end in new[]{End.AfterDrop,End.AfterAdd,End.Commit})
            {
                await Attempt(end,source,target,writer,sourceMarker,targetMarker,sourceBefore,targetBefore,draft!,reviewHash,sqlHash,principal,token);
                Pass(end switch{End.AfterDrop=>"serializable writer lock contention and after-lock observations before DROP",End.AfterAdd=>"typed ADD after locked revalidation and in-transaction postconditions",_=>"typed commit after locked revalidation and in-transaction postconditions"});
                var sourceAfter=await Read(source,sourceMarker,token);var targetAfter=await Read(target,targetMarker,token);
                Require(Same(sourceBefore,sourceAfter)&&targetAfter.Rows==targetBefore.Rows,"independent observation found source, fixture rows or sentinel changed");
                if(end!=End.Commit)
                {
                    Require(Same(targetBefore,targetAfter)&&draft!.MatchesBefore(sourceAfter.Catalog.Snapshot,targetAfter.Catalog.Snapshot,Evidence(sourceAfter,targetAfter)),"rollback did not restore full observed identity and catalog");
                    Pass(end==End.AfterDrop?"rollback after DROP preserves native identities, rows and catalog":"rollback after ADD preserves native identities, rows and catalog");
                }
                else
                {
                    Require(draft!.MatchesAfter(sourceAfter.Catalog.Snapshot,targetAfter.Catalog.Snapshot,Evidence(sourceAfter,targetAfter)),"independent post-commit observation differs");
                    Pass("independent post-commit observation preserves source, rows and unselected catalog");
                    await RejectStaleAfterLock(source,writer,sourceMarker,targetMarker,sourceBefore,targetAfter,draft,principal,token);
                    Require(Same(targetAfter,await Read(target,targetMarker,token)),"stale rejection changed committed destination");
                    Pass("old review rejected after reacquiring lock with no further mutation");
                }
            }
            return 0;
        }
        catch(FixtureFailure e){Console.Error.WriteLine("Typed fixture failed: "+e.Message);return 1;}
        catch(PlanBlockedException e){Console.Error.WriteLine("Typed fixture blocked: "+e.Code);return 1;}
        catch(SqlException e){Console.Error.WriteLine("Typed fixture SQL state: "+e.Number);return 1;}
        catch(Exception e){Console.Error.WriteLine("Typed fixture failed: "+e.GetType().Name);return 1;}
    }
}
