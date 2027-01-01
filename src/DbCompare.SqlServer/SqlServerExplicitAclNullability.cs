using System.Collections.Immutable;
using System.Data;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Dedicated typed scope. The shared ordinary nullability export remains unchanged.
// No authorization is conferred by visible catalog entries; both native effective
// authorization and an independent true owner reference are required at execution.
public sealed class SqlServerExplicitAclNullability
{
    const string Prefix="sql16-explicit-acl-int-v1:";
    readonly ComparisonReport report;
    readonly SelectionRequest selection;
    readonly Observation baseline;
    readonly ImmutableArray<int?> rows;
    readonly CatalogSnapshot expected;
    internal sealed record Shape(ObjectKey Column,bool Tightening);
    internal sealed record Observation(SqlServerAdapter.ObservedCatalog Source,SqlServerAdapter.ObservedCatalog Target,
        string Security,SqlServerAdapter.NullabilityPermissionEvidence Permissions);
    public ObjectKey Key {get;}
    public ObjectKey Table=>new(ObjectKind.Table,Key.Schema,Key.Parent!);
    public bool Tightening {get;}
    static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    string TableName=>Q(Table.Schema)+"."+Q(Table.Name);
    public string Sql=>$"ALTER TABLE {TableName} ALTER COLUMN {Q(Key.Name)} int {(Tightening?"NOT NULL":"NULL")};";
    public ImmutableArray<CatalogObject> Expected=>expected.Objects.Where(o=>o.Id==Table.Id||o.Id==Key.Id).ToImmutableArray();
    public static bool Marked(string? marker)=>marker?.StartsWith(Prefix,StringComparison.Ordinal)==true;
    static string Physical(DropObservation o)=>ModelJson.Hash(ModelJson.Serialize(new{o.Identity,o.DdlSafe,Objects=o.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value)}));
    static string Marker(Observation o)=>Prefix+ModelJson.Hash(ModelJson.Serialize(new{Source=Physical(o.Source.Drop),Target=Physical(o.Target.Drop),o.Security}));
    static bool SameStructure(CatalogObject a,CatalogObject b)=>a.Supported&&b.Supported&&a.UnsupportedReason is null&&b.UnsupportedReason is null&&a.Dependencies.SequenceEqual(b.Dependencies);
    internal static Shape? Describe(ComparisonReport report,SelectionRequest selection)
    {
        if(report.Engine!=Engine.SqlServer||selection.ObjectIds is not [var id]||
           new[]{report.Source,report.Target}.Any(s=>!s.CoverageLimits.Contains("SQL Server catalog major version: 16")))return null;
        var delta=report.Differences.SingleOrDefault(x=>x.Id==id);
        if(delta is null||delta.Action!=ChangeAction.Change||delta.Key.Kind!=ObjectKind.Column||delta.Key.Schema!="dbo"||delta.Key.Parent is null||
            !delta.Dependencies.IsEmpty||delta.Risks.Contains(Risk.PossibleDataLoss))return null;
        var key=delta.Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
        if(SqlServerNullabilityExport.AssessNullability(report.Target,table)!=SqlServerNullabilityExport.NullabilityProfile.ExplicitAclUnqualified||
           SqlServerNullabilityExport.AssessNullability(report.Source,table) is not (SqlServerNullabilityExport.NullabilityProfile.Ordinary or SqlServerNullabilityExport.NullabilityProfile.ExplicitAclUnqualified))return null;
        if(new[]{report.Source,report.Target}.Any(s=>s.Objects.Any(o=>o.Key.Kind is ObjectKind.View or ObjectKind.Procedure or ObjectKind.Function or ObjectKind.Trigger or ObjectKind.Other)))return null;
        var a=report.Source.Objects.SingleOrDefault(o=>o.Id==key.Id);var b=report.Target.Objects.SingleOrDefault(o=>o.Id==key.Id);
        var ap=report.Source.Objects.SingleOrDefault(o=>o.Id==table.Id);var bp=report.Target.Objects.SingleOrDefault(o=>o.Id==table.Id);
        if(a is null||b is null||ap is null||bp is null||!SameStructure(a,b)||!SameStructure(ap,bp)||
           !a.Dependencies.SequenceEqual(new[]{table.Id})||!ap.Dependencies.IsEmpty)return null;
        if(JsonNode.Parse(a.Definition) is not JsonObject ac||JsonNode.Parse(b.Definition) is not JsonObject bc||
           JsonNode.Parse(ap.Definition) is not JsonObject at||JsonNode.Parse(bp.Definition) is not JsonObject bt||
           !SqlServerNullabilityExport.OrdinaryColumn(ac)||!SqlServerNullabilityExport.OrdinaryColumn(bc)||
           !SqlServerNullabilityExport.OrdinaryTable(ap,at)||!SqlServerNullabilityExport.OrdinaryTable(bp,bt)||
           ac["typeName"]?.GetValue<string>()!="int"||ac["ordinal"]?.GetValue<int>()!=1||
           ac["is_nullable"]?.GetValue<bool>() is not bool nullable||bc["is_nullable"]?.GetValue<bool>()!=!nullable||
           at["columns"] is not JsonArray aa||aa.Count!=1||bt["columns"] is not JsonArray bb||bb.Count!=1||
           !JsonNode.DeepEquals(aa[0],ac)||!JsonNode.DeepEquals(bb[0],bc))return null;
        ac["is_nullable"]=!nullable;aa[0]!["is_nullable"]=!nullable;
        return JsonNode.DeepEquals(ac,bc)&&JsonNode.DeepEquals(at,bt)?new(key,!nullable):null;
    }
    SqlServerExplicitAclNullability(ComparisonReport r,SelectionRequest s,Shape shape,Observation o,ImmutableArray<int?> values)
    {
        report=r;selection=s;Key=shape.Column;Tightening=shape.Tightening;baseline=o;rows=values;
        expected=CatalogSnapshot.Create(Engine.SqlServer,r.Target.Objects.Select(x=>x.Id==Key.Id||x.Id==Table.Id?
            x with {Definition=r.Source.Objects.Single(y=>y.Id==x.Id).Definition}:x),r.Target.CoverageLimits);
    }
    static void Require(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Explicit ACL nullability scope or exact independent observation not established.");}
    static async Task<bool> ActualOwner(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN USER_NAME()=N'dbo' AND IS_SRVROLEMEMBER('sysadmin')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=SUSER_SID(ORIGINAL_LOGIN())) THEN 1 ELSE 0 END;";
        return await q.ExecuteScalarAsync(token) is 1;
    }
    static async Task<string> Security(SqlConnection db,SqlTransaction tx,ObjectKey key,DropPhysicalObject obj,bool owner,bool tightening,CancellationToken token)
    {
        Require(tx.Connection==db&&obj.SchemaId>0&&obj.ObjectId>0,"explicit_acl_relation");
        if(owner)Require(await ActualOwner(db,tx,token),"explicit_acl_owner");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=15;
        var native=owner?"1=1":"SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER ANY ROLE')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','ALTER ANY USER')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 AND HAS_PERMS_BY_NAME(N'dbo','SCHEMA','VIEW DEFINITION')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','VIEW DEFINITION')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1"+(tightening?" AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1":"");
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND "+native+" AND OBJECT_ID(@table,'U')=@obj AND EXISTS(SELECT 1 FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.object_id=@obj AND t.schema_id=@schema AND t.principal_id IS NULL AND s.name=N'dbo' AND s.principal_id=DATABASE_PRINCIPAL_ID(N'dbo')) AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=@obj)=1 AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id=@obj AND column_id=1 AND name=@column AND system_type_id=56 AND user_type_id=56) AND HAS_PERMS_BY_NAME('sys.security_predicates','OBJECT','SELECT')=1 AND NOT EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=@obj) AND EXISTS(SELECT 1 FROM sys.database_permissions p WHERE (p.class=3 AND p.major_id=@schema OR p.class=1 AND p.major_id=@obj) AND p.state='G') AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p WHERE (p.class=3 AND p.major_id=@schema OR p.class=1 AND p.major_id=@obj) AND (p.state<>'G' OR NOT (p.class=3 AND p.minor_id=0 AND p.permission_name='ALTER' OR p.class=1 AND p.minor_id=0 AND p.permission_name='UPDATE' OR p.class=1 AND p.minor_id=1 AND p.permission_name='SELECT'))) THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(key.Schema)+"."+Q(key.Parent!);
        q.Parameters.Add("@obj",SqlDbType.Int).Value=obj.ObjectId;q.Parameters.Add("@schema",SqlDbType.Int).Value=obj.SchemaId;
        q.Parameters.Add("@column",SqlDbType.NVarChar,128).Value=key.Name;
        Require(await q.ExecuteScalarAsync(token) is 1,"explicit_acl_native_scope");
        q.CommandText="""
            SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state
            FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH, INCLUDE_NULL_VALUES;
            SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role
            FROM sys.database_principals ORDER BY principal_id FOR JSON PATH, INCLUDE_NULL_VALUES;
            SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH, INCLUDE_NULL_VALUES;
            """;
        var parts=new List<string>();await using var r=await q.ExecuteReaderAsync(token);
        do {var part=new System.Text.StringBuilder();while(await r.ReadAsync(token))part.Append(r.GetString(0));parts.Add(part.ToString());}while(await r.NextResultAsync(token));
        Require(parts.Count==3&&parts.All(p=>JsonNode.Parse(p) is JsonArray),"explicit_acl_catalog");
        return ModelJson.Hash(ModelJson.Serialize(parts));
    }
    static async Task<ImmutableArray<int?>> ReadRows(ObjectKey key,SqlTransaction tx,bool locked,CancellationToken token)
    {
        if(tx.Connection is not {} db)return default;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText=$"SELECT TOP (10001) {Q(key.Name)} FROM {Q(key.Schema)}.{Q(key.Parent!)}"+(locked?" WITH (TABLOCKX,HOLDLOCK);":";");
        var values=ImmutableArray.CreateBuilder<int?>();await using var r=await q.ExecuteReaderAsync(token);
        while(await r.ReadAsync(token)){if(values.Count==10000)return default;values.Add(r.IsDBNull(0)?null:r.GetInt32(0));}
        return values.Order().ToImmutableArray();
    }
    static async Task<Observation?> Observe(ComparisonReport report,Shape shape,SqlTransaction source,SqlTransaction target,CancellationToken token)
    {
        if(source.Connection is not {} a||target.Connection is not {} b||a==b)return null;
        var sa=await SqlServerAdapter.ObserveCatalogInTransaction(a,source,token);
        var tb=await SqlServerAdapter.ObserveCatalogInTransaction(b,target,token);
        var table=new ObjectKey(ObjectKind.Table,shape.Column.Schema,shape.Column.Parent!);
        if(!sa.Drop.DdlSafe||!tb.Drop.DdlSafe||!SqlServerDropExport.Distinct(sa.Drop.Identity,tb.Drop.Identity)||
           sa.Snapshot.Fingerprint!=report.SourceFingerprint||tb.Snapshot.Fingerprint!=report.TargetFingerprint||
           !tb.Drop.Objects.TryGetValue(table.Id,out var physical))return null;
        var security=await Security(b,target,shape.Column,physical,true,shape.Tightening,token);
        return new(sa,tb,security,await SqlServerAdapter.ObserveNullabilityPermissions(b,target,tb.Snapshot,token));
    }
    public static async Task<ComparisonReport> Qualify(ComparisonReport report,SelectionRequest selection,SqlTransaction source,SqlTransaction target,CancellationToken token)
    {
        if(Describe(report,selection) is not {} shape)return report;
        var delta=report.Differences.Single(x=>x.Id==shape.Column.Id);
        if(delta.ExportSupported||delta.SelectionGranularity is not null)return report;
        var o=await Observe(report,shape,source,target,token);if(o is null)return report;
        var result=report with {Differences=report.Differences.Replace(delta,delta with {ExportSupported=true,UnsupportedReason=null,Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=Marker(o)})};
        return Planning.CloseSelection(result,selection) is [_]?result:report;
    }
    public static async Task<SqlServerExplicitAclNullability?> Capture(ComparisonReport report,SelectionRequest selection,SqlTransaction source,SqlTransaction target,CancellationToken token)
    {
        if(Describe(report,selection) is not {} shape||Planning.CloseSelection(report,selection) is not [_])return null;
        var delta=report.Differences.Single(x=>x.Id==shape.Column.Id);
        if(!delta.ExportSupported||!Marked(delta.SelectionGranularity))return null;
        var o=await Observe(report,shape,source,target,token);if(o is null||Marker(o)!=delta.SelectionGranularity)return null;
        var values=await ReadRows(shape.Column,target,false,token);
        if(values.IsDefault||shape.Tightening&&values.Any(x=>x is null))return null;
        var after=await Observe(report,shape,source,target,token);
        return after is not null&&Marker(o)==Marker(after)?new(report,selection,shape,o,values):null;
    }
    public ExportPlan Plan()=>Planning.CreatePlan(report,selection,Planning.CloseSelection(report,selection),
        "-- Bluegate reviewed direct NULL / NOT NULL alteration\n-- "+Sql+"\n",
        ["Preserva os valores e as atribuições explícitas observadas. Não preenche NULL; manutenção exclusiva necessária.",
         "Revisão: "+ModelJson.Hash(ModelJson.Serialize(new{Marker=Marker(baseline),rows,Expected=expected.Fingerprint}))]);
    static bool AfterPhysical(DropObservation before,DropObservation after,ObjectKey table)=>before.Identity==after.Identity&&before.DdlSafe&&after.DdlSafe&&before.Objects.Count==after.Objects.Count&&
        before.Objects.All(x=>after.Objects.TryGetValue(x.Key,out var a)&&(x.Key==table.Id?a==x.Value with {Modified=a.Modified}:a==x.Value));
    public async Task VerifyBoundary(SqlTransaction source,SqlTransaction owner,SqlTransaction writer,bool post,CancellationToken token)
    {
        if(source.Connection is not {} a||owner.Connection is not {} b||writer.Connection is not {} w||a==b||a==w||b==w||writer.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("explicit_acl_transaction","Distinct reader, owner and serializable writer required.");
        var actual=await SqlServerAdapter.ObserveCatalogInTransaction(w,writer,token);
        var sa=await SqlServerAdapter.ObserveCatalogInTransaction(a,source,token);
        Require(sa.Snapshot.Fingerprint==report.SourceFingerprint&&SqlServerDropExport.SameObservation(baseline.Source.Drop,sa.Drop),"explicit_acl_source");
        Require(actual.Snapshot.Fingerprint==(post?expected.Fingerprint:report.TargetFingerprint)&&
            (post?AfterPhysical(baseline.Target.Drop,actual.Drop,Table):SqlServerDropExport.SameObservation(baseline.Target.Drop,actual.Drop))&&
            actual.Drop.Objects.TryGetValue(Table.Id,out _),"explicit_acl_physical");
        var obj=actual.Drop.Objects[Table.Id];var security=await Security(w,writer,Key,obj,false,Tightening,token);
        Require(security==baseline.Security&&baseline.Permissions.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(w,writer,actual.Snapshot,token)),"explicit_acl_writer");
        if(!post)
        {
            var independent=await Observe(report,new Shape(Key,Tightening),source,owner,token);
            Require(independent is not null&&Marker(independent)==Marker(baseline)&&baseline.Permissions.PreservedBy(independent.Permissions),"explicit_acl_independent");
        }
        var values=await ReadRows(Key,writer,true,token);
        Require(!values.IsDefault&&rows.SequenceEqual(values),"explicit_acl_rows");
    }
    public async Task VerifyCommitted(SqlTransaction owner,CancellationToken token)
    {
        if(owner.Connection is not {} db)throw new PlanBlockedException("explicit_acl_post_owner","Owner reference unavailable.");
        var observed=await SqlServerAdapter.ObserveCatalogInTransaction(db,owner,token);
        Require(observed.Snapshot.Fingerprint==expected.Fingerprint&&AfterPhysical(baseline.Target.Drop,observed.Drop,Table)&&observed.Drop.Objects.TryGetValue(Table.Id,out _),"explicit_acl_post_owner");
        Require(await Security(db,owner,Key,observed.Drop.Objects[Table.Id],true,Tightening,token)==baseline.Security&&
            baseline.Permissions.PreservedBy(await SqlServerAdapter.ObserveNullabilityPermissions(db,owner,observed.Snapshot,token)),"explicit_acl_post_security");
        var values=await ReadRows(Key,owner,false,token);
        Require(!values.IsDefault&&rows.SequenceEqual(values),"explicit_acl_post_rows");
    }
}
