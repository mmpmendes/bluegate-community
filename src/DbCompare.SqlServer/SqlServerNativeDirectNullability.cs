using System.Collections.Immutable;
using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Closed native boundary. No automatic Apply admission, role/permission
// changes, fill, rebuilding, or arbitrary SQL. True owner reference is an
// independent read-only observation, never the writer.
internal static class SqlServerNativeDirectNullability
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Side(SqlServerDirectNullabilityContract.NativeAclObservation Acl,string PhysicalInventory);
    internal sealed record Review(SqlServerDirectNullabilityContract.Review Contract,Side Source,Side Target,CatalogSnapshot SourceCatalog,CatalogSnapshot TargetCatalog);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=tx;
        internal ImmutableArray<ImmutableArray<NativeScalarValue>> Rows{get;}=rows;
        internal Side? Verified{get;set;}
    }
    static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    static bool? Flag(object a)=>a switch{1=>true,0=>false,_=>null};
    static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact native direct nullability evidence unavailable.");}
    internal static bool ExactJsonArray(string text)
    {
        if(string.IsNullOrWhiteSpace(text)||text.Length>8*1024*1024)return false;
        try{return JsonNode.Parse(text) is JsonArray;}
        catch(System.Text.Json.JsonException){return false;}
    }
    static async Task<string[]?> JsonParts(SqlCommand command,int count,CancellationToken token)
    {
        var parts=new List<string>();
        await using var reader=await command.ExecuteReaderAsync(token);
        do
        {
            // SQL returns one explicit scalar array per result set, even for
            // a legitimate empty catalogue section. Never infer [] from an
            // absent result, SQL NULL, truncated/malformed JSON, or extra row.
            if(reader.FieldCount!=1||!await reader.ReadAsync(token)||reader.IsDBNull(0))return null;
            var value=reader.GetString(0);
            if(!ExactJsonArray(value)||await reader.ReadAsync(token))return null;
            parts.Add(value);
        }while(await reader.NextResultAsync(token));
        return parts.Count==count?parts.ToArray():null;
    }
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,SqlServerDirectNullabilityContract.Proposal proposal,
        CatalogSnapshot expected,ImmutableArray<NativeScalarColumn> shapes,CancellationToken token,bool fillStatistics=false)
    {
        if(tx.Connection!=db)return null;
        var scoped=await SqlServerAdapter.CapturePermissionTargetsInTransaction(db,tx,token);
        var observed=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(scoped.Snapshot.Fingerprint!=expected.Fingerprint||observed.Snapshot.Fingerprint!=expected.Fingerprint||
            !observed.Drop.DdlSafe||!observed.Drop.Objects.TryGetValue(proposal.Table.Id,out var physical))return null;
        await using var access=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND "+
            "HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 AND "+
            string.Join(" AND ",new[]{"database_permissions","database_principals","database_role_members","tables","schemas","columns","objects","indexes","partitions","allocation_units","index_columns","stats"}.Select(n=>"HAS_PERMS_BY_NAME('sys."+n+"','OBJECT','SELECT')=1"))+(fillStatistics?" AND HAS_PERMS_BY_NAME('sys.stats_columns','OBJECT','SELECT')=1":"")+" THEN 1 ELSE 0 END,"+
            "CASE WHEN USER_NAME()=N'dbo' AND IS_SRVROLEMEMBER('sysadmin')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=SUSER_SID(ORIGINAL_LOGIN())) THEN 1 ELSE 0 END,"+
            "CASE WHEN SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) THEN 1 ELSE 0 END,IS_SRVROLEMEMBER('sysadmin'),IS_MEMBER('db_owner'),"+
            "HAS_PERMS_BY_NAME(NULL,NULL,'CONTROL SERVER'),HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CONTROL'),HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER'),"+
            "HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT'),HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE'),CONVERT(varchar(256),SUSER_SID(ORIGINAL_LOGIN()),2),"+
            "(SELECT CONVERT(varchar(256),sid,2) FROM sys.database_principals WHERE principal_id=DATABASE_PRINCIPAL_ID()),DATABASE_PRINCIPAL_ID(),ORIGINAL_LOGIN(),USER_NAME();");
        access.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(proposal.Table.Schema)+"."+Q(proposal.Table.Name);
        bool owner;string principal;SqlServerDirectNullabilityContract.EffectiveAccess rights;
        await using(var r=await access.ExecuteReaderAsync(token))
        {
            if(!await r.ReadAsync(token)||Flag(r.GetValue(0))!=true||Enumerable.Range(10,5).Any(r.IsDBNull))return null;
            owner=Flag(r.GetValue(1))==true;rights=new(Flag(r.GetValue(2)),Flag(r.GetValue(3)),Flag(r.GetValue(4)),Flag(r.GetValue(5)),Flag(r.GetValue(6)),
                Flag(r.GetValue(7)),Flag(r.GetValue(8)),Flag(r.GetValue(9)));
            principal=ModelJson.Hash(ModelJson.Serialize(Enumerable.Range(10,5).Select(r.GetValue).ToArray()));
            if(await r.ReadAsync(token))return null;
        }
        await using var sec=Query(db,tx,"""
SELECT ISNULL((SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state
FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role
FROM sys.database_principals ORDER BY principal_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
""");
        var security=await JsonParts(sec,3,token);if(security is null)return null;
        var securityHash=ModelJson.Hash(ModelJson.Serialize(security));
        await using var raw=Query(db,tx,"""
SELECT ISNULL((SELECT t.object_id,t.schema_id,CONVERT(varchar(30),t.create_date,126) created,t.max_column_id_used,t.principal_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.object_id=@obj AND t.schema_id=@schema
 AND t.principal_id IS NULL AND s.name=N'dbo' AND s.principal_id=1 FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT column_id,name,system_type_id,user_type_id,max_length,precision,scale,collation_name,is_nullable,default_object_id,rule_object_id,
 is_identity,is_computed,is_sparse,is_hidden,is_ansi_padded
FROM sys.columns WHERE object_id=@obj ORDER BY column_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT object_id,name,type,parent_object_id,CONVERT(varchar(30),create_date,126) created,CONVERT(varchar(30),modify_date,126) modified
FROM sys.objects WHERE parent_object_id=@obj ORDER BY object_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT index_id,name,type,data_space_id,is_unique,is_primary_key,is_unique_constraint,is_disabled,has_filter
FROM sys.indexes WHERE object_id=@obj ORDER BY index_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT index_id,partition_number,partition_id,hobt_id,data_compression FROM sys.partitions WHERE object_id=@obj ORDER BY index_id,partition_number FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT p.index_id,p.partition_number,a.allocation_unit_id,a.type FROM sys.partitions p JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=@obj ORDER BY p.index_id,p.partition_number,a.allocation_unit_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT index_id,index_column_id,column_id,key_ordinal,is_included_column,is_descending_key
FROM sys.index_columns WHERE object_id=@obj ORDER BY index_id,index_column_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
SELECT ISNULL((SELECT stats_id,name,auto_created,user_created,no_recompute,has_filter FROM sys.stats WHERE object_id=@obj ORDER BY stats_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
""");
        if(fillStatistics)raw.CommandText=raw.CommandText.Replace(
            "SELECT ISNULL((SELECT stats_id,name,auto_created,user_created,no_recompute,has_filter FROM sys.stats WHERE object_id=@obj ORDER BY stats_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');",
            """
SELECT ISNULL((SELECT s.stats_id,s.name,s.auto_created,s.user_created,s.no_recompute,s.has_filter,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=s.object_id AND i.index_id=s.stats_id) THEN 1 ELSE 0 END) AS index_backed,
 JSON_QUERY((SELECT c.stats_column_id,c.column_id FROM sys.stats_columns c WHERE c.object_id=s.object_id AND c.stats_id=s.stats_id ORDER BY c.stats_column_id FOR JSON PATH, INCLUDE_NULL_VALUES)) AS stats_columns
 FROM sys.stats s WHERE s.object_id=@obj ORDER BY s.stats_id FOR JSON PATH, INCLUDE_NULL_VALUES),N'[]');
""",StringComparison.Ordinal);
        raw.Parameters.Add("@obj",SqlDbType.Int).Value=physical.ObjectId;raw.Parameters.Add("@schema",SqlDbType.Int).Value=physical.SchemaId;
        var inventory=await JsonParts(raw,8,token);if(inventory is null)return null;
        var table=JsonNode.Parse(inventory[0])!.AsArray();var cols=JsonNode.Parse(inventory[1])!.AsArray();
        var indexes=JsonNode.Parse(inventory[3])!.AsArray();var partitions=JsonNode.Parse(inventory[4])!.AsArray();
        var allocations=JsonNode.Parse(inventory[5])!.AsArray();
        if(table.Count!=1||table[0]?["max_column_id_used"]?.GetValue<int>()!=shapes.Length||cols.Count!=shapes.Length||
            indexes.Count==0||partitions.Count==0)return null;
        if(allocations.Count==0)
        {
            // An absent allocation is not equivalent to missing metadata.
            // Admitted only for a precisely observed empty ordinary heap, no
            // indexes, complete catalog SELECT and independently empty rows.
            // Postcondition still requires exact native allocation inventory.
            if(!EmptyHeapShape(indexes,partitions)||rights.Select!=true)return null;
            await using var empty=Query(db,tx,"SELECT TOP(1) 1 FROM "+Q(proposal.Table.Schema)+"."+Q(proposal.Table.Name)+";");
            if(await empty.ExecuteScalarAsync(token) is not null)return null;
        }
        for(int i=0;i<shapes.Length;i++)
        {
            var c=cols[i];var s=shapes[i];var obj=expected.Objects.SingleOrDefault(o=>o.Key==s.Key);
            if(obj is null||JsonNode.Parse(obj.Definition) is not JsonObject j||SqlServerAppendColumnType.FromCatalog(j) is not {} typed||
                typed.Spec!=s.Type||c?["column_id"]?.GetValue<int>()!=s.Ordinal||c["name"]?.GetValue<string>()!=s.Key.Name||
                c["system_type_id"]?.GetValue<int>()!=typed.SystemTypeId||c["user_type_id"]?.GetValue<int>()!=typed.SystemTypeId||
                c["max_length"]?.GetValue<int>()!=typed.Bytes||c["precision"]?.GetValue<int>()!=typed.Precision||
                c["scale"]?.GetValue<int>()!=typed.Scale||c["collation_name"]?.GetValue<string>()!=s.Type.Collation?.Name||
                c["is_nullable"]?.GetValue<bool>()!=s.Nullable)return null;
        }
        return new(new(expected.Fingerprint,observed.Drop,scoped.Visibility,scoped.Rows,securityHash,principal,true,owner,rights),
            ModelJson.Serialize(inventory));
    }
    internal static bool Same(Side? a,Side? b)=>a is not null&&b is not null&&a.Acl.CatalogFingerprint==b.Acl.CatalogFingerprint&&
        a.Acl.SecurityInventorySha256==b.Acl.SecurityInventorySha256&&a.Acl.PrincipalIdentitySha256==b.Acl.PrincipalIdentitySha256&&
        a.Acl.Visibility==b.Acl.Visibility&&a.Acl.ActualOwnerReference==b.Acl.ActualOwnerReference&&a.Acl.Access==b.Acl.Access&&
        a.PhysicalInventory==b.PhysicalInventory&&SqlServerDropExport.SameObservation(a.Acl.Physical,b.Acl.Physical)&&a.Acl.Rows.OrderBy(x=>ModelJson.Serialize(x),StringComparer.Ordinal).SequenceEqual(b.Acl.Rows.OrderBy(x=>ModelJson.Serialize(x),StringComparer.Ordinal));
    // Normalize only the selected native is_nullable flag, not physical heap,
    // index allocation, constraint identity, stats, or any unselected column.
    internal static bool PhysicalAfter(SqlServerDirectNullabilityContract.Proposal p,string before,string after)
    {
        try
        {
            var a=System.Text.Json.JsonSerializer.Deserialize<string[]>(before);var b=System.Text.Json.JsonSerializer.Deserialize<string[]>(after);
            if(a is not {Length:8}||b is not {Length:8})return false;
            var old=JsonNode.Parse(a[1])!.AsArray();var next=JsonNode.Parse(b[1])!.AsArray();var ix=p.Before.Single(c=>c.Key==p.Column).Ordinal-1;
            if(ix<0||ix>=old.Count||old.Count!=next.Count||old[ix]?["is_nullable"]?.GetValue<bool>()!=p.Before[ix].Nullable||
                next[ix]?["is_nullable"]?.GetValue<bool>()!=p.After[ix].Nullable)return false;
            old[ix]!["is_nullable"]=p.After[ix].Nullable;
            return JsonNode.DeepEquals(old,next)&&Enumerable.Range(0,8).Where(i=>i!=1).All(i=>a[i]==b[i]);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return false;}
    }
    // Independent SQL Server 2022 references establish that UPDATE may
    // create one automatic statistic and ALTER may invalidate it. Permit
    // only the native, single selected-column, non-index/user profile.
    // No application-issued CREATE/DROP STATISTICS, no changes to any
    // other native inventory, and no normalization of unrelated columns.
    private static bool FillStatisticsTransition(SqlServerDirectNullabilityContract.Proposal p,string before,string after,
        bool allowCreate,bool allowDrop,bool changedNullability)
    {
        try
        {
            var a=System.Text.Json.JsonSerializer.Deserialize<string[]>(before);var b=System.Text.Json.JsonSerializer.Deserialize<string[]>(after);
            if(a is not {Length:8}||b is not {Length:8})return false;
            var ordinal=p.Before.Single(c=>c.Key==p.Column).Ordinal;
            var prior=JsonNode.Parse(a[7])!.AsArray();var current=JsonNode.Parse(b[7])!.AsArray();
            bool Complete(JsonNode? n)=>n is JsonObject&&n["stats_id"]?.GetValue<int>()>0&&n["name"]?.GetValue<string>() is {Length:>0}&&
                n["auto_created"]?.GetValue<bool>() is not null&&n["user_created"]?.GetValue<bool>() is not null&&
                n["no_recompute"]?.GetValue<bool>() is not null&&n["has_filter"]?.GetValue<bool>() is not null&&
                n["index_backed"]?.GetValue<bool>() is not null&&n["stats_columns"] is JsonArray {Count:>0} columns&&
                columns.All(c=>c?["stats_column_id"]?.GetValue<int>()>0&&c?["column_id"]?.GetValue<int>()>0);
            bool SelectedAuto(JsonNode? n)=>n?["auto_created"]?.GetValue<bool>()==true&&n["user_created"]?.GetValue<bool>()==false&&
                n["no_recompute"]?.GetValue<bool>()==false&&n["has_filter"]?.GetValue<bool>()==false&&n["index_backed"]?.GetValue<bool>()==false&&
                n["stats_columns"] is JsonArray {Count:1} c&&c[0]?["stats_column_id"]?.GetValue<int>()==1&&c[0]?["column_id"]?.GetValue<int>()==ordinal;
            if(!prior.All(Complete)||!current.All(Complete))return false;
            var old=prior.ToDictionary(n=>n!["stats_id"]!.GetValue<int>());var live=current.ToDictionary(n=>n!["stats_id"]!.GetValue<int>());
            if(live.Any(x=>old.TryGetValue(x.Key,out var previous)&&!JsonNode.DeepEquals(previous,x.Value)))return false;
            var created=live.Where(x=>!old.ContainsKey(x.Key)).ToArray();var deleted=old.Where(x=>!live.ContainsKey(x.Key)).ToArray();
            if(created.Length>1||deleted.Length>1||created.Any(x=>!allowCreate||!SelectedAuto(x.Value))||
                deleted.Any(x=>!allowDrop||!SelectedAuto(x.Value)))return false;
            b[7]=a[7];
            return changedNullability?PhysicalAfter(p,before,ModelJson.Serialize(b)):a.SequenceEqual(b);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return false;}
    }
    internal static bool PhysicalAfterExistingFillUpdate(SqlServerDirectNullabilityContract.Proposal p,string before,string after)=>
        FillStatisticsTransition(p,before,after,true,false,false);
    internal static bool PhysicalAfterExistingFill(SqlServerDirectNullabilityContract.Proposal p,string before,string after)=>
        FillStatisticsTransition(p,before,after,false,true,true);
    // SQL Server can retain a newly created optimizer statistic even when
    // the whole UPDATE + ALTER transaction has rolled back. Require it to be
    // the same statistic actually observed in that fill transaction.
    internal static bool PhysicalAfterExistingFillRollback(SqlServerDirectNullabilityContract.Proposal p,string before,string updated,string actual)
    {
        if(!PhysicalAfterExistingFillUpdate(p,before,updated)||!PhysicalAfterExistingFillUpdate(p,before,actual))return false;
        try
        {
            var u=System.Text.Json.JsonSerializer.Deserialize<string[]>(updated)!;
            var a=System.Text.Json.JsonSerializer.Deserialize<string[]>(actual)!;
            var expected=JsonNode.Parse(u[7])!.AsArray();var returned=JsonNode.Parse(a[7])!.AsArray();
            return returned.All(n=>expected.Any(e=>JsonNode.DeepEquals(n,e)));
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return false;}
    }
    internal static string PhysicalAfterMismatch(SqlServerDirectNullabilityContract.Proposal p,string before,string after)
    {
        try
        {
            var a=System.Text.Json.JsonSerializer.Deserialize<string[]>(before);var b=System.Text.Json.JsonSerializer.Deserialize<string[]>(after);
            if(a is not {Length:8}||b is not {Length:8})return "inventory";
            var old=JsonNode.Parse(a[1])!.AsArray();var next=JsonNode.Parse(b[1])!.AsArray();var ix=p.Before.Single(c=>c.Key==p.Column).Ordinal-1;
            if(ix<0||ix>=old.Count||old.Count!=next.Count||old[ix]?["is_nullable"]?.GetValue<bool>()!=p.Before[ix].Nullable||
                next[ix]?["is_nullable"]?.GetValue<bool>()!=p.After[ix].Nullable)return "column_nullability";
            old[ix]!["is_nullable"]=p.After[ix].Nullable;
            if(!JsonNode.DeepEquals(old,next))return "columns";
            string[] labels=["table","columns","components","indexes","partitions","allocation","index_columns","statistics"];
            return string.Join("_",Enumerable.Range(0,8).Where(j=>j!=1&&a[j]!=b[j]).Select(j=>labels[j]));
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return "inventory";}
    }
    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey column,SqlConnection src,SqlTransaction st,
        SqlConnection target,SqlTransaction tt,CancellationToken token)
    {
        var p=SqlServerDirectNullabilityContract.Analyze(report.Source,report.Target,column);
        if(p is null||src==target)return null;
        var a=await Read(src,st,p,report.Source,p.After,token);var b=await Read(target,tt,p,report.Target,p.Before,token);
        var bound=SqlServerDirectNullabilityContract.Bind(report,request,column,a?.Acl,b?.Acl);
        return bound is null||a is null||b is null?null:new(bound,a,b,report.Source,report.Target);
    }
    internal static string Digest(Review r)=>ModelJson.Hash(ModelJson.Serialize(new{r.Contract.ReviewSha256,r.Source.PhysicalInventory,Target=r.Target.PhysicalInventory}));
    internal static bool EmptyHeapShape(JsonArray indexes,JsonArray partitions)=>
        indexes.Count==1&&partitions.Count==1&&indexes[0]?["index_id"]?.GetValue<int>()==0&&indexes[0]?["type"]?.GetValue<int>()==0&&
        partitions[0]?["index_id"]?.GetValue<int>()==0&&partitions[0]?["partition_number"]?.GetValue<int>()==1&&
        partitions[0]?["partition_id"]?.GetValue<long>()>0&&partitions[0]?["hobt_id"]?.GetValue<long>()>0&&partitions[0]?["data_compression"]?.GetValue<int>()==0;
    static bool Bytes(NativeScalarKind k)=>k is NativeScalarKind.Char or NativeScalarKind.VarChar or NativeScalarKind.NChar or NativeScalarKind.NVarChar or NativeScalarKind.Binary or NativeScalarKind.VarBinary;
    private static NativeScalarValue Value(SqlDataReader r,int i,NativeScalarSpec s)
    {
        if(r.IsDBNull(i))return NativeScalarValue.Null;
        if(Bytes(s.Kind)&&r.GetFieldType(i)==typeof(byte[]))return NativeScalarValue.NativeBytes(r.GetFieldValue<byte[]>(i).ToImmutableArray());
        return s.Kind switch
        {
            NativeScalarKind.TinyInt=>NativeScalarValue.Integer(r.GetByte(i)),NativeScalarKind.SmallInt=>NativeScalarValue.Integer(r.GetInt16(i)),
            NativeScalarKind.Int=>NativeScalarValue.Integer(r.GetInt32(i)),NativeScalarKind.BigInt=>NativeScalarValue.Integer(r.GetInt64(i)),
            NativeScalarKind.Bit=>NativeScalarValue.Boolean(r.GetBoolean(i)),
            NativeScalarKind.UniqueIdentifier=>new(NativeScalarValueKind.Guid,r.GetGuid(i).ToString("D")),
            NativeScalarKind.Decimal or NativeScalarKind.Numeric when r.GetSqlDecimal(i).Scale==s.Scale=>Numeric(r.GetSqlDecimal(i)),
            NativeScalarKind.Date when r.GetDateTime(i).Kind==DateTimeKind.Unspecified&&r.GetDateTime(i).TimeOfDay==TimeSpan.Zero=>
                new(NativeScalarValueKind.Temporal,DateOnly.FromDateTime(r.GetDateTime(i)).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)),
            NativeScalarKind.Time=>new(NativeScalarValueKind.Temporal,TimeOnly.FromTimeSpan(r.GetTimeSpan(i)).ToString("HH:mm:ss.fffffff",CultureInfo.InvariantCulture)),
            NativeScalarKind.DateTime2 when r.GetDateTime(i).Kind==DateTimeKind.Unspecified=>new(NativeScalarValueKind.Temporal,r.GetDateTime(i).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff",CultureInfo.InvariantCulture)),
            NativeScalarKind.DateTimeOffset=>new(NativeScalarValueKind.Temporal,r.GetDateTimeOffset(i).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz",CultureInfo.InvariantCulture)),
            _=>throw new PlanBlockedException("native_nullability_row_type","Native exact typed witness unavailable.")
        };
    }
    static NativeScalarValue Numeric(SqlDecimal n)
    {
        BigInteger magnitude=0;var words=n.Data;for(int k=words.Length-1;k>=0;k--)magnitude=(magnitude<<32)+(uint)words[k];
        if(!n.IsPositive)magnitude=-magnitude;return NativeScalarValue.ExactNumeric(magnitude.ToString(CultureInfo.InvariantCulture),n.Scale);
    }
    internal static async Task<ImmutableArray<ImmutableArray<NativeScalarValue>>> Rows(SqlConnection db,SqlTransaction tx,
        SqlServerDirectNullabilityContract.Proposal p,bool after,bool locked,CancellationToken token)
    {
        Need(tx.Connection==db&&(!locked||tx.IsolationLevel==IsolationLevel.Serializable),"native_nullability_transaction");
        var shapes=after?p.After:p.Before;
        var sql="SELECT TOP (10001) "+string.Join(",",shapes.Select(s=>Bytes(s.Type.Kind)?"CONVERT(varbinary(8000),"+Q(s.Key.Name)+")":Q(s.Key.Name)))+
            " FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+(locked?" WITH (TABLOCKX,HOLDLOCK)":"")+";";
        await using var q=Query(db,tx,sql);await using var r=await q.ExecuteReaderAsync(token);
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        while(await r.ReadAsync(token))
        {
            Need(rows.Count<10000,"native_nullability_row_limit");var row=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<shapes.Length;i++)
            {
                var v=Value(r,i,shapes[i].Type);bytes+=5+(v.Bytes.IsDefault?(v.Text?.Length??0)*3:v.Bytes.Length);
                Need(bytes<=8L*1024*1024,"native_nullability_row_limit");row.Add(v);
            }
            rows.Add(row.ToImmutable());
        }
        return rows.ToImmutable();
    }
    internal static bool SameRows(ImmutableArray<NativeScalarColumn> shapes,ImmutableArray<ImmutableArray<NativeScalarValue>> a,ImmutableArray<ImmutableArray<NativeScalarValue>> b)
    {
        const string id="sql_direct_nullability_rollback_v1";var limit=new NativeScalarWitnessLimits(10000,8L*1024*1024);
        return NativeScalarWitness.SameValues(NativeScalarWitness.Capture(shapes,a,limit,projection:id),NativeScalarWitness.Capture(shapes,b,limit,projection:id));
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var p=r.Contract.Proposal;
        Need(source!=writer&&st.Connection==source&&wt.Connection==writer&&wt.IsolationLevel==IsolationLevel.Serializable,"native_nullability_transaction");
        var rows=await Rows(writer,wt,p,false,true,token);
        Need(SqlServerDirectNullabilityContract.HistoricalRows(p,rows,rows) is not null,"native_nullability_historical_null");
        var a=await Read(source,st,p,r.SourceCatalog,p.After,token);var b=await Read(writer,wt,p,r.TargetCatalog,p.Before,token);
        Need(Same(r.Source,a)&&b is not null&&r.Target.PhysicalInventory==b.PhysicalInventory&&SqlServerDirectNullabilityContract.WriterMatches(r.Contract,b.Acl),"native_nullability_stale");
        return new(r,writer,wt,rows);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        var p=r.Contract.Proposal;Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Verified is null,"native_nullability_witness");
        var rows=await Rows(writer,wt,p,true,true,token);
        Need(SqlServerDirectNullabilityContract.HistoricalRows(p,w.Rows,rows) is not null,"native_nullability_values");
        var a=await Read(source,st,p,r.SourceCatalog,p.After,token);var b=await Read(writer,wt,p,p.ExpectedTarget,p.After,token);
        Need(Same(r.Source,a)&&b is not null&&SqlServerDirectNullabilityContract.WriterMatches(r.Contract,b.Acl,true)&&
            PhysicalAfter(p,r.Target.PhysicalInventory,b.PhysicalInventory),"native_nullability_postcondition");w.Verified=b;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Contract.Proposal;
        Need(w.Review==r&&w.Verified is not null&&Same(r.Target,await Read(reader,tx,p,r.TargetCatalog,p.Before,token))&&
            SameRows(p.Before,w.Rows,await Rows(reader,tx,p,false,false,token)),"native_nullability_rollback");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Contract.Proposal;var actual=await Read(reader,tx,p,p.ExpectedTarget,p.After,token);
        Need(w.Review==r&&w.Verified is not null&&actual is not null&&w.Verified.PhysicalInventory==actual.PhysicalInventory&&
            actual.Acl.PrincipalIdentitySha256==r.Target.Acl.PrincipalIdentitySha256&&actual.Acl.ActualOwnerReference==r.Target.Acl.ActualOwnerReference&&
            actual.Acl.SecurityInventorySha256==r.Target.Acl.SecurityInventorySha256&&
            SqlServerDropExport.SameObservation(w.Verified.Acl.Physical,actual.Acl.Physical)&&
            new SqlServerAdapter.NullabilityPermissionEvidence(r.Target.Acl.Rows,r.Target.Acl.Visibility).PreservedBy(new(actual.Acl.Rows,actual.Acl.Visibility))&&
            SqlServerDirectNullabilityContract.HistoricalRows(p,w.Rows,await Rows(reader,tx,p,true,false,token)) is not null,"native_nullability_commit");
    }
}
