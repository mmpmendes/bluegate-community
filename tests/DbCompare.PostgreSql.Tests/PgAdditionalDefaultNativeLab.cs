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
