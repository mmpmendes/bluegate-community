using System.Buffers;
using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace DbCompare.Data;
internal sealed class ProviderWireMetrics : IDisposable
{
    private readonly MeterListener listener=new();
    private long reads,writes,measurements;
    public ProviderWireMetrics()
    {
        listener.InstrumentPublished=(instrument,meter)=>{
            if(instrument.Meter.Name=="Npgsql"&&instrument.Name is "db.client.operation.npgsql.bytes_read" or "db.client.operation.npgsql.bytes_written")
                meter.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((i,v,_,_)=>{
            if(i.Name.EndsWith("bytes_read",StringComparison.Ordinal))Interlocked.Add(ref reads,v);else Interlocked.Add(ref writes,v);
            Interlocked.Increment(ref measurements);
        });
        listener.Start();
    }
    public (long? Read,long? Written) Values=>Interlocked.Read(ref measurements)==0?(null,null):(Interlocked.Read(ref reads),Interlocked.Read(ref writes));
    public void Dispose()=>listener.Dispose();
}
public sealed class DataSession : IAsyncDisposable
{
    private readonly DbConnection db;
    private readonly DbTransaction tx;
    private readonly NpgsqlDataSource? dataSource;
    public Engine Engine{get;}
    public EndpointIdentity Identity{get;}
    private DataSession(Engine engine,EndpointIdentity identity,DbConnection db,DbTransaction tx,NpgsqlDataSource? ds)
    { Engine=engine;Identity=identity;this.db=db;this.tx=tx;dataSource=ds; }
    public static async Task<DataSession> Open(Endpoint endpoint,bool allowLockingRead,CancellationToken token,bool write=false)
    {
        if(endpoint.Engine==Engine.SqlServer)
        {
            SqlConnectionStringBuilder b;
            try{b=new(endpoint.GetConnectionString()){Pooling=false};}catch(ArgumentException){throw new PlanBlockedException("invalid_connection","Invalid SQL Server connection");}
            var local=endpoint.AllowInsecureLocalLab&&b.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal)&&b.InitialCatalog=="dbcmp";
            if(endpoint.AllowInsecureLocalLab&&!local)throw new PlanBlockedException("invalid_lab_endpoint","Lab requires loopback and dbcmp");
            if(!local&&(b.TrustServerCertificate||b.Encrypt==SqlConnectionEncryptOption.Optional))throw new PlanBlockedException("tls_required","SQL Server TLS validation required");
            if(string.IsNullOrWhiteSpace(b.DataSource)||string.IsNullOrWhiteSpace(b.InitialCatalog))throw new PlanBlockedException("explicit_database_required","Explicit database required");
            var connection=new SqlConnection(b.ConnectionString){StatisticsEnabled=true};
            try
            {
                await connection.OpenAsync(token);
                await using var q=connection.CreateCommand();
                q.CommandText="SELECT snapshot_isolation_state FROM sys.databases WHERE database_id=DB_ID()";
                var snapshot=Convert.ToInt32(await q.ExecuteScalarAsync(token),CultureInfo.InvariantCulture)==1;
                if(!write&&!snapshot&&!allowLockingRead)throw new PlanBlockedException("snapshot_unavailable","SQL Server snapshot isolation unavailable; explicit locking-read approval required (no database setting is changed)");
                var transaction=await connection.BeginTransactionAsync(!write&&snapshot?IsolationLevel.Snapshot:IsolationLevel.Serializable,token);
                return new(endpoint.Engine,new(b.DataSource,b.InitialCatalog),connection,transaction,null);
            }
            catch {await connection.DisposeAsync();throw;}
        }
        else
        {
            NpgsqlConnectionStringBuilder b;
            try{b=new(endpoint.GetConnectionString()){Pooling=false};}catch(ArgumentException){throw new PlanBlockedException("invalid_connection","Invalid PostgreSQL connection");}
            var local=endpoint.AllowInsecureLocalLab&&b.Host=="127.0.0.1"&&b.Database=="dbcmp";
            if(endpoint.AllowInsecureLocalLab&&!local)throw new PlanBlockedException("invalid_lab_endpoint","Lab requires loopback and dbcmp");
            if(!local&&b.SslMode!=SslMode.VerifyFull)throw new PlanBlockedException("tls_required","PostgreSQL TLS VerifyFull required");
            if(string.IsNullOrWhiteSpace(b.Host)||string.IsNullOrWhiteSpace(b.Database)||b.Host.Contains(','))throw new PlanBlockedException("explicit_database_required","Single explicit host and database required");
            var sourceBuilder=new NpgsqlDataSourceBuilder(b.ConnectionString){Name="dbcompare-data"};
            var ds=sourceBuilder.Build();NpgsqlConnection? connection=null;DbTransaction? transaction=null;
            try
            {
                connection=await ds.OpenConnectionAsync(token);
                transaction=await connection.BeginTransactionAsync(write?IsolationLevel.Serializable:IsolationLevel.RepeatableRead,token);
                await using(var q=connection.CreateCommand()){q.Transaction=(NpgsqlTransaction)transaction;q.CommandText=(write?"SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='30s'; ":"SET TRANSACTION READ ONLY; ")+"SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on; SET LOCAL TIME ZONE 'UTC'; SET LOCAL DateStyle TO 'ISO,YMD';";await q.ExecuteNonQueryAsync(token);}
                return new(endpoint.Engine,new(b.Host+":"+b.Port,b.Database),connection,transaction,ds);
            }
            catch{if(transaction is not null)await transaction.DisposeAsync();if(connection is not null)await connection.DisposeAsync();await ds.DisposeAsync();throw;}
        }
    }
    public DbConnection Connection=>db;
    public DbTransaction Transaction=>tx;
    public async Task<PhysicalDatabase> ActualIdentity(CancellationToken token)
    {
        var sql=Engine==Engine.SqlServer?"SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')), DB_NAME(), CONVERT(nvarchar(40),DB_ID()), COALESCE(CONVERT(nvarchar(128),CONNECTIONPROPERTY('local_net_address')),''), COALESCE(CONVERT(nvarchar(20),CONNECTIONPROPERTY('local_tcp_port')),'')":"SELECT current_database(), current_database(), oid::text, COALESCE(inet_server_addr()::text,''), COALESCE(inet_server_port()::text,'') FROM pg_catalog.pg_database WHERE datname=current_database()";
        PhysicalDatabase id;
        await using(var q=Command(sql))await using(var r=await q.ExecuteReaderAsync(token))
        {if(!await r.ReadAsync(token))throw new PlanBlockedException("identity_unavailable","Cannot establish actual database identity");id=new(Engine,r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4));}
        if(Engine==Engine.PostgreSql)
        {
            // Only use pg_control_system when the actual login may execute it.
            // Do not attempt a permission-denied call in the read transaction.
            await using var permission=Command("SELECT pg_catalog.has_function_privilege(current_user,'pg_catalog.pg_control_system()','EXECUTE')");
            if(Convert.ToBoolean(await permission.ExecuteScalarAsync(token)))
            {
                await using var cluster=Command("SELECT system_identifier::text FROM pg_catalog.pg_control_system()");
                id=id with{ClusterId=Convert.ToString(await cluster.ExecuteScalarAsync(token),CultureInfo.InvariantCulture)??""};
            }
        }
        return id;
    }
    public async Task<string> ActualPrincipal(CancellationToken token)
    {await using var q=Command(Engine==Engine.SqlServer?"SELECT ORIGINAL_LOGIN()":"SELECT session_user");return Convert.ToString(await q.ExecuteScalarAsync(token),CultureInfo.InvariantCulture)??throw new PlanBlockedException("principal_unavailable","Cannot establish actual login identity");}
    public async Task<string> ActualDatabasePrincipal(CancellationToken token)
    {await using var q=Command(Engine==Engine.SqlServer?"SELECT USER_NAME()":"SELECT current_user");return Convert.ToString(await q.ExecuteScalarAsync(token),CultureInfo.InvariantCulture)??throw new PlanBlockedException("principal_unavailable","Cannot establish effective database user");}
    public async Task<RelationIdentity?> ObserveRelation(TableRef table,CancellationToken token)
    {
        // SQL Server's creation time reduces object_id reuse ambiguity. PG's
        // tuple xmin and ctid detect most OID reuse without binding relfilenode,
        // which can change during legitimate rewrites. Frozen xmin is unsafe.
        var sql=Engine==Engine.SqlServer?
            "SELECT CONVERT(varchar(20),t.object_id), CONVERT(varchar(33),t.create_date,126), 'table' FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table":
            "SELECT c.oid::text, c.xmin::text, c.ctid::text FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table AND c.relkind='r'";
        await using var q=Command(sql,("schema",table.Schema),("table",table.Table));
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||r.IsDBNull(0)||r.IsDBNull(1)||r.IsDBNull(2))return null;
        var id=new RelationIdentity(Engine,r.GetString(0),r.GetString(1),r.GetString(2));
        if(Engine==Engine.PostgreSql&&id.Incarnation is "0" or "1" or "2")return null;
        return id;
    }
    public async Task CheckDdlTriggerSafety(CancellationToken token)
    {
        if(Engine==Engine.SqlServer)
        {
            // Server-scoped DDL triggers can fire on database DDL. A missing
            // row in permission-filtered sys.server_triggers is not proof.
            await using var visibility=Command("""
SELECT CASE WHEN HAS_PERMS_BY_NAME(NULL,NULL,'VIEW ANY DEFINITION')=1
 AND NOT EXISTS(SELECT 1 FROM sys.server_permissions p JOIN sys.login_token tok ON tok.principal_id=p.grantee_principal_id
 WHERE p.state='D' AND p.permission_name IN ('VIEW ANY DEFINITION','VIEW ANY SECURITY DEFINITION','VIEW ANY PERFORMANCE DEFINITION','CONTROL SERVER'))
 THEN 1 ELSE 0 END
""");
            if(Convert.ToInt32(await visibility.ExecuteScalarAsync(token))!=1||!await DependencyMetadataVisible(token))
                throw new PlanBlockedException("ddl_trigger_visibility","Complete server and database DDL trigger visibility is required; export only if unavailable.");
        }
        await using var q=Command(Engine==Engine.SqlServer?
            "SELECT (SELECT COUNT_BIG(*) FROM sys.triggers WHERE parent_class=0 AND is_disabled=0)+(SELECT COUNT_BIG(*) FROM sys.server_triggers WHERE is_disabled=0)":
            "SELECT count(*) FROM pg_catalog.pg_event_trigger WHERE evtenabled <> 'D'");
        // COUNT_BIG/count(*) both return bigint. Missing or unexpected
        // scalar values are uncertainty, not evidence that no trigger exists.
        RequireDdlTriggerCount(await q.ExecuteScalarAsync(token));
    }
    // Shared typed decision used by every actual observation. This is not a
    // permission grant, and a zero count alone does not prove global exclusion.
    internal static void RequireDdlTriggerCount(object? observed)
    {
        if(observed is not long count||count<0)
            throw new PlanBlockedException("ddl_trigger_visibility","Complete DDL trigger observation is required; export only if unavailable.");
        if(count!=0)
            throw new PlanBlockedException("ddl_triggers","Enabled database/server DDL or event triggers require manual export review");
    }
    public async Task PrepareWrite(CancellationToken token)
    {if(Engine==Engine.SqlServer){await using var q=Command("SET XACT_ABORT ON; SET LOCK_TIMEOUT 3000; SET NOCOUNT OFF;");q.CommandTimeout=30;await q.ExecuteNonQueryAsync(token);}}
    public async Task LockTable(TableRef table,CancellationToken token)
    {await using var q=Command(Engine==Engine.SqlServer?"SELECT COUNT_BIG(*) FROM "+Name(table)+" WITH (TABLOCKX,HOLDLOCK)":"LOCK TABLE "+Name(table)+" IN ACCESS EXCLUSIVE MODE");q.CommandTimeout=30;await q.ExecuteNonQueryAsync(token);}
    public async Task<int> ExecuteApproved(string sql,ImmutableArray<BoundValue> parameters,CancellationToken token)
    {if(!ReferenceEquals(tx.Connection,db))throw new PlanBlockedException("transaction_inactive","Approved mutation requires an active bound transaction");await using var q=Command(sql);q.CommandTimeout=30;foreach(var v in parameters){var p=q.CreateParameter();p.ParameterName=v.Name;p.DbType=v.Kind switch{DataKind.Binary=>DbType.Binary,DataKind.Boolean=>DbType.Boolean,_=>DbType.String};p.Value=ParameterValue(new(v.Kind,v.Value));q.Parameters.Add(p);}return await q.ExecuteNonQueryAsync(token);}
    public Task Commit(CancellationToken token)=>tx.CommitAsync(token);
    public Task Rollback(CancellationToken token)=>tx.RollbackAsync(token);
    public string Q(string value)=>Engine==Engine.SqlServer?"["+value.Replace("]","]]")+"]":"\""+value.Replace("\"","\"\"")+"\"";
    public string Name(TableRef table)=>Q(table.Schema)+"."+Q(table.Table);
    private DbCommand Command(string sql,params (string Name,object Value)[] parameters)
    {
        var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandText=sql;cmd.CommandTimeout=120;
        foreach(var (name,value) in parameters){var p=cmd.CreateParameter();p.ParameterName=name;p.Value=value;cmd.Parameters.Add(p);}
        return cmd;
    }
    private async Task Query(string sql,TableRef table,Action<DbDataReader> row,CancellationToken token)
    {
        await using var cmd=Command(sql,("schema",table.Schema),("table",table.Table));await using var r=await cmd.ExecuteReaderAsync(token);
        while(await r.ReadAsync(token))row(r);
    }
    static string? S(DbDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);
    public async Task<bool> DependencyMetadataVisible(CancellationToken token)
    {
        if(Engine==Engine.PostgreSql)return true; // catalog query failures still fail inspection
        await using var cmd=Command(SqlServerCatalogVisibility.CompleteMetadataQuery);
        var result=await cmd.ExecuteScalarAsync(token);
        return result is not null&&result!=DBNull.Value&&Convert.ToInt32(result,CultureInfo.InvariantCulture)==1;
    }

    private static DataKind SqlKind(string n)=>n.ToLowerInvariant() switch
    {
        "int" or "bigint" or "smallint" or "tinyint"=>DataKind.Integer,
        "decimal" or "numeric" or "money" or "smallmoney"=>DataKind.Decimal,
        "bit"=>DataKind.Boolean,"char" or "nchar" or "varchar" or "nvarchar"=>DataKind.Text,
        "binary" or "varbinary" or "timestamp" or "rowversion"=>DataKind.Binary,"uniqueidentifier"=>DataKind.Guid,
        "date"=>DataKind.Date,"datetime" or "datetime2" or "smalldatetime"=>DataKind.Timestamp,"datetimeoffset"=>DataKind.OffsetTimestamp,"time"=>DataKind.Time,
        "real" or "float"=>DataKind.Floating,_=>DataKind.Unsupported
    };
    private static string SqlNative(string n,int len,int precision,int scale)=>n.ToLowerInvariant() switch
    {
        "nvarchar" or "nchar"=>n+"("+(len==-1?"max":(len/2).ToString(CultureInfo.InvariantCulture))+")",
        "varchar" or "char" or "varbinary" or "binary"=>n+"("+(len==-1?"max":len.ToString(CultureInfo.InvariantCulture))+")",
        "decimal" or "numeric"=>$"{n}({precision},{scale})","datetime2" or "datetimeoffset" or "time"=>$"{n}({scale})",
        "float"=>$"{n}({precision})",_=>n
    };
    private static DataKind PgKind(string n)=>n switch
    {
        "int2" or "int4" or "int8"=>DataKind.Integer,"numeric" or "money"=>DataKind.Decimal,"bool"=>DataKind.Boolean,
        "text" or "varchar" or "bpchar"=>DataKind.Text,"bytea"=>DataKind.Binary,"uuid"=>DataKind.Guid,
        "date"=>DataKind.Date,"timestamp"=>DataKind.Timestamp,"timestamptz"=>DataKind.OffsetTimestamp,"time" or "timetz"=>DataKind.Time,
        "float4" or "float8"=>DataKind.Floating,"json" or "jsonb"=>DataKind.Json,_=>DataKind.Unsupported
    };
    public async Task<TableShape> Inspect(TableRef table,CancellationToken token)
    {
        if(string.IsNullOrEmpty(table.Schema)||string.IsNullOrEmpty(table.Table))throw new PlanBlockedException("invalid_table","Explicit schema and table required");
        var cols=new List<DataColumn>();
        var keys=new List<(string Name,string Column,int Position,bool Primary,bool NotNull,bool Enforced)>();
        var fks=new List<(string Name,TableRef Related,string Col,string RelatedCol,int Position,bool Incoming,string Delete,string Update)>();
        var found=false;var special=false;var triggers=false;var restricted=false;var sequenceDefault=false;var completeDependencyMetadata=false;var semantics=new List<string>();
        if(Engine==Engine.SqlServer)
        {
            // sys.foreign_keys/triggers/dependencies are permission-filtered:
            // a SELECT on the compared table alone does not establish visibility
            // of a referencing table. Do not certify automatic writes without
            // database-wide metadata visibility for this actual login.
            completeDependencyMetadata=await DependencyMetadataVisible(token);
            await Query("""
SELECT CAST(CASE WHEN t.temporal_type<>0 OR t.is_memory_optimized=1 OR t.is_filetable=1 OR t.is_external=1 OR t.is_node=1 OR t.is_edge=1 OR EXISTS(SELECT 1 FROM sys.security_predicates p WHERE p.target_object_id=t.object_id) THEN 1 ELSE 0 END AS bit),
 CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.triggers tr WHERE tr.parent_id=t.object_id AND tr.is_disabled=0) THEN 1 ELSE 0 END AS bit)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table
""",table,r=>{found=true;special=r.GetBoolean(0);triggers=r.GetBoolean(1);},token);
            await Query("""
SELECT c.name,c.column_id,ty.name,SCHEMA_NAME(ty.schema_id),c.max_length,c.precision,c.scale,c.is_nullable,c.is_identity,c.is_computed,c.generated_always_type,c.is_hidden,c.collation_name,c.encryption_type,
 CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.masked_columns mc WHERE mc.object_id=c.object_id AND mc.column_id=c.column_id AND mc.is_masked=1) THEN 1 ELSE 0 END AS bit)
FROM sys.columns c JOIN sys.tables t ON t.object_id=c.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.types ty ON ty.user_type_id=c.user_type_id
WHERE s.name=@schema AND t.name=@table ORDER BY c.column_id
""",table,r=>{
                var raw=r.GetString(2);var kind=SqlKind(raw);var generated=r.GetBoolean(9)||Convert.ToInt32(r.GetValue(10),CultureInfo.InvariantCulture)!=0||r.GetBoolean(11)||raw is "timestamp" or "rowversion";
                var ok=kind!=DataKind.Unsupported&&r.GetString(3)=="sys"&&r.IsDBNull(13)&&!r.GetBoolean(14)&&!r.GetBoolean(11);
                cols.Add(new(r.GetString(0),r.GetInt32(1),kind,SqlNative(raw,Convert.ToInt32(r.GetValue(4)),Convert.ToInt32(r.GetValue(5)),Convert.ToInt32(r.GetValue(6))),r.GetBoolean(7),r.GetBoolean(8),generated,S(r,12),ok,ok?null:"Unsupported, hidden, masked, encrypted or user-defined SQL type"));
            },token);
            await Query("""
SELECT i.name,c.name,CONVERT(int,ic.key_ordinal),i.is_primary_key,c.is_nullable,CAST(CASE WHEN i.is_unique=1 AND i.is_disabled=0 AND i.has_filter=0 AND i.is_hypothetical=0 THEN 1 ELSE 0 END AS bit)
FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE s.name=@schema AND t.name=@table AND i.is_unique=1 AND ic.key_ordinal>0 ORDER BY i.name,ic.key_ordinal
""",table,r=>keys.Add((r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetBoolean(3),!r.GetBoolean(4),r.GetBoolean(5))),token);
            // Do not misrepresent a partially visible FK list as complete.
            if(completeDependencyMetadata)await Query("""
SELECT fk.name,CASE WHEN fk.parent_object_id=t.object_id THEN OBJECT_SCHEMA_NAME(fk.referenced_object_id) ELSE OBJECT_SCHEMA_NAME(fk.parent_object_id) END,
 CASE WHEN fk.parent_object_id=t.object_id THEN OBJECT_NAME(fk.referenced_object_id) ELSE OBJECT_NAME(fk.parent_object_id) END,
 CASE WHEN fk.parent_object_id=t.object_id THEN COL_NAME(fc.parent_object_id,fc.parent_column_id) ELSE COL_NAME(fc.referenced_object_id,fc.referenced_column_id) END,
 CASE WHEN fk.parent_object_id=t.object_id THEN COL_NAME(fc.referenced_object_id,fc.referenced_column_id) ELSE COL_NAME(fc.parent_object_id,fc.parent_column_id) END,
 fc.constraint_column_id,CAST(CASE WHEN fk.parent_object_id=t.object_id THEN 0 ELSE 1 END AS bit),fk.delete_referential_action_desc,fk.update_referential_action_desc
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.foreign_keys fk ON t.object_id IN (fk.parent_object_id,fk.referenced_object_id)
JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=fk.object_id
WHERE s.name=@schema AND t.name=@table ORDER BY fk.name,fc.constraint_column_id
""",table,r=>fks.Add((r.GetString(0),new(r.GetString(1),r.GetString(2)),r.GetString(3),r.GetString(4),r.GetInt32(5),r.GetBoolean(6),r.GetString(7),r.GetString(8))),token);
        }
        else
        {
            await Query("""
SELECT c.relkind<>'r' OR c.relispartition OR c.relrowsecurity OR c.relforcerowsecurity OR c.relpersistence<>'p' OR c.relhasrules OR EXISTS(SELECT 1 FROM pg_inherits i WHERE i.inhrelid=c.oid OR i.inhparent=c.oid),
 EXISTS(SELECT 1 FROM pg_trigger t WHERE t.tgrelid=c.oid AND NOT t.tgisinternal AND t.tgenabled<>'D')
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table AND c.relkind IN ('r','p','f')
""",table,r=>{found=true;special=r.GetBoolean(0);triggers=r.GetBoolean(1);},token);
            await Query("""
SELECT a.attname,a.attnum::int,t.typname,tn.nspname,format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity::text,a.attgenerated::text,
 CASE WHEN co.oid IS NOT NULL THEN cn.nspname||'.'||co.collname||':'||co.collprovider::text||':'||co.collisdeterministic::text||':'||COALESCE(co.collcollate,'')||':'||COALESCE(co.collctype,'')||
 CASE WHEN co.collname='default' THEN (SELECT ':'||datcollate||':'||datctype FROM pg_database WHERE datname=current_database()) ELSE '' END END
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_attribute a ON a.attrelid=c.oid JOIN pg_type t ON t.oid=a.atttypid JOIN pg_namespace tn ON tn.oid=t.typnamespace
LEFT JOIN pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_namespace cn ON cn.oid=co.collnamespace
WHERE n.nspname=@schema AND c.relname=@table AND a.attnum>0 AND NOT a.attisdropped ORDER BY a.attnum
""",table,r=>{
                var kind=PgKind(r.GetString(2));var supported=kind!=DataKind.Unsupported&&r.GetString(3)=="pg_catalog";
                cols.Add(new(r.GetString(0),r.GetInt32(1),kind,r.GetString(4),!r.GetBoolean(5),r.GetString(6)!="",r.GetString(7)!="",S(r,8),supported,supported?null:"Unsupported or user-defined PostgreSQL type"));
            },token);
            await Query("""
SELECT ix.relname,a.attname,k.ord::int,i.indisprimary,a.attnotnull,
 i.indisunique AND i.indisvalid AND i.indisready AND i.indpred IS NULL AND i.indexprs IS NULL
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_index i ON i.indrelid=c.oid JOIN pg_class ix ON ix.oid=i.indexrelid
CROSS JOIN LATERAL unnest(i.indkey) WITH ORDINALITY k(attnum,ord)
JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=k.attnum
WHERE n.nspname=@schema AND c.relname=@table AND i.indisunique AND k.ord<=i.indnkeyatts ORDER BY ix.relname,k.ord
""",table,r=>keys.Add((r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5))),token);
            await Query("""
SELECT k.conname,CASE WHEN k.conrelid=c.oid THEN rn.nspname ELSE fn.nspname END,
 CASE WHEN k.conrelid=c.oid THEN ref.relname ELSE src.relname END,
 CASE WHEN k.conrelid=c.oid THEN a.attname ELSE b.attname END,CASE WHEN k.conrelid=c.oid THEN b.attname ELSE a.attname END,
 f.ord::int,k.conrelid<>c.oid,k.confdeltype::text,k.confupdtype::text
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_constraint k ON k.contype='f' AND c.oid IN(k.conrelid,k.confrelid)
JOIN pg_class src ON src.oid=k.conrelid JOIN pg_namespace fn ON fn.oid=src.relnamespace JOIN pg_class ref ON ref.oid=k.confrelid JOIN pg_namespace rn ON rn.oid=ref.relnamespace
CROSS JOIN LATERAL unnest(k.conkey,k.confkey) WITH ORDINALITY f(a_num,b_num,ord)
JOIN pg_attribute a ON a.attrelid=k.conrelid AND a.attnum=f.a_num JOIN pg_attribute b ON b.attrelid=k.confrelid AND b.attnum=f.b_num
WHERE n.nspname=@schema AND c.relname=@table ORDER BY k.conname,f.ord
""",table,r=>fks.Add((r.GetString(0),new(r.GetString(1),r.GetString(2)),r.GetString(3),r.GetString(4),r.GetInt32(5),r.GetBoolean(6),r.GetString(7),r.GetString(8))),token);
        }
        if(!found||cols.Count==0)throw new PlanBlockedException("table_not_found","Selected table not found/visible (ordinary table required)");
        // Self FK is both incoming and outgoing. Preserve both directions.
        foreach(var f in fks.Where(f=>f.Related==table&&!f.Incoming).ToArray())fks.Add((f.Name,f.Related,f.RelatedCol,f.Col,f.Position,true,f.Delete,f.Update));
        var keyModels=keys.GroupBy(x=>x.Name,StringComparer.Ordinal).Select(g=>new KeyCandidate(g.Key,g.OrderBy(x=>x.Position).Select(x=>x.Column).ToImmutableArray(),g.First().Primary,g.All(x=>x.NotNull),g.All(x=>x.Enforced))).OrderBy(x=>x.Name,StringComparer.Ordinal).ToImmutableArray();
        if(Engine==Engine.SqlServer)
        {
            await Query("""
SELECT 'check',cc.name,cc.definition,CONVERT(nvarchar(8),cc.is_disabled),CONVERT(nvarchar(8),cc.is_not_trusted)
FROM sys.check_constraints cc JOIN sys.tables t ON cc.parent_object_id=t.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table
UNION ALL SELECT 'default',dc.name,dc.definition,'','' FROM sys.default_constraints dc JOIN sys.tables t ON dc.parent_object_id=t.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table
UNION ALL SELECT 'index',i.name,COALESCE(i.filter_definition,''),CONVERT(nvarchar(8),i.is_disabled),i.type_desc FROM sys.indexes i JOIN sys.tables t ON i.object_id=t.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table AND i.name IS NOT NULL
""",table,r=>semantics.Add(ModelJson.Serialize(Enumerable.Range(0,5).Select(i=>r.IsDBNull(i)?null:r.GetString(i)).ToArray())),token);
            // With incomplete metadata, still allow value comparison/export;
            // never attempt a permission-filtered dependency certification.
            if(completeDependencyMetadata)
            {
            await Query("""
SELECT CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.check_constraints cc JOIN sys.sql_expression_dependencies d ON d.referencing_id=cc.object_id LEFT JOIN sys.objects o ON o.object_id=d.referenced_id WHERE cc.parent_object_id=t.object_id AND (d.referenced_database_name IS NOT NULL OR d.referenced_server_name IS NOT NULL OR (d.referenced_id IS NULL AND d.referenced_entity_name IS NOT NULL) OR o.type IN ('FN','FS','FT','IF','TF','PC','X'))) THEN 1 ELSE 0 END AS bit)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table
""",table,r=>restricted=r.GetBoolean(0),token);
            await Query("""
SELECT CAST(CASE WHEN EXISTS(SELECT 1 FROM sys.default_constraints d WHERE d.parent_object_id=t.object_id AND (LOWER(d.definition) LIKE '%next%value%for%' OR EXISTS(SELECT 1 FROM sys.sql_expression_dependencies dep JOIN sys.sequences seq ON seq.object_id=dep.referenced_id WHERE dep.referencing_id=d.object_id))) THEN 1 ELSE 0 END AS bit)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=@schema AND t.name=@table
""",table,r=>sequenceDefault=r.GetBoolean(0),token);
            }
            else restricted=true;
        }
        else
        {
            await Query("""
SELECT 'constraint',co.conname,pg_get_constraintdef(co.oid,true),co.convalidated::text FROM pg_constraint co JOIN pg_class c ON c.oid=co.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table
UNION ALL SELECT 'index',ic.relname,pg_get_indexdef(i.indexrelid),i.indisvalid::text FROM pg_index i JOIN pg_class c ON c.oid=i.indrelid JOIN pg_class ic ON ic.oid=i.indexrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table
UNION ALL SELECT 'default',a.attname,pg_get_expr(d.adbin,d.adrelid),'' FROM pg_attrdef d JOIN pg_class c ON c.oid=d.adrelid JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=d.adnum JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table
""",table,r=>semantics.Add(ModelJson.Serialize(Enumerable.Range(0,4).Select(i=>r.IsDBNull(i)?null:r.GetString(i)).ToArray())),token);
            await Query("""
SELECT EXISTS(SELECT 1 FROM pg_index i WHERE i.indrelid=c.oid AND (i.indexprs IS NOT NULL OR i.indpred IS NOT NULL)) OR EXISTS(SELECT 1 FROM pg_constraint co JOIN pg_depend d ON d.classid='pg_constraint'::regclass AND d.objid=co.oid WHERE co.conrelid=c.oid AND ((d.refclassid='pg_proc'::regclass AND EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace pn ON pn.oid=p.pronamespace WHERE p.oid=d.refobjid AND pn.nspname<>'pg_catalog')) OR (d.refclassid='pg_operator'::regclass AND EXISTS(SELECT 1 FROM pg_operator op JOIN pg_namespace pn ON pn.oid=op.oprnamespace WHERE op.oid=d.refobjid AND pn.nspname<>'pg_catalog'))))
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table
""",table,r=>restricted=r.GetBoolean(0),token);
            // PostgreSQL CHECK may invoke even built-in volatile functions, e.g.
            // nextval/setval/large-object functions. Sequences do not roll back.
            // Numeric CHECK(total>=0) uses a FUNCEXPR for an integer-to-numeric
            // cast even for the ordinary literal 0. Admit only the exact
            // pg_catalog INTERNAL immutable integer numeric conversions, proven
            // against this server's pg_cast/pg_proc, not arbitrary functions.
            var checkTrees=new List<string?>();
            await Query("""
SELECT co.conbin::text FROM pg_constraint co JOIN pg_class c ON c.oid=co.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table AND co.contype='c'
""",table,r=>checkTrees.Add(S(r,0)),token);
            var numericCasts=new HashSet<(long Function,long Result)>();
            if(checkTrees.Any(tree=>tree?.Contains("{FUNCEXPR",StringComparison.Ordinal)==true))
                await Query("""
SELECT p.oid::bigint,ca.casttarget::bigint
FROM pg_catalog.pg_cast ca JOIN pg_catalog.pg_proc p ON p.oid=ca.castfunc
JOIN pg_catalog.pg_namespace pn ON pn.oid=p.pronamespace JOIN pg_catalog.pg_language l ON l.oid=p.prolang
JOIN pg_catalog.pg_type st ON st.oid=ca.castsource
WHERE ca.castsource IN ('pg_catalog.int2'::regtype,'pg_catalog.int4'::regtype,'pg_catalog.int8'::regtype)
 AND ca.casttarget='pg_catalog.numeric'::regtype AND ca.castcontext='i' AND ca.castmethod='f'
 AND pn.nspname='pg_catalog' AND p.proname='numeric' AND p.prosrc=st.typname||'_numeric'
 AND l.lanname='internal' AND p.provolatile='i' AND p.proisstrict AND p.prokind='f'
 AND NOT p.prosecdef AND NOT p.proretset AND p.provariadic=0 AND p.proconfig IS NULL
 AND p.pronargs=1 AND p.proargtypes[0]=ca.castsource AND p.prorettype=ca.casttarget
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table)
""",table,r=>numericCasts.Add((r.GetInt64(0),r.GetInt64(1))),token);
            if(checkTrees.Any(tree=>tree is null||!SimplePgCheck(tree,numericCasts)))restricted=true;
            // Custom operator classes/families and non-btree access methods can
            // run code during otherwise ordinary DML. Keep them export-only.
            await Query("""
SELECT EXISTS(SELECT 1 FROM pg_index i JOIN pg_class ic ON ic.oid=i.indexrelid JOIN pg_am am ON am.oid=ic.relam WHERE i.indrelid=c.oid AND am.amname<>'btree') OR EXISTS(SELECT 1 FROM pg_index i CROSS JOIN LATERAL unnest(i.indclass::oid[]) AS classes(ocid) JOIN pg_opclass oc ON oc.oid=classes.ocid JOIN pg_namespace onsp ON onsp.oid=oc.opcnamespace JOIN pg_opfamily ofa ON ofa.oid=oc.opcfamily JOIN pg_namespace fnsp ON fnsp.oid=ofa.opfnamespace WHERE i.indrelid=c.oid AND (onsp.nspname<>'pg_catalog' OR fnsp.nspname<>'pg_catalog'))
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table
""",table,r=>{if(r.GetBoolean(0))restricted=true;},token);
            // Legacy serial has attidentity empty. Explicit values can leave its
            // sequence allocator behind; do not silently reseed or risk collisions.
            await Query("""
SELECT EXISTS(SELECT 1 FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped AND pg_get_serial_sequence(format('%I.%I',n.nspname,c.relname),a.attname) IS NOT NULL) OR EXISTS(SELECT 1 FROM pg_attrdef d WHERE d.adrelid=c.oid AND (lower(pg_get_expr(d.adbin,d.adrelid)) LIKE '%nextval%' OR EXISTS(SELECT 1 FROM pg_depend dep JOIN pg_class seq ON seq.oid=dep.refobjid AND seq.relkind='S' WHERE dep.classid='pg_attrdef'::regclass AND dep.objid=d.oid AND dep.refclassid='pg_class'::regclass)))
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table
""",table,r=>sequenceDefault=r.GetBoolean(0),token);
            // PostgreSQL system catalogs expose relation constraints and
            // triggers without per-table metadata filtering. Failure to query
            // any catalog above aborts inspection rather than certifying it.
            completeDependencyMetadata=true;
        }
        var fkModels=fks.GroupBy(x=>(x.Name,x.Related,x.Incoming)).Select(g=>new ForeignKey(g.Key.Name,g.Key.Related,g.OrderBy(x=>x.Position).Select(x=>x.Col).ToImmutableArray(),g.OrderBy(x=>x.Position).Select(x=>x.RelatedCol).ToImmutableArray(),g.Key.Incoming,g.First().Delete,g.First().Update)).OrderBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.Incoming).ToImmutableArray();
        return new(table,cols.OrderBy(x=>x.Name,StringComparer.Ordinal).ToImmutableArray(),keyModels,fkModels,triggers,special,ModelJson.Hash(ModelJson.Serialize(semantics.Order(StringComparer.Ordinal).ToArray())),restricted,sequenceDefault,completeDependencyMetadata);
    }
    static readonly Regex PgNumericCastNode=new(@"\G\{FUNCEXPR\s+:funcid\s+(\d+)\s+:funcresulttype\s+(\d+)\s+:funcretset\s+false\s+:funcvariadic\s+false\s+:funcformat\s+[12]\b",RegexOptions.CultureInvariant);
    public static bool SimplePgCheck(string tree,IReadOnlySet<(long Function,long Result)>? numericCasts=null)
    {
        // pg_node_tree is server-generated, but version-specific: fail closed on
        // unfamiliar nodes. Ordinary constants, column vars and operators only,
        // plus the exact catalog-verified pure numeric casts above in implicit
        // or explicit cast form (never ordinary function invocation).
        var nodes=Regex.Matches(tree,@"\{([A-Z][A-Z0-9_]*)\b");
        if(nodes.Count==0)return false;
        foreach(Match node in nodes)
        {
            if(node.Groups[1].Value is "OPEXPR" or "VAR" or "CONST" or "BOOLEXPR" or "NULLTEST" or "BOOLEANTEST" or "RELABELTYPE")continue;
            if(node.Groups[1].Value!="FUNCEXPR"||numericCasts is null)return false;
            var cast=PgNumericCastNode.Match(tree,node.Index);
            if(!cast.Success||cast.Index!=node.Index||
               !long.TryParse(cast.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var func)||
               !long.TryParse(cast.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var result)||
               !numericCasts.Contains((func,result)))return false;
        }
        return true;
    }
    public async Task<long> Count(TableRef table,CancellationToken token)
    {await using var c=Command("SELECT "+(Engine==Engine.SqlServer?"COUNT_BIG(*)":"COUNT(*)")+" FROM "+Name(table));return Convert.ToInt64(await c.ExecuteScalarAsync(token),CultureInfo.InvariantCulture);}
    public async Task ValidateKey(TableRef table,ImmutableArray<string> key,CancellationToken token)
    {
        var where=string.Join(" OR ",key.Select(k=>Q(k)+" IS NULL"));
        var group=string.Join(",",key.Select(Q));
        var prefix=Engine==Engine.SqlServer?"SELECT TOP (1) 1":"SELECT 1";var suffix=Engine==Engine.SqlServer?"":" LIMIT 1";
        await using(var c=Command(prefix+" FROM "+Name(table)+" WHERE "+where+suffix))
            if(await c.ExecuteScalarAsync(token) is not null)throw new PlanBlockedException("null_key","Mapped key contains NULL");
        await using(var c=Command(prefix+" FROM "+Name(table)+" GROUP BY "+group+" HAVING "+(Engine==Engine.SqlServer?"COUNT_BIG(*)":"COUNT(*)")+">1"+suffix))
            if(await c.ExecuteScalarAsync(token) is not null)throw new PlanBlockedException("duplicate_key","Mapped key is not unique under database equality");
    }
    private string Projection(DataColumn c)
    {
        var q=Q(c.Name);
        if(Engine==Engine.SqlServer)
        {
            if(c.Kind==DataKind.Decimal)return "CONVERT(varchar(100),"+(c.NativeType is "money" or "smallmoney"?"CONVERT(decimal(38,4),"+q+")":q)+")";
            if(c.Kind is DataKind.Date or DataKind.Timestamp or DataKind.OffsetTimestamp or DataKind.Time)return "CONVERT(varchar(100),"+q+",126)";
        }
        else
        {
            if(c.Kind==DataKind.Decimal)return c.NativeType=="money"?"("+q+"::numeric)::text":q+"::text";
            if(c.Kind is DataKind.Date or DataKind.Timestamp or DataKind.OffsetTimestamp or DataKind.Time or DataKind.Json)return q+"::text";
        }
        return q;
    }
    private string OrderKey(DataColumn c)
    {
        var q=Q(c.Name);
        if(c.Kind==DataKind.Guid)return Engine==Engine.SqlServer?"LOWER(CONVERT(char(36),"+q+")) COLLATE Latin1_General_100_BIN2":q+"::text COLLATE pg_catalog.\"C\"";
        if(c.Kind==DataKind.Text)return Engine==Engine.SqlServer?"CONVERT(varbinary(max),CONVERT(nvarchar(max),"+q+"))":"convert_to("+q+"::text,'UTF8')";
        return q;
    }
    public async IAsyncEnumerable<DataRow> Rows(TableShape shape,ImmutableArray<string> key,[EnumeratorCancellation]CancellationToken token)
    {
        var indices=key.Select(k=>shape.Columns.FindIndex(c=>c.Name==k)).ToArray();
        if(indices.Any(i=>i<0))throw new PlanBlockedException("invalid_key_mapping","Key column missing from shape");
        var sql="SELECT "+string.Join(",",shape.Columns.Select(Projection))+" FROM "+Name(shape.Table)+" ORDER BY "+string.Join(",",indices.Select(i=>OrderKey(shape.Columns[i])));
        await using var cmd=Command(sql);await using var reader=await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess,token);
        while(await reader.ReadAsync(token))
        {
            var cells=ImmutableArray.CreateBuilder<Cell>(shape.Columns.Length);long rowBytes=0;
            for(var i=0;i<shape.Columns.Length;i++)
            {
                var cell=await ReadCell(reader,i,shape.Columns[i],token);cells.Add(cell);
                rowBytes+=5+(cell.Value is null?0:Encoding.UTF8.GetByteCount(cell.Value));
                if(rowBytes>8L*1024*1024)throw new PlanBlockedException("large_row","Canonical row exceeds 8 MiB comparison limit; no truncation");
            }
            var values=cells.MoveToImmutable();var kv=indices.Select(i=>values[i]).ToImmutableArray();
            if(kv.Any(k=>k.IsNull))throw new PlanBlockedException("null_key","Key contains null during ordered read");
            yield return new(kv,values);
        }
    }
    private static async ValueTask<Cell> ReadCell(DbDataReader r,int i,DataColumn c,CancellationToken token)
    {
        if(await r.IsDBNullAsync(i,token))return new(c.Kind,null);
        string value;
        switch(c.Kind)
        {
            case DataKind.Integer:value=Convert.ToInt64(r.GetValue(i),CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);break;
            case DataKind.Decimal:value=DataRules.DecimalCanonical(r.GetString(i));break;
            case DataKind.Boolean:value=r.GetBoolean(i)?"true":"false";break;
            case DataKind.Guid:value=r.GetGuid(i).ToString("D");break;
            case DataKind.Floating:var raw=r.GetValue(i);value=raw is float f?f.ToString("R",CultureInfo.InvariantCulture):Convert.ToDouble(raw,CultureInfo.InvariantCulture).ToString("R",CultureInfo.InvariantCulture);break;
            case DataKind.Binary:
                await using(var stream=r.GetStream(i))
                {
                    using var memory=new MemoryStream();var buf=ArrayPool<byte>.Shared.Rent(8192);
                    try{int n;while((n=await stream.ReadAsync(buf.AsMemory(0,8192),token))>0){if(memory.Length+n>4*1024*1024)throw new PlanBlockedException("large_cell","Binary cell exceeds 4 MiB comparison limit");memory.Write(buf,0,n);}value=Convert.ToBase64String(memory.GetBuffer(),0,(int)memory.Length);}
                    finally{ArrayPool<byte>.Shared.Return(buf,clearArray:true);}
                }break;
            case DataKind.Text:
            case DataKind.Json:
                // Bounded varchar/char are fast, unbounded text/JSON are streamed with a hard cap.
                if(c.NativeType.Contains('(')&&!c.NativeType.Contains("max",StringComparison.OrdinalIgnoreCase)&&c.Kind==DataKind.Text)
                {value=r.GetString(i);if(value.Length>1024*1024)throw new PlanBlockedException("large_cell","Text cell exceeds limit");}
                else
                {
                    using var textReader=r.GetTextReader(i);var sb=new StringBuilder();var buf=ArrayPool<char>.Shared.Rent(4096);
                    try{int n;while((n=await textReader.ReadAsync(buf.AsMemory(0,4096),token))>0){if(sb.Length+n>1024*1024)throw new PlanBlockedException("large_cell","Text/JSON cell exceeds 1 Mi-character comparison limit");sb.Append(buf,0,n);}value=sb.ToString();}
                    finally{ArrayPool<char>.Shared.Return(buf,clearArray:true);}
                }break;
            case DataKind.Date:case DataKind.Timestamp:case DataKind.OffsetTimestamp:case DataKind.Time:value=r.GetString(i);break;
            default:throw new PlanBlockedException("unsupported_type","Unsupported data projection");
        }
        return new(c.Kind,value);
    }
    public (long? Read,long? Written) SqlWire()
    {
        if(db is not SqlConnection sql)return(null,null);
        var stats=sql.RetrieveStatistics();return(Convert.ToInt64(stats["BytesReceived"],CultureInfo.InvariantCulture),Convert.ToInt64(stats["BytesSent"],CultureInfo.InvariantCulture));
    }
    // Data-plan check: compare target's actual database key semantics (including
    // collation) before previewing an INSERT with a different byte-exact key.
    public async Task<bool> Exists(TableRef table,IReadOnlyList<(DataColumn Column,Cell Value)> values,CancellationToken token)
    {
        var where=string.Join(" AND ",values.Select((x,i)=>Q(x.Column.Name)+(x.Value.IsNull?" IS NULL":" = "+ParameterCast(x.Column,"@p"+i))));
        var sql=(Engine==Engine.SqlServer?"SELECT TOP (1) 1":"SELECT 1")+" FROM "+Name(table)+" WHERE "+where+(Engine==Engine.SqlServer?"":" LIMIT 1");
        await using var cmd=Command(sql);
        for(var i=0;i<values.Count;i++)
        {
            var v=values[i];if(v.Value.IsNull)continue;
            var p=cmd.CreateParameter();p.ParameterName="p"+i;p.Value=ParameterValue(v.Value);cmd.Parameters.Add(p);
        }
        return await cmd.ExecuteScalarAsync(token) is not null;
    }
    internal static object ParameterValue(Cell cell)=>cell.Value is null?DBNull.Value:cell.Kind switch
    {DataKind.Binary=>Convert.FromBase64String(cell.Value),DataKind.Boolean=>cell.Value=="true",_=>cell.Value};
    private string ParameterCast(DataColumn c,string p)=>"CAST("+p+" AS "+c.NativeType+")";
    public async ValueTask DisposeAsync()
    {
        try{await tx.DisposeAsync();}finally{try{await db.DisposeAsync();}finally{if(dataSource is not null)await dataSource.DisposeAsync();}}
    }
}
internal static class ArrayExtensions
{
    public static int FindIndex<T>(this ImmutableArray<T> array,Func<T,bool> match)
    {for(var i=0;i<array.Length;i++)if(match(array[i]))return i;return -1;}
}
