using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Independently qualified native route for an entire new variable ordinary table.
// Does not inherit the old fixed compound or composed-schema writer gates.
internal static class SqlServerVariableTableCreate
{
    // Independent SQL Server 2022 native 3/5-column rollback+commit
    // qualification: 12 driver +24 independent checks, receipt SHA256
    // 1b4394cd1912310f8d7de757d5e27d52503dcd5784179fa0fa4c104cd3fe2252.
    // Every individual public application still requires fresh native review,
    // exact server-held plan and physical pre/post/commit verification.
    internal static bool NativeGatePassed=>true;
    internal const string DraftLabel="Ordinary variable integer table with IDENTITY, named constraints and independent indexes (fresh native execution review required)";
    internal const string ApplyLabel="Independently reviewed variable SQL Server ordinary integer table creation";
    private static readonly ConditionalWeakTable<ExportPlan,Scope> Drafts=new();
    private static readonly ConditionalWeakTable<ExportPlan,Review> Qualified=new();
    internal sealed record Candidate(SqlServerNewTableComponentContract.Composition Composition,string Collation);
    internal sealed record Scope(ExportPlan Plan,Candidate Candidate,OrdinaryTableScopedReview Structural,SqlServerOrdinaryTableCommands.Plan Commands,
        CatalogSnapshot Source,CatalogSnapshot Before,CatalogSnapshot After,DropObservation SourcePhysical,DropObservation TargetPhysical)
    {
        internal ObjectKey Table=>Candidate.Composition.Spec.Table;
        internal OrdinaryTableSpec Spec=>Candidate.Composition.Spec;
        internal ImmutableArray<CatalogObject> Expected=>Candidate.Composition.Observed;
        internal string Sql=>string.Join("\n",Commands.Commands.Select(c=>c.Sql));
    }
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool I(JsonNode? n,string key,int expected)=>n?[key] is JsonValue v&&v.TryGetValue<int>(out var x)&&x==expected;
    private static bool B(JsonNode? n,string key,bool expected)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==expected;
    private static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string L(string n)=>"N'"+n.Replace("'","''",StringComparison.Ordinal)+"'";
    private static OrdinaryIntegerType? Type(string? n)=>n switch
    {"tinyint"=>OrdinaryIntegerType.TinyInt,"smallint"=>OrdinaryIntegerType.SmallInt,"int"=>OrdinaryIntegerType.Int,"bigint"=>OrdinaryIntegerType.BigInt,_=>null};
    private static string Type(OrdinaryIntegerType n)=>n switch
    {OrdinaryIntegerType.TinyInt=>"tinyint",OrdinaryIntegerType.SmallInt=>"smallint",OrdinaryIntegerType.Int=>"int",OrdinaryIntegerType.BigInt=>"bigint",_=>""};
    internal static Scope? For(ExportPlan plan)=>Drafts.TryGetValue(plan,out var scope)?scope:null;
    internal static bool IsScope(ExportPlan plan)=>For(plan) is not null||plan.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);

    private static bool Permissions(CatalogSnapshot snapshot,string schema,HashSet<string> names)
    {
        var p=snapshot.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        if(p is null||JsonNode.Parse(p.Definition) is not JsonArray rows)return false;
        foreach(var r in rows)
        {
            if(S(r,"class_desc") is not {} cls)return false;
            if(cls=="SCHEMA"&&(S(r,"objectName") is not {} s||s.Equals(schema,StringComparison.OrdinalIgnoreCase)))return false;
            if(cls=="OBJECT_OR_COLUMN"&&(S(r,"objectSchema") is not {} sc||S(r,"objectName") is not {} n||
                sc.Equals(schema,StringComparison.OrdinalIgnoreCase)&&names.Contains(n)))return false;
        }
        return true;
    }
    internal static Candidate? Describe(CatalogSnapshot source,CatalogSnapshot target,CatalogObject table,DropObservation? a,DropObservation? b)
    {
        try
        {
            if(table.Key is not {Kind:ObjectKind.Table,Schema:"dbo",Parent:null} key||!table.Supported||!table.Dependencies.IsEmpty||
                source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||a is not {DdlSafe:true,Identity:not null}||b is not {DdlSafe:true,Identity:not null}||
                !SqlServerDropExport.Distinct(a.Identity,b.Identity)||target.Objects.Any(o=>o.Id==key.Id)||b.Objects.ContainsKey(key.Id)||
                !a.Objects.TryGetValue(key.Id,out var physical)||physical.Type!="U"||physical.ObjectId<=0||physical.SchemaId<=0)return null;
            var coverage=SqlServerSimpleIndexApply.UniqueTableEvidence(key);
            if(!new[]{source,target}.All(c=>c.CoverageLimits.Contains("SQL Server catalog major version: 16")&&c.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence))||
                !source.CoverageLimits.Contains(coverage)||target.CoverageLimits.Contains(coverage))return null;
            var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
            var ls=source.Objects.SingleOrDefault(o=>o.Key==schema);var rs=target.Objects.SingleOrDefault(o=>o.Key==schema);
            if(ls is null||rs is null||ls.Definition!=rs.Definition||!SqlServerNullabilityExport.DboSchema(ls)||!SqlServerNullabilityExport.DboSchema(rs))return null;
            string ca=source.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            string cb=target.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            if(ca!=cb||JsonNode.Parse(ca[SqlServerExtendedTableExport.ContextPrefix.Length..]) is not JsonObject context||
                !I(context,"compatibilityLevel",160)||!I(context,"serverDefaultFillFactor",0)||S(context,"defaultTableFilegroup")!="PRIMARY"||
                S(context,"databaseCollation") is not {Length:>0} collation)return null;
            if(JsonNode.Parse(table.Definition) is not JsonObject root||S(root,"databaseCollation")!=collation||S(root,"defaultTableFilegroup")!="PRIMARY"||
                !I(root,"serverDefaultFillFactor",0)||root["columns"] is not JsonArray cols||cols.Count is <3 or >1024)return null;
            var children=source.Objects.Where(o=>o.Key.Schema=="dbo"&&o.Key.Parent==key.Name).ToArray();
            var basis=ImmutableArray.CreateBuilder<OrdinaryTableColumn>();
            var strippedRoot=(JsonObject)root.DeepClone();
            foreach(var c in cols)
            {
                if(c is not JsonObject j||S(j,"name") is not {} name||Type(S(j,"typeName")) is not {} type||
                    SqlServerCompoundIdentity.Shape(S(j,"typeName")) is not {} shape||S(j,"typeSchema")!="sys"||
                    !I(j,"ordinal",basis.Count+1)||!I(j,"max_length",shape.Length)||!I(j,"precision",shape.Precision)||!I(j,"scale",0)||
                    j["is_nullable"] is not JsonValue nullFlag||!nullFlag.TryGetValue<bool>(out bool nullable))return null;
                OrdinaryTableIdentity? identity=null;
                if(B(j,"is_identity",true))
                {
                    if(nullable||!B(j,"identityNotForReplication",false)||j["defaultDefinition"] is not null||
                        SqlServerCompoundIdentity.Canonical(S(j,"identitySeed")) is not long seed||
                        SqlServerCompoundIdentity.Canonical(S(j,"identityIncrement")) is not long increment||
                        !new SqlServerCompoundIdentity(shape.Type,seed,increment).Valid)return null;
                    identity=new(OrdinaryIdentityMode.SqlServer,seed,increment);
                }
                else if(!B(j,"is_identity",false)||j["identitySeed"] is not null||j["identityIncrement"] is not null||j["identityNotForReplication"] is not null)return null;
                basis.Add(new(new(ObjectKind.Column,"dbo",name,key.Name),basis.Count+1,type,nullable,identity));
                var stripped=(JsonObject)strippedRoot["columns"]![basis.Count-1]!;
                stripped["is_identity"]=false;stripped["identitySeed"]=null;stripped["identityIncrement"]=null;stripped["identityNotForReplication"]=null;stripped["defaultDefinition"]=null;
            }
            if(basis.Count(c=>c.Identity is not null)!=1)return null;
            var composition=SqlServerNewTableComponentContract.Compose(table,children,new(Engine.SqlServer,key,basis.ToImmutable(),[],[],[]));
            if(composition is null||composition.Spec.Columns.All(c=>c.Default is null)||composition.Spec.Checks.IsEmpty||
                !composition.Spec.Keys.Any(k=>k.Primary)||!composition.Spec.Keys.Any(k=>!k.Primary)||composition.Spec.Indexes.IsEmpty)return null;
            // The first independent recut intentionally requires the full
            // variable-table mix including standalone IX (outside old export).
            if(composition.Spec.Keys.Any(k=>k.BackingIndex is null)||composition.Spec.Indexes.Any(ix=>ix.Unique))return null;
            var names=composition.Spec.Columns.Where(c=>c.Default?.Key is not null).Select(c=>c.Default!.Key!.Name)
                .Concat(composition.Spec.Checks.Select(c=>c.Key.Name)).Concat(composition.Spec.Keys.Select(k=>k.Key.Name)).Append(key.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(!Permissions(source,"dbo",names)||!Permissions(target,"dbo",names)||
                target.Objects.Any(o=>o.Key.Schema.Equals("dbo",StringComparison.OrdinalIgnoreCase)&&
                    (o.Key.Parent?.Equals(key.Name,StringComparison.OrdinalIgnoreCase)==true||
                     o.Key.Kind is not (ObjectKind.Column or ObjectKind.Index or ObjectKind.Permission or ObjectKind.Principal or ObjectKind.Schema)&&names.Contains(o.Key.Name))))return null;
            strippedRoot["children"]=null;strippedRoot["indexes"]=null;
            if(!SqlServerNullabilityExport.OrdinaryTable(table,strippedRoot))return null;
            var childIds=children.Where(o=>o.Key.Kind is ObjectKind.Constraint or ObjectKind.Index).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            var strippedCatalog=CatalogSnapshot.Create(source.Engine,source.Objects.Where(o=>!childIds.Contains(o.Id))
                .Select(o=>o.Id==key.Id?o with{Definition=strippedRoot.ToJsonString()}:o),source.CoverageLimits);
            if(!SqlServerNullabilityExport.Independent(strippedCatalog,key)||!SqlServerNullabilityExport.Independent(target,key))return null;
            return new(composition,collation);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or OverflowException){return null;}
    }

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,DropObservation? source,DropObservation? target)
    {
        if(request.AllowDestructive||request.ObjectIds is not [var selected]||included is not [var only]||selected!=only||
            report.Source.Objects.SingleOrDefault(o=>o.Id==selected) is not {} table||source is null||target is null||
            Describe(report.Source,report.Target,table,source,target) is not {} candidate)
            throw new PlanBlockedException("variable_table_scope","Exactly one independently observed ordinary table must be selected.");
        var structural=OrdinaryTableScopeReview.Bind(report,request,candidate.Composition.Spec);
        var commands=SqlServerOrdinaryTableCommands.Build(report,request,candidate.Composition,structural);
        if(commands is null||commands.Commands.IsDefaultOrEmpty||commands.ExpectedTarget.Engine!=Engine.SqlServer||
            !commands.ExpectedTarget.CoverageLimits.SequenceEqual(report.Target.CoverageLimits))
            throw new PlanBlockedException("variable_table_commands","Exact typed component commands unavailable.");
        var after=CatalogSnapshot.Create(Engine.SqlServer,commands.ExpectedTarget.Objects,report.Target.CoverageLimits.Append(SqlServerSimpleIndexApply.UniqueTableEvidence(table.Key)));
        // Guard the exported artifact, rather than offering an executable
        // unqualified multi-command script. The product consumes the separate
        // server-generated exact commands only after the native gate/review.
        var body=string.Join("\n",commands.Commands.Select(c=>c.Sql));
        var script="-- Application-only variable ordinary table review\nIF DB_NAME()<>"+L(report.TargetEndpoint!.Database)+" THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use the qualified Bluegate transaction', 1;\n"+body+"\n";
        var plan=Planning.CreatePlan(report,request,included,script,["Ordinary integer-table graph; new table empty, identity declaration only, no rows or live allocator state copied.","Requires fresh native execution review, complete metadata, a legitimate distinct writer, reviewed backup and exclusive maintenance."]);
        var scope=new Scope(plan,candidate,structural,commands,report.Source,report.Target,after,source,target);
        Drafts.Add(plan,scope);return plan;
    }

    internal static async Task<ExportPlan> Qualify(ExportPlan plan,string source,string target,CancellationToken token)
    {
        if(!NativeGatePassed||For(plan) is not {} scope)return plan;
        try
        {
            var r=await CaptureReview(scope,source,target,token);
            if(r is null)return plan;
            var qualified=plan with{Changes=[plan.Changes.Single() with{SelectionGranularity=ApplyLabel}],
                Warnings=["Reviewed exact ordinary SQL Server multi-column table, declared positive/signed IDENTITY, named DEFAULT/CHECK/PK/UQ and independent nonclustered indexes. New table empty.","No rows, live allocator, permissions or owners copied. Requires exact distinct ordinary writer, DDL trigger safety, backup and exclusive maintenance."]};
            Qualified.Add(qualified,r with{Scope=scope with{Plan=qualified}});return qualified;
        }
        catch(Exception e) when(e is SqlException or PlanBlockedException or InvalidOperationException){return plan;}
    }
    internal static SqlServerVariableTableExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!NativeGatePassed||!Qualified.TryGetValue(plan,out var r)||!ReferenceEquals(plan,r.Scope.Plan)||
            report.Engine!=Engine.SqlServer||plan.Engine!=report.Engine||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.DestructiveAllowed||plan.Changes is not [var c]||
            c.Key!=r.Scope.Table||c.Action!=ChangeAction.Add||c.SelectionGranularity!=ApplyLabel||plan.Requested is not [var requested]||
            plan.Included is not [var included]||requested!=c.Id||included!=c.Id||!plan.AddedDependencies.IsEmpty||!SameReview(r,r.Source,r.Before))return null;
        return new(r);
    }
    internal static bool Fresh(Review r,ExportPlan plan)=>NativeGatePassed&&Qualified.TryGetValue(plan,out var fresh)&&
        plan.PlanSha256==r.Scope.Plan.PlanSha256&&Digest(r)==Digest(fresh);

    internal sealed record NativeNamespace(int SchemaId,string OwnerSid,int FilegroupId,string Collation,int Compatibility);
    internal sealed record NativeColumn(int Id,string Name,int Type,int UserType,int Length,int Precision,int Scale,bool Nullable,bool Identity,
        long? Seed,long? Increment,string? Last,bool? NotForReplication);
    internal sealed record NativeConstraint(int Id,string Name,string Type,int ParentId,string Created,int? ColumnId,int? UniqueIndexId,
        string? Definition,bool SystemNamed,bool? Disabled,bool? Untrusted,bool? NotForReplication);
    internal sealed record NativeIndex(int Id,string? Name,int Type,bool Unique,bool Primary,bool UniqueConstraint,int DataSpace,int Partitions,bool Disabled,bool Filtered);
    internal sealed record NativeIndexColumn(int IndexId,int ColumnId,int Ordinal,bool Descending,bool Included,int PartitionOrdinal);
    internal sealed record NativePartition(int IndexId,int Number,long PartitionId,long HobtId,int Compression);
    internal sealed record NativeTable(int Id,string Created,ImmutableArray<NativeColumn> Columns,ImmutableArray<NativeConstraint> Constraints,
        ImmutableArray<NativeIndex> Indexes,ImmutableArray<NativeIndexColumn> Keys,ImmutableArray<NativePartition> Partitions);
    internal sealed record Side(CatalogSnapshot Catalog,DropObservation Physical,NativeNamespace Namespace,NativeTable? Table,bool? Empty);
    internal sealed record Review(Scope Scope,Side Source,Side Before);

    private static bool ShapeMatches(Scope scope,Side side,bool after)
    {
        if(side.Table is not {} t||t.Id<=0||string.IsNullOrEmpty(t.Created)||
            !side.Physical.Objects.TryGetValue(scope.Table.Id,out var p)||p.ObjectId!=t.Id||p.SchemaId!=side.Namespace.SchemaId||p.Type!="U"||
            t.Columns.Length!=scope.Spec.Columns.Length||t.Columns.Select(c=>c.Id).Distinct().Count()!=t.Columns.Length||
            t.Constraints.Length!=scope.Expected.Count(o=>o.Key.Kind==ObjectKind.Constraint)||
            t.Constraints.Any(c=>c.Id<=0||c.ParentId!=t.Id||string.IsNullOrEmpty(c.Created)||c.SystemNamed)||
            t.Constraints.Select(c=>c.Id).Append(t.Id).Distinct().Count()!=t.Constraints.Length+1||
            t.Indexes.Length!=1+scope.Spec.Keys.Length+scope.Spec.Indexes.Length||t.Indexes.Select(i=>i.Id).Distinct().Count()!=t.Indexes.Length||
            t.Indexes.Any(i=>i.DataSpace!=side.Namespace.FilegroupId||i.Partitions!=1||i.Disabled||i.Filtered)||
            t.Partitions.Length!=t.Indexes.Length||t.Partitions.Any(p=>p.Number!=1||p.PartitionId<=0||p.HobtId<=0||p.Compression!=0)||
            t.Partitions.Select(p=>p.PartitionId).Distinct().Count()!=t.Partitions.Length||
            !t.Indexes.Select(i=>i.Id).ToHashSet().SetEquals(t.Partitions.Select(p=>p.IndexId)))return false;
        foreach(var c in scope.Spec.Columns)
        {
            var shape=SqlServerCompoundIdentity.Shape(Type(c.Type))!;
            var actual=t.Columns.SingleOrDefault(x=>x.Id==c.Ordinal);
            if(actual is null||actual.Name!=c.Key.Name||actual.Type!=shape.SystemTypeId||actual.UserType!=shape.SystemTypeId||
                actual.Length!=shape.Length||actual.Precision!=shape.Precision||actual.Scale!=0||actual.Nullable!=c.Nullable||actual.Identity!=(c.Identity is not null))return false;
            if(c.Identity is {} id)
            {
                if(actual.Seed!=id.Start||actual.Increment!=id.Increment||actual.NotForReplication!=false||after&&actual.Last is not null)return false;
            }
            else if(actual.Seed is not null||actual.Increment is not null||actual.Last is not null||actual.NotForReplication is not null)return false;
            if(c.Default?.Key is {} df)
            {
                var observed=t.Constraints.SingleOrDefault(x=>x.Name==df.Name);
                if(observed is null||observed.Type!="D"||observed.ColumnId!=c.Ordinal||observed.UniqueIndexId is not null||
                    observed.Definition!=S(JsonNode.Parse(scope.Expected.Single(o=>o.Key==df).Definition),"definition"))return false;
            }
        }
        foreach(var ck in scope.Spec.Checks)
        {
            var col=scope.Spec.Columns.Single(c=>c.Key.Id==ck.ColumnId);
            var observed=t.Constraints.SingleOrDefault(x=>x.Name==ck.Key.Name);
            if(observed is null||observed.Type!="C"||observed.ColumnId!=col.Ordinal||observed.Disabled!=false||observed.Untrusted!=false||
                observed.NotForReplication!=false||observed.Definition!=S(JsonNode.Parse(scope.Expected.Single(o=>o.Key==ck.Key).Definition),"definition"))return false;
        }
        if(t.Indexes.SingleOrDefault(i=>i.Id==0) is not {Type:0,Name:null,Unique:false,Primary:false,UniqueConstraint:false})return false;
        bool Index(ObjectKey index,ImmutableArray<string> ids,bool unique,bool primary,bool uq,out int nativeId)
        {
            nativeId=-1;var native=t.Indexes.SingleOrDefault(i=>i.Name==index.Name);
            if(native is null||native.Id<=0||native.Type!=2||native.Unique!=unique||native.Primary!=primary||native.UniqueConstraint!=uq)return false;
            nativeId=native.Id;
            var keys=t.Keys.Where(k=>k.IndexId==native.Id).OrderBy(k=>k.Ordinal).ToArray();
            return keys.Length==ids.Length&&keys.Select((k,n)=>k.Ordinal==n+1&&!k.Descending&&!k.Included&&k.PartitionOrdinal==0&&
                k.ColumnId==scope.Spec.Columns.Single(c=>c.Key.Id==ids[n]).Ordinal).All(x=>x);
        }
        foreach(var key in scope.Spec.Keys)
        {
            if(key.BackingIndex is null||!Index(key.BackingIndex,key.ColumnIds,true,key.Primary,!key.Primary,out int ix))return false;
            var observed=t.Constraints.SingleOrDefault(x=>x.Name==key.Key.Name);
            if(observed is null||observed.Type!=(key.Primary?"PK":"UQ")||observed.UniqueIndexId!=ix)return false;
        }
        foreach(var ix in scope.Spec.Indexes)if(!Index(ix.Key,ix.ColumnIds,ix.Unique,false,false,out _))return false;
        return t.Keys.All(k=>k.IndexId>0&&t.Indexes.Any(i=>i.Id==k.IndexId));
    }
    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandText=sql;q.CommandTimeout=45;return q;}
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,Scope scope,bool present,bool after,CancellationToken token)
    {
        if(tx.Connection!=db||after&&!present)return null;
        var observed=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(!observed.Drop.DdlSafe||observed.Drop.Identity is null)return null;
        NativeNamespace ns;
        await using(var q=Query(db,tx,"""
SELECT s.schema_id,CONVERT(varchar(170),p.sid,2),f.data_space_id,d.collation_name,CONVERT(int,d.compatibility_level)
FROM sys.schemas s JOIN sys.database_principals p ON p.principal_id=s.principal_id JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
CROSS JOIN sys.filegroups f
WHERE s.name=N'dbo' AND p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN(2,3,4) AND d.compatibility_level=160
 AND CONVERT(varbinary(256),d.collation_name)=CONVERT(varbinary(256),@collation) AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.check_constraints','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.default_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.identity_columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.index_columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.key_constraints','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.xml_schema_collections','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=3 AND major_id=s.schema_id);
"""))
        {
            q.Parameters.Add("@collation",SqlDbType.NVarChar,128).Value=scope.Candidate.Collation;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
            ns=new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetString(3),r.GetInt32(4));if(await r.ReadAsync(token))return null;
        }
        if(!observed.Drop.Objects.TryGetValue(new ObjectKey(ObjectKind.Schema,"dbo","dbo").Id,out var schema)||schema.SchemaId!=ns.SchemaId||schema.Type!="SCHEMA")return null;
        NativeTable? table=null;
        if(present)
        {
            await using var q=Query(db,tx,"""
DECLARE @oid int=(SELECT object_id FROM sys.tables WHERE schema_id=@schemaid AND CONVERT(varbinary(256),name)=CONVERT(varbinary(256),@table));
SELECT t.object_id,CONVERT(varchar(30),t.create_date,126) FROM sys.tables t
WHERE t.object_id=@oid AND t.principal_id IS NULL
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=@oid OR referenced_object_id=@oid)
 AND NOT EXISTS(SELECT 1 FROM sys.stats st WHERE st.object_id=@oid AND NOT EXISTS(SELECT 1 FROM sys.indexes ix WHERE ix.object_id=@oid AND ix.index_id=st.stats_id))
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE p.class=1 AND (p.major_id=@oid OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@oid AND o.object_id=p.major_id)))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties p WHERE p.class IN(1,7) AND (p.major_id=@oid OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@oid AND o.object_id=p.major_id)));
SELECT c.column_id,c.name,CONVERT(int,c.system_type_id),c.user_type_id,CONVERT(int,c.max_length),CONVERT(int,c.precision),CONVERT(int,c.scale),c.is_nullable,c.is_identity,
 CONVERT(bigint,i.seed_value),CONVERT(bigint,i.increment_value),CONVERT(varchar(40),i.last_value),i.is_not_for_replication
FROM sys.columns c LEFT JOIN sys.identity_columns i ON i.object_id=c.object_id AND i.column_id=c.column_id WHERE c.object_id=@oid ORDER BY c.column_id;
SELECT o.object_id,o.name,RTRIM(o.type),o.parent_object_id,CONVERT(varchar(30),o.create_date,126),
 COALESCE(d.parent_column_id,k.parent_column_id),kc.unique_index_id,COALESCE(d.definition,k.definition),
 CONVERT(bit,COALESCE(d.is_system_named,k.is_system_named,kc.is_system_named,1)),k.is_disabled,k.is_not_trusted,k.is_not_for_replication
FROM sys.objects o LEFT JOIN sys.default_constraints d ON d.object_id=o.object_id
 LEFT JOIN sys.check_constraints k ON k.object_id=o.object_id LEFT JOIN sys.key_constraints kc ON kc.object_id=o.object_id
WHERE o.parent_object_id=@oid ORDER BY o.object_id;
SELECT ix.index_id,ix.name,CONVERT(int,ix.type),ix.is_unique,ix.is_primary_key,ix.is_unique_constraint,ix.data_space_id,
 (SELECT COUNT(*) FROM sys.partitions p WHERE p.object_id=ix.object_id AND p.index_id=ix.index_id),ix.is_disabled,ix.has_filter
FROM sys.indexes ix WHERE ix.object_id=@oid ORDER BY ix.index_id;
SELECT index_id,column_id,CONVERT(int,key_ordinal),is_descending_key,is_included_column,CONVERT(int,partition_ordinal)
FROM sys.index_columns WHERE object_id=@oid AND index_id>0 ORDER BY index_id,index_column_id;
SELECT index_id,partition_number,partition_id,hobt_id,CONVERT(int,data_compression)
FROM sys.partitions WHERE object_id=@oid ORDER BY index_id,partition_number;
""");
            q.Parameters.Add("@schemaid",SqlDbType.Int).Value=ns.SchemaId;q.Parameters.Add("@table",SqlDbType.NVarChar,128).Value=scope.Table.Name;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||r.IsDBNull(0)||r.IsDBNull(1))return null;
            var id=r.GetInt32(0);var created=r.GetString(1);if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return null;
            var cols=ImmutableArray.CreateBuilder<NativeColumn>();
            while(await r.ReadAsync(token))
            {
                if(cols.Count>=1024||Enumerable.Range(0,9).Any(r.IsDBNull))return null;
                cols.Add(new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetInt32(6),r.GetBoolean(7),r.GetBoolean(8),
                    r.IsDBNull(9)?null:r.GetInt64(9),r.IsDBNull(10)?null:r.GetInt64(10),r.IsDBNull(11)?null:r.GetString(11),r.IsDBNull(12)?null:r.GetBoolean(12)));
            }
            if(!await r.NextResultAsync(token))return null;
            var constraints=ImmutableArray.CreateBuilder<NativeConstraint>();
            while(await r.ReadAsync(token))
            {
                if(constraints.Count>=512||Enumerable.Range(0,5).Any(r.IsDBNull)||r.IsDBNull(8))return null;
                constraints.Add(new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4),r.IsDBNull(5)?null:r.GetInt32(5),
                    r.IsDBNull(6)?null:r.GetInt32(6),r.IsDBNull(7)?null:r.GetString(7),r.GetBoolean(8),r.IsDBNull(9)?null:r.GetBoolean(9),
                    r.IsDBNull(10)?null:r.GetBoolean(10),r.IsDBNull(11)?null:r.GetBoolean(11)));
            }
            if(!await r.NextResultAsync(token))return null;
            var indexes=ImmutableArray.CreateBuilder<NativeIndex>();
            while(await r.ReadAsync(token))
            {
                if(indexes.Count>=257||Enumerable.Range(0,10).Where(i=>i!=1).Any(r.IsDBNull))return null;
                indexes.Add(new(r.GetInt32(0),r.IsDBNull(1)?null:r.GetString(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),
                    r.GetInt32(6),r.GetInt32(7),r.GetBoolean(8),r.GetBoolean(9)));
            }
            if(!await r.NextResultAsync(token))return null;
            var keys=ImmutableArray.CreateBuilder<NativeIndexColumn>();
            while(await r.ReadAsync(token))
            {
                if(keys.Count>=8192||Enumerable.Range(0,6).Any(r.IsDBNull))return null;
                keys.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetInt32(5)));
            }
            if(!await r.NextResultAsync(token))return null;
            var partitions=ImmutableArray.CreateBuilder<NativePartition>();
            while(await r.ReadAsync(token))
            {
                if(partitions.Count>=257||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
                partitions.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt64(2),r.GetInt64(3),r.GetInt32(4)));
            }
            if(await r.NextResultAsync(token))return null;
            table=new(id,created,cols.ToImmutable(),constraints.ToImmutable(),indexes.ToImmutable(),keys.ToImmutable(),partitions.ToImmutable());
        }
        var names=scope.Expected.Where(o=>o.Key.Kind is ObjectKind.Table or ObjectKind.Constraint).Select(o=>o.Key.Name).ToArray();
        var list=string.Join(",",names.Select((_,n)=>"@name"+n));
        await using(var q=Query(db,tx,$"""
SELECT CASE WHEN
 (SELECT COUNT_BIG(*) FROM sys.objects WHERE schema_id=@schemaid AND name IN({list}))=@expected
 AND NOT EXISTS(SELECT 1 FROM sys.types WHERE schema_id=@schemaid AND name IN({list}))
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id=@schemaid AND name IN({list}))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE PARSENAME(base_object_name,1) IS NULL OR
     (PARSENAME(base_object_name,1) IN({list}) AND (PARSENAME(base_object_name,2) IS NULL OR PARSENAME(base_object_name,2)=N'dbo')))
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x
  WHERE (x.referencing_id IN(SELECT object_id FROM sys.objects WHERE object_id=@oid OR parent_object_id=@oid) OR
    x.referenced_id IN(SELECT object_id FROM sys.objects WHERE object_id=@oid OR parent_object_id=@oid) OR
    (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN({list})) AND
      (x.referenced_schema_name IS NULL OR x.referenced_schema_name=N'dbo')))
  AND NOT(x.referenced_id=@oid AND EXISTS(SELECT 1 FROM sys.check_constraints k WHERE k.object_id=x.referencing_id AND k.parent_object_id=@oid))) THEN 1 ELSE 0 END;
"""))
        {
            for(int n=0;n<names.Length;n++)q.Parameters.Add("@name"+n,SqlDbType.NVarChar,128).Value=names[n];
            q.Parameters.Add("@schemaid",SqlDbType.Int).Value=ns.SchemaId;q.Parameters.Add("@expected",SqlDbType.Int).Value=present?names.Length:0;
            q.Parameters.Add("@oid",SqlDbType.Int).Value=table?.Id??-1;
            if(await q.ExecuteScalarAsync(token) is not int value||value!=1)return null;
        }
        bool? empty=null;
        if(after)
        {
            await using var q=Query(db,tx,"SELECT COUNT_BIG(*) FROM [dbo]."+Q(scope.Table.Name)+";");
            if(await q.ExecuteScalarAsync(token) is not long count||count!=0)return null;empty=true;
        }
        var side=new Side(observed.Snapshot,observed.Drop,ns,table,empty);
        return PresentValid(scope,side,present,after)?side:null;
    }
    private static bool PresentValid(Scope scope,Side? side,bool present,bool after=false)=>
        side is not null&&side.Physical.DdlSafe&&side.Physical.Identity is not null&&side.Catalog.Engine==Engine.SqlServer&&
        side.Namespace is {SchemaId:>0,FilegroupId:>0,Compatibility:160} n&&n.Collation==scope.Candidate.Collation&&side.Empty==(after?true:null)&&
        side.Physical.Objects.TryGetValue(new ObjectKey(ObjectKind.Schema,"dbo","dbo").Id,out var schema)&&schema.Type=="SCHEMA"&&schema.SchemaId==n.SchemaId&&
        (present?ShapeMatches(scope,side,after):side.Table is null&&!side.Physical.Objects.ContainsKey(scope.Table.Id));
    private static bool Before(Scope scope,Side? side,bool source)=>PresentValid(scope,side,source)&&
        side!.Catalog.Fingerprint==(source?scope.Source:scope.Before).Fingerprint&&SqlServerDropExport.SameObservation(source?scope.SourcePhysical:scope.TargetPhysical,side.Physical);
    private static string NativeDigest(NativeTable? table)=>ModelJson.Hash(ModelJson.Serialize(table));
    internal static bool SameReview(Review r,Side? source,Side? target)=>Before(r.Scope,source,true)&&Before(r.Scope,target,false)&&
        source!.Namespace==r.Source.Namespace&&target!.Namespace==r.Before.Namespace&&NativeDigest(source.Table)==NativeDigest(r.Source.Table);
    internal static async Task<Review?> CaptureReview(Scope scope,string source,string target,CancellationToken token)
    {
        async Task<Side?> SideRead(string connection,bool present)
        {
            await using var db=new SqlConnection(new SqlConnectionStringBuilder(connection){Pooling=false}.ConnectionString);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var side=await Read(db,tx,scope,present,false,token);await tx.CommitAsync(token);return side;
        }
        var a=await SideRead(source,true);var b=await SideRead(target,false);
        return Before(scope,a,true)&&Before(scope,b,false)?new(scope,a!,b!):null;
    }
    internal static string Digest(Review r)
    {
        object SideHash(Side s)=>new{s.Catalog.Fingerprint,s.Physical.Identity,s.Physical.DdlSafe,s.Namespace,s.Table,
            Physical=s.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()};
        return ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_variable_table_native_v1",ExportPlanSha256=r.Scope.Plan.PlanSha256,r.Scope.Structural.ReviewSha256,
            CommandPlanSha256=r.Scope.Commands.PlanSha256,Expected=r.Scope.After.Fingerprint,Source=SideHash(r.Source),Target=SideHash(r.Before)}));
    }
    internal static bool MatchesAfter(Review r,Side? side)=>Before(r.Scope,r.Before,false)&&PresentValid(r.Scope,side,true,true)&&
        side!.Catalog.Fingerprint==r.Scope.After.Fingerprint&&side.Namespace==r.Before.Namespace&&side.Physical.Identity==r.Before.Physical.Identity&&
        side.Physical.Objects.Count==r.Before.Physical.Objects.Count+1&&r.Before.Physical.Objects.All(x=>side.Physical.Objects.TryGetValue(x.Key,out var v)&&v==x.Value)&&
        side.Table is {} t&&!r.Before.Physical.Objects.Values.Any(o=>o.ObjectId==t.Id||t.Constraints.Any(c=>c.Id==o.ObjectId));
    internal sealed class Witness(Review r,SqlConnection writer,SqlTransaction tx)
    {
        internal Review Review{get;}=r;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Tx{get;}=tx;internal Side? After{get;set;}
    }
    private static async Task Writer(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("variable_table_transaction","Active serializable writer required.");
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 AND HAS_PERMS_BY_NAME(N'dbo','SCHEMA','ALTER')=1 THEN 1 ELSE 0 END;");
        if(await q.ExecuteScalarAsync(token) is not int x||x!=1)throw new PlanBlockedException("variable_table_writer","Existing ordinary writer permissions and complete metadata required.");
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(source==writer||sourceTx.Connection!=source)throw new PlanBlockedException("variable_table_transaction","Distinct active source/target required.");
        await Writer(writer,writerTx,token);
        if(!SameReview(r,await Read(source,sourceTx,r.Scope,true,false,token),await Read(writer,writerTx,r.Scope,false,false,token)))
            throw new PlanBlockedException("variable_table_stale","Reviewed exact source/target native scope changed.");
        return new(r,writer,writerTx);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(w.Review!=r||w.Writer!=writer||w.Tx!=writerTx||source==writer||sourceTx.Connection!=source)
            throw new PlanBlockedException("variable_table_transaction","Exact original active writer witness required.");
        await Writer(writer,writerTx,token);
        var left=await Read(source,sourceTx,r.Scope,true,false,token);var after=await Read(writer,writerTx,r.Scope,true,true,token);
        if(!SameReview(r,left,r.Before)||!MatchesAfter(r,after))throw new PlanBlockedException("variable_table_postcondition","Exact native new-table, source, empty allocator or unselected metadata differs.");
        w.After=after;
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var side=await Read(reader,tx,r.Scope,true,true,token);
        if(w.Review!=r||w.After is not {} precommit||!MatchesAfter(r,side)||side!.Namespace!=precommit.Namespace||
            NativeDigest(side.Table)!=NativeDigest(precommit.Table)||!SqlServerDropExport.SameObservation(precommit.Physical,side.Physical))
            throw new PlanBlockedException("variable_table_committed","Independent exact committed native scope differs from precommit evidence.");
    }
}

