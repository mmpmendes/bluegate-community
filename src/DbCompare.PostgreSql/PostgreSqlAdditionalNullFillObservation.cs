using System.Collections.Immutable;
using DbCompare.Core;
using Npgsql;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;
using F=DbCompare.PostgreSql.PostgreSqlAdditionalNullFillEffect;
namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    internal static bool AdditionalNullFillNativeGatePassed=>false;
    internal sealed record AdditionalFillColumnObservation(ObjectKey Key,long TableOid,int Ordinal,bool Nullable,ulong AttributeVersion,T.Observation Type,X.Bound? Current,
        L.NativeMissing Historical,string AttributeSha256,string Digest,PostgreSqlCatalogTupleRevision? TupleRevision,PostgreSqlCatalogTupleRevision? DefaultRevision);
    internal static async Task<AdditionalFillColumnObservation?> ObserveAdditionalFillDefaultColumn(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey column,T.Observation type,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel is not(System.Data.IsolationLevel.RepeatableRead or System.Data.IsolationLevel.Serializable)||
            column.Kind!=ObjectKind.Column||column.Parent is null||!ValidIdentityName(column.Name)||S.Describe(type) is not {} declaration)return null;
        var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent);
        var env=await ReadFillIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("""
SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT')
 AND has_function_privilege('pg_catalog.array_send(anyarray)','EXECUTE')
""",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long relation,defaultOid;int ordinal;bool nullable,present;ulong version;string attrSha;ImmutableArray<byte> missing;string? tree,expression,defaultSha;PostgreSqlCatalogTupleRevision? attributeRevision=null,defaultRevision=null;
        await using(var q=new NpgsqlCommand("""
SELECT t.oid::bigint,a.attnum::int,a.attnotnull,a.attoptions,to_jsonb(a)::text,a.atthasmissing,
 CASE WHEN a.attmissingval IS NOT NULL THEN pg_catalog.array_send(a.attmissingval) END,
 COALESCE(d.oid,0)::bigint,d.adbin::text,pg_catalog.pg_get_expr(d.adbin,d.adrelid,true),to_jsonb(d)::text,a.xmin::text,a.ctid::text,d.xmin::text,d.ctid::text
FROM pg_catalog.pg_class t JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid JOIN pg_catalog.pg_type p ON p.oid=a.atttypid
JOIN pg_catalog.pg_proc f ON f.oid=p.typsend JOIN pg_catalog.pg_namespace fn ON fn.oid=f.pronamespace
LEFT JOIN pg_catalog.pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_catalog.pg_namespace cn ON cn.oid=co.collnamespace
JOIN pg_catalog.pg_database db ON db.datname=current_database()
LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=t.oid AND d.adnum=a.attnum
WHERE n.nspname=@schema AND t.relname=@table AND a.attname=@column
 AND t.relkind='r' AND t.relpersistence='p' AND t.relowner=n.nspowner AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity
 AND a.attnum>0 AND NOT a.attisdropped AND a.attidentity='' AND a.attgenerated='' AND a.attislocal AND a.attinhcount=0
 AND a.attndims=0 AND a.attfdwoptions IS NULL AND a.attstorage=p.typstorage AND a.attcompression='' AND (a.attstattarget IS NULL OR a.attstattarget=-1)
 AND a.atttypid=@type::oid AND a.atttypmod=@typmod AND a.attcollation=@collation::oid
 AND p.typnamespace='pg_catalog'::regnamespace AND p.typname=@typeName AND p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0
 AND p.typlen=@len AND p.typbyval=@byValue AND p.typstorage::text=@storage AND p.typcollation=@typeCollation::oid
 AND pg_catalog.format_type(a.atttypid,a.atttypmod)=@format
 AND (a.attcollation=0 OR (co.oid=100 AND cn.nspname='pg_catalog' AND co.collname='default' AND co.collprovider='d' AND co.collencoding=-1 AND co.collisdeterministic
   AND co.collcollate IS NULL AND co.collctype IS NULL AND co.collversion IS NULL AND to_jsonb(co)->>'colllocale' IS NULL AND to_jsonb(co)->>'collicurules' IS NULL
   AND pg_catalog.pg_encoding_to_char(db.encoding)='UTF8' AND db.datlocprovider='c' AND db.datcollate=@dbCollate AND db.datctype=@dbCtype
   AND db.datcollversion IS NOT DISTINCT FROM @dbVersion AND db.datcollversion IS NOT DISTINCT FROM pg_catalog.pg_database_collation_actual_version(db.oid)
   AND to_jsonb(db)->>'datlocale' IS NULL AND to_jsonb(db)->>'daticurules' IS NULL))
 AND f.oid=@send::oid AND f.oid<16384 AND fn.nspname='pg_catalog' AND f.proname=@sendName AND f.pronargs=1 AND f.proargtypes[0]=p.oid AND f.prorettype='bytea'::regtype
 AND NOT f.proretset AND f.proisstrict AND f.provolatile IN ('i','s')
 AND a.atthasdef=(d.oid IS NOT NULL) AND a.atthasmissing=(a.attmissingval IS NOT NULL)
 AND (d.oid IS NULL OR ((SELECT count(*) FROM pg_depend dep WHERE dep.classid='pg_attrdef'::regclass AND dep.objid=d.oid)=1
   AND EXISTS(SELECT 1 FROM pg_depend dep WHERE dep.classid='pg_attrdef'::regclass AND dep.objid=d.oid AND dep.objsubid=0
   AND dep.refclassid='pg_class'::regclass AND dep.refobjid=t.oid AND dep.refobjsubid=a.attnum AND dep.deptype='a')
   AND NOT EXISTS(SELECT 1 FROM pg_depend dep WHERE dep.refclassid='pg_attrdef'::regclass AND dep.refobjid=d.oid)))
""",db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);q.Parameters.AddWithValue("column",column.Name);
            q.Parameters.AddWithValue("type",(long)type.Native.Oid);q.Parameters.AddWithValue("typmod",type.Native.Typmod);q.Parameters.AddWithValue("collation",(long)type.Native.AttributeCollationOid);
            q.Parameters.AddWithValue("typeName",type.Native.Name);q.Parameters.AddWithValue("len",type.Native.Length);q.Parameters.AddWithValue("byValue",type.Native.ByValue);
            q.Parameters.AddWithValue("storage",type.Native.Storage);q.Parameters.AddWithValue("typeCollation",(long)type.Native.TypeCollationOid);q.Parameters.AddWithValue("format",type.Native.FormatType);
            q.Parameters.AddWithValue("dbCollate",NpgsqlTypes.NpgsqlDbType.Text,(object?)type.Native.Collation?.DatabaseCollate??DBNull.Value);
            q.Parameters.AddWithValue("dbCtype",NpgsqlTypes.NpgsqlDbType.Text,(object?)type.Native.Collation?.DatabaseCType??DBNull.Value);
            q.Parameters.AddWithValue("dbVersion",NpgsqlTypes.NpgsqlDbType.Text,(object?)type.Native.Collation?.DatabaseCatalogVersion??DBNull.Value);
            q.Parameters.AddWithValue("send",(long)type.SendOid);q.Parameters.AddWithValue("sendName",type.SendName);
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct)||NativeIdentityAttributeVersion(170012,r.IsDBNull(3)?null:r.GetFieldValue<string[]>(3)) is not {} observedVersion)return null;
            relation=r.GetInt64(0);ordinal=r.GetInt32(1);nullable=!r.GetBoolean(2);version=observedVersion;attrSha=ModelJson.Hash(r.GetString(4));present=r.GetBoolean(5);
            missing=r.IsDBNull(6)?ImmutableArray<byte>.Empty:r.GetFieldValue<byte[]>(6).ToImmutableArray();defaultOid=r.GetInt64(7);tree=r.IsDBNull(8)?null:r.GetString(8);
            expression=r.IsDBNull(9)?null:r.GetString(9);defaultSha=r.IsDBNull(10)?null:ModelJson.Hash(r.GetString(10));
            {
                attributeRevision=PostgreSqlCatalogTupleRevision.Parse(r.GetString(11),r.GetString(12));
                defaultRevision=r.IsDBNull(13)||r.IsDBNull(14)?null:PostgreSqlCatalogTupleRevision.Parse(r.GetString(13),r.GetString(14));
                if(attributeRevision is null||(defaultOid>0?defaultRevision is null:defaultRevision is not null))return null;
                attrSha=ModelJson.Hash(ModelJson.Serialize(new{attrSha,attributeRevision,defaultRevision}));
            }
            if(await r.ReadAsync(ct))return null;
        }
        // Bind same physical attribute and actual historical bytes separately
        // from mutable DEFAULT expression and attribute version. SET DEFAULT
        // is not allowed to substitute its new literal for this value.
        var rawHistory=new L.NativeMissing(present,missing,ModelJson.Hash(ModelJson.Serialize(new{env.Database,relation,ordinal,column,present,missing})));
        if(X.DecodeMissing(type,rawHistory) is null)return null;
        X.Bound? current=null;
        if(defaultOid>0)
        {
            if(tree is null||expression is null||defaultSha is null||X.Normalize(type,tree) is not {} literal)return null;
            // Only our own closed, escaped literal is evaluated, never the
            // original deparse/AST string. Native send confirms cast semantics.
            await using var cmd=new NpgsqlCommand("SELECT "+declaration.SendFunction+"("+literal.Sql+")",db,tx){CommandTimeout=10};
            if(await cmd.ExecuteScalarAsync(ct) is not byte[] actual)return null;
            var measured=Convert.ToHexString(actual).ToLowerInvariant();
            current=X.Bind(type,new L.NativeDefault(defaultOid,tree,expression,measured,defaultSha));if(current is null)return null;
        }
        else if(tree is not null||expression is not null||defaultSha is not null)return null;
        return new(column,relation,ordinal,nullable,version,type,current,rawHistory,attrSha,
            ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_additional_fill_column_observation_v1",env,column,relation,ordinal,nullable,version,type,current,rawHistory,attrSha,attributeRevision,defaultRevision})),attributeRevision,defaultRevision);
    }

    internal static async Task<F.Scope?> ReadAdditionalFillScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey selected,CatalogSnapshot catalog,CancellationToken ct)
    {
        var shape=await ReadAdditionalDirectScope(db,tx,selected,catalog,ct,defaults:true);if(shape is null)return null;
        var defaults=ImmutableArray.CreateBuilder<F.DefaultColumn>();
        foreach(var c in shape.Native.Columns)
        {
            L.NativeDefault? current;string? sql,binary;L.NativeMissing historical;L.Missing? missing;PostgreSqlCatalogTupleRevision? revision,defRevision;
            int ordinal;long relation;ulong version;bool nullable;ObjectKey key;
            if(c.Extra is not null)
            {
                var a=await ObserveAdditionalFillDefaultColumn(db,tx,c.Key,c.Native,ct);if(a is null)return null;
                current=a.Current?.Native;sql=a.Current?.Value.Sql;binary=a.Current?.Value.BinaryHex;historical=a.Historical;missing=X.DecodeMissing(c.Native,historical);
                revision=a.TupleRevision;defRevision=a.DefaultRevision;ordinal=a.Ordinal;relation=a.TableOid;version=a.AttributeVersion;nullable=a.Nullable;key=a.Key;
            }
            else
            {
                var a=await ObserveBroadFillDefaultColumn(db,tx,c.Key,c.Native,ct);if(a is null)return null;
                current=a.Current?.Native;sql=a.Current?.Value.Sql;binary=a.Current?.Value.BinaryHex;historical=a.Historical;missing=L.DecodeMissing(c.Native,historical);
                // All attributes have already been independently observed with
                // their real xmin/ctid in this same repeatable-read transaction.
                // The common observer captures the exact current/default bytes;
                // separately observe its attrdef revision when present.
                revision=shape.AttributeRevisions[c.Ordinal-1];defRevision=null;ordinal=a.Ordinal;relation=a.TableOid;version=a.AttributeVersion;nullable=a.Nullable;key=a.Key;
                if(current is not null)
                {
                    await using var q=new NpgsqlCommand("SELECT xmin::text,ctid::text FROM pg_catalog.pg_attrdef WHERE oid=@oid::oid AND adrelid=@relation::oid AND adnum=@ordinal::pg_catalog.int2",db,tx){CommandTimeout=10};
                    q.Parameters.AddWithValue("oid",current.Oid);q.Parameters.AddWithValue("relation",relation);q.Parameters.AddWithValue("ordinal",ordinal);
                    await using var r=await q.ExecuteReaderAsync(ct);
                    if(!await r.ReadAsync(ct)||PostgreSqlCatalogTupleRevision.Parse(r.GetString(0),r.GetString(1)) is not {} actual||await r.ReadAsync(ct))return null;
                    defRevision=actual;
                }
            }
            var obj=catalog.Objects.SingleOrDefault(o=>o.Key==c.Key);
            if(obj is null||key!=c.Key||ordinal!=c.Ordinal||relation!=shape.Native.RelationOid||version!=c.AttributeVersion||nullable!=c.Nullable||
                revision!=shape.AttributeRevisions[ordinal-1]||missing is null||current?.DeparsedExpression!=Parse<ColumnDef>(obj.Definition).Default||
                (current is null?defRevision is not null:defRevision is not {Valid:true}))return null;
            defaults.Add(new(c.Key,current,sql,binary,historical,missing,defRevision));
        }
        return defaults.Single(c=>c.Key==selected).Current is not null?new(shape,defaults.ToImmutable()):null;
    }
}
