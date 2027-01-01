using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgParameterizedCompoundIdentityNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string Owner,string Nonce,string Table);
    private sealed record Variant(string Type,string Mode,long Start,long Increment,long Min,long Max,long Cache,bool Cycle);
    private static readonly Dictionary<string,Variant> Cases=new(StringComparer.Ordinal)
    {
        ["bg_id_pgsmall"]=new("smallint","a",-11,3,-30,45,4,true),
        ["bg_id_pgint"]=new("integer","d",50,-7,-100,100,3,false),
        ["bg_id_pgbigneg"]=new("bigint","a",-2147483649,-3,long.MinValue,long.MaxValue,2,false),
        ["bg_id_pgbigpos"]=new("bigint","d",2147483648,11,1,long.MaxValue,5,true)
    };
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
        await using(var r=await cmd.ExecuteReaderAsync(ct))Require(await r.ReadAsync(ct)&&r.GetString(0)==marker&&!await r.ReadAsync(ct),"exact fixture nonce required");
        await tx.CommitAsync(ct);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_PARAMETERIZED_COMPOUND_IDENTITY_NATIVE_ONLY")=="1"&&
                !ParameterizedCompoundIdentityReaderQualified&&!ParameterizedCompoundIdentityWriterQualified,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&Cases.ContainsKey(r.Table),"fixed explicit disposable variant required");
            var variant=Cases[r!.Table];
            Require(new[]{Port(r.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);
            var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var key=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            async Task<ParameterizedCompoundExecutionReview> Review()=>await PrepareParameterizedCompoundExecutionReviewAsync(source,target,restore,report,key.Id,ct);
            ParameterizedCompoundApproval Approval(ParameterizedCompoundExecutionReview review)=>new(review.Hash,true,true,true);
            async Task<ParameterizedCompoundResult> Execute(ParameterizedCompoundExecutionReview review,ParameterizedCompoundApproval approved,Endpoint writer,bool rollback)=>await ExecuteParameterizedCompoundNativeAsync(review,approved,source,target,restore,writer,rollback,ct);
            var rejected=await Review();var scope=rejected.Draft.Source;var identity=scope.Identity;
            Require(scope.Parameterized&&scope.IdentityType==variant.Type&&identity.Mode==variant.Mode&&identity.Start==variant.Start&&identity.Increment==variant.Increment&&
                identity.Min==variant.Min&&identity.Max==variant.Max&&identity.Cache==variant.Cache&&identity.Cycle==variant.Cycle&&identity.Sequence.Name==r.Table+"_allocator"&&
                scope.DefaultLiteral==(variant.Mode=="a"?7:5)&&scope.CheckMinimum==(variant.Mode=="a"?0:2)&&rejected.Draft.Draft.ContractDigest?.Length==64,
                "exact observed native sequence and compound table contract");
            Require(PostgreSqlAdapter.PrepareCompoundIdentityDraft(scope,rejected.Draft.Target) is null&&
                PostgreSqlAdapter.BindCompoundCreateReview(report,scope,rejected.Draft.Target) is null&&!IsVerifiedWebCompoundVariant(scope),
                "historical compound route must not admit new native recorte");
            Console.WriteLine("PASS native typed identity parameters and historical route remains unchanged");
            Require(rejected.Draft.ExpectedTarget.Fingerprint!=report.TargetFingerprint&&rejected.Draft.Draft.Sql.Contains("SEQUENCE NAME",StringComparison.Ordinal)&&
                rejected.Draft.Draft.Sql.Contains("CACHE "+variant.Cache,StringComparison.Ordinal),"exact reviewed expected catalog and independently restored target");
            Console.WriteLine("PASS typed review binds catalog, native identities, exact command and independent restore");
            Require((await Execute(rejected,Approval(rejected) with{MaintenanceConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing consent and consumed review");
            Console.WriteLine("PASS missing consent rejects and consumes review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot execute");
            Console.WriteLine("PASS metadata reader cannot write");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code=="pg_parameterized_compound_rollback_verified","rollback: "+rolled.Code);
            Console.WriteLine("PASS typed rollback and original catalog/absence verified");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="pg_parameterized_compound_commit_verified","commit: "+committed.Code);
            Console.WriteLine("PASS typed commit, exact catalog, empty new table and initial uncalled allocator");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                after.Rows.Single(x=>x.Id==key.Id).State==AlignmentState.Equal,"fresh independent catalog recompare");
            Console.WriteLine("PASS fresh normal comparison verifies exact expected destination catalog");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL parameterized compound lab: "+e.GetType().Name);return 1;}
    }

    internal static int Offline()
    {
        var table=new ObjectKey(ObjectKind.Table,"bg_id_scope","things");
        var seq=new ObjectKey(ObjectKind.Sequence,table.Schema,"custom_allocator");
        var id=new ObjectKey(ObjectKind.Column,table.Schema,"id",table.Name);
        var val=new ObjectKey(ObjectKind.Column,table.Schema,"n",table.Name);
        var ck=new ObjectKey(ObjectKind.Constraint,table.Schema,"ck_things_n",table.Name);
        var source=new IdentityEnvironment(new("dbcmp",1,"123","127.0.0.1",5432),9,"owner");
        var target=new IdentityEnvironment(new("dbcmp",2,"456","127.0.0.1",5433),10,"owner");
        var absent=new IdentityAbsent(target,table,seq,"_things");
        const string graph="array:0:row:0:i;check:0:table:0:a;check:0:table:2:n;default:0:table:2:a;row:0:table:0:i;sequence:0:table:1:i;table:0:namespace:0:n";
        foreach(var (name,v) in Cases)
        {
            var o=new IdentityObservation(table,id,seq,20,1,21,"owner","owner",v.Mode,v.Start,v.Increment,v.Min,v.Max,v.Cache,v.Cycle,true,170012,3);
            var s=new CompoundIdentityScope(source,o,val,ck,22,23,24,25,"_things",4,graph,v.Mode=="a"?7:5,v.Mode=="a"?0:2,v.Type,true);
            var draft=PrepareParameterizedCompoundIdentityDraft(s,absent);
            Require(draft is not null&&draft.ContractDigest?.Length==64&&draft.Sql.Contains(v.Type+" GENERATED ",StringComparison.Ordinal)&&
                draft.Sql.Contains("START WITH "+v.Start+" INCREMENT BY "+v.Increment+" MINVALUE "+v.Min+" MAXVALUE "+v.Max+" CACHE "+v.Cache+(v.Cycle?" CYCLE":" NO CYCLE"),StringComparison.Ordinal),"parameterized typed SQL "+name);
            Console.WriteLine("PASS parameterized typed SQL "+name);
            Require(PrepareCompoundIdentityDraft(s,absent) is null&&!IsVerifiedWebCompoundVariant(s)&&(!ParameterizedCompoundIdentityWriterQualified||ParameterizedCompoundIdentityReaderQualified),"legacy and independent parameterized gates "+name);
            Console.WriteLine("PASS legacy admission unchanged "+name);
            Require(PrepareParameterizedCompoundIdentityDraft(s with{Identity=o with{Increment=0}},absent) is null&&
                PrepareParameterizedCompoundIdentityDraft(s with{Identity=o with{Cache=0}},absent) is null&&
                PrepareParameterizedCompoundIdentityDraft(s with{Identity=o with{Min=v.Max}},absent) is null&&
                PrepareParameterizedCompoundIdentityDraft(s with{Identity=o with{Start=long.MaxValue,Max=0}},absent) is null,"invalid allocator parameters "+name);
            Console.WriteLine("PASS invalid bounds, zero increment/cache rejected "+name);
            Require(PrepareParameterizedCompoundIdentityDraft(s with{IdentityType="numeric"},absent) is null&&
                PrepareParameterizedCompoundIdentityDraft(s with{Identity=o with{Sequence=seq with{Name=table.Name}}},absent) is null&&
                PrepareParameterizedCompoundIdentityDraft(s,absent with{Environment=source}) is null&&
                PrepareParameterizedCompoundIdentityDraft(s with{Graph=graph+";default:0:table:2:a"},absent) is null,"invalid types/collisions/same endpoint/extra dependency "+name);
            Console.WriteLine("PASS native shape, type, collision, endpoint and graph refusal "+name);
            Require(PrepareParameterizedCompoundIdentityDraft(s with{Identity=o with{Cycle=!v.Cycle}},absent) is {} changed&&changed.ContractDigest!=draft!.ContractDigest&&changed.Sql!=draft.Sql,
                "typed digest binds cycle "+name);
            Console.WriteLine("PASS typed native contract digest binds parameters "+name);
        }
        return 0;
    }
}
