using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    public sealed record OrdinalFinalReview(string FinalHash,string Confirmation,int Rows,string Commands);
    public sealed record OrdinalFinalResult(string State,int Changes,string Code,string Message);
    private sealed record OrdinalFinalMaterial(ExportPlan Export,OrdinalReorderDraft Draft,OrdinalReorderCommandPlan Commands,OrdinalRecoveryReview Recovery)
    {
        internal OrdinalFinalReview Review()=>new(ModelJson.Hash(ModelJson.Serialize(new{Operation="pg17-ordinal-final-review-v1",Export.PlanSha256,Draft.ReviewDigest,Commands.PlanDigest,Recovery.RecoveryDigest,Recovery.Confirmation})),Recovery.Confirmation,Draft.Count,string.Join('\n',Commands.Commands));
    }
    private async Task<OrdinalFinalMaterial> ReadOrdinalFinalMaterial(Endpoint source,Endpoint target,Endpoint restored,SelectionRequest request,CancellationToken token)
    {
        Planning.ValidateEndpoints(Engine,source,target);Planning.ValidateEndpoints(Engine,target,restored);
        OrdinalReorderDraft? draft=null;OrdinalReorderCommandPlan? commands=null;OrdinalRecoveryReview? recovery=null;
        var export=await ReviewOrdinalPlan(await CompareAsync(source,target,token),source,target,request,token,restored,(d,c,r)=>{draft=d;commands=c;recovery=r;});
        if(draft is null||commands is null||recovery is null||draft.Target.ReaderAcl is not {ExactOrdinaryReadOnlyAssignment:true}||commands.Commands.Length!=6||commands.ExistingReader!=draft.Target.ReaderAcl.Reader)
            throw new PlanBlockedException("pg_ordinal_final_scope","Exact ordinary owner and restored backup review unavailable.");
        return new(export,draft,commands,recovery);
    }
    public async Task<(ExportPlan Plan,OrdinalFinalReview Final)> ReviewOrdinalFinalAsync(Endpoint source,Endpoint target,Endpoint restored,SelectionRequest request,CancellationToken token)
    {
        var material=await ReadOrdinalFinalMaterial(source,target,restored,request,token);return(material.Export,material.Review());
    }
    // Dedicated, typed final operation, never general Apply or arbitrary SQL.
    // All credentials remain transient, source/restored are read-only, and the
    // exact current owner must already be authorized. No rights/roles are
    // changed on existing objects. A commit can only follow exact checks.
    public async Task<OrdinalFinalResult> ExecuteOrdinalFinalAsync(Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,SelectionRequest request,
        ExportPlan approved,string finalHash,string confirmation,bool reviewed,bool backup,bool maintenance,bool space,bool replacement,CancellationToken token)
    {
        if(!reviewed||!backup||!maintenance||!space||!replacement||!IsOrdinalReorderPreview(approved))
            throw new PlanBlockedException("pg_ordinal_final_confirmation","Confirm exact plan, backup, space, exclusive maintenance and replacement.");
        var material=await ReadOrdinalFinalMaterial(source,target,restored,request,token);var draft=material.Draft;var plan=material.Commands;var consent=material.Review();
        if(material.Export.PlanSha256!=approved.PlanSha256||material.Export.Script!=approved.Script||consent.FinalHash!=finalHash||consent.Confirmation!=confirmation)
            throw new PlanBlockedException("pg_ordinal_final_stale","Exact reviewed catalog, recovery or plan changed; recompare.");
        var wb=new NpgsqlConnectionStringBuilder(SecretConnection(writer));var sb=new NpgsqlConnectionStringBuilder(SecretConnection(source));var tb=new NpgsqlConnectionStringBuilder(SecretConnection(target));var rb=new NpgsqlConnectionStringBuilder(SecretConnection(restored));
        EndpointIdentity Ep(NpgsqlConnectionStringBuilder b)=>new(b.Host+":"+b.Port,b.Database!);
        if(Ep(wb)!=draft.Target.Endpoint||Ep(wb)==draft.Source.Endpoint||Ep(rb)!=material.Recovery.Restored.Endpoint||Ep(rb)==Ep(wb)||Ep(rb)==Ep(sb)||
            wb.Username!=draft.Target.Owner||wb.Username==tb.Username||wb.Username==sb.Username||wb.Username==rb.Username)
            throw new PlanBlockedException("pg_ordinal_final_writer","Use the reviewed destination's distinct ordinary owner account and the same independent restored-copy reader.");
        await using var a=new NpgsqlConnection(sb.ConnectionString);await using var b=new NpgsqlConnection(tb.ConnectionString);await using var c=new NpgsqlConnection(rb.ConnectionString);
        await a.OpenAsync(token);await b.OpenAsync(token);await c.OpenAsync(token);
        var original=await ObserveOrdinalReaderState(b,plan,token);var sourceBefore=await ObserveOrdinalReaderState(a,plan,token);var recoveryBefore=await ObserveOrdinalReaderState(c,plan,token);
        if(original is null||sourceBefore is null||recoveryBefore is null||!original.HelpersAbsent||
            ModelJson.Serialize(original.Native)!=ModelJson.Serialize(draft.Target)||ModelJson.Serialize(sourceBefore.Native)!=ModelJson.Serialize(draft.Source)||ModelJson.Serialize(recoveryBefore.Native)!=ModelJson.Serialize(material.Recovery.Restored)||original.Rows!=draft.TargetRowsDigest||original.Count!=draft.Count||recoveryBefore.Rows!=draft.TargetRowsDigest)
            throw new PlanBlockedException("pg_ordinal_final_preflight","Fresh independent original, source, recovery and helper-name witnesses required.");
        await using var w=new NpgsqlConnection(wb.ConnectionString);await w.OpenAsync(token);
        await using var tx=await w.BeginTransactionAsync(IsolationLevel.Serializable,token);
        bool sent=false,commitStarted=false;string stage="lock";OrdinalReorderNative? replacementNative=null;
        async Task Exec(string sql,CancellationToken ct){await using var q=new NpgsqlCommand(sql,w,tx){CommandTimeout=20};await q.ExecuteNonQueryAsync(ct);}
        async Task<bool> NoEventTriggers()
        {
            // Fresh independent catalog read, no access to the locked table.
            await using var db=new NpgsqlConnection(tb.ConnectionString);await db.OpenAsync(token);
            await using var t=await db.BeginTransactionAsync(IsolationLevel.ReadCommitted,token);
            await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,t))await setup.ExecuteNonQueryAsync(token);
            await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT FROM pg_event_trigger WHERE evtenabled<>'D') AND (SELECT system_identifier::text FROM pg_control_system())=@system AND (SELECT oid FROM pg_database WHERE datname=current_database())=@database",db,t){CommandTimeout=10};q.Parameters.AddWithValue("system",draft.Target.SystemIdentifier.ToString(System.Globalization.CultureInfo.InvariantCulture));q.Parameters.AddWithValue("database",NpgsqlTypes.NpgsqlDbType.Oid,draft.Target.DatabaseOid);return await q.ExecuteScalarAsync(token) is true;
        }
        async Task<bool> OtherEndpointsUnchanged(CancellationToken ct)=>OrdinalSameState(sourceBefore,await ObserveOrdinalReaderState(a,plan,ct))&&OrdinalSameState(recoveryBefore,await ObserveOrdinalReaderState(c,plan,ct));
        try
        {
            await Exec("SET LOCAL search_path TO pg_catalog; SET LOCAL lock_timeout='3s'; LOCK TABLE "+Name(draft.Table)+" IN ACCESS EXCLUSIVE MODE;",token);
            stage="locked_catalog";var catalog=await CatalogInTransaction(w,tx,token);stage="locked_owner";var n=await ObserveOrdinalOwnerNative(w,tx,catalog,draft,token);
            if(n is null||ModelJson.Serialize(n)!=ModelJson.Serialize(draft.Target))throw new PlanBlockedException("pg_ordinal_final_locked","Fresh locked original native identity required.");
            stage="locked_helpers";if(!await OrdinalHelperNamesAbsent(w,tx,plan,token))throw new PlanBlockedException("pg_ordinal_final_locked","Helper namespace not empty.");
            stage="locked_rows";if(OrdinalRowsDigest(await ReadOrdinalRows(w,tx,draft.Table,draft.Target.Columns[0],draft.Target.Columns[1],token))!=draft.TargetRowsDigest)throw new PlanBlockedException("pg_ordinal_final_locked","Fresh locked original rows differ.");
            stage="locked_unselected";if(await OrdinalUnselectedNative(w,tx,plan,token)!=original.Unselected)throw new PlanBlockedException("pg_ordinal_final_locked","Unselected native objects or roles differ.");
            stage="locked_recovery";if(!await OtherEndpointsUnchanged(token))throw new PlanBlockedException("pg_ordinal_final_locked","Source or recovery observations differ.");
            stage="locked_event_trigger";if(!await NoEventTriggers())throw new PlanBlockedException("pg_ordinal_final_locked","Fresh event trigger observation unavailable.");
            stage="shadow";sent=true;
            foreach(var sql in plan.Commands.Take(3))await Exec(sql,token);
            var helper=new ObjectKey(ObjectKind.Table,draft.Table.Schema,plan.NewName);
            if(!draft.MatchesMappedRows(await ReadOrdinalRows(w,tx,helper,draft.First.Name,draft.Second.Name,token)))throw new PlanBlockedException("pg_ordinal_copy","Replacement values differ.");
            await using(var acl=new NpgsqlCommand("SELECT (SELECT c.relacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname::text=@schema AND c.relname::text=@original) IS NOT DISTINCT FROM (SELECT c.relacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname::text=@schema AND c.relname::text=@helper);",w,tx))
            {acl.Parameters.AddWithValue("schema",draft.Table.Schema);acl.Parameters.AddWithValue("original",draft.Table.Name);acl.Parameters.AddWithValue("helper",plan.NewName);if(await acl.ExecuteScalarAsync(token) is not true)throw new PlanBlockedException("pg_ordinal_acl","Replacement exact existing ACL differs.");}
            stage="replace";if(!await NoEventTriggers())throw new PlanBlockedException("pg_ordinal_event_trigger","Fresh event trigger check unavailable.");
            foreach(var sql in plan.Commands.Skip(3))await Exec(sql,token);
            stage="verify";var post=await CatalogInTransaction(w,tx,token);replacementNative=await ObserveOrdinalOwnerNative(w,tx,post,draft,token);
            if(replacementNative is null||!OrdinalReplacementIdentity(draft,replacementNative)||ModelJson.Hash(ModelJson.Serialize(post.Objects))!=draft.ExpectedLogicalObjectsDigest||
                !draft.MatchesMappedRows(await ReadOrdinalRows(w,tx,draft.Table,draft.First.Name,draft.Second.Name,token))||await OrdinalUnselectedNative(w,tx,plan,token)!=original.Unselected||!await OrdinalHelperNamesAbsent(w,tx,plan,token)||!await OtherEndpointsUnchanged(token)||!await NoEventTriggers())
                throw new PlanBlockedException("pg_ordinal_postcondition","Exact reviewed replacement identity, logical catalog, rows and ACL not proven.");
            token.ThrowIfCancellationRequested();stage="commit";commitStarted=true;await tx.CommitAsync(CancellationToken.None);
            stage="postcommit";using var afterDeadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=afterDeadline.Token;
            var after=await ObserveOrdinalReaderState(b,plan,ct);
            if(!OrdinalReplacementMatches(after,draft,replacementNative,original.Unselected)||!await OtherEndpointsUnchanged(ct))
                return new("unknown",0,"pg_ordinal_postcommit_unconfirmed","Commit acknowledged but independent verification incomplete. Inspect destination; do not retry.");
            return new("committed",1,"pg_ordinal_final_verified","Reviewed ordinary reconstruction committed; exact new identity, catalog and values independently verified. Recompare.");
        }
        catch(Exception e)
        {
            var diagnostic=e is PostgresException pe?":"+pe.SqlState:e is PlanBlockedException?":guard":e is OperationCanceledException?":cancelled":":provider";
            if(commitStarted)return new("unknown",0,"pg_ordinal_commit_unconfirmed:"+stage,"Commit or independent confirmation unavailable. Inspect destination; do not retry.");
            try{await tx.RollbackAsync(CancellationToken.None);}catch{return new("unknown",0,"pg_ordinal_rollback_unconfirmed:"+stage,"Rollback acknowledgement unavailable. Inspect destination; do not retry.");}
            if(!sent)return new("rejected",0,"pg_ordinal_preflight:"+stage+diagnostic,"Reconstruction rejected before creating the replacement. Recompare.");
            try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=deadline.Token;
                if(!OrdinalSameState(original,await ObserveOrdinalReaderState(b,plan,ct))||!await OtherEndpointsUnchanged(ct))throw new InvalidOperationException();}
            catch{return new("unknown",0,"pg_ordinal_cleanup_unconfirmed:"+stage,"Independent rollback verification unavailable. Inspect destination; do not retry.");}
            return new("rolled_back",0,"pg_ordinal_rollback_verified:"+stage,"Reconstruction rolled back and original independently verified. Recompare.");
        }
    }
}
