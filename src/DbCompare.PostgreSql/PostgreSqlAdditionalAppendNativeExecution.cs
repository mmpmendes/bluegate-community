using System.Data;
using System.Text;
using DbCompare.Core;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed qualification entry point: typed native SQL only. No generic
    // route, client-supplied SQL, admission switch or public Apply activation.
    internal sealed record AdditionalAppendRead(CatalogSnapshot Catalog,AdditionalAppendScope Native,string Principal,string RawDigest,S.RowWitness? Rows);
    internal sealed record AdditionalAppendApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record AdditionalAppendResult(string State,string Code);
    internal sealed class AdditionalAppendExecutionReview
    {
        private int consumed;
        internal AdditionalAppendExecutionReview(ComparisonReport report,SelectionRequest selection,AdditionalAppendDraft draft,AdditionalAppendRead source,AdditionalAppendRead target,AdditionalAppendRead owner)
        {
            Report=report;Selection=selection;Draft=draft;Source=source;Target=target;Owner=owner;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope=draft.EmptyRequired?"pg_additional_empty_required_append_native_v1":"pg_additional_nullable_append_native_v1",draft.Digest,SourceReader=source.Principal,TargetReader=target.Principal,Owner=owner.Principal,
                SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,OwnerRaw=owner.RawDigest,owner.Rows}));
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal AdditionalAppendDraft Draft{get;}
        internal AdditionalAppendRead Source{get;}
        internal AdditionalAppendRead Target{get;}
        internal AdditionalAppendRead Owner{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL additional nullable append execution review (redacted)";
    }
    private static bool AdditionalEmptyRequiredLabEnabled()=>!AdditionalEmptyRequiredAppendNativeGatePassed&&
        Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_EMPTY_REQUIRED_APPEND_ONLY")=="1";
    private static void RequireAdditionalAppend(bool ok,string code)
    {if(!ok)throw new PlanBlockedException(code,"Exact native additional nullable append proof required. Recompare.");}

    // Whole raw ledger excluding only independently proven newly created
    // main attributes and (when predicted) the native toast/index pair.
    // User-owned toast relations of all other tables remain in this ledger.
    private static async Task<string> AdditionalAppendRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,AdditionalAppendScope native,int originalColumnCount,bool toastTransition,bool normalizeNew,CancellationToken ct)
    {
        var count=0;long bytes=0;var hashes=new List<string>();
        var created=toastTransition&&normalizeNew&&native.Toast is {} t?new[]{t.Oid,t.IndexOid}:Array.Empty<long>();
        const string allToast="""
SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname='pg_toast' AND NOT(c.oid::bigint=ANY(@tables)) AND (EXISTS(
 SELECT 1 FROM pg_class p JOIN pg_namespace own ON own.oid=p.relnamespace WHERE p.reltoastrelid=c.oid AND own.nspname NOT IN('pg_catalog','information_schema') AND own.nspname !~ '^pg_')
 OR EXISTS(SELECT 1 FROM pg_index i JOIN pg_class p ON p.reltoastrelid=i.indrelid JOIN pg_namespace own ON own.oid=p.relnamespace WHERE i.indexrelid=c.oid AND own.nspname NOT IN('pg_catalog','information_schema') AND own.nspname !~ '^pg_'))
""";
        var allToastAttributes=allToast.Replace("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace","SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace",StringComparison.Ordinal);
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p").Append(allToast).Append(allToastAttributes))
        {
            var sql=template switch
            {
                _ when template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace",StringComparison.Ordinal)&&template!=allToast
                    =>template.Replace("to_jsonb(c)::text",toastTransition?
                       "(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-ARRAY['relnatts','reltoastrelid'] ELSE to_jsonb(c) END)::text":
                       "(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-'relnatts' ELSE to_jsonb(c) END)::text",StringComparison.Ordinal),
                _ when template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)&&template!=allToastAttributes
                    =>template+" AND NOT(a.attrelid::bigint=@selected AND a.attnum>@original)",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",native.RelationOid);
            if(sql.Contains("@original",StringComparison.Ordinal))q.Parameters.AddWithValue("original",originalColumnCount);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",created);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireAdditionalAppend(!r.IsDBNull(0)&&++count<=65536,"pg_additional_nullable_append_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireAdditionalAppend(bytes<=16*1024*1024,"pg_additional_nullable_append_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }

    private static async Task<AdditionalAppendRead> ReadAdditionalAppendEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,int? original,bool ownerRows,bool toastTransition,bool normalizeNew,CancellationToken ct,AdditionalAppendScope? desired=null,bool emptyRequired=false)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireAdditionalAppend(principal==b.Username,"pg_additional_nullable_append_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var native=await ObserveAdditionalAppendScope(db,tx,table,ct);
        RequireAdditionalAppend(native is not null&&native.Endpoint==ClusterEndpoint(b),"pg_additional_nullable_append_native_observation");
        var columns=original??native!.Columns.Length;
        RequireAdditionalAppend(columns>=1&&columns<=native!.Columns.Length&&native.Columns.Length-columns<=64&&(!ownerRows||principal==native.Environment.Owner),"pg_additional_nullable_append_owner_reader");
        var raw=await AdditionalAppendRawDigest(db,tx,native!,columns,toastTransition,normalizeNew,ct);
        var values=ownerRows&&desired is not null?await ReadAdditionalAppendRows(db,tx,native!,desired,columns,ct,emptyRequired):null;
        RequireAdditionalAppend(!ownerRows||values is not null,"pg_additional_nullable_append_row_witness");
        await tx.CommitAsync(ct);return new(catalog,native!,principal!,raw,values);
    }
    private static bool SameAdditionalAppendRead(AdditionalAppendRead a,AdditionalAppendRead b)=>
        a.Principal==b.Principal&&a.RawDigest==b.RawDigest&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameAdditionalAppendScope(a.Native,b.Native)&&a.Rows==b.Rows;
    private static bool SameAdditionalAppendMetadata(AdditionalAppendRead a,AdditionalAppendRead b)=>
        a.RawDigest==b.RawDigest&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&SameAdditionalAppendScope(a.Native,b.Native);

    internal static async Task<AdditionalAppendExecutionReview> PrepareAdditionalAppendExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        ComparisonReport report,SelectionRequest selection,CancellationToken ct,bool emptyRequired=false)
    {
        RequireAdditionalAppend(!emptyRequired||AdditionalEmptyRequiredLabEnabled()||AdditionalEmptyRequiredAppendWebQualified,"pg_additional_empty_required_append_gate");
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);
        RequireAdditionalAppend(ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&ClusterEndpoint(w)==ClusterEndpoint(t)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&selection.ObjectIds.Length is >=1 and <=64,"pg_additional_nullable_append_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireAdditionalAppend(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_additional_nullable_append_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var a=await ReadAdditionalAppendEndpoint(s,table,null,false,false,false,ct);var initial=await ReadAdditionalAppendEndpoint(t,table,null,false,false,false,ct);
        var transition=initial.Native.Toast is null&&a.Native.Toast is not null;
        var b=transition?await ReadAdditionalAppendEndpoint(t,table,null,false,true,false,ct):initial;
        RequireAdditionalAppend(SameAdditionalAppendScope(initial.Native,b.Native)&&initial.Catalog.Fingerprint==b.Catalog.Fingerprint,"pg_additional_nullable_append_stale_target");
        var ownerRead=await ReadAdditionalAppendEndpoint(w,table,b.Native.Columns.Length,true,transition,false,ct,a.Native,emptyRequired);
        RequireAdditionalAppend(SameAdditionalAppendMetadata(b,ownerRead)&&a.Catalog.Fingerprint==report.SourceFingerprint&&b.Catalog.Fingerprint==report.TargetFingerprint&&
            a.Principal!=a.Native.Environment.Owner&&b.Principal!=b.Native.Environment.Owner&&ownerRead.Principal==b.Native.Environment.Owner,"pg_additional_nullable_append_review_metadata");
        var draft=BindAdditionalAppendDraft(report,selection,a.Native,b.Native,ownerRead.Rows!,emptyRequired);
        RequireAdditionalAppend(draft is not null,"pg_additional_nullable_append_review_scope");
        return new(report,selection,draft!,a,b,ownerRead);
    }

    internal static async Task<AdditionalAppendResult> ExecuteAdditionalAppendNativeAsync(AdditionalAppendExecutionReview review,AdditionalAppendApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(d.EmptyRequired&&!AdditionalEmptyRequiredLabEnabled()&&!AdditionalEmptyRequiredAppendWebQualified)return new("rejected","pg_additional_empty_required_append_gate");
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)
            return new("rejected","pg_additional_nullable_append_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);
            RequireAdditionalAppend(ClusterEndpoint(s)==d.Source.Endpoint&&ClusterEndpoint(t)==d.Target.Endpoint&&ClusterEndpoint(w)==d.Target.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==d.Owner&&w.Username!=s.Username&&w.Username!=t.Username,"pg_additional_nullable_append_writer_endpoint");
            var table=d.Table;var original=d.Target.Columns.Length;var transition=d.CreatesToast;
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameAdditionalAppendRead(review.Source,await ReadAdditionalAppendEndpoint(s,table,null,false,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameAdditionalAppendRead(review.Target,await ReadAdditionalAppendEndpoint(t,table,original,false,transition,false,token))&&
                (!includeRows||SameAdditionalAppendRead(review.Owner,await ReadAdditionalAppendEndpoint(w,table,original,true,transition,false,token,d.Source,d.EmptyRequired)));
            if(!await SourceUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_additional_nullable_append_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                // Lock before taking the first writer snapshot. A new metadata
                // reader AFTER the lock catches same-name replacement during wait.
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_preflight";
                RequireAdditionalAppend(await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner,"pg_additional_nullable_append_owner");
                var writerCatalog=await CatalogInTransaction(db,tx,ct);var before=await ObserveAdditionalAppendScope(db,tx,table,ct);
                var rows=before is null?null:await ReadAdditionalAppendRows(db,tx,before,d.Source,original,ct,d.EmptyRequired);
                RequireAdditionalAppend(before is not null&&rows is not null&&d.Before(review.Source.Catalog,writerCatalog,d.Source,before,rows)&&
                    await AdditionalAppendRawDigest(db,tx,before,original,transition,false,ct)==review.Target.RawDigest&&await SourceUnchanged(ct)&&await OriginalTarget(ct,false),"pg_additional_nullable_append_locked_before");
                var canonical=BindAdditionalAppendDraft(review.Report,review.Selection,d.Source,before!,rows!,d.EmptyRequired);
                RequireAdditionalAppend(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.SequenceEqual(d.Commands),"pg_additional_nullable_append_canonical");
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var sql in canonical!.Commands)
                {
                    sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);
                }
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);var after=await ObserveAdditionalAppendScope(db,tx,table,ct);
                var finalRows=after is null?null:await ReadAdditionalAppendRows(db,tx,after,d.Source,original,ct,d.EmptyRequired);
                RequireAdditionalAppend(after is not null&&finalRows is not null&&d.After(review.Source.Catalog,targetCatalog,d.Source,after,finalRows)&&
                    await AdditionalAppendRawDigest(db,tx,after,original,transition,true,ct)==review.Target.RawDigest&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Environment,table.Schema,ct)==d.Owner&&await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct),"pg_additional_nullable_append_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireAdditionalAppend(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_additional_nullable_append_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token))return new("unknown","pg_additional_nullable_append_source_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back",d.EmptyRequired?"pg_additional_empty_required_append_rollback_verified":"pg_additional_nullable_append_rollback_verified"):new("unknown","pg_additional_nullable_append_rollback_readback");
                var actual=await ReadAdditionalAppendEndpoint(t,table,original,false,transition,true,token);var ownerRead=await ReadAdditionalAppendEndpoint(w,table,original,true,transition,true,token,d.Source,d.EmptyRequired);
                return actual.Principal==review.Target.Principal&&ownerRead.Principal==d.Owner&&SameAdditionalAppendMetadata(actual,ownerRead)&&
                    actual.Catalog.Fingerprint==d.ExpectedTarget.Fingerprint&&actual.RawDigest==review.Target.RawDigest&&SameAdditionalAppendScope(actual.Native,after!)&&ownerRead.Rows==finalRows
                    ?new("committed",d.EmptyRequired?"pg_additional_empty_required_append_commit_verified":"pg_additional_nullable_append_commit_verified"):new("unknown","pg_additional_nullable_append_commit_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_additional_nullable_append_completion_unconfirmed:"+stage);
                if(!sent)return new("rejected","pg_additional_nullable_append_preflight:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_additional_nullable_append_rollback_verified:"+stage):new("unknown","pg_additional_nullable_append_rollback_readback:"+stage);}
                catch{return new("unknown","pg_additional_nullable_append_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_additional_nullable_append_completion_unconfirmed"):new("rejected","pg_additional_nullable_append_preflight");}
    }
}
