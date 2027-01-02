using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAdditionalNullFillLab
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
    {["bg_extra_fill_real"]=PostgreSqlAdditionalScalar.Kind.Real,["bg_extra_fill_double"]=PostgreSqlAdditionalScalar.Kind.DoublePrecision,
      ["bg_extra_fill_timetz"]=PostgreSqlAdditionalScalar.Kind.TimeWithZone,["bg_extra_fill_interval"]=PostgreSqlAdditionalScalar.Kind.Interval};
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_NULL_FILL_ONLY")=="1"&&
                !AdditionalNullFillNativeGatePassed,"closed separate disposable qualification path required");
            var r=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(r is not null&&Regex.IsMatch(r.Nonce,"^[a-f0-9]{48}$")&&Cases.ContainsKey(r.Table),"fixed explicit disposable variant required");
            Require(new[]{Port(r!.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var backupOwner=new NpgsqlConnectionStringBuilder(r.Owner){Port=Port(r.Restore),Pooling=false,Timeout=5}.ConnectionString;
            await Verify(backupOwner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);
            var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);
            var restoreOwner=new Endpoint(Engine.PostgreSql,backupOwner,true);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            var key=new ObjectKey(ObjectKind.Column,"bg_id_scope","n",r.Table);
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[key.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
            Task<AdditionalFillReview> Review()=>PrepareAdditionalFillReviewAsync(source,target,owner,restore,restoreOwner,report,selection,ct);
            AdditionalFillApproval Approval(AdditionalFillReview rev)=>new(rev.Hash,true,true,true,true);
            Task<AdditionalFillResult> Execute(AdditionalFillReview rev,AdditionalFillApproval approved,Endpoint writer,bool rollback)
                =>ExecuteAdditionalFillAsync(rev,approved,source,target,writer,restore,restoreOwner,rollback,ct);
            var first=await Review();var effect=first.Rule;
            var selected=effect.Target.Shape.Native.Columns.Single(c=>c.Key==key);var def=effect.Target.Defaults[selected.Ordinal-1];
            Require(selected.Extra?.Kind==Cases[r.Table]&&effect.NullCount==2&&selected.Ordinal==3&&effect.Target.Shape.Native.Columns.Length==3&&
                def.Current is not null&&def.Missing.Present&&def.Missing.BinaryHex!=def.BinaryHex&&effect.Before.Witness.RowCount==5&&effect.Expected.RowCount==5&&
                first.Commands.Length==2&&!first.CanApply,"exact additional typed current default, historical missing and full binary tuple effect");
            Console.WriteLine("PASS exact native existing default, missing history, NULL count and complete typed tuple effect");
            Require(first.Owner.Permissions!.Acls.Any(a=>a.Scope==PostgreSqlNativeNullability.AclScope.Table&&!a.IsNull)&&
                first.Owner.Permissions.Acls.Any(a=>a.Scope==PostgreSqlNativeNullability.AclScope.Column&&!a.IsNull),"explicit ordinary table and column grants");
            Console.WriteLine("PASS legitimate owner and explicit native ACL");
            await PgAdditionalFillLockedReaderLab.Verify(r.Owner,r.Target,first.Target,first.Locked,ct);
            Console.WriteLine("PASS exact DEFAULT deparse blocked (55P03), independent raw journal replay and detached/wrong reader refusal under same lock");
            Require(first.RestoreOwner.Scope.Shape.Native.Environment.Database.Cluster!=first.Target.Scope.Shape.Native.Environment.Database.Cluster&&
                first.RestoreOwner.Scope.Shape.Native.Environment.Database.Cluster!=first.Source.Scope.Shape.Native.Environment.Database.Cluster,"independent restore");
            Console.WriteLine("PASS actual independent restored original shape and full rows");
            foreach(var neg in new[]{"bg_extra_fill_no_default","bg_extra_fill_zero_nulls","bg_extra_fill_mismatch"})
            {
                var id=new ObjectKey(ObjectKind.Column,"bg_id_scope","n",neg).Id;
                Require(report.Source.Objects.Any(o=>o.Id==id)&&report.Target.Objects.Any(o=>o.Id==id),"negative fixture present");
                bool blocked=false;try{_=await PrepareAdditionalFillReviewAsync(source,target,owner,restore,restoreOwner,report,selection with{ObjectIds=[id]},ct);}catch(PlanBlockedException){blocked=true;}
                Require(blocked,"negative fill case must not enter mutation: "+neg);
            }
            Console.WriteLine("PASS no-default, zero-NULL and mismatched-default cases blocked");
            Require((await Execute(first,Approval(first) with{ExistingRowsConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(first,Approval(first),owner,true)).State=="rejected","missing effect consent consumes");
            Console.WriteLine("PASS missing explicit historical data effect consent consumes review");
            var backup=await Review();Require((await Execute(backup,Approval(backup) with{BackupConfirmed=false},owner,true)).State=="rejected","missing backup consent");
            Console.WriteLine("PASS separate backup consent required");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot write");
            Console.WriteLine("PASS metadata reader denied as writer");
            var rollback=await Review();var rb=await Execute(rollback,Approval(rollback),owner,true);
            Require(rb.State=="rolled_back"&&rb.Code=="pg_additional_fill_rollback_verified","rollback: "+rb.Code);
            Console.WriteLine("PASS atomic NULL fill + SET NOT NULL rollback exact old history, tuples and ACL");
            var commit=await Review();var result=await Execute(commit,Approval(commit),owner,false);
            Require(result.State=="committed"&&result.Code=="pg_additional_fill_commit_verified","commit: "+result.Code);
            Console.WriteLine("PASS committed exact reviewed NULL-only effect and preserved DEFAULT/history/ACL");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","replay forbidden");
            Console.WriteLine("PASS consumed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);
            Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Expected.Fingerprint&&
                after.Rows.Single(x=>x.Id==key.Id).State==AlignmentState.Equal,"fresh compare");
            Console.WriteLine("PASS fresh normal comparison verifies exact nullability and existing DEFAULT");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL native NULL fill SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL native NULL fill lab: "+e.GetType().Name);return 1;}
    }
}
