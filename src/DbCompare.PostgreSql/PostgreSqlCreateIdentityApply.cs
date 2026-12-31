using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Draft route is wired but remains fail-closed. No raw client SQL, no
    // environment flag, no promotion of other comparison categories.
    internal const string IdentityCreateGranularity="Independent new PostgreSQL identity table (atomic table, column and owned sequence)";
    private static readonly ConditionalWeakTable<ComparisonReport,IdentityCreateReview> IdentityReviews=new();
    internal static IdentityCreateReview? BindIdentityCreateReview(ComparisonReport report,IdentityScope? source,IdentityAbsent? target)
    {
        if(source is null||target is null||report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
           report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
           source.Environment.Owner!=target.Environment.Owner||source.Environment.NamespaceOid<=0||target.Environment.NamespaceOid<=0||
           !DistinctIdentityDatabases(source.Environment.Database,target.Environment.Database))return null;
        try
        {
            var o=source.Identity;
            var draft=PrepareIdentityDraft(o,true);
            if(draft is null||source.Environment.Owner!=draft.Owner||draft.Table!=target.Table||draft.Sequence!=target.Sequence||source.ArrayName!=target.ArrayName||
               source.ArrayName!="_"+draft.Table.Name||source.ArrayName==draft.Sequence.Name||source.RowTypeOid<=0||source.ArrayTypeOid<=0||
               source.ArrayTypeOid==source.RowTypeOid||!ValidIdentityName(source.ArrayName))return null;
            var schema=new ObjectKey(ObjectKind.Schema,draft.Table.Schema,draft.Table.Schema);
            var schemaPermission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Schema:"+schema.Name);
            var tablePermission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Table:"+draft.Table.Name);
            var sequencePermission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Sequence:"+draft.Sequence.Name);
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(schema.Id,out var aschema)||!b.TryGetValue(schema.Id,out var bschema)||!aschema.Supported||!bschema.Supported||aschema.Definition!=bschema.Definition||
                !a.TryGetValue(schemaPermission.Id,out var sap)||!b.TryGetValue(schemaPermission.Id,out var tap)||sap.Definition!=tap.Definition||
                Parse<PermissionDef>(sap.Definition)!=new PermissionDef("Schema",draft.Owner,null))return null;
            var sourceOwner=OwnerRole(report.Source,draft.Owner);var targetOwner=OwnerRole(report.Target,draft.Owner);
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(sourceOwner is null||targetOwner is null||sourceOwner!=targetOwner||src is null||dst is null||
                src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||
                src.MaxIdentifierLength!=63||dst.MaxIdentifierLength!=63)return null;
            if(!a.TryGetValue(draft.Table.Id,out var table)||!table.Supported||!a.TryGetValue(draft.Column.Id,out var column)||!a.TryGetValue(draft.Sequence.Id,out var sequence)||
               !a.TryGetValue(tablePermission.Id,out var tperm)||!a.TryGetValue(sequencePermission.Id,out var sperm)||
               new[]{table,column,sequence,tperm,sperm}.Any(x=>b.ContainsKey(x.Id)))return null;
            if(Parse<TableDef>(table.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
               Parse<ColumnDef>(column.Definition)!=new ColumnDef(1,"integer","pg_catalog",true,null,o.Mode,"",null,null,false,"p","p","",-1,null,true,0)||
               Parse<SequenceDef>(sequence.Definition)!=new SequenceDef("integer",1,1,1,2147483647,1,false,true)||
               Parse<PermissionDef>(tperm.Definition)!=new PermissionDef("Table",draft.Owner,null)||Parse<PermissionDef>(sperm.Definition)!=new PermissionDef("Sequence",draft.Owner,null))return null;
            if(!table.Dependencies.SequenceEqual([schema.Id])||!column.Dependencies.SequenceEqual([table.Id])||!sequence.Dependencies.SequenceEqual([schema.Id])||
               !tperm.Dependencies.SequenceEqual([table.Id])||!sperm.Dependencies.SequenceEqual([sequence.Id]))return null;
            var selected=new[]{table,column,sequence,tperm,sperm};var ids=selected.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            if(a.Values.Any(x=>!ids.Contains(x.Id)&&(x.Key.Schema==schema.Schema&&x.Key.Parent==draft.Table.Name||x.Dependencies.Any(ids.Contains)))||
               b.Values.Any(x=>x.Key.Schema==schema.Schema&&(x.Key.Parent==draft.Table.Name||x.Key.Name==draft.Table.Name||x.Key.Name==draft.Sequence.Name||x.Key.Name==source.ArrayName)))return null;
            var sourceNames=NamespaceOf(report.Source);var targetNames=NamespaceOf(report.Target);var sourceRelations=RelationNames(report.Source);var targetRelations=RelationNames(report.Target);
            var rowType=new TypeNamespaceName(schema.Schema,draft.Table.Name);var arrayType=new TypeNamespaceName(schema.Schema,source.ArrayName);
            var tableRel=new RelationNamespaceName(schema.Schema,draft.Table.Name,"r");var sequenceRel=new RelationNamespaceName(schema.Schema,draft.Sequence.Name,"S");
            if(sourceNames is null||targetNames is null||sourceRelations is null||targetRelations is null||
                !sourceNames.Names.Contains(rowType)||!sourceNames.Names.Contains(arrayType)||sourceNames.Names.Contains(new(schema.Schema,draft.Sequence.Name))||
                !sourceRelations.Names.Contains(tableRel)||!sourceRelations.Names.Contains(sequenceRel)||
                targetNames.Names.Any(x=>x.Schema==schema.Schema&&(x.Name==draft.Table.Name||x.Name==draft.Sequence.Name||x.Name==source.ArrayName))||
                targetRelations.Names.Any(x=>x.Schema==schema.Schema&&(x.Name==draft.Table.Name||x.Name==draft.Sequence.Name||x.Name==source.ArrayName)))return null;
            // These are the only catalog coverage markers that a new ordinary
            // identity heap may introduce. No broad source coverage copying.
            var expectedAdded=new[]{CheckTableEvidence(draft.Table),ViewBaseEvidence(draft.Table),UniqueTableEvidence(draft.Table)};
            if(expectedAdded.Any(x=>!report.Source.CoverageLimits.Contains(x,StringComparer.Ordinal)||report.Target.CoverageLimits.Contains(x,StringComparer.Ordinal)))return null;
            if(!new[]{CheckEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence}.All(e=>report.Source.CoverageLimits.Contains(e,StringComparer.Ordinal)&&report.Target.CoverageLimits.Contains(e,StringComparer.Ordinal)))return null;
            var expectedTypes=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(new TypeNamespaceDef(OrderNamespace(targetNames.Names.Add(rowType).Add(arrayType))))};
            var expectedRelations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(new RelationNamespaceDef(true,OrderRelationNamespace(targetRelations.Names.Add(tableRel).Add(sequenceRel))))};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,b.Values.Where(x=>x.Id!=expectedTypes.Id&&x.Id!=expectedRelations.Id).Concat(selected).Append(expectedTypes).Append(expectedRelations),
                report.Target.CoverageLimits.Where(x=>x!=EmptySchemaEvidence(schema.Id)).Concat(expectedAdded));
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=2,report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,source,target,draft,Expected=expected.Fingerprint}));
            return new(source,target,draft,report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,expected,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException){return null;}
    }

    private static async Task<IdentityCreateReview?> CaptureIdentityCreateReview(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        var tables=report.Differences.Where(d=>d.Key.Kind==ObjectKind.Table&&d.Action==ChangeAction.Add&&!d.ExportSupported).Select(d=>d.Key).Where(k=>report.Source.Objects.Any(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Parent==k.Name&&x.Key.Schema==k.Schema&&Parse<ColumnDef>(x.Definition).Identity is "a" or "d")).Take(2).ToArray();
        if(tables.Length!=1)return null;
        try
        {
            await using var a=new NpgsqlConnection(SecretConnection(source));await a.OpenAsync(token);await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var b=new NpgsqlConnection(SecretConnection(target));await b.OpenAsync(token);await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            foreach(var (db,tx) in new[]{(a,at),(b,bt)})await using(var q=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))await q.ExecuteNonQueryAsync(token);
            var ac=await CatalogInTransaction(a,at,token);var bc=await CatalogInTransaction(b,bt,token);
            if(ac.Fingerprint!=report.SourceFingerprint||bc.Fingerprint!=report.TargetFingerprint)return null;
            var scope=await ReadIdentityScope(a,at,tables[0],token);if(scope is null)return null;
            var absent=await ReadIdentityAbsent(b,bt,tables[0],scope.Identity.Sequence,token);
            var review=BindIdentityCreateReview(report,scope,absent);
            await at.CommitAsync(token);await bt.CommitAsync(token);return review;
        }
        catch(PostgresException){return null;}
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static async Task<ComparisonReport> ReviewIdentityCreate(ComparisonReport report,Endpoint source,Endpoint target,CancellationToken token)
    {
        if(!IdentityCreateNativeGatePassed)return report;
        var review=await CaptureIdentityCreateReview(report,source,target,token);if(review is null)return report;
        var p=review.Draft;
        var d=report.Differences.SingleOrDefault(x=>x.Id==p.Table.Id);
        if(d is not {Action:ChangeAction.Add,ExportSupported:false})return report;
        var candidate=report with{Differences=report.Differences.Select(x=>x.Id==p.Table.Id?x with{
            ExportSupported=true,UnsupportedReason=null,SourceDefinition=IdentityReviewArtifact(review),Dependencies=[],Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=IdentityCreateGranularity,
            Components=[new("Column",p.Column.DisplayName,"Add",false,1),new("Sequence",p.Sequence.DisplayName,"Add",false,1)]}:x).ToImmutableArray()};
        IdentityReviews.Add(candidate,review);return candidate;
    }
    private static string IdentityReviewArtifact(IdentityCreateReview review)=>
        "-- PostgreSQL application-only review (not an executable export); evidence SHA-256: "+review.Digest+"\n"+
        "BEGIN;\nDO LANGUAGE plpgsql $bluegate$ BEGIN RAISE EXCEPTION 'Use approved Bluegate transaction only'; END; $bluegate$;\n"+review.Draft.Sql+"\nCOMMIT;\n";
    private static ExportPlan? PlanIdentityCreate(ComparisonReport report,SelectionRequest selection,ImmutableArray<string> included)
    {
        if(!IdentityCreateNativeGatePassed||!IdentityReviews.TryGetValue(report,out var review)||!included.Contains(review.Draft.Table.Id))return null;
        if(included.Length!=1||selection.ObjectIds.Length!=1||selection.ObjectIds[0]!=review.Draft.Table.Id||selection.AllowDestructive)throw new PlanBlockedException("pg_identity_create_selection","Review a single new identity table and its implicit objects separately.");
        return Planning.CreatePlan(report,selection,included,IdentityReviewArtifact(review),["Application-only SQL. Creates a new empty PostgreSQL identity table with fixed allocator configuration. Source rows and live counter are not read or copied.","Requires the separate existing ordinary owner and exact namespace, complete dependencies, no custom grants or triggers, and a verified backup/exclusive maintenance window."]);
    }
    public static bool IsIdentityCreateScope(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql)return false;
        return plan.Changes.Any(c=>c.SelectionGranularity==IdentityCreateGranularity||c.Key.Kind==ObjectKind.Table&&c.Action==ChangeAction.Add&&
            report.Source.Objects.Any(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Schema==c.Key.Schema&&x.Key.Parent==c.Key.Name&&Parse<ColumnDef>(x.Definition).Identity is "a" or "d"));
    }
    public static PostgreSqlIdentityCreateExecution? PrepareIdentityCreateApply(ExportPlan plan,ComparisonReport report)
    {
        if(!IdentityCreateNativeGatePassed||!IdentityReviews.TryGetValue(report,out var review)||plan.Engine!=Engine.PostgreSql||plan.Included.Length!=1||plan.Changes.Length!=1||plan.Changes[0].Key!=review.Draft.Table||!plan.AddedDependencies.IsEmpty)return null;
        try
        {
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            Planning.ValidateFingerprints(report,request);
            var fresh=PlanIdentityCreate(report,request,plan.Included);
            return fresh is not null&&fresh.PlanSha256==plan.PlanSha256?new(review):null;
        }
        catch(PlanBlockedException){return null;}
    }
}

