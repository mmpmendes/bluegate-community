using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Current observations supplement, never replace, exclusive maintenance.
    // This dedicated path uses the reviewed independent reader rather than
    // the ordinary owner's old transaction snapshot.
    internal sealed record OrdinalEventTriggerEvidence(ulong SystemIdentifier,uint DatabaseOid,string Database,
        string Login,string EffectiveUser,bool ReadOnly,bool ReadCommitted,bool CatalogReadable,long EnabledCount);

    internal static bool MatchesOrdinalEventTriggerEvidence(OrdinalReorderNative target,OrdinalEventTriggerEvidence? observation)=>
        target.ReaderAcl is {ExactOrdinaryReadOnlyAssignment:true} reader&&!string.IsNullOrWhiteSpace(reader.Reader)&&reader.Reader!=target.Owner&&
        target.SystemIdentifier>0&&target.DatabaseOid>0&&observation is {ReadOnly:true,ReadCommitted:true,CatalogReadable:true,EnabledCount:0}&&
        observation.SystemIdentifier==target.SystemIdentifier&&observation.DatabaseOid==target.DatabaseOid&&observation.Database==target.Endpoint.Database&&
        observation.Login==reader.Reader&&observation.EffectiveUser==reader.Reader;

    private static async Task<bool> ObserveOrdinalEventTriggerSafety(NpgsqlConnectionStringBuilder reader,OrdinalReorderNative target,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var ct=deadline.Token;
        try
        {
            // Always acquire a fresh physical read-only connection; never
            // elevate its privileges or read the writer's locked table.
            var settings=new NpgsqlConnectionStringBuilder(reader.ConnectionString){Pooling=false};
            await using var db=new NpgsqlConnection(settings.ConnectionString);
            await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx){CommandTimeout=10})
                await setup.ExecuteNonQueryAsync(ct);
            await using var q=new NpgsqlCommand("""
SELECT current_database()::text,session_user::text,current_user::text,
 (SELECT system_identifier::text FROM pg_catalog.pg_control_system()),
 (SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database()),
 current_setting('transaction_read_only')='on',current_setting('transaction_isolation')='read committed',
 pg_catalog.has_table_privilege(current_user,'pg_catalog.pg_event_trigger','SELECT'),
 (SELECT count(*) FROM pg_catalog.pg_event_trigger WHERE evtenabled<>'D')
""",db,tx){CommandTimeout=10};
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct)||Enumerable.Range(0,9).Any(r.IsDBNull)||
                !ulong.TryParse(r.GetString(3),NumberStyles.None,CultureInfo.InvariantCulture,out var cluster))return false;
            var evidence=new OrdinalEventTriggerEvidence(cluster,r.GetFieldValue<uint>(4),r.GetString(0),r.GetString(1),r.GetString(2),
                r.GetBoolean(5),r.GetBoolean(6),r.GetBoolean(7),r.GetInt64(8));
            if(await r.ReadAsync(ct))return false;
            ct.ThrowIfCancellationRequested();
            return MatchesOrdinalEventTriggerEvidence(target,evidence);
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {
            throw new PlanBlockedException("pg_ordinal_event_trigger_timeout","Current event trigger observation could not be established within the observation deadline.");
        }
    }
}
