using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Isolated read-only observation. This is not a plan, consent, gate, or
    // claim of visibility beyond the normal catalog projection at this snapshot.
    internal sealed record GlobalDefaultReadResult(CatalogSnapshot Catalog,GlobalDefaultProjectionContract.Observation Observation);
    internal const string GlobalSql="""
SELECT a.attrelid::bigint,a.attnum::int,a.attname,format_type(a.atttypid,a.atttypmod),tn.nspname,a.attnotnull,
 pg_get_expr(ad.adbin,ad.adrelid,true),a.attidentity::text,a.attgenerated::text,
 CASE WHEN a.attcollation<>t.typcollation THEN cn.nspname END,CASE WHEN a.attcollation<>t.typcollation THEN co.collname END,
 EXISTS(SELECT 1 FROM pg_depend d JOIN pg_class sq ON sq.oid=d.refobjid AND sq.relkind='S' WHERE d.classid='pg_attrdef'::regclass AND d.objid=ad.oid AND d.refclassid='pg_class'::regclass AND EXISTS(SELECT 1 FROM pg_depend own WHERE own.classid='pg_class'::regclass AND own.objid=sq.oid AND own.refclassid='pg_class'::regclass AND own.refobjsubid>0 AND own.deptype IN ('a','i'))),
 ad.oid::bigint,a.atttypid::bigint,a.attstorage::text,t.typstorage::text,a.attcompression::text,a.attstattarget,NULLIF(ARRAY(SELECT opt FROM unnest(a.attoptions) AS opt WHERE split_part(opt,'=',1)<>'pg_attver' ORDER BY opt)::text,'{}'),a.attislocal,a.attinhcount,a.attacl::text,pg_get_userbyid(c.relowner),n.nspname,c.relname,ad.adbin::text
FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
JOIN pg_type t ON t.oid=a.atttypid JOIN pg_namespace tn ON tn.oid=t.typnamespace
LEFT JOIN pg_attrdef ad ON ad.adrelid=a.attrelid AND ad.adnum=a.attnum
LEFT JOIN pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_namespace cn ON cn.oid=co.collnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)' AND c.relkind IN ('r','p','f','v','m')
AND a.attnum>0 AND NOT a.attisdropped ORDER BY a.attrelid,a.attnum
""";
    internal const string LiteralSql="""
SELECT ad.adrelid::bigint,ad.adnum::int,pg_get_expr(ad.adbin,ad.adrelid,true),ad.oid::bigint,ad.adbin::text
FROM pg_attrdef ad JOIN pg_class t ON t.oid=ad.adrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=ad.adnum
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r'
AND a.attnum>0 AND NOT a.attisdropped AND a.atttypid='int4'::regtype AND a.atttypmod=-1 AND a.attidentity='' AND a.attgenerated='' AND a.attacl IS NULL
AND strpos(ad.adbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')=1
AND length(ad.adbin::text)-length(replace(ad.adbin::text,'{',''))=1
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_attrdef'::regclass AND d.objid=ad.oid
 AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='a')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_attrdef'::regclass AND d.objid=ad.oid
 AND NOT (d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='a'))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_attrdef'::regclass AND d.refobjid=ad.oid)
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE d.classoid='pg_attrdef'::regclass AND d.objoid=ad.oid)
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE d.classoid='pg_attrdef'::regclass AND d.objoid=ad.oid)
""";

    private static string ProjectionCellValue(object value)=>value switch
    {
        string s=>s,bool b=>b?"true":"false",short x=>x.ToString(CultureInfo.InvariantCulture),
        int x=>x.ToString(CultureInfo.InvariantCulture),long x=>x.ToString(CultureInfo.InvariantCulture),
        _=>throw new InvalidOperationException("unrecognized catalog cell")
    };
    internal static async Task<GlobalDefaultReadResult?> ObserveGlobalDefaultProjection(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel is not (IsolationLevel.RepeatableRead or IsolationLevel.Serializable))return null;
        try
        {
            await using(var guard=new NpgsqlCommand("SELECT current_setting('transaction_read_only')='on' AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on' AND current_setting('server_version_num')='170012' AND has_table_privilege('pg_catalog.pg_attrdef','SELECT') AND has_function_privilege('pg_catalog.pg_control_system()','EXECUTE')",db,tx){CommandTimeout=45})
                if(await guard.ExecuteScalarAsync(ct) is not true)return null;
            IdentityDatabase identity;
            await using(var q=new NpgsqlCommand("SELECT current_database(),d.oid::bigint,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0) FROM pg_database d CROSS JOIN pg_control_system() c WHERE d.datname=current_database()",db,tx){CommandTimeout=45})
            await using(var r=await q.ExecuteReaderAsync(ct)){
                if(!await r.ReadAsync(ct))return null;
                identity=new(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetInt32(4));
                if(await r.ReadAsync(ct))return null;
            }
            var catalog=await CatalogInTransaction(db,tx,ct);
            if(!catalog.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal))return null;
            var columns=ImmutableArray.CreateBuilder<GlobalDefaultProjectionContract.Column>();
            var literal=ImmutableArray.CreateBuilder<GlobalDefaultProjectionContract.Pair>();
            var ids=new Dictionary<(long,int),long?>();long bytes=0;
            PostgreSqlAddDefaultCatalogWitness.Cell Cell(NpgsqlDataReader r,int i){
                var v=r.IsDBNull(i)?null:ProjectionCellValue(r.GetValue(i));var t=r.GetDataTypeName(i);
                bytes+=Encoding.UTF8.GetByteCount(t)+(v is null?0:Encoding.UTF8.GetByteCount(v));
                if(bytes>8*1024*1024)throw new InvalidOperationException("projection byte limit exceeded");return new(t,v);
            }
            await using(var q=new NpgsqlCommand(GlobalSql,db,tx){CommandTimeout=45})
            await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct)){
                if(columns.Count>=4096||r.FieldCount!=26)return null;
                var normal=Enumerable.Range(0,23).Select(i=>Cell(r,i)).ToImmutableArray();
                var raw=normal.SetItem(6,Cell(r,25));
                var key=new ObjectKey(ObjectKind.Column,r.GetString(23),r.GetString(2),r.GetString(24));
                long? oid=r.IsDBNull(12)?null:r.GetInt64(12);
                if(!ids.TryAdd((r.GetInt64(0),r.GetInt32(1)),oid))return null;
                columns.Add(new(key,new(normal,raw)));
            }
            await using(var q=new NpgsqlCommand(LiteralSql,db,tx){CommandTimeout=45})
            await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct)){
                if(literal.Count>=4096||r.FieldCount!=5)return null;
                var normal=Enumerable.Range(0,3).Select(i=>Cell(r,i)).ToImmutableArray();
                if(!ids.TryGetValue((r.GetInt64(0),r.GetInt32(1)),out var oid)||oid!=r.GetInt64(3))return null;
                literal.Add(new(normal,normal.SetItem(2,Cell(r,4))));
            }
            var b=new NpgsqlConnectionStringBuilder(db.ConnectionString);
            var endpoint=new EndpointIdentity(b.Host+":"+b.Port,b.Database!);
            var observed=GlobalDefaultProjectionContract.MatchObserved(identity,endpoint,catalog,columns.ToImmutable(),literal.ToImmutable());
            return observed is null?null:new(catalog,observed);
        }
        catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException or FormatException){return null;}
    }
    // Companion to ObserveGlobalDefaultProjection. This compares only the
    // two previously observed DEFAULT projections, never the full catalog.
    // The caller supplies and owns a fresh independent read-only transaction.
    // It does not acquire locks, execute mutations, authorize plans or assert
    // visibility of concurrent/uncommitted changes. No Apply caller.
    internal static async Task<bool> MatchesRawDefaultProjection(
        NpgsqlConnection db,NpgsqlTransaction tx,GlobalDefaultProjectionContract.Observation expected,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel is not (IsolationLevel.RepeatableRead or IsolationLevel.Serializable)||
            expected is null||expected.Columns.IsDefault||expected.LiteralProofRows.IsDefault||
            expected.Columns.Length>4096||expected.LiteralProofRows.Length>4096)return false;
        try{
            var b=new NpgsqlConnectionStringBuilder(db.ConnectionString);
            if(expected.Endpoint!=new EndpointIdentity(b.Host+":"+b.Port,b.Database!)||
               expected.Digest!=ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_global_default_projection_observed_v1",
                expected.Physical,expected.Endpoint,expected.Fingerprint,expected.Columns,expected.LiteralProofRows})))return false;
            static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
            await using(var guard=new NpgsqlCommand("SELECT current_setting('transaction_read_only')='on' AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on' AND current_setting('server_version_num')='170012' AND has_table_privilege('pg_catalog.pg_attrdef','SELECT') AND has_function_privilege('pg_catalog.pg_control_system()','EXECUTE')",db,tx))
                Require(await guard.ExecuteScalarAsync(ct) is true,"independent raw catalog guard unavailable");
            await using(var q=new NpgsqlCommand("SELECT current_database(),d.oid::bigint,c.system_identifier::text,COALESCE(inet_server_addr()::text,''),COALESCE(inet_server_port(),0) FROM pg_database d CROSS JOIN pg_control_system() c WHERE d.datname=current_database()",db,tx))
            await using(var r=await q.ExecuteReaderAsync(ct)){
                Require(await r.ReadAsync(ct),"raw endpoint identity unavailable");
                Require(new IdentityDatabase(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetInt32(4))==expected.Physical&&!await r.ReadAsync(ct),"raw physical endpoint differs");
            }
            var builders=expected.Columns.ToDictionary(c=>(c.Key.Schema,c.Key.Parent,c.Key.Name));
            var seen=new HashSet<(string,string,string)>();
            var columnPositions=new Dictionary<(string?,string?),GlobalDefaultProjectionContract.Column>();
            long bytes=0;
            PostgreSqlAddDefaultCatalogWitness.Cell ReadCell(NpgsqlDataReader r,int i){
                var val=r.IsDBNull(i)?null:ProjectionCellValue(r.GetValue(i));
                var type=r.GetDataTypeName(i);bytes+=System.Text.Encoding.UTF8.GetByteCount(type)+(val is null?0:System.Text.Encoding.UTF8.GetByteCount(val));
                Require(bytes<=8*1024*1024,"raw projection bound exceeded");
                return new(type,val);
            }
            var global=PostgreSqlAddDefaultCatalogWitness.RawQuery(GlobalSql);
            Require(global.Index==6,"unexpected fixed global projection");
            await using(var q=new NpgsqlCommand(global.Sql,db,tx){CommandTimeout=8})
            await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct)){
                Require(r.FieldCount==26&&seen.Count<4096,"raw global bound or shape changed");
                var k=(r.GetString(23),r.GetString(24),r.GetString(2));
                Require(seen.Add(k)&&builders.ContainsKey(k),"raw column identity changed");
                var old=builders[k];var cells=Enumerable.Range(0,23).Select(i=>ReadCell(r,i)).ToImmutableArray();
                Require(old.Projection.Raw.SequenceEqual(cells)&&cells[6]==ReadCell(r,25),"raw global column projection changed");
                Require(columnPositions.TryAdd((cells[0].Value,cells[1].Value),old),"duplicate raw relation attribute");
            }
            Require(seen.Count==builders.Count,"raw global column projection incomplete");
            var proofs=expected.LiteralProofRows.ToDictionary(c=>(c.Raw[0].Value,c.Raw[1].Value));
            var seenProof=new HashSet<(string?,string?)>();
            var literal=PostgreSqlAddDefaultCatalogWitness.RawQuery(LiteralSql);
            Require(literal.Index==2,"unexpected fixed literal projection");
            await using(var q=new NpgsqlCommand(literal.Sql,db,tx){CommandTimeout=8})
            await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct)){
                Require(r.FieldCount==5&&seenProof.Count<4096,"raw literal bound or shape changed");
                var cells=Enumerable.Range(0,3).Select(i=>ReadCell(r,i)).ToImmutableArray();var k=(cells[0].Value,cells[1].Value);
                Require(seenProof.Add(k)&&proofs.ContainsKey(k)&&columnPositions.ContainsKey(k),"raw literal identity changed");
                Require(proofs[k].Raw.SequenceEqual(cells)&&cells[2]==ReadCell(r,4)&&columnPositions[k].Projection.Raw[12]==ReadCell(r,3),
                    "raw literal projection or DEFAULT OID changed");
            }
            Require(seenProof.Count==proofs.Count,"raw literal proof projection incomplete");
            return true;
        }
        catch(Exception e) when(e is NpgsqlException or PlanBlockedException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException or FormatException){return false;}
    }
}