public sealed class PostgreSqlIdentityCreateExecution
{
    private readonly PostgreSqlAdapter.IdentityCreateReview review;
    internal PostgreSqlIdentityCreateExecution(PostgreSqlAdapter.IdentityCreateReview review)=>this.review=review;
    [JsonIgnore] public string Sql=>review.Draft.Sql;
    [JsonIgnore] public string RequiredOwner=>review.Draft.Owner;
    [JsonIgnore] public ObjectKey Table=>review.Draft.Table;
    public string EvidenceSha256=>review.Digest;
    public string SqlSha256=>ModelJson.Hash(Sql);
    private static string Q(string value)=>"\""+value.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";
    private static string Name(ObjectKey k)=>Q(k.Schema)+"."+Q(k.Name);
    private void ValidateWriter(NpgsqlConnection db,NpgsqlTransaction tx)
    {
        if(!PostgreSqlAdapter.IdentityCreateNativeGatePassed||!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("pg_identity_create_gate","PostgreSQL identity CREATE is not validated or lacks the approved serializable writer.");
    }
    private async Task RequireOwner(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT session_user=current_user AND current_user=@owner AND has_schema_privilege(@schema,'CREATE') AND has_schema_privilege(@schema,'USAGE')",db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("owner",RequiredOwner);q.Parameters.AddWithValue("schema",Table.Schema);
        if(await q.ExecuteScalarAsync(token) is not true)throw new PlanBlockedException("pg_identity_create_owner","Existing authenticated destination owner with CREATE and USAGE is required; no grants are made.");
    }
    public async Task VerifyBefore(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CancellationToken token)
    {
        ValidateWriter(writer,writerTx);await RequireOwner(writer,writerTx,token);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("pg_identity_create_identity","Distinct active source and writer observations required.");
        var a=await PostgreSqlAdapter.ReadIdentityScope(source,sourceTx,Table,token);var b=await PostgreSqlAdapter.ReadIdentityAbsent(writer,writerTx,Table,review.Draft.Sequence,token);
        if(a!=review.Source||b!=review.Target)throw new PlanBlockedException("pg_identity_create_stale","Reviewed table, owned sequence, schema, dependency or namespace evidence changed.");
    }
    public async Task VerifyAfter(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CatalogSnapshot after,CancellationToken token)
    {
        ValidateWriter(writer,writerTx);await RequireOwner(writer,writerTx,token);
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer)||after.Fingerprint!=review.ExpectedTarget.Fingerprint)
            throw new PlanBlockedException("pg_identity_create_catalog","Selected and unselected target catalog differ from the reviewed post-state.");
        if((await PostgreSqlAdapter.CatalogInTransaction(source,sourceTx,token)).Fingerprint!=review.SourceFingerprint)throw new PlanBlockedException("pg_identity_create_source","Source catalog changed before commit.");
        var a=await PostgreSqlAdapter.ReadIdentityScope(source,sourceTx,Table,token);var b=await PostgreSqlAdapter.ReadIdentityScope(writer,writerTx,Table,token);
        if(a!=review.Source||b is null||b.Environment!=review.Target.Environment||b.ArrayName!=review.Target.ArrayName||
           PostgreSqlAdapter.PrepareIdentityDraft(b.Identity,true)!=review.Draft)
            throw new PlanBlockedException("pg_identity_create_postcondition","Fresh table identity and owned allocator association/configuration could not be proven.");
        // Read only destination initial allocator state. No source allocator
        // values, nextval, setval or reseed. An uncalled allocator is mandatory.
        await using(var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM "+Name(Table)+");",writer,writerTx){CommandTimeout=30})
            if(await q.ExecuteScalarAsync(token) is not true)throw new PlanBlockedException("pg_identity_create_rows","New table must be empty.");
        await using(var q=new NpgsqlCommand("SELECT last_value,is_called FROM "+Name(review.Draft.Sequence)+";",writer,writerTx){CommandTimeout=30})
        await using(var r=await q.ExecuteReaderAsync(token))
            if(!await r.ReadAsync(token)||r.GetInt64(0)!=1||r.GetBoolean(1)||await r.ReadAsync(token))throw new PlanBlockedException("pg_identity_create_allocator","New allocator must start at 1 and be uncalled.");
    }
}
