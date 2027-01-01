using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Distinct variable-table native qualification. Neither this nor a
    // successful pure component draft grants a Web execution capability.
    internal sealed record VariableTableAbsent(IdentityAbsent Identity,ImmutableArray<string> ReservedNames);
    internal sealed record VariableTableRead(CatalogSnapshot Catalog,VariableNativeScope? Scope,
        OrdinaryTableComponents.Binding? Binding,OrdinaryTableCommands.IdentityWitness? IdentityWitness,
        VariableTableAbsent? Absent,string Reader,string RawDigest);
    internal sealed record VariableTableClosedDraft(VariableNativeScope Source,VariableTableAbsent Target,OrdinaryTableScopedReview Review,
        OrdinaryTableComponents.Binding Binding,OrdinaryTableCommands.IdentityWitness Identity,OrdinaryTableCommands.Draft Commands,
        CatalogSnapshot ExpectedTarget,string Digest);
    internal sealed record VariableTableApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record VariableTableResult(string State,string Code);
    internal sealed class VariableTableExecutionReview
    {
        private int consumed;
        internal VariableTableExecutionReview(ComparisonReport report,VariableTableClosedDraft draft,VariableTableRead source,VariableTableRead target,VariableTableRead restore,EndpointIdentity restoreEndpoint)
        {
            Report=report;Draft=draft;Source=source;Target=target;Restore=restore;RestoreEndpoint=restoreEndpoint;
            Hash=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_variable_compound_table_native_v1",draft.Digest,SourceReader=source.Reader,TargetReader=target.Reader,RestoreReader=restore.Reader,
                SourceRaw=source.RawDigest,TargetRaw=target.RawDigest,RestoreRaw=restore.RawDigest,restore.Absent,restoreEndpoint}));
        }
        internal ComparisonReport Report{get;}
        internal VariableTableClosedDraft Draft{get;}
        internal VariableTableRead Source{get;}
        internal VariableTableRead Target{get;}
        internal VariableTableRead Restore{get;}
        internal EndpointIdentity RestoreEndpoint{get;}
        internal string Hash{get;}
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL variable compound table native review (redacted)";
    }
    private static void RequireVariable(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact variable ordinary PostgreSQL table native proof required. Recompare.");}
    private static string VariableScopeHash(VariableNativeScope s)=>ModelJson.Hash(ModelJson.Serialize(s));
    private static bool SameVariableScope(VariableNativeScope? a,VariableNativeScope? b)=>a is null&&b is null||a is not null&&b is not null&&VariableScopeHash(a)==VariableScopeHash(b);
    private static string VariableSemanticHash(VariableNativeScope s)
    {
        // Only native node location and physical OIDs differ across the new
        // creation; retain ordered columns, literal AST, exact constraint and
        // index SQL, selected ownership and every normalized dependency edge.
        static string? Tree(string? raw)=>raw is null?null:Regex.Replace(raw,@"(?<= :location )-?\d+","-1",RegexOptions.CultureInvariant);
        return ModelJson.Hash(ModelJson.Serialize(new{Spec=OrdinaryTableContract.Digest(s.Spec),s.Environment.Owner,s.ArrayName,
            Columns=s.Columns.Select(c=>new{c.Key,c.Ordinal,c.Type,c.Nullable,c.IdentityMode,c.DefaultLiteral,DefaultTree=Tree(c.DefaultTree)}),
            Keys=s.Keys.Select(k=>new{k.Name,k.Kind,k.Column,k.NativeSql}),
            Indexes=s.Indexes.Select(i=>new{i.Name,i.Column,i.Unique,i.Primary,Owned=i.OwnerConstraintOid!=0,i.NativeSql}),
            Checks=s.Checks.Select(c=>new{c.Constraint,c.Column,c.Capture.Observation,Tree=Tree(c.Capture.RawTree),c.Capture.Native}),
            Edges=s.Edges.OrderBy(e=>e.Object,StringComparer.Ordinal).ThenBy(e=>e.SubId).ThenBy(e=>e.Referenced,StringComparer.Ordinal).ThenBy(e=>e.ReferencedSubId).ThenBy(e=>e.Kind,StringComparer.Ordinal)}));
    }
    private static OrdinaryTableCommands.IdentityWitness VariableIdentityWitness(VariableNativeScope s)
    {
        var c=s.Spec.Columns.Single(c=>c.Identity is not null);var native=s.Columns.Single(x=>x.Key==c.Key);
        return new(s.TableOid,s.Identity.Oid,c.Key,s.Identity.Sequence,c.Identity!,s.Environment.Owner,
            s.Edges.Count(e=>e==new VariableNativeEdge("sequence",0,"table",c.Ordinal,"i"))==1,
            ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_variable_native_identity_v1",s.Environment,s.TableOid,s.TableFile,s.RowTypeOid,s.ArrayTypeOid,s.Identity,
                AttributeVersion=native.Version,native.Ordinal,s.Edges})));
    }
    private static OrdinaryTableComponents.Binding? BindVariableComponents(VariableNativeScope s,CatalogSnapshot catalog,GlobalDefaultProjectionContract.Observation observation)
    {
        ObjectKey Column(string n)=>new(ObjectKind.Column,s.Table.Schema,n,s.Table.Name);
        var keys=s.Keys.Select(k=>new OrdinaryTableComponents.KeyInput(new(ObjectKind.Constraint,s.Table.Schema,k.Name,s.Table.Name),Column(k.Column),k,s.Indexes.Single(i=>i.Oid==k.BackingIndexOid))).ToImmutableArray();
        var indexes=s.Indexes.Where(i=>i.OwnerConstraintOid==0).Select(i=>new OrdinaryTableComponents.IndexInput(new(ObjectKind.Index,s.Table.Schema,i.Name,s.Table.Name),Column(i.Column),i)).ToImmutableArray();
        return OrdinaryTableComponents.Bind(s.Spec,catalog,s.TableOid,observation,s.Checks,keys,indexes);
    }
    private static async Task<VariableTableAbsent?> ObserveVariableTableAbsence(NpgsqlConnection db,NpgsqlTransaction tx,VariableNativeScope source,CancellationToken ct)
    {
        var absent=await ReadIdentityAbsent(db,tx,source.Table,source.Identity.Sequence,ct);if(absent is null)return null;
        var names=source.Indexes.Select(i=>i.Name).Concat([source.Table.Name,source.Identity.Sequence.Name,source.ArrayName]).Order(StringComparer.Ordinal).ToImmutableArray();
        if(names.Distinct(StringComparer.Ordinal).Count()!=names.Length)return null;
        await using var q=new NpgsqlCommand("""
SELECT NOT EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.oid::bigint=@namespace AND c.relname=ANY(@names))
 AND NOT EXISTS(SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.oid::bigint=@namespace AND t.typname=ANY(@names))
""",db,tx){CommandTimeout=15};
        q.Parameters.AddWithValue("namespace",absent.Environment.NamespaceOid);q.Parameters.AddWithValue("names",names.ToArray());
        return await q.ExecuteScalarAsync(ct) is true?new(absent,names):null;
    }
    private static async Task<string> VariableTableRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,VariableNativeScope? created,CancellationToken ct)
    {
        var relations=created?.RelationIds??[];var types=created?.TypeIds??[];var constraints=created?.ConstraintIds??[];var defaults=created?.DefaultIds??[];
        var sequences=created is null?Array.Empty<long>():new[]{created.Identity.Oid};
        int count=0;long bytes=0;var hashes=new List<string>();
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p WHERE NOT(p.seqrelid::bigint=ANY(@sequences))"))
        {
            var sql=template switch
            {
                "SELECT to_jsonb(a)::text FROM pg_attrdef a"=>"SELECT to_jsonb(a)::text FROM pg_attrdef a WHERE NOT(a.oid::bigint=ANY(@defaults))",
                _ when template.StartsWith("SELECT to_jsonb(d)::text FROM pg_depend d ",StringComparison.Ordinal)
                    =>template[..^1]+" OR (d.classid='pg_attrdef'::regclass AND d.objid::bigint=ANY(@defaults)))",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",relations);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",types);
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",constraints);
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            if(sql.Contains("@defaults",StringComparison.Ordinal))q.Parameters.AddWithValue("defaults",defaults);
            if(sql.Contains("@sequences",StringComparison.Ordinal))q.Parameters.AddWithValue("sequences",sequences);
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireVariable(!r.IsDBNull(0)&&++count<=65536,"pg_variable_table_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireVariable(bytes<=16*1024*1024,"pg_variable_table_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }
    private static async Task<VariableTableRead> ReadVariableTable(NpgsqlConnectionStringBuilder b,ObjectKey table,VariableNativeScope? source,bool present,bool normalizeNew,CancellationToken ct)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireVariable(principal==b.Username,"pg_variable_table_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);var scope=present?await ObserveVariableCompoundTable(db,tx,table,ct):null;
        var absent=present||source is null?null:await ObserveVariableTableAbsence(db,tx,source,ct);
        RequireVariable(present?scope is not null:absent is not null,"pg_variable_table_observation");
        OrdinaryTableComponents.Binding? binding=null;OrdinaryTableCommands.IdentityWitness? identity=null;
        if(present)
        {
            // The normal global literal-projection reader remains strictly
            // read-only. It is not weakened to run in a writer transaction.
            var observed=await ObserveGlobalDefaultProjection(db,tx,ct);
            RequireVariable(observed is not null&&observed.Catalog.Fingerprint==catalog.Fingerprint,"pg_variable_table_default_projection");
            binding=BindVariableComponents(scope!,catalog,observed!.Observation);
            identity=VariableIdentityWitness(scope!);
            RequireVariable(binding is not null&&OrdinaryTableCommands.Projection(scope!.Spec,binding,identity) is not null,"pg_variable_table_component_projection");
        }
        var raw=await VariableTableRawDigest(db,tx,normalizeNew?scope:null,ct);await tx.CommitAsync(ct);return new(catalog,scope,binding,identity,absent,principal!,raw);
    }
    private static bool SameVariableRead(VariableTableRead a,VariableTableRead b)=>a.Reader==b.Reader&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.RawDigest==b.RawDigest&&
        SameVariableScope(a.Scope,b.Scope)&&a.Binding?.Digest==b.Binding?.Digest&&a.IdentityWitness==b.IdentityWitness&&
        (a.Absent is null&&b.Absent is null||a.Absent is not null&&b.Absent is not null&&a.Absent.Identity==b.Absent.Identity&&a.Absent.ReservedNames.SequenceEqual(b.Absent.ReservedNames));
    private static VariableTableClosedDraft? BindVariableTableClosedDraft(ComparisonReport report,VariableTableRead source,VariableTableRead target)
    {
        try
        {
            if(source.Scope is not {} scope||source.Binding is not {} binding||source.IdentityWitness is not {} identity||target.Absent is not {} absent||
                source.Catalog.Fingerprint!=report.SourceFingerprint||target.Catalog.Fingerprint!=report.TargetFingerprint||scope.Environment.Owner!=absent.Identity.Environment.Owner||
                !DistinctIdentityDatabases(scope.Environment.Database,absent.Identity.Environment.Database)||scope.Table!=absent.Identity.Table||scope.Identity.Sequence!=absent.Identity.Sequence||
                scope.ArrayName!=absent.Identity.ArrayName)return null;
            // Preserve the established ordinary-owner and exact pinned type
            // environment boundary of the original compound CREATE, not only
            // the spelling of the schema/table owner.
            var owner=OwnerRole(report.Source,scope.Environment.Owner);
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(owner is null||OwnerRole(report.Target,scope.Environment.Owner)!=owner||src is null||dst is null||
                src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||
                src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8"||src.MaxIdentifierLength!=63||dst.MaxIdentifierLength!=63||
                IndexEvidence(report.Source) is null||IndexEvidence(report.Target) is null)return null;
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[scope.Table.Id],false,false,report.SourceEndpoint,report.TargetEndpoint);
            var review=OrdinaryTableScopeReview.Bind(report,request,scope.Spec);
            var commands=OrdinaryTableCommands.Prepare(scope.Spec,review,binding,identity);
            var expected=OrdinaryTableCommands.ExpectedTarget(report,scope.Spec,review,binding,identity,scope.ArrayName);
            if(commands is null||expected is null)return null;
            return new(scope,absent,review,binding,identity,commands,expected,ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_variable_compound_closed_draft_v1",
                review.ReviewSha256,scope=VariableScopeHash(scope),absent,source.RawDigest,TargetRaw=target.RawDigest,commands.Digest,Expected=expected.Fingerprint})));
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static async Task<bool> VariableInitialAllocator(NpgsqlConnection db,NpgsqlTransaction tx,VariableNativeScope scope,CancellationToken ct)
    {
        await using(var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM ONLY "+Name(scope.Table)+");",db,tx){CommandTimeout=10})
            if(await q.ExecuteScalarAsync(ct) is not true)return false;
        await using var cmd=new NpgsqlCommand("SELECT last_value,is_called FROM "+Name(scope.Identity.Sequence)+";",db,tx){CommandTimeout=10};
        await using var r=await cmd.ExecuteReaderAsync(ct);return await r.ReadAsync(ct)&&r.GetInt64(0)==scope.Identity.Start&&!r.GetBoolean(1)&&!await r.ReadAsync(ct);
    }
    internal static async Task<VariableTableExecutionReview> PrepareVariableTableExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,string tableId,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);
        var se=ClusterEndpoint(s);var te=ClusterEndpoint(t);var re=ClusterEndpoint(r);
        RequireVariable(se==report.SourceEndpoint&&te==report.TargetEndpoint&&se!=te&&re!=se&&re!=te&&tableId.Length<=128,"pg_variable_table_endpoint");
        var key=report.Source.Objects.SingleOrDefault(o=>o.Id==tableId)?.Key;RequireVariable(key is {Kind:ObjectKind.Table,Parent:null},"pg_variable_table_selection");
        var a=await ReadVariableTable(s,key!,null,true,false,ct);var b=await ReadVariableTable(t,key!,a.Scope,false,false,ct);var backup=await ReadVariableTable(r,key!,a.Scope,false,false,ct);
        var d=BindVariableTableClosedDraft(report,a,b);
        RequireVariable(d is not null&&backup.Catalog.Fingerprint==b.Catalog.Fingerprint&&backup.Absent!.Identity.Environment.Database.Cluster!=a.Scope!.Environment.Database.Cluster&&
            backup.Absent.Identity.Environment.Database.Cluster!=b.Absent!.Identity.Environment.Database.Cluster&&backup.Absent.Identity.Environment.Owner==b.Absent.Identity.Environment.Owner&&
            a.Reader!=d.Identity.Owner&&b.Reader!=d.Identity.Owner&&backup.Reader!=d.Identity.Owner,"pg_variable_table_review_or_restore");
        return new(report,d!,a,b,backup,re);
    }
    internal static async Task<VariableTableResult> ExecuteVariableTableNativeAsync(VariableTableExecutionReview review,VariableTableApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,bool rollbackForQualification,CancellationToken ct)
    {
        var d=review.Draft;bool sent=false;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed)return new("rejected","pg_variable_table_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var r=ClusterConnection(restored);var w=ClusterConnection(writer);
            RequireVariable(ClusterEndpoint(s)==review.Report.SourceEndpoint&&ClusterEndpoint(t)==review.Report.TargetEndpoint&&ClusterEndpoint(r)==review.RestoreEndpoint&&
                ClusterEndpoint(w)==ClusterEndpoint(t)&&w.Username==d.Identity.Owner&&w.Username!=s.Username&&w.Username!=t.Username&&w.Username!=r.Username,"pg_variable_table_writer_endpoint");
            var table=d.Source.Table;
            async Task<bool> OtherEndpoints(CancellationToken token)=>SameVariableRead(review.Source,await ReadVariableTable(s,table,null,true,false,token))&&
                SameVariableRead(review.Restore,await ReadVariableTable(r,table,d.Source,false,false,token));
            async Task<bool> OriginalTarget(CancellationToken token)=>SameVariableRead(review.Target,await ReadVariableTable(t,table,d.Source,false,false,token));
            if(!await OtherEndpoints(ct)||!await OriginalTarget(ct))return new("rejected","pg_variable_table_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                var original=await ObserveVariableTableAbsence(db,tx,d.Source,ct);
                RequireVariable(original is not null&&original.Identity==d.Target.Identity&&original.ReservedNames.SequenceEqual(d.Target.ReservedNames)&&
                    await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Identity.Environment,table.Schema,ct)==d.Identity.Owner&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==review.Report.TargetFingerprint&&await VariableTableRawDigest(db,tx,null,ct)==review.Target.RawDigest,
                    "pg_variable_table_writer_before");
                var canonical=BindVariableTableClosedDraft(review.Report,review.Source,review.Target);
                RequireVariable(canonical is not null&&canonical.Digest==d.Digest&&canonical.Commands.Statements.SequenceEqual(d.Commands.Statements)&&
                    await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_variable_table_final_preflight");
                var transaction=await MissingKeyTransaction(db,tx,ct);stage="native";
                foreach(var command in canonical!.Commands.Statements)
                {sent=true;await using var q=new NpgsqlCommand(command,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);}
                stage="postcondition";var created=await ObserveVariableCompoundTable(db,tx,table,ct);
                RequireVariable(created is not null&&created.Environment==d.Target.Identity.Environment&&VariableSemanticHash(created)==VariableSemanticHash(d.Source)&&
                    (await CatalogInTransaction(db,tx,ct)).Fingerprint==d.ExpectedTarget.Fingerprint&&await VariableTableRawDigest(db,tx,created,ct)==review.Target.RawDigest&&
                    await VariableInitialAllocator(db,tx,created,ct)&&await ParameterizedCompoundWriterPrincipal(db,tx,d.Target.Identity.Environment,table.Schema,ct)==d.Identity.Owner&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await OtherEndpoints(ct)&&await OriginalTarget(ct),"pg_variable_table_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireVariable(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_variable_table_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await OtherEndpoints(token))return new("unknown","pg_variable_table_other_readback");
                if(rollbackForQualification)return await OriginalTarget(token)?new("rolled_back","pg_variable_table_rollback_verified"):new("unknown","pg_variable_table_rollback_readback");
                var actual=await ReadVariableTable(t,table,null,true,true,token);
                if(actual.Reader!=review.Target.Reader||actual.Catalog.Fingerprint!=d.ExpectedTarget.Fingerprint||actual.RawDigest!=review.Target.RawDigest||!SameVariableScope(created,actual.Scope)||
                    actual.Scope is null||actual.Binding is null||actual.IdentityWitness is null||OrdinaryTableCommands.Projection(actual.Scope.Spec,actual.Binding,actual.IdentityWitness)!=d.Commands.ProjectionSha256)
                    return new("unknown","pg_variable_table_commit_readback");
                await using var ownerDb=new NpgsqlConnection(w.ConnectionString);await ownerDb.OpenAsync(token);await using var rt=await ownerDb.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);await ClusterExecSetup(ownerDb,rt,true,token);
                var read=await ObserveVariableCompoundTable(ownerDb,rt,table,token);
                var good=await RelatedSchemaPrincipal(ownerDb,rt,false,token)==d.Identity.Owner&&SameVariableScope(created,read)&&await VariableInitialAllocator(ownerDb,rt,read!,token);
                await rt.CommitAsync(token);
                return good?new("committed","pg_variable_table_commit_verified"):new("unknown","pg_variable_table_allocator_readback");
            }
            catch
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_variable_table_completion_unconfirmed:"+stage);
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));if(!await OtherEndpoints(deadline.Token)||!await OriginalTarget(deadline.Token))return new("unknown","pg_variable_table_rollback_readback:"+stage);
                    return sent?new("rolled_back","pg_variable_table_rollback_verified:"+stage):new("rejected","pg_variable_table_preflight:"+stage);}
                catch{return new("unknown","pg_variable_table_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_variable_table_completion_unconfirmed"):new("rejected","pg_variable_table_preflight");}
    }
}
