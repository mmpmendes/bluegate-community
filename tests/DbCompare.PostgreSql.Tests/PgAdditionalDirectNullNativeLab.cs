using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalDirectNullNativeLab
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
    private static readonly Dictionary<string,PostgreSqlAdditionalScalar.Kind> Cases=new(StringComparer.Ordinal)
    {["real"]=PostgreSqlAdditionalScalar.Kind.Real,["double"]=PostgreSqlAdditionalScalar.Kind.DoublePrecision,
     ["timetz"]=PostgreSqlAdditionalScalar.Kind.TimeWithZone,["timetz3"]=PostgreSqlAdditionalScalar.Kind.TimeWithZone,
     ["interval"]=PostgreSqlAdditionalScalar.Kind.Interval,["interval3"]=PostgreSqlAdditionalScalar.Kind.Interval};
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_DIRECT_NULL_NATIVE_ONLY")=="1"&&
                !AdditionalDirectNullNativeGatePassed,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&r.Table.StartsWith("bg_extra_null_",StringComparison.Ordinal)&&
                (r.Table.EndsWith("_set",StringComparison.Ordinal)||r.Table.EndsWith("_drop",StringComparison.Ordinal))&&
                Cases.ContainsKey(r.Table["bg_extra_null_".Length..r.Table.LastIndexOf('_')]),"fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var backupOwner=new NpgsqlConnectionStringBuilder(r.Owner){Port=Port(r.Restore),Pooling=false,Timeout=5}.ConnectionString;
            await Verify(backupOwner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);
            var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);
            var restoreOwner=new Endpoint(Engine.PostgreSql,backupOwner,true);var adapter=new PostgreSqlAdapter();
            var report=await adapter.CompareAsync(source,target,ct);
            var key=new ObjectKey(ObjectKind.Column,"bg_id_scope","n",r.Table);
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[key.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<AdditionalDirectNullReview> Review()=>PrepareAdditionalDirectReviewAsync(source,target,owner,restore,restoreOwner,report,selection,ct);
            AdditionalDirectNullApproval Approval(AdditionalDirectNullReview rev)=>new(rev.Hash,true,true,true);
            Task<AdditionalDirectNullResult> Execute(AdditionalDirectNullReview rev,AdditionalDirectNullApproval approved,Endpoint writer,bool rollback)
                =>ExecuteAdditionalDirectNativeAsync(rev,approved,source,target,writer,restore,restoreOwner,rollback,ct);
            var first=await Review();var shape=Cases[r.Table["bg_extra_null_".Length..r.Table.LastIndexOf('_')]];var tighten=r.Table.EndsWith("_set",StringComparison.Ordinal);var rule=first.Rule;
            Require(rule.Target.Native.Columns.Single(c=>c.Key==key).Extra?.Kind==shape&&rule.Tightens==tighten&&
                first.Target.Scope.Native.Columns.Length==3&&first.Owner.Rows!.Witness.RowCount>=3&&rule.Before.SelectedNullCount==0&&!first.CanApply,
                "exact additional native direct no-fill typed shape and binary-send full row witness");
            Console.WriteLine("PASS exact native typed direct nullability and complete multicolumn row witness");
            Require(first.Owner.Permissions!.Acls.Any(a=>a.Scope==PostgreSqlNativeNullability.AclScope.Table&&!a.IsNull)&&
                first.Owner.Permissions.Acls.Any(a=>a.Scope==PostgreSqlNativeNullability.AclScope.Column&&!a.IsNull),
                "actual explicit ordinary table and column grants");
            Console.WriteLine("PASS legitimate owner with explicit native table/column ACLs");
            Require(first.RestoreOwner.Scope.Native.Environment.Database.Cluster!=first.Target.Scope.Native.Environment.Database.Cluster&&
                first.RestoreOwner.Scope.Native.Environment.Database.Cluster!=first.Source.Scope.Native.Environment.Database.Cluster,"independent restore");
            Console.WriteLine("PASS actual independent restored shape and full values");
            foreach(var neg in new[]{"bg_extra_direct_incompatible","bg_extra_direct_pk","bg_extra_direct_identity"})
            {
                var id=new ObjectKey(ObjectKind.Column,"bg_id_scope","n",neg).Id;
                Require(report.Source.Objects.Any(o=>o.Id==id)&&report.Target.Objects.Any(o=>o.Id==id),"negative fixture is present");
                bool blocked=false;try{_=await PrepareAdditionalDirectReviewAsync(source,target,owner,restore,restoreOwner,report,selection with{ObjectIds=[id]},ct);}catch(PlanBlockedException){blocked=true;}
                Require(blocked,"native incompatible nullability/PK/identity must not enter executor: "+neg);
            }
            Console.WriteLine("PASS NULL-containing tightening and PK/identity relaxation blocked before mutation");
            Require((await Execute(first,Approval(first) with{BackupConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(first,Approval(first),owner,true)).State=="rejected","missing consent consumes");
            Console.WriteLine("PASS missing backup consent consumes review");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot write");
            Console.WriteLine("PASS metadata reader denied as writer");
            var rollback=await Review();var rb=await Execute(rollback,Approval(rollback),owner,true);
            Require(rb.State=="rolled_back"&&rb.Code=="pg_additional_direct_rollback_verified","rollback: "+rb.Code);
            Console.WriteLine("PASS direct ALTER rollback exact raw data, metadata and ACL");
            var commit=await Review();var result=await Execute(commit,Approval(commit),owner,false);
            Require(result.State=="committed"&&result.Code=="pg_additional_direct_commit_verified","commit: "+result.Code);
            Console.WriteLine("PASS direct ALTER commit verified selected attribute and complete unselected data/ACL");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","replay forbidden");
            Console.WriteLine("PASS consumed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Expected.Fingerprint&&
                after.Rows.Single(x=>x.Id==key.Id).State==AlignmentState.Equal,"fresh compare");
            Console.WriteLine("PASS fresh normal comparison verifies exact selected nullability");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL direct nullability native SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL direct nullability native lab: "+e.GetType().Name);return 1;}
    }
}
