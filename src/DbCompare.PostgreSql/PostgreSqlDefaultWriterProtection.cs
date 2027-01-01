using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Private qualification of the real writer observations. This contract does
    // not execute DDL, enable a gate, or permit an Apply route.
    internal static DefaultWriterProtection? PrepareDefaultWriterProtectionDraft(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||plan.Changes.Length!=1||plan.DestructiveAllowed||plan.Changes[0].Key.Kind!=ObjectKind.Column)return null;
        var key=plan.Changes[0].Key;
        if(key.Parent is null||report.SourceFingerprint!=plan.SourceFingerprint||report.TargetFingerprint!=plan.TargetFingerprint)return null;
        ImmutableArray<string> Columns(CatalogSnapshot c)
        {
            var rows=c.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==key.Schema&&o.Key.Parent==key.Parent)
                .Take(65).Select(o=>(o.Key.Name,Def:Parse<ColumnDef>(o.Definition),o.Supported)).OrderBy(o=>o.Def.Position).ToArray();
            if(rows.Length is <1 or >64||rows.Any(o=>!o.Supported||!OrdinaryDefaultColumn(o.Def))||
                rows.Select(o=>o.Name).Distinct(StringComparer.Ordinal).Count()!=rows.Length||
                !rows.Select(o=>o.Def.Position).SequenceEqual(Enumerable.Range(1,rows.Length)))return default;
            return rows.Select(o=>o.Name).ToImmutableArray();
        }
        try{
            var columns=Columns(report.Source);var target=Columns(report.Target);
            if(columns.IsDefaultOrEmpty||target.IsDefaultOrEmpty||!columns.SequenceEqual(target))return null;
            if(IsBoundExistingDefaultReplacementPlan(plan)){
                var draft=PrepareExistingDefaultReplacementDraftExecution(plan,report);
                var protection=PostgreSqlExistingDefaultReplacementExecution.ForClosedManualReview(plan);
                return draft is not null&&draft.MatchesPlan(plan)&&protection is not null&&protection.MatchesExactReview(plan)
                    ?new(plan,columns,draft,protection,null,null):null;
            }
            if(IsBoundRemoveDefaultPlan(plan)){
                var draft=PrepareRemoveDefaultExecutionDraft(plan,report);
                var protection=ForClosedRemoveDefaultManualReview(plan);
                return draft is not null&&draft.MatchesPlan(plan)&&protection is not null&&protection.MatchesExactReview(plan)
                    ?new(plan,columns,null,null,draft,protection):null;
            }
        }catch(Exception e) when(e is InvalidOperationException or System.Text.Json.JsonException or ArgumentException or KeyNotFoundException){return null;}
        return null;
    }

    // Actual Web review must carry the captured artifact, and both existing
    // mode-specific admission gates remain mandatory. No generic fallback.
    public static DefaultWriterProtection? PrepareDefaultWriterProtectionApply(ExportPlan plan,ComparisonReport report)
    {
        if(IsBoundExistingDefaultReplacementPlan(plan)&&ExistingDefaultReplacementNativeGatePassed&&ExistingDefaultReplacementFreshGlobalCatalogValidated||
           IsBoundRemoveDefaultPlan(plan)&&RemoveDefaultNativeGatePassed&&RemoveDefaultFreshGlobalCatalogValidated)
        {
            var result=PrepareDefaultWriterProtectionDraft(plan,report);
            if(result is null||result.QualifiedColumnCount!=2)return null;
            var selected=report.Target.Objects.SingleOrDefault(o=>o.Key==plan.Changes[0].Key);
            return selected is not null&&!Parse<ColumnDef>(selected.Definition).NotNull?result:null;
        }
        return null;
    }
    public sealed class DefaultWriterProtection
    {
        private readonly ExportPlan plan;
        private readonly ImmutableArray<string> columns;
        private readonly PostgreSqlExistingDefaultReplacementExecution? set;
        private readonly PostgreSqlExistingDefaultReplacementExecution.ReadOnlyProtection? setProtection;
        private readonly PostgreSqlRemoveDefaultExecution? drop;
        private readonly RemoveDefaultPlanProtection? dropProtection;
        private DateProtectionIdentity? sourcePhysical,targetPhysical;
        private NpgsqlTransaction? pending;
        private bool started;
        private PostgreSqlRemoveDefaultExecution.RowDigest? originalSource,originalTarget;
        private long originalRelation;
        internal DefaultWriterProtection(ExportPlan plan,ImmutableArray<string> columns,
            PostgreSqlExistingDefaultReplacementExecution? set,PostgreSqlExistingDefaultReplacementExecution.ReadOnlyProtection? setProtection,
            PostgreSqlRemoveDefaultExecution? drop,RemoveDefaultPlanProtection? dropProtection)
        {this.plan=plan;this.columns=columns;this.set=set;this.setProtection=setProtection;this.drop=drop;this.dropProtection=dropProtection;}
        internal int QualifiedColumnCount=>columns.Length;
        public string Digest=>setProtection?.Digest??dropProtection!.Digest;
        private string Review=>set?.ReviewSha256??drop!.ReviewSha256;
        private ObjectKey Table=>set?.Table??drop!.Table;
        private string Owner=>set?.RequiredOwner??drop!.RequiredOwner;
        private ObjectKey Column=>plan.Changes[0].Key;
        public bool Bind(ExportPlan approved,DateProtectionIdentity source,DateProtectionIdentity target,string digest)
        {
            if(started||approved.PlanSha256!=plan.PlanSha256||approved.ScriptSha256!=plan.ScriptSha256||digest!=Digest||source==target)return false;
            var valid=setProtection is not null?setProtection.MatchesBinding(approved,Review,digest,source,target):
                dropProtection is not null&&dropProtection.MatchesExactReview(approved)&&dropProtection.MatchesPhysical(source,target);
            if(!valid)return false;
            if(sourcePhysical is not null||targetPhysical is not null)return sourcePhysical==source&&targetPhysical==target;
            sourcePhysical=source;targetPhysical=target;return true;
        }
        private static void Require(bool good,string detail)
        {if(!good)throw new PlanBlockedException("pg_default_writer_protection",detail);}
        private static EndpointIdentity Ep(NpgsqlConnection db)=>new(db.Host+":"+db.Port,db.Database);
        private static async Task<DateProtectionIdentity> Physical(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            await using var q=new NpgsqlCommand("SELECT current_database(),d.oid::bigint,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0) FROM pg_database d CROSS JOIN pg_control_system() c WHERE d.datname=current_database()",db,tx){CommandTimeout=8};
            await using var r=await q.ExecuteReaderAsync(ct);
            Require(await r.ReadAsync(ct),"Physical database identity unavailable.");
            var id=new DateProtectionIdentity(r.GetString(0),r.GetInt64(1).ToString(CultureInfo.InvariantCulture),r.GetString(2),r.GetString(3),r.GetInt32(4).ToString(CultureInfo.InvariantCulture));
            Require(!await r.ReadAsync(ct),"Ambiguous physical database identity.");return id;
        }
        private async Task<long> WriterLock(NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken ct)
        {
            Require(tx.Connection==writer&&tx.IsolationLevel==IsolationLevel.Serializable,"The reviewed writer must be serializable.");
            await using var q=new NpgsqlCommand("""
SELECT c.oid::bigint FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_roles r ON r.rolname=current_user
WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r' AND current_user=session_user
 AND current_user::text=@owner AND current_user=pg_get_userbyid(c.relowner)
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
 AND current_setting('search_path')='pg_catalog' AND current_setting('transaction_read_only')='off'
 AND EXISTS(SELECT 1 FROM pg_locks l WHERE l.pid=pg_backend_pid() AND l.relation=c.oid AND l.database=(SELECT oid FROM pg_database WHERE datname=current_database())
 AND l.locktype='relation' AND l.granted AND l.mode='AccessExclusiveLock')
""",writer,tx){CommandTimeout=8};
            q.Parameters.AddWithValue("schema",Table.Schema);q.Parameters.AddWithValue("table",Table.Name);q.Parameters.AddWithValue("owner",Owner);
            await using var r=await q.ExecuteReaderAsync(ct);
            Require(await r.ReadAsync(ct),"Actual ordinary owner and exclusive reviewed table lock required.");
            var oid=r.GetInt64(0);Require(oid>0&&!await r.ReadAsync(ct),"Ambiguous writer relation lock.");return oid;
        }
        private async Task<PostgreSqlRemoveDefaultExecution.RowDigest> Rows(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
        {
            var names=columns.Select(Q).ToArray();
            await using var q=new NpgsqlCommand("SELECT "+string.Join(",",names)+" FROM ONLY "+Name(Table)+" ORDER BY "+string.Join(",",names.Select(n=>n+" NULLS FIRST"))+" LIMIT 100001",db,tx){CommandTimeout=30};
            await using var r=await q.ExecuteReaderAsync(ct);
            Require(r.FieldCount==columns.Length&&Enumerable.Range(0,r.FieldCount).All(i=>r.GetFieldType(i)==typeof(int)&&r.GetDataTypeName(i) is "integer" or "int4"),"Native int4 row shape differs from review.");
            using var proof=new PostgreSqlRemoveDefaultExecution.RowProof(columns.Length);
            var values=new int?[columns.Length];
            while(await r.ReadAsync(ct)){
                for(var i=0;i<values.Length;i++)values[i]=r.IsDBNull(i)?null:r.GetInt32(i);
                proof.Append(values);
            }
            return proof.Finish();
        }
        public async Task Verify(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken ct)
        {
            Require(sourcePhysical is not null&&targetPhysical is not null&&(after?ReferenceEquals(pending,tx):!started),"Exact approved protection and same writer transaction required.");
            started=true;pending=null;
            var relation=await WriterLock(writer,tx,ct);
            Require(await Physical(writer,tx,ct)==targetPhysical&&(!after||relation==originalRelation),"Writer physical identity or lock changed.");
            await using var a=new NpgsqlConnection(SecretConnection(source));await a.OpenAsync(ct);
            await using var b=new NpgsqlConnection(SecretConnection(target));await b.OpenAsync(ct);
            Require(Ep(a)==plan.SourceEndpoint&&Ep(b)==plan.TargetEndpoint,"Reviewed reader endpoints differ.");
            await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            foreach(var (db,t) in new[]{(a,at),(b,bt)}){
                await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,t){CommandTimeout=8};
                await setup.ExecuteNonQueryAsync(ct);
            }
            Require(await Physical(a,at,ct)==sourcePhysical&&await Physical(b,bt,ct)==targetPhysical,"Independent reader physical identity changed.");
            if(setProtection is not null)
                Require(await setProtection.MatchesCommittedOriginal(plan,Review,Digest,sourcePhysical!,targetPhysical!,a,at,b,bt,ct),"Independent committed original SET catalog changed.");
            else
                Require(dropProtection is not null&&dropProtection.MatchesExactReview(plan)&&
                    await dropProtection.Protection.MatchesCommittedCatalog(true,a,at,ct)&&await dropProtection.Protection.MatchesCommittedCatalog(false,b,bt,ct),"Independent committed original DROP catalog or history changed.");
            var src=await CatalogInTransaction(a,at,ct);var dst=await CatalogInTransaction(writer,tx,ct);
            var sr=await Rows(a,at,ct);var wr=await Rows(writer,tx,ct);
            Require(src.Fingerprint==plan.SourceFingerprint&&(!after?dst.Fingerprint==plan.TargetFingerprint:sr==originalSource&&wr==originalTarget),"Reviewed catalog or native row multiset changed.");
            if(set is not null){
                var x=await ReadScopedExistingDefault(a,at,Column,ct);
                var y=await ReadScopedExistingDefault(writer,tx,Column,ct);
                Require(y is not null&&y.Historical.RelationOid==relation,"Native writer scope unavailable.");
                var now=new PostgreSqlExistingDefaultReplacementExecution.DraftRows(relation,wr.Count,wr.Sha256);
                var before=after?new PostgreSqlExistingDefaultReplacementExecution.DraftRows(originalRelation,originalTarget!.Count,originalTarget.Sha256):now;
                Require(after?set.MatchesWriterExpectedInputs(src,dst,x,y,before,now):set.MatchesWriterOriginalInputs(src,dst,x,y,now),"Actual SET writer expected or original contract rejected.");
            }else{
                var review=dropProtection!.Review;
                var x=await ReadScopedRemoveDefault(a,at,Column,false,ct);
                var y=await ReadScopedRemoveDefault(writer,tx,Column,!after,ct);
                Require(y is not null&&y.Historical.RelationOid==relation&&x==review.Source&&
                    (after?drop!.MatchesPostCatalog(src,dst)&&MatchesScopedRemoveDefaultPostcondition(review,y):MatchesScopedRemoveDefaultWriter(review,y)),
                    "Actual DROP writer expected or original contract rejected.");
            }
            await at.CommitAsync(ct);await bt.CommitAsync(ct);
            if(!after){originalRelation=relation;originalSource=sr;originalTarget=wr;pending=tx;}
        }
    }
}
