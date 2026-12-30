using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using DbCompare.PostgreSql;
using Microsoft.Data.SqlClient;
using Npgsql;
using Endpoint=DbCompare.Core.Endpoint;

// A deliberately narrow DDL execution policy. The wider M1 catalogue remains exportable.
sealed record ExpectedDefinition(string Id,string Definition,bool IgnoreOrdinal=false,[property:System.Text.Json.Serialization.JsonIgnore] bool CompareJson=false);
sealed record DdlExecutionSpec(string Sql,ImmutableArray<TableRef> Tables,ImmutableArray<ExpectedDefinition> ExpectedDefinitions,[property:System.Text.Json.Serialization.JsonIgnore] bool RequireUnselectedCatalogUnchanged=false,[property:System.Text.Json.Serialization.JsonIgnore] ImmutableArray<string> ExpectedAddedCoverage=default,string? RequiredDatabasePrincipal=null,[property:System.Text.Json.Serialization.JsonIgnore] ImmutableArray<string> ExpectedRemovedCoverage=default,[property:System.Text.Json.Serialization.JsonIgnore] bool UniqueConstraint=false,[property:System.Text.Json.Serialization.JsonIgnore] bool RequireCoverageUnchanged=false,[property:System.Text.Json.Serialization.JsonIgnore] bool ForeignKeyConstraint=false,[property:System.Text.Json.Serialization.JsonIgnore] bool StandaloneUniqueIndex=false,[property:System.Text.Json.Serialization.JsonIgnore] bool NullabilityChange=false,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SqlServerExistingDefaultExecution? ExistingDefault=null);
static class DdlApply
{
    public static DdlExecutionSpec? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Change)
        {
            var spec=SqlServerExistingDefaultApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,ExistingDefault:spec);
        }
        // A column change is eligible only through its independently verified policy.
        if(plan.Engine==Engine.SqlServer&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Column&&plan.Changes[0].Action==ChangeAction.Change)
        {
            var spec=SqlServerNullabilityApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:true,NullabilityChange:true);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Column&&plan.Changes[0].Action==ChangeAction.Change)
        {
            var spec=PostgreSqlAdapter.PrepareDefaultApply(plan,report);
            if(spec is not null)
                return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner);
            var change=PostgreSqlAdapter.PrepareNullabilityApply(plan,report);
            return change is null?null:new(change.Sql,[new TableRef(change.Table.Schema,change.Table.Name)],
                [new ExpectedDefinition(change.Expected.Id,change.Expected.Definition)],RequireUnselectedCatalogUnchanged:true,
                RequiredDatabasePrincipal:change.RequiredOwner,RequireCoverageUnchanged:true,NullabilityChange:true);
        }
        if(plan.Changes.Length==0||plan.Changes.Any(c=>c.Action!=ChangeAction.Add||c.Risks.Contains(Risk.PossibleDataLoss)))return null;
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.Key.Kind==ObjectKind.View))
        {
            var spec=PostgreSqlAdapter.PrepareViewApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema))
        {
            var spec=PostgreSqlAdapter.PrepareSchemaApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(PostgreSqlAdapter.IsUniqueScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PrepareUniqueApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,UniqueConstraint:true);
        }
        if(PostgreSqlAdapter.IsForeignKeyScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PrepareForeignKeyApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,ForeignKeyConstraint:true);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint))
        {
            var spec=PostgreSqlAdapter.PrepareCheckApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(PostgreSqlAdapter.IsStandaloneUniqueIndexScope(plan,report))
        {
            var spec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.RequiredOwner,ExpectedRemovedCoverage:spec.RemovedCoverage,StandaloneUniqueIndex:true);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Index))
        {
            var spec=PostgreSqlAdapter.PrepareIndexApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[new TableRef(spec.Table.Schema,spec.Table.Name)],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(plan.Engine==Engine.PostgreSql&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Type))
        {
            var spec=PostgreSqlAdapter.PrepareEnumApply(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequiredDatabasePrincipal:spec.RequiredOwner);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema))
        {
            var spec=SqlServerEmptySchemaApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,[],spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray(),
                RequireUnselectedCatalogUnchanged:true,ExpectedAddedCoverage:spec.ExpectedCoverage,RequiredDatabasePrincipal:spec.Owner);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Index))
        {
            var spec=SqlServerSimpleIndexApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),
                spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true,RequireCoverageUnchanged:spec.RequireCoverageUnchanged);
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.View))
        {
            var spec=SqlServerSimpleViewApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),
                spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition)).ToImmutableArray());
        }
        if(plan.Engine==Engine.SqlServer&&plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint))
        {
            var spec=SqlServerSimpleConstraintApply.Prepare(plan,report);
            if(spec is null)return null;
            return new(spec.Sql,spec.Tables.Select(t=>new TableRef(t.Schema,t.Name)).ToImmutableArray(),
                spec.Expected.Select(o=>new ExpectedDefinition(o.Id,o.Definition,CompareJson:true)).ToImmutableArray(),RequireUnselectedCatalogUnchanged:true);
        }
        var newTables=plan.Changes.Where(c=>c.Key.Kind==ObjectKind.Table).Select(c=>new TableRef(c.Key.Schema,c.Key.Name)).ToHashSet();
        var tables=plan.Changes.Where(c=>c.Key.Kind is ObjectKind.Column or ObjectKind.Constraint).Select(c=>new TableRef(c.Key.Schema,c.Key.Parent!)).Where(t=>!newTables.Contains(t)).Distinct().OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Table,StringComparer.Ordinal).ToImmutableArray();
        if(tables.Any(t=>!report.Target.Objects.Any(o=>o.Key.Kind==ObjectKind.Table&&o.Key.Schema==t.Schema&&o.Key.Name==t.Table&&o.Supported)))return null;
        var expected=ImmutableArray.CreateBuilder<ExpectedDefinition>();
        foreach(var c in plan.Changes.Where(c=>c.Key.Kind is ObjectKind.Table or ObjectKind.Schema or ObjectKind.Constraint or ObjectKind.Column))
        {var o=report.Source.Objects.SingleOrDefault(x=>x.Id==c.Id);if(o is null||!o.Supported)return null;expected.Add(new(o.Id,o.Definition,c.Key.Kind==ObjectKind.Column&&!newTables.Contains(new(c.Key.Schema,c.Key.Parent!))));}
        string prefix;
        if(plan.Engine==Engine.SqlServer)
        {
            if(plan.Changes.Any(c=>c.Key.Kind==ObjectKind.Column?c.SelectionGranularity?.StartsWith("Independent typed nullable-column addition",StringComparison.Ordinal)!=true:c.Key.Kind==ObjectKind.Table?c.SelectionGranularity?.StartsWith("Independent typed simple table creation",StringComparison.Ordinal)!=true:true))return null;
            var db="N'"+plan.TargetEndpoint!.Database.Replace("'","''")+"'";
            prefix=(newTables.Count!=0?"-- SQL Server reviewed typed table/column export\n":"-- SQL Server reviewed independent nullable-column export\n")+"SET XACT_ABORT ON;\nIF DB_NAME() <> "+db+" THROW 50000, 'Review target database', 1;\nBEGIN TRANSACTION;\n";
        }
        else
        {
            foreach(var c in plan.Changes)
            {
                var item=report.Source.Objects.SingleOrDefault(o=>o.Id==c.Id);if(item is null||!item.Supported)return null;
                using var j=JsonDocument.Parse(item.Definition);var d=j.RootElement;
                switch(c.Key.Kind)
                {
                    case ObjectKind.Schema: return null;
                    case ObjectKind.Table:
                        if(d.GetProperty("kind").GetString()!="r"||d.GetProperty("persistence").GetString()!="p"||d.GetProperty("partition").GetBoolean()||d.GetProperty("inheritance").GetBoolean()||d.GetProperty("rls").GetBoolean()||d.GetProperty("forceRls").GetBoolean()||d.GetProperty("options").ValueKind!=JsonValueKind.Null||d.GetProperty("tablespace").ValueKind!=JsonValueKind.Null||d.GetProperty("accessMethod").GetString()!="heap")return null;break;
                    case ObjectKind.Column:
                        if(c.Key.Parent is null||d.GetProperty("typeSchema").GetString()!="pg_catalog"||d.GetProperty("notNull").GetBoolean()&&!newTables.Contains(new(c.Key.Schema,c.Key.Parent))||d.GetProperty("default").ValueKind!=JsonValueKind.Null||!string.IsNullOrEmpty(d.GetProperty("identity").GetString())||!string.IsNullOrEmpty(d.GetProperty("generated").GetString())||d.GetProperty("ownedSequence").GetBoolean())return null;break;
                    case ObjectKind.Constraint:
                        if(c.Key.Parent is null||!newTables.Contains(new(c.Key.Schema,c.Key.Parent))||d.GetProperty("type").GetString() is not ("p" or "u")||!d.GetProperty("valid").GetBoolean())return null;break;
                    default:return null;
                }
            }
            prefix=PostgreSqlAdapter.DdlExportHeader;
        }
        const string suffix="COMMIT;\n";
        if(!plan.Script.StartsWith(prefix,StringComparison.Ordinal)||!plan.Script.EndsWith(suffix,StringComparison.Ordinal))return null;
        var sql=plan.Script[prefix.Length..^suffix.Length];if(string.IsNullOrWhiteSpace(sql))return null;
        return new(sql,tables,expected.ToImmutable());
    }
    static bool DefinitionMatches(ExpectedDefinition expected,CatalogObject actual)
    {
        if(expected.Id!=actual.Id)return false;
        if(!expected.IgnoreOrdinal&&!expected.CompareJson)return expected.Definition==actual.Definition;
        var a=JsonNode.Parse(expected.Definition)?.AsObject();var b=JsonNode.Parse(actual.Definition)?.AsObject();if(a is null||b is null)return false;
        if(expected.IgnoreOrdinal){a.Remove("ordinal");a.Remove("position");b.Remove("ordinal");b.Remove("position");}return JsonNode.DeepEquals(a,b);
    }
    static async Task<CatalogSnapshot> Catalog(DataSession s,CancellationToken token)=>s.Engine==Engine.SqlServer?await SqlServerAdapter.CatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token):await PostgreSqlAdapter.CatalogInTransaction((NpgsqlConnection)s.Connection,(NpgsqlTransaction)s.Transaction,token);
    // Boundary checks supplement the earlier checks, not the exclusive-maintenance
    // requirement. PostgreSQL's writer keeps a SERIALIZABLE snapshot, so catalog
    // reads within it are not current. A new read-only authenticated session is
    // necessary at EACH boundary, bound to the reviewed physical destination
    // and both writer principals. Never lock system catalogs or elevate roles.
    // The SQL Server writer can observe current trigger metadata in its own
    // transaction; avoid another connection which could contend with its DDL.
    static async Task CheckCurrentDdlTriggerSafety(DataSession writerSession,Endpoint writer,PhysicalDatabase source,PhysicalDatabase target,string principal,string effectivePrincipal,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var checkToken=deadline.Token;
        async Task Check(DataSession observation)
        {
            if(observation.Identity!=writerSession.Identity)throw new PlanBlockedException("destination_identity","Trigger observation did not identify the reviewed destination connection");
            DatabaseGuard.Check(source,target,await observation.ActualIdentity(checkToken));
            if(await observation.ActualPrincipal(checkToken)!=principal||await observation.ActualDatabasePrincipal(checkToken)!=effectivePrincipal)
                throw new PlanBlockedException("principal_changed","Trigger observation did not identify the reviewed writer login and effective user");
            await observation.CheckDdlTriggerSafety(checkToken);
            checkToken.ThrowIfCancellationRequested();
        }
        try
        {
            if(writerSession.Engine==Engine.PostgreSql)
            {
                // Pooling is disabled by Open; this read-only session neither
                // shares the writer's old snapshot nor sees its uncommitted DDL.
                await using var observation=await DataSession.Open(writer,true,checkToken);
                await Check(observation);
            }
            else await Check(writerSession);
            checkToken.ThrowIfCancellationRequested();
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        {
            // A wait, timeout, or inability to establish fresh metadata is
            // never successful observation. Execute's sent/commit flags
            // retain the established rejection/rollback/unknown semantics.
            throw new PlanBlockedException("ddl_trigger_observation_timeout","Current DDL trigger safety could not be established within the observation deadline");
        }
    }
    public static async Task<ApplyOutcome> Execute(Endpoint source,Endpoint target,Endpoint writer,IDdlAdapter adapter,ExportPlan plan,DdlExecutionSpec spec,PhysicalDatabase reviewedSource,PhysicalDatabase reviewedTarget,CancellationToken token)
    {
        var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
        var fresh=await ApplyPreflight.Read(()=>adapter.ExportAsync(source,target,request,token));if(fresh.PlanSha256!=plan.PlanSha256)throw new PlanBlockedException("stale_plan","Revalidated DDL plan differs from reviewed plan");
        var sa=await ApplyPreflight.Read(()=>DatabaseGuard.Read(source,token));var tb=await ApplyPreflight.Read(()=>DatabaseGuard.Read(target,token));if(sa!=reviewedSource||tb!=reviewedTarget)throw new PlanBlockedException("endpoint_changed","Actual source/destination changed since review");
        DatabaseGuard.Check(sa,tb,await ApplyPreflight.Read(()=>DatabaseGuard.Read(writer,token)));var principal=await ApplyPreflight.Read(()=>DatabaseGuard.CheckWriterPrincipal(source,target,writer,token));await using var session=await ApplyPreflight.Read(()=>DataSession.Open(writer,true,token,write:true));
        if(session.Identity!=plan.TargetEndpoint)throw new PlanBlockedException("destination_identity","Writer endpoint must match reviewed destination");
        bool sent=false,commitStarted=false;string stage="locks";
        try {
            // Establish the actual physical destination and principal before
            // taking exclusive table locks, not only before executing DDL.
            await session.PrepareWrite(token);
            DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
            if(await session.ActualPrincipal(token)!=principal)throw new PlanBlockedException("principal_changed","Writer login changed before execution");
            // Verify the actual writer sees all database and server trigger
            // metadata, then reject enabled triggers before executing DDL.
            await session.CheckDdlTriggerSafety(token);
            var effectivePrincipal=await session.ActualDatabasePrincipal(token);
            if(string.IsNullOrWhiteSpace(effectivePrincipal))throw new PlanBlockedException("principal_unavailable","Cannot establish effective database user");
            // Preserve SQL Server database-user ownership, and additionally
            // require the PostgreSQL session login to equal its effective
            // owner. Neither path switches roles or grants privileges.
            if(spec.RequiredDatabasePrincipal is { } owner&&(effectivePrincipal!=owner||session.Engine==Engine.PostgreSql&&principal!=owner))
                throw new PlanBlockedException(session.Engine==Engine.PostgreSql?(plan.Changes.All(c=>c.Key.Kind==ObjectKind.Index)?"index_owner":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Schema)?"schema_owner":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?(spec.UniqueConstraint?"unique_owner":spec.ForeignKeyConstraint?"fk_owner":"check_owner"):plan.Changes.All(c=>c.Key.Kind==ObjectKind.Column)?(spec.NullabilityChange?"nullability_owner":"default_owner"):plan.Changes.Any(c=>c.Key.Kind==ObjectKind.View)?"view_owner":"enum_owner"):"schema_owner",session.Engine==Engine.PostgreSql?"The distinct destination writer and effective principal must be the reviewed object owner":"Existing writer must already be the observed schema owner");
            if(spec.ExistingDefault is { } defaultWriter)await defaultWriter.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            foreach(var t in spec.Tables)await session.LockTable(t,token);
            if(spec.Tables.Length!=0)
            {
                DatabaseGuard.Check(sa,tb,await session.ActualIdentity(token));
                if(await session.ActualPrincipal(token)!=principal||spec.RequiredDatabasePrincipal is { } lockedOwner&&await session.ActualDatabasePrincipal(token)!=lockedOwner)
                    throw new PlanBlockedException("principal_changed","Writer identity changed while acquiring locks");
                await session.CheckDdlTriggerSafety(token);
            }
            stage="catalog_pre";var current=await Catalog(session,token);if(current.Fingerprint!=plan.TargetFingerprint)throw new PlanBlockedException("stale_catalog","Destination catalog changed inside write transaction");
            stage="source_pre";await using(var read=await DataSession.Open(source,true,token))
            {
                if(await read.ActualIdentity(token)!=sa||(await Catalog(read,token)).Fingerprint!=plan.SourceFingerprint)throw new PlanBlockedException("stale_source","Source catalog changed before apply");
                if(spec.ExistingDefault is { } replacement)
                {
                    stage="default_pre";
                    await replacement.CheckWriter((SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    await replacement.VerifyBefore((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
                    if(spec.Sql!=replacement.Sql||replacement.SqlSha256!=ModelJson.Hash(spec.Sql))throw new PlanBlockedException("default_review","Approved DEFAULT command pair differs from the review");
                }
            }
            stage="ddl_trigger_pre";await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token);
            stage="ddl_body";token.ThrowIfCancellationRequested();sent=true;await session.ExecuteApproved(spec.Sql,[],token);
            stage="catalog_post";var after=await Catalog(session,token);if(plan.Included.Any(id=>!after.Objects.Any(o=>o.Id==id))||spec.ExpectedDefinitions.Any(e=>!after.Objects.Any(o=>DefinitionMatches(e,o))))throw new PlanBlockedException("postcondition","Selected object missing or reviewed definition differs after DDL");
            if(spec.RequireUnselectedCatalogUnchanged)
            {
                var allowed=spec.ExpectedDefinitions.Select(e=>e.Id).ToHashSet(StringComparer.Ordinal);
                var beforeById=current.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var afterById=after.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
                if(beforeById.Values.Where(o=>!allowed.Contains(o.Id)).Any(o=>!afterById.TryGetValue(o.Id,out var actual)||
                    o.Definition!=actual.Definition||o.Supported!=actual.Supported||o.UnsupportedReason!=actual.UnsupportedReason||!o.Dependencies.SequenceEqual(actual.Dependencies))||
                    afterById.Keys.Any(id=>!beforeById.ContainsKey(id)&&!allowed.Contains(id)))
                    throw new PlanBlockedException("unselected_postcondition","Unselected catalog object changed during reviewed DDL");
            }
            if(spec.RequireCoverageUnchanged&&!current.CoverageLimits.ToHashSet(StringComparer.Ordinal).SetEquals(after.CoverageLimits))
                throw new PlanBlockedException(spec.ExistingDefault is not null?"default_postcondition":spec.NullabilityChange?"nullability_postcondition":"index_postcondition",
                    spec.ExistingDefault is not null?"Reviewed DEFAULT or unselected catalog coverage changed":spec.NullabilityChange?"Reviewed column dependencies or unselected catalog coverage changed":"Reviewed independent index dependency evidence or unselected catalog coverage changed");
            if(!spec.ExpectedAddedCoverage.IsDefaultOrEmpty||!spec.ExpectedRemovedCoverage.IsDefaultOrEmpty)
            {
                var removed=spec.ExpectedRemovedCoverage.IsDefaultOrEmpty?ImmutableArray<string>.Empty:spec.ExpectedRemovedCoverage;
                var added=spec.ExpectedAddedCoverage.IsDefaultOrEmpty?ImmutableArray<string>.Empty:spec.ExpectedAddedCoverage;
                var beforeCoverage=current.CoverageLimits.ToHashSet(StringComparer.Ordinal);
                var directView=plan.Engine==Engine.PostgreSql&&plan.Changes.Any(c=>c.Key.Kind==ObjectKind.View);
                var independentUnique=spec.UniqueConstraint&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Add;
                var independentFk=spec.ForeignKeyConstraint&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Constraint&&plan.Changes[0].Action==ChangeAction.Add;
                var independentUniqueIndex=spec.StandaloneUniqueIndex&&plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&plan.Changes[0].Key.Kind==ObjectKind.Index&&plan.Changes[0].Action==ChangeAction.Add;
                if((removed.Length!=0&&!directView&&!independentUnique&&!independentFk&&!independentUniqueIndex)||removed.Any(e=>!beforeCoverage.Contains(e))||
                    !beforeCoverage.Except(removed,StringComparer.Ordinal).Concat(added).ToHashSet(StringComparer.Ordinal).SetEquals(after.CoverageLimits))
                    throw new PlanBlockedException(directView?"view_postcondition":independentUnique?"unique_postcondition":independentFk?"fk_postcondition":independentUniqueIndex?"unique_index_postcondition":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?"check_postcondition":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Column)?"default_postcondition":"schema_postcondition",
                        directView?"Reviewed view, implicit type/array or dependency evidence changed":independentUnique?"Reviewed UNIQUE, backing index or dependency evidence changed":independentFk?"Reviewed NO ACTION FK, referenced key or internal RI dependency evidence changed":independentUniqueIndex?"Reviewed standalone UNIQUE index or dependency evidence changed":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?"Reviewed CHECK metadata or unselected catalog evidence changed":plan.Changes.All(c=>c.Key.Kind==ObjectKind.Column)?"Reviewed DEFAULT metadata or unselected catalog evidence changed":"Reviewed namespace is not empty or unselected catalog evidence changed");
            }
            if(spec.ExistingDefault is { } appliedDefault)
            {
                stage="default_post";
                await using var read=await DataSession.Open(source,true,token);
                if(await read.ActualIdentity(token)!=sa)throw new PlanBlockedException("stale_source","Source identity changed before commit");
                await appliedDefault.VerifyAfter((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)session.Connection,(SqlTransaction)session.Transaction,token);
            }
            stage="ddl_trigger_post";await CheckCurrentDdlTriggerSafety(session,writer,sa,tb,principal,effectivePrincipal,token);
            token.ThrowIfCancellationRequested();commitStarted=true;await session.Commit(CancellationToken.None);return new("committed",plan.Included.Length,"ok","Committed. Recompare the destination to verify the result.");
        }catch(Exception ex){var code=ex is SqlException se?"sql_"+se.Number:ex is PostgresException pg?"pg_"+pg.SqlState:ex is PlanBlockedException pbx?pbx.Code:ex is OperationCanceledException?"cancelled":ex.GetType().Name;code=stage+":"+code;if(commitStarted)return new("unknown",0,"commit_unknown","Commit acknowledgement unavailable. Do not retry; inspect destination and recompare.");try{await session.Rollback(CancellationToken.None);}catch{return new(sent?"unknown":"rejected",0,"rollback_unconfirmed:"+code,"Rollback acknowledgement unavailable; inspect destination before retrying.");}return new(sent?"rolled_back":"rejected",0,code,"Transaction rolled back. Recompare before another attempt.");}
    }
}
