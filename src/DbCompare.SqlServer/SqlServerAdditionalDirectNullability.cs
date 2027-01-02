using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using N=DbCompare.SqlServer.SqlServerAppendNullableColumns;

namespace DbCompare.SqlServer;

// Closed direct same-type nullability operation. Independent ordinary two
// column dbo heap (bigint NOT NULL seed + additional scalar). No DEFAULT,
// data fill, dependencies, explicit ACL, indexes, or hidden casts. The native
// proof uses original byte length and all actual stored bytes, not text or a
// common CLR numeric/temporal representation. No public admission here.
internal static class SqlServerAdditionalDirectNullability
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Proposal(ObjectKey Table,ObjectKey Seed,ObjectKey Column,A.Shape Before,A.Shape After,
        string Sql,CatalogSnapshot ExpectedTarget,ImmutableArray<CatalogObject> ExpectedSelected)
    {internal bool CanApply=>false;internal bool Tighten=>!After.Nullable;internal bool PhysicalEffectRequired=>Before.IsMax&&Tighten;}
    internal sealed record Allocation(long Id,int Type,long Container,int Filegroup);
    internal sealed record DirectLayout(N.NativePartition Heap,ImmutableArray<Allocation> Units)
    {
        internal string Digest=>ModelJson.Hash(ModelJson.Serialize(new{Heap,Units}));
        internal bool Valid=>Heap is {IndexId:0,Number:1,PartitionId:>0,HobtId:>0,Compression:>=0}&&!Units.IsDefault&&
            Units.Select(x=>x.Id).Distinct().Count()==Units.Length&&Units.Select(x=>x.Type).Distinct().Count()==Units.Length&&
            Units.SequenceEqual(Units.OrderBy(x=>x.Id))&&Units.All(x=>x.Id>0&&x.Filegroup>0&&x.Type is >=1 and <=3&&
                x.Container==(x.Type==2?Heap.PartitionId:Heap.HobtId));
        internal bool Same(DirectLayout? other)=>other is not null&&Valid&&other.Valid&&Heap==other.Heap&&Units.SequenceEqual(other.Units);
        internal bool OverflowBefore(int filegroup)=>Valid&&Heap.Compression==0&&Units.Length==2&&Units.Any(x=>x.Type==1)&&Units.Any(x=>x.Type==2)&&Units.All(x=>x.Filegroup==filegroup);
        internal Allocation? AddedOverflow(DirectLayout actual,int filegroup)=>OverflowBefore(filegroup)&&actual.Valid&&actual.Heap==Heap&&actual.Units.Length==3&&
            Units.All(x=>actual.Units.Contains(x))&&actual.Units.SingleOrDefault(x=>x.Type==3) is {} added&&added.Filegroup==filegroup&&
            added.Container==Heap.HobtId&&!Units.Any(x=>x.Id==added.Id)?added:null;
    }
    internal const string OverflowEffect="sql16_max_direct_tighten_add_one_row_overflow_v1";
    internal const string OverflowWarning="Direct MAX NOT NULL adds exactly one ROW_OVERFLOW allocation unit in the original heap, partition and filegroup. Existing IN_ROW and LOB identities and every historical value byte remain intact. No UPDATE, DEFAULT or full table rewrite is claimed. Explicit physical allocation confirmation and maintenance capacity required.";
    internal sealed record PhysicalEffect(string Kind,string OriginalLayoutSha256,N.NativePartition Heap,int Filegroup);
    internal sealed record Side(N.Side Graph,A.Bound Selected,string Layout,string Security,string Counters,
        N.RowWitness Rows,int SelectedNulls,string Principal,DirectLayout PhysicalLayout,string UnrelatedLayoutSha256,string UnrelatedStatisticsSha256);
    internal sealed class Review(Proposal proposal,CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,Side source,Side target,string digest,PhysicalEffect? physical)
    {
        internal Proposal Proposal{get;}=proposal;internal CatalogSnapshot SourceCatalog{get;}=sourceCatalog;internal CatalogSnapshot TargetCatalog{get;}=targetCatalog;
        internal Side Source{get;}=source;internal Side Target{get;}=target;internal string Digest{get;}=digest;internal PhysicalEffect? Physical{get;}=physical;internal bool CanApply=>false;
        int used;internal bool Consume()=>Interlocked.CompareExchange(ref used,1,0)==0;
    }
    internal sealed record Approval(string Digest,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool PhysicalEffectConfirmed=false);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction transaction,string principal)
    {
        internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=transaction;internal string Principal{get;}=principal;internal Side? Verified{get;set;}internal Allocation? AddedOverflow{get;set;}
    }
    const int MaxRows=10000;const long MaxBytes=8L*1024*1024;
    static readonly string Projection=ModelJson.Hash("sql_additional_direct_complete_native_bytes_v1");
    static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    static CatalogObject? One(CatalogSnapshot s,ObjectKey k)=>s.Objects.SingleOrDefault(o=>o.Key==k);
    static bool SameObject(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    static bool Child(CatalogObject o,ObjectKey t)=>StringComparer.OrdinalIgnoreCase.Equals(o.Key.Schema,t.Schema)&&StringComparer.OrdinalIgnoreCase.Equals(o.Key.Parent,t.Name);
    static bool Inventory(CatalogSnapshot s,ObjectKey table,ObjectKey seed,ObjectKey col)
    {
        var children=s.Objects.Where(o=>Child(o,table)).ToArray();
        return children.Length==2&&children.Select(o=>o.Key).ToHashSet().SetEquals([seed,col])&&
            !s.Objects.Any(o=>o.Key!=table&&!children.Contains(o)&&o.Dependencies.Any(d=>d==table.Id||d==seed.Id||d==col.Id));
    }
    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        try
        {
            if(column is not {Kind:ObjectKind.Column,Schema:"dbo",Parent:not null}||source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||
                !new[]{source,target}.All(s=>s.CoverageLimits.Contains("SQL Server catalog major version: 16")&&s.Objects.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()==s.Objects.Length))return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent);var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
            var a=One(source,table);var b=One(target,table);var sa=One(source,schema);var sb=One(target,schema);var ac=One(source,column);var bc=One(target,column);
            if(a is not {Supported:true}||b is not {Supported:true}||sa is null||sb is null||!SameObject(sa,sb)||!SqlServerNullabilityExport.DboSchema(sa)||
                !sa.Dependencies.IsEmpty||!a.Dependencies.IsEmpty||!b.Dependencies.IsEmpty||a.UnsupportedReason!=b.UnsupportedReason||
                ac is null||bc is null||A.Describe(ac)is not {} desired||A.Describe(bc)is not {} before||desired.Ordinal!=2||before.Ordinal!=2||desired.Nullable==before.Nullable||
                A.Declaration(desired)is not {} declaration||desired!=before with{Nullable=desired.Nullable,NativeDefinitionSha256=desired.NativeDefinitionSha256}||
                JsonNode.Parse(a.Definition)is not JsonObject ar||JsonNode.Parse(b.Definition)is not JsonObject br||!SqlServerNullabilityExport.OrdinaryTable(a,ar)||!SqlServerNullabilityExport.OrdinaryTable(b,br)||
                ar["columns"]is not JsonArray{Count:2} aa||br["columns"]is not JsonArray{Count:2} ba||aa[0]is not JsonObject seed||ba[0]is not JsonObject oldSeed||
                aa[1]is not JsonObject selected||ba[1]is not JsonObject oldSelected||!JsonNode.DeepEquals(seed,oldSeed)||S(seed,"name")is not {} seedName||
                !SqlServerExistingDefaultReview.OrdinaryColumn(seed,"bigint")||seed["is_nullable"]?.GetValue<bool>()!=false||seed["ordinal"]?.GetValue<int>()!=1||
                !JsonNode.DeepEquals(JsonNode.Parse(ac.Definition),selected)||!JsonNode.DeepEquals(JsonNode.Parse(bc.Definition),oldSelected)||
                StringComparer.OrdinalIgnoreCase.Equals(seedName,column.Name)||source.Objects.Concat(target.Objects).Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&StringComparer.OrdinalIgnoreCase.Equals(o.Key.Schema,table.Schema)&&StringComparer.OrdinalIgnoreCase.Equals(o.Key.Name,table.Name)))return null;
            var seedKey=new ObjectKey(ObjectKind.Column,table.Schema,seedName,table.Name);var s=One(source,seedKey);var t=One(target,seedKey);
            if(s is not {Supported:true}||t is not {Supported:true}||!SameObject(s,t)||!s.Dependencies.SequenceEqual([table.Id])||!JsonNode.DeepEquals(JsonNode.Parse(s.Definition),seed)||
                !Inventory(source,table,seedKey,column)||!Inventory(target,table,seedKey,column))return null;
            var normalized=(JsonObject)selected.DeepClone();normalized["is_nullable"]=before.Nullable;
            if(!JsonNode.DeepEquals(normalized,oldSelected))return null;aa[1]=normalized;if(!JsonNode.DeepEquals(ar,br))return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Key==table?a:o.Key==column?ac:o),target.CoverageLimits);
            return new(table,seedKey,column,before,desired,"ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ALTER COLUMN "+Q(column.Name)+" "+declaration+(desired.Nullable?" NULL;":" NOT NULL;"),expected,[a,ac]);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return null;}
    }
    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql){var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    static void Need(bool b,string code){if(!b)throw new PlanBlockedException(code,"Exact additional direct nullability proof unavailable; no historical fill.");}
    static string Qualified(ObjectKey t)=>Q(t.Schema)+"."+Q(t.Name);
    static bool Heap(N.NativeTable t,Proposal p,A.Shape shape)=>t.Id>0&&t.SchemaId>0&&t.MaxColumnId==2&&!string.IsNullOrWhiteSpace(t.Created)&&t.Filegroup>0&&
        t.Children.IsEmpty&&t.Keys.IsEmpty&&t.Statistics.IsEmpty&&t.Indexes is [{Id:0,Type:0}]&&t.Partitions is [{IndexId:0,Number:1}]&&
        t.Columns is [var seed,var selected]&&seed.Id==1&&seed.Name==p.Seed.Name&&seed.SystemType==127&&seed.UserType==127&&seed.Bytes==8&&seed.Precision==19&&seed.Scale==0&&
        !seed.Nullable&&seed.Collation is null&&!seed.Identity&&seed.DefaultId==0&&selected.Id==2&&selected.Name==shape.Key.Name&&selected.SystemType==shape.SystemTypeId&&
        selected.UserType==shape.SystemTypeId&&selected.Bytes==shape.CatalogBytes&&selected.Precision==shape.Precision&&selected.Scale==shape.Scale&&selected.Nullable==shape.Nullable&&
        selected.Collation==shape.Collation&&!selected.Identity&&selected.DefaultId==0&&t.Columns.All(c=>c.IdentitySeed is null&&c.IdentityIncrement is null&&c.IdentityLast is null&&c.NotForReplication is null);
    static async Task<string[]?> Parts(SqlCommand q,int count,CancellationToken token)
    {
        var result=new List<string>();await using var r=await q.ExecuteReaderAsync(token);
        do{var text=new StringBuilder();while(await r.ReadAsync(token)){if(r.IsDBNull(0))return null;text.Append(r.GetString(0));if(text.Length>MaxBytes)return null;}
            string raw=text.Length==0?"[]":text.ToString();if(JsonNode.Parse(raw)is not JsonArray)return null;result.Add(raw);
        }while(await r.NextResultAsync(token));return result.Count==count?result.ToArray():null;
    }
    static async Task<string?> Principal(SqlConnection db,SqlTransaction tx,Proposal p,bool writer,CancellationToken ct)
    {
        var guard="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 AND "+
            string.Join(" AND ",new[]{"database_permissions","database_principals","database_role_members","allocation_units","partitions","stats","stats_columns","indexes","tables","columns"}.Select(n=>"HAS_PERMS_BY_NAME('sys."+n+"','OBJECT','SELECT')=1"))+
            " AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1"+
            (writer?" AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL')=0 AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1":"")+
            (writer&&p.Tighten?" AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1":"")+
            " THEN 1 ELSE 0 END,CONVERT(varchar(256),SUSER_SID(ORIGINAL_LOGIN()),2),DATABASE_PRINCIPAL_ID(),ORIGINAL_LOGIN(),USER_NAME();";
        await using var q=Query(db,tx,guard);q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Qualified(p.Table);
        await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct)||r.GetInt32(0)!=1||Enumerable.Range(1,4).Any(r.IsDBNull))return null;
        var digest=ModelJson.Hash(ModelJson.Serialize(Enumerable.Range(1,4).Select(r.GetValue).ToArray()));return await r.ReadAsync(ct)?null:digest;
    }
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,Proposal p,CatalogSnapshot expected,A.Shape shape,bool writer,CancellationToken ct,Action<string>? diagnostic=null)
    {
        Side? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        if(tx.Connection!=db||writer&&tx.IsolationLevel!=IsolationLevel.Serializable)return Reject("transaction");
        var principal=await Principal(db,tx,p,writer,ct);if(principal is null)return Reject("principal");
        var values=new List<IReadOnlyList<byte[]?>>();var cells=new List<ImmutableArray<A.Cell>>();long bytes=0;int nulls=0;
        var expressions=new[]{p.Seed.Name,p.Column.Name}.Select(n=>"DATALENGTH("+Q(n)+"),CONVERT(varbinary(max),"+Q(n)+")");
        // Take the independent selected table lock before authoritative
        // metadata and all rows. No data predicates or prefix conversion.
        await using(var q=Query(db,tx,"SELECT TOP (10001) "+string.Join(",",expressions)+" FROM "+Qualified(p.Table)+(writer?" WITH (TABLOCKX,HOLDLOCK)":" WITH (TABLOCK,HOLDLOCK)")+";"))
        await using(var r=await q.ExecuteReaderAsync(CommandBehavior.SequentialAccess,ct))
        while(await r.ReadAsync(ct))
        {
            Need(values.Count<MaxRows,"additional_direct_rows_bound");var row=new byte[]?[2];
            for(int i=0;i<2;i++)
            {
                Need(++bytes<=MaxBytes,"additional_direct_byte_bound");
                if(r.IsDBNull(i*2)){Need(i==1&&shape.Nullable&&r.IsDBNull(i*2+1),"additional_direct_null");nulls++;continue;}
                long len=Convert.ToInt64(r.GetValue(i*2));Need(len>=0&&len<=MaxBytes-bytes,"additional_direct_length");
                var v=r.GetFieldValue<byte[]>(i*2+1);Need(v.LongLength==len&&(i!=0||len==8),"additional_direct_complete_bytes");bytes+=len;row[i]=v;
            }
            values.Add(row);cells.Add([row[1] is {} val?A.Cell.Raw(val.LongLength,val.ToImmutableArray()):A.Cell.Null]);
        }
        var graph=await SqlServerAdditionalNullableAppendNative.ReadGraph(db,tx,p.Table,expected,ct);if(graph is null)return Reject("graph");if(!graph.Native.Statistics.IsEmpty)return Reject("statistics");if(!Heap(graph.Native,p,shape))return Reject("heap_or_native_shape");
        var oid=graph.Native.Id;var c=graph.Native.Columns[1];int? codePage=null;
        await using(var q=Query(db,tx,"SELECT CONVERT(int,COLLATIONPROPERTY(collation_name,'CodePage')) FROM sys.columns WHERE object_id=@oid AND column_id=2;"))
        {
            q.Parameters.Add("@oid",SqlDbType.Int).Value=oid;await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return Reject("codepage_missing");
            if(!r.IsDBNull(0))codePage=r.GetInt32(0);if(await r.ReadAsync(ct))return Reject("codepage_shape");
        }
        if(shape.Kind==A.Kind.VarCharMax&&codePage is not(1252 or 65001))return Reject("codepage");
        var bound=A.Bind(shape,new(16,c.Id,c.SystemType,c.UserType,c.Bytes,c.Precision,c.Scale,c.Nullable,c.Collation,codePage),shape.IsMax?A.Representation.MaxCompleteBytes:A.Representation.NativeStorageBytes,Projection);
        if(bound is null)return Reject("selected_shape");
        if(A.Capture([bound],cells,new(MaxRows,MaxBytes)) is null||N.CanonicalRows(values,2)is not {Valid:true} rows||rows.Bytes!=bytes)return Reject("complete_rows");
        string[]? parts;await using(var q=Query(db,tx,"""
SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=@oid AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted FROM sys.sequences ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT p.object_id,p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression
FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>@oid
ORDER BY p.object_id,p.index_id,p.partition_number FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>@oid AND
 ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id)))
ORDER BY u.allocation_unit_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT st.object_id,st.stats_id,st.name,st.auto_created,st.user_created,st.no_recompute,st.has_filter,sc.stats_column_id,sc.column_id,c.name AS column_name,
 CASE WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=st.object_id AND i.index_id=st.stats_id) THEN 1 ELSE 0 END AS index_backed
FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id
LEFT JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id WHERE t.is_ms_shipped=0 AND st.object_id<>@oid
ORDER BY st.object_id,st.stats_id,sc.stats_column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
""")){q.Parameters.Add("@oid",SqlDbType.Int).Value=oid;parts=await Parts(q,9,ct);}
        if(parts is null)return Reject("layout_acl_counter_read");
        DirectLayout layout;
        try
        {
            if(JsonNode.Parse(parts[0]) is not JsonArray units||units.Count>3||units.Any(x=>x is not JsonObject{Count:4}))return Reject("allocation_shape");
            layout=new(graph.Native.Partitions[0],units.Select(x=>new Allocation(x!["allocation_unit_id"]!.GetValue<long>(),x["type"]!.GetValue<int>(),x["container_id"]!.GetValue<long>(),x["data_space_id"]!.GetValue<int>())).ToImmutableArray());
            if(!layout.Valid)return Reject("allocation_shape");
        }
        catch(Exception e) when(e is InvalidOperationException or NullReferenceException or FormatException or OverflowException){return Reject("allocation_shape");}
        return new(graph,bound,layout.Digest,ModelJson.Hash(ModelJson.Serialize(parts.Skip(1).Take(3))),ModelJson.Hash(ModelJson.Serialize(parts.Skip(4).Take(2))),rows,nulls,principal,
            layout,ModelJson.Hash(ModelJson.Serialize(parts.Skip(6).Take(2))),ModelJson.Hash(parts[8]));
    }
    internal static bool Same(Side a,Side? b,bool samePrincipal=true)=>b is not null&&a.Graph.Catalog.Fingerprint==b.Graph.Catalog.Fingerprint&&
        SqlServerDropExport.SameObservation(a.Graph.Physical,b.Graph.Physical)&&ModelJson.Serialize(a.Graph.Native)==ModelJson.Serialize(b.Graph.Native)&&a.Selected==b.Selected&&
        a.Layout==b.Layout&&a.PhysicalLayout.Same(b.PhysicalLayout)&&a.UnrelatedLayoutSha256==b.UnrelatedLayoutSha256&&a.UnrelatedStatisticsSha256==b.UnrelatedStatisticsSha256&&a.Security==b.Security&&a.Counters==b.Counters&&a.SelectedNulls==b.SelectedNulls&&N.SameRows(a.Rows,b.Rows)&&(!samePrincipal||a.Principal==b.Principal);
    static string Digest(Side s)=>ModelJson.Hash(ModelJson.Serialize(new{s.Graph.Catalog.Fingerprint,s.Graph.Physical.Identity,Objects=s.Graph.Physical.Objects.OrderBy(o=>o.Key,StringComparer.Ordinal),s.Graph.Native,s.Selected,s.Layout,s.UnrelatedLayoutSha256,s.UnrelatedStatisticsSha256,s.Security,s.Counters,s.Rows,s.SelectedNulls,s.Principal}));
    static bool Valid(Side s,Proposal p,A.Shape shape)=>s.Graph.Physical.DdlSafe&&s.Graph.Physical.Identity is not null&&
        s.Graph.Physical.Objects.TryGetValue(p.Table.Id,out var identity)&&identity.ObjectId==s.Graph.Native.Id&&identity.SchemaId==s.Graph.Native.SchemaId&&
        Heap(s.Graph.Native,p,shape)&&s.Selected.Shape==shape&&A.Bind(shape,s.Selected.Native,shape.IsMax?A.Representation.MaxCompleteBytes:A.Representation.NativeStorageBytes,Projection)==s.Selected&&
        s.PhysicalLayout.Valid&&s.PhysicalLayout.Heap==s.Graph.Native.Partitions[0]&&s.Layout==s.PhysicalLayout.Digest&&NativeScalarContract.IsDigest(s.UnrelatedLayoutSha256)&&NativeScalarContract.IsDigest(s.UnrelatedStatisticsSha256)&&NativeScalarContract.IsDigest(s.Security)&&NativeScalarContract.IsDigest(s.Counters)&&NativeScalarContract.IsDigest(s.Principal)&&
        s.Rows is {Valid:true}&&s.SelectedNulls>=0&&s.SelectedNulls<=s.Rows.Rows.Length&&(shape.Nullable||s.SelectedNulls==0);
    internal static Review? Bind(ComparisonReport report,SelectionRequest request,Proposal p,Side? a,Side? b)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);
            if(report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||request.AllowDestructive||request.IncludeDependencies||!request.ObjectIds.SequenceEqual([p.Column.Id])||
                report.Differences.SingleOrDefault(d=>d.Id==p.Column.Id)is not {Action:ChangeAction.Change}||Analyze(report.Source,report.Target,p.Column)is not {} fresh||fresh.Sql!=p.Sql||fresh.ExpectedTarget.Fingerprint!=p.ExpectedTarget.Fingerprint||fresh.Before!=p.Before||fresh.After!=p.After||
                a is null||b is null||a.Graph.Catalog.Fingerprint!=report.SourceFingerprint||b.Graph.Catalog.Fingerprint!=report.TargetFingerprint||!SqlServerDropExport.Distinct(a.Graph.Physical.Identity,b.Graph.Physical.Identity)||a.Graph.Physical.Identity?.Database!=report.SourceEndpoint.Database||b.Graph.Physical.Identity?.Database!=report.TargetEndpoint.Database||
                !Valid(a,p,p.After)||!Valid(b,p,p.Before)||a.Selected.Native with{Nullable=b.Selected.Native.Nullable}!=b.Selected.Native||p.Tighten&&b.SelectedNulls!=0||!p.Tighten&&a.Selected.Shape.Nullable!=true)return null;
            PhysicalEffect? physical=null;
            if(fresh.PhysicalEffectRequired)
            {
                if(!b.PhysicalLayout.OverflowBefore(b.Graph.Native.Filegroup))return null;
                physical=new(OverflowEffect,b.Layout,b.PhysicalLayout.Heap,b.Graph.Native.Filegroup);
            }
            return new(fresh,report.Source,report.Target,a,b,ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_additional_direct_native_v1",report.SourceEndpoint,report.TargetEndpoint,request.ObjectIds,fresh.Sql,Expected=fresh.ExpectedTarget.Fingerprint,Source=Digest(a),Target=Digest(b),Physical=physical})),physical);
        }
        catch(Exception e) when(e is InvalidOperationException or PlanBlockedException or ArgumentException){return null;}
    }
    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey column,SqlConnection src,SqlTransaction st,SqlConnection dst,SqlTransaction dt,CancellationToken ct)
    {
        if(src==dst||Analyze(report.Source,report.Target,column)is not {} p)return null;
        var a=await Read(src,st,p,report.Source,p.After,false,ct);var b=await Read(dst,dt,p,report.Target,p.Before,false,ct);return Bind(report,request,p,a,b);
    }
    static bool ReviewedPhysical(Review r)=>r.Physical is {} physical?
        r.Proposal.PhysicalEffectRequired&&r.Target.PhysicalLayout.OverflowBefore(r.Target.Graph.Native.Filegroup)&&
        physical==new PhysicalEffect(OverflowEffect,r.Target.Layout,r.Target.PhysicalLayout.Heap,r.Target.Graph.Native.Filegroup):
        !r.Proposal.PhysicalEffectRequired;
    internal static bool Accepts(Review r,Approval approval)=>approval.Reviewed&&approval.BackupConfirmed&&approval.MaintenanceConfirmed&&approval.Digest==r.Digest&&
        ReviewedPhysical(r)&&approval.PhysicalEffectConfirmed==(r.Physical is not null);
    internal static bool LayoutAfter(Review r,Side after)=>
        ReviewedPhysical(r)&&after.UnrelatedLayoutSha256==r.Target.UnrelatedLayoutSha256&&after.UnrelatedStatisticsSha256==r.Target.UnrelatedStatisticsSha256&&
        after.Layout==after.PhysicalLayout.Digest&&
        (r.Physical is not null?r.Target.PhysicalLayout.AddedOverflow(after.PhysicalLayout,r.Target.Graph.Native.Filegroup) is not null:
            after.Layout==r.Target.Layout&&r.Target.PhysicalLayout.Same(after.PhysicalLayout));
    internal static bool Post(Review r,Side? after)
    {
        var p=r.Proposal;var prior=r.Target;var old=prior.Graph.Native;
        if(after is null||after.Graph.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||after.Selected!=r.Source.Selected||!Valid(after,p,p.After)||
            ModelJson.Serialize(after.Graph.Native)!=ModelJson.Serialize(old with{Columns=old.Columns.SetItem(1,old.Columns[1] with{Nullable=p.After.Nullable})})||
            !LayoutAfter(r,after)||after.Security!=prior.Security||after.Counters!=prior.Counters||after.SelectedNulls!=prior.SelectedNulls||!N.SameRows(prior.Rows,after.Rows)||
            after.Graph.Physical.Identity!=prior.Graph.Physical.Identity||after.Graph.Physical.Objects.Count!=prior.Graph.Physical.Objects.Count)return false;
        return prior.Graph.Physical.Objects.All(x=>after.Graph.Physical.Objects.TryGetValue(x.Key,out var actual)&&(x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
    // Fixed categories are diagnostics only. The original complete Post
    // and Same predicates still decide authorization and success.
    internal static string PostFailure(Review r,Side? after)
    {
        if(after is null)return "unobserved";
        var p=r.Proposal;var prior=r.Target;var old=prior.Graph.Native;
        if(after.Graph.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint)return "catalog";
        if(after.Selected!=r.Source.Selected)return "selected_shape";
        if(after.UnrelatedStatisticsSha256!=prior.UnrelatedStatisticsSha256)return "unrelated_statistics";
        if(!after.Graph.Native.Partitions.SequenceEqual(old.Partitions))return "heap_partition";
        if(!LayoutAfter(r,after))return "allocation_layout";
        if(!Valid(after,p,p.After))return "side_invalid";
        if(ModelJson.Serialize(after.Graph.Native)!=ModelJson.Serialize(old with{Columns=old.Columns.SetItem(1,old.Columns[1] with{Nullable=p.After.Nullable})}))return "native_graph";
        if(after.Security!=prior.Security)return "permissions";
        if(after.Counters!=prior.Counters)return "counters";
        if(after.SelectedNulls!=prior.SelectedNulls||!N.SameRows(prior.Rows,after.Rows))return "complete_rows";
        return "physical_inventory";
    }
    internal static async Task<Witness> VerifyBefore(Review r,Approval approval,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(Accepts(r,approval)&&r.Consume()&&src!=writer&&st.Connection==src&&wt.Connection==writer&&wt.IsolationLevel==IsolationLevel.Serializable,"additional_direct_consent");
        var p=r.Proposal;var b=await Read(writer,wt,p,r.TargetCatalog,p.Before,true,ct);var a=await Read(src,st,p,r.SourceCatalog,p.After,false,ct);
        Need(Same(r.Source,a)&&b is not null&&b.Principal!=r.Target.Principal&&Same(r.Target,b,false)&&(!p.Tighten||b.SelectedNulls==0),"additional_direct_stale");return new(r,writer,wt,b!.Principal);
    }
    internal static async Task CheckBoundary(Review r,Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Verified is null&&st.Connection==src,"additional_direct_witness");var p=r.Proposal;
        var a=await Read(src,st,p,r.SourceCatalog,p.After,false,ct);var b=await Read(writer,wt,p,r.TargetCatalog,p.Before,true,ct);
        Need(Same(r.Source,a)&&b is not null&&b.Principal==w.Principal&&Same(r.Target,b,false)&&(!p.Tighten||b.SelectedNulls==0),"additional_direct_boundary");
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Verified is null,"additional_direct_witness");var p=r.Proposal;
        string? reason=null;
        var a=await Read(src,st,p,r.SourceCatalog,p.After,false,ct,x=>reason=x);
        Need(Same(r.Source,a),"additional_direct_after_source_"+(reason??"changed"));
        reason=null;
        var b=await Read(writer,wt,p,p.ExpectedTarget,p.After,true,ct,x=>reason=x);
        Need(b is not null,"additional_direct_after_target_unobserved_"+(reason??"unknown"));
        Need(b!.Principal==w.Principal,"additional_direct_after_writer_principal");
        if(!Post(r,b))throw new PlanBlockedException("additional_direct_after_target_"+PostFailure(r,b),"Exact additional direct nullability proof unavailable; no historical fill.");
        w.AddedOverflow=r.Physical is not null?r.Target.PhysicalLayout.AddedOverflow(b.PhysicalLayout,r.Target.Graph.Native.Filegroup):null;
        Need((w.AddedOverflow is not null)==(r.Physical is not null),"additional_direct_physical_witness");
        w.Verified=b;
    }
    internal static async Task VerifyReadback(Review r,Witness w,SqlConnection db,SqlTransaction tx,bool rollback,CancellationToken ct)
    {
        var p=r.Proposal;var actual=await Read(db,tx,p,rollback?r.TargetCatalog:p.ExpectedTarget,rollback?p.Before:p.After,false,ct);
        Need(w.Review==r&&w.Verified is not null&&(rollback?Same(r.Target,actual):actual is not null&&actual.Principal==r.Target.Principal&&Post(r,actual)&&Same(w.Verified,actual,false)&&w.AddedOverflow==(r.Physical is not null?r.Target.PhysicalLayout.AddedOverflow(actual.PhysicalLayout,r.Target.Graph.Native.Filegroup):null)),rollback?"additional_direct_rollback":"additional_direct_commit");
    }
}