internal sealed class SqlServerVariableTableExecution(SqlServerVariableTableCreate.Review r)
{
    internal string Sql=>r.Scope.Sql;
    internal ImmutableArray<SqlServerOrdinaryTableCommands.Command> Commands=>r.Scope.Commands.Commands;
    internal ObjectKey Table=>r.Scope.Table;
    internal ImmutableArray<CatalogObject> Expected=>r.Scope.Expected;
    internal ImmutableArray<string> ExpectedCoverage=>[SqlServerSimpleIndexApply.UniqueTableEvidence(Table)];
    internal string EvidenceSha256=>SqlServerVariableTableCreate.Digest(r);
    internal bool MatchesFreshPlan(ExportPlan plan)=>SqlServerVariableTableCreate.Fresh(r,plan);
    internal Task<SqlServerVariableTableCreate.Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        SqlServerVariableTableCreate.VerifyBefore(r,source,sourceTx,writer,writerTx,token);
    internal Task VerifyAfter(SqlServerVariableTableCreate.Witness w,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        SqlServerVariableTableCreate.VerifyAfter(r,w,source,sourceTx,writer,writerTx,token);
    internal Task VerifyCommitted(SqlServerVariableTableCreate.Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)=>
        SqlServerVariableTableCreate.VerifyCommitted(r,w,reader,tx,token);
}
