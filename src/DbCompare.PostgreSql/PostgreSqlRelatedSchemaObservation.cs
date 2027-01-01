using System.Collections.Immutable;
using System.Data;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Separate catalog proof for ordinary related schemas. All object/edge
    // facts are native reads, including internal RI triggers. No gate opened.
    internal sealed record RelatedSchemaScope(IdentityEnvironment Environment,ImmutableArray<RelatedTable> Tables,
        ImmutableArray<RelatedColumn> Columns,ImmutableArray<RelatedIndex> Indexes,ImmutableArray<RelatedConstraint> Constraints,ImmutableArray<long> TriggerOids);
    internal sealed record RelatedTable(long Oid,long File,long RowType,long ArrayType,string Name);
    internal sealed record RelatedColumn(long TableOid,int Position,string Name,bool NotNull,ulong Version);
    internal sealed record RelatedIndex(long Oid,long TableOid,long File,string Name,string Column,bool Unique,bool Primary,long OwnerConstraintOid,string NativeSql);
    internal sealed record RelatedConstraint(long Oid,long TableOid,string Name,string Kind,string Column,long BackingIndexOid,long ReferenceTableOid,string? ReferenceColumn,string NativeSql);

    // Closed proof of the exact incident dependency multiset. The only
    // allowed logical constraints are ordinary one-column PK/UQ and valid
    // immediate NO ACTION FK to an owned PK/UQ in the same new schema.
    private const string RelatedSchemaScopeSql="""
WITH n AS (SELECT oid,nspowner FROM pg_namespace WHERE nspname=@schema),
 t AS (SELECT c.* FROM pg_class c JOIN n ON c.relnamespace=n.oid WHERE c.relkind='r'),
 x AS (SELECT c.* FROM pg_class c JOIN n ON c.relnamespace=n.oid WHERE c.relkind='i'),
 ty AS (SELECT p.* FROM pg_type p JOIN n ON p.typnamespace=n.oid),
 k AS (SELECT c.* FROM pg_constraint c JOIN n ON c.connamespace=n.oid),
 g AS (SELECT q.* FROM pg_trigger q WHERE EXISTS(SELECT 1 FROM t WHERE t.oid=q.tgrelid)),
 scope(cls,id) AS (
 SELECT 'pg_namespace'::regclass::oid,oid FROM n UNION ALL
 SELECT 'pg_class'::regclass::oid,oid FROM t UNION ALL SELECT 'pg_class'::regclass::oid,oid FROM x UNION ALL
 SELECT 'pg_type'::regclass::oid,oid FROM ty UNION ALL SELECT 'pg_constraint'::regclass::oid,oid FROM k UNION ALL
 SELECT 'pg_trigger'::regclass::oid,oid FROM g),
 expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (
 SELECT 'pg_class'::regclass::oid,t.oid,0,'pg_namespace'::regclass::oid,t.relnamespace,0,'n'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,t.reltype,0,'pg_class'::regclass::oid,t.oid,0,'i'::"char" FROM t
 UNION ALL SELECT 'pg_type'::regclass::oid,p.typarray,0,'pg_type'::regclass::oid,p.oid,0,'i'::"char" FROM t JOIN pg_type p ON p.oid=t.reltype
 UNION ALL SELECT 'pg_class'::regclass::oid,c.conindid,0,'pg_constraint'::regclass::oid,c.oid,0,'i'::"char" FROM k c WHERE c.contype IN ('p','u')
 UNION ALL SELECT 'pg_constraint'::regclass::oid,c.oid,0,'pg_class'::regclass::oid,c.conrelid,c.conkey[1]::int,'a'::"char" FROM k c
 UNION ALL SELECT 'pg_constraint'::regclass::oid,c.oid,0,'pg_class'::regclass::oid,c.confrelid,c.confkey[1]::int,'n'::"char" FROM k c WHERE c.contype='f'
 UNION ALL SELECT 'pg_constraint'::regclass::oid,c.oid,0,'pg_class'::regclass::oid,c.conindid,0,'n'::"char" FROM k c WHERE c.contype='f'
 UNION ALL SELECT 'pg_class'::regclass::oid,i.indexrelid,0,'pg_class'::regclass::oid,i.indrelid,i.indkey[0]::int,'a'::"char" FROM x JOIN pg_index i ON i.indexrelid=x.oid
 WHERE NOT EXISTS(SELECT 1 FROM k c WHERE c.conindid=x.oid AND c.contype IN ('p','u'))
 UNION ALL SELECT 'pg_trigger'::regclass::oid,g.oid,0,'pg_constraint'::regclass::oid,g.tgconstraint,0,'i'::"char" FROM g),
 observed AS (SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype FROM pg_depend d
 WHERE EXISTS(SELECT 1 FROM scope s WHERE (s.cls=d.classid AND s.id=d.objid) OR (s.cls=d.refclassid AND s.id=d.refobjid)))
SELECT (SELECT count(*) FROM n)=1
 AND ((NOT @existingParent AND (SELECT count(*) FROM t) BETWEEN 2 AND 32
       AND (SELECT count(*) FROM x) BETWEEN 1 AND 128
       AND (SELECT count(*) FROM k WHERE contype='f') BETWEEN 1 AND 64)
      OR (@existingParent AND (SELECT count(*) FROM t)=1 AND (SELECT count(*) FROM x) BETWEEN 1 AND 2
       AND (SELECT count(*) FROM k WHERE contype='p')<=1 AND (SELECT count(*) FROM k WHERE contype='u')<=1
       AND (SELECT count(*) FROM k)=(SELECT count(*) FROM x) AND (SELECT count(*) FROM k WHERE contype IN ('p','u'))=(SELECT count(*) FROM k) AND (SELECT count(*) FROM g)=0))
 AND (SELECT count(*) FROM k) <=128
 AND (SELECT count(*) FROM g)=4*(SELECT count(*) FROM k WHERE contype='f')
 AND (SELECT count(*) FROM ty)=2*(SELECT count(*) FROM t)
 AND NOT EXISTS(SELECT 1 FROM pg_class c JOIN n ON c.relnamespace=n.oid WHERE c.relkind NOT IN ('r','i'))
 AND NOT EXISTS(SELECT 1 FROM t CROSS JOIN n WHERE NOT(t.relowner=n.nspowner AND t.relacl IS NULL AND t.relpersistence='p' AND t.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384) AND t.reltablespace=0 AND t.reloptions IS NULL AND t.relreplident='d' AND t.reltoastrelid=0 AND t.relfilenode>0 AND t.relnatts BETWEEN 1 AND 32 AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhassubclass
 AND (SELECT count(*) FROM pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0)=t.relnatts
 AND NOT EXISTS(SELECT 1 FROM pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0 AND NOT(a.attnum<=t.relnatts AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1 AND a.attcollation=0 AND NOT a.attisdropped AND a.attacl IS NULL AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attidentity='' AND a.attgenerated='' AND a.attislocal AND a.attinhcount=0 AND a.attstattarget IS NULL AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1 AND a.attfdwoptions IS NULL AND a.attstorage='p' AND a.attcompression=''))
 AND EXISTS(SELECT 1 FROM pg_type rt JOIN pg_type ar ON ar.oid=rt.typarray WHERE rt.oid=t.reltype AND rt.typname=t.relname AND rt.typnamespace=n.oid AND rt.typrelid=t.oid AND rt.typtype='c' AND rt.typcategory='C' AND rt.typowner=t.relowner AND rt.typacl IS NULL AND rt.typisdefined AND rt.typlen=-1 AND rt.typelem=0 AND NOT rt.typnotnull AND rt.typdefault IS NULL AND rt.typdefaultbin IS NULL AND ar.typname='_'||t.relname::text AND ar.typnamespace=n.oid AND ar.typrelid=0 AND ar.typtype='b' AND ar.typcategory='A' AND ar.typelem=rt.oid AND ar.typarray=0 AND ar.typowner=t.relowner AND ar.typacl IS NULL AND ar.typisdefined AND ar.typlen=-1 AND NOT ar.typnotnull AND ar.typdefault IS NULL AND ar.typdefaultbin IS NULL)))
 AND NOT EXISTS(SELECT 1 FROM x LEFT JOIN pg_index i ON i.indexrelid=x.oid LEFT JOIN t ON t.oid=i.indrelid LEFT JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=i.indkey[0] LEFT JOIN pg_opclass op ON op.oid=i.indclass[0] LEFT JOIN pg_namespace ons ON ons.oid=op.opcnamespace WHERE t.oid IS NULL OR NOT(x.relowner=t.relowner AND x.relacl IS NULL AND x.relpersistence='p' AND x.relam=(SELECT oid FROM pg_am WHERE amname='btree' AND oid<16384) AND x.relfilenode>0 AND x.reloptions IS NULL AND x.reltablespace=0 AND x.relreplident='n' AND NOT x.relispartition AND NOT x.relhasrules AND NOT x.relhastriggers AND op.opcname='int4_ops' AND op.oid<16384 AND ons.nspname='pg_catalog' AND op.opcdefault AND op.opcintype='int4'::regtype AND op.opcmethod=x.relam AND a.attnum>0 AND a.atttypid='int4'::regtype AND i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND NOT i.indisexclusion AND NOT i.indnullsnotdistinct AND NOT i.indisclustered AND NOT i.indisreplident AND i.indnatts=1 AND i.indnkeyatts=i.indnatts AND i.indcollation[0]=0::oid AND i.indoption[0]=0::smallint AND i.indexprs IS NULL AND i.indpred IS NULL
 AND i.indisunique=EXISTS(SELECT 1 FROM k WHERE k.conindid=x.oid AND k.contype IN ('p','u'))
 AND i.indisprimary=EXISTS(SELECT 1 FROM k WHERE k.conindid=x.oid AND k.contype='p')
 AND (SELECT count(*) FROM k WHERE k.conindid=x.oid AND k.contype IN ('p','u'))<=1))
 AND NOT EXISTS(SELECT 1 FROM k c LEFT JOIN t ON t.oid=c.conrelid LEFT JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=c.conkey[1]
 WHERE t.oid IS NULL OR NOT(c.contype IN ('p','u','f') AND c.convalidated AND NOT c.condeferrable AND NOT c.condeferred AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0 AND c.connoinherit AND c.connamespace=t.relnamespace AND c.contypid=0 AND c.conbin IS NULL AND c.conexclop IS NULL AND cardinality(c.conkey)=1 AND a.attnum>0 AND a.atttypid='int4'::regtype
 AND ((c.contype IN ('p','u') AND a.attnotnull AND c.confrelid=0 AND EXISTS(SELECT 1 FROM x JOIN pg_index i ON i.indexrelid=x.oid WHERE x.oid=c.conindid AND i.indrelid=t.oid AND i.indkey[0]=a.attnum AND x.relname=c.conname AND i.indisunique AND i.indisprimary=(c.contype='p')))
 OR (c.contype='f' AND c.confrelid<>t.oid AND c.confupdtype='a' AND c.confdeltype='a' AND c.confmatchtype='s' AND c.confdelsetcols IS NULL AND cardinality(c.confkey)=1 AND c.conpfeqop=ARRAY[96::oid] AND c.conppeqop=ARRAY[96::oid] AND c.conffeqop=ARRAY[96::oid] AND EXISTS(SELECT 1 FROM t p JOIN k u ON u.conrelid=p.oid JOIN pg_attribute b ON b.attrelid=p.oid AND b.attnum=c.confkey[1] WHERE p.oid=c.confrelid AND b.attnotnull AND b.atttypid='int4'::regtype AND u.contype IN('p','u') AND u.conindid=c.conindid AND u.conkey=c.confkey)))))
 AND NOT EXISTS(SELECT 1 FROM k f WHERE f.contype='f' AND ((SELECT count(*) FROM g WHERE tgconstraint=f.oid)<>4 OR (SELECT count(DISTINCT tgfoid) FROM g WHERE tgconstraint=f.oid)<>4))
 AND NOT EXISTS(SELECT 1 FROM g LEFT JOIN k f ON f.oid=g.tgconstraint WHERE f.oid IS NULL OR NOT(f.contype='f' AND g.tgisinternal AND g.tgparentid=0 AND g.tgconstrindid=f.conindid AND g.tgenabled='O' AND NOT g.tgdeferrable AND NOT g.tginitdeferred AND g.tgnargs=0 AND cardinality(g.tgattr)=0 AND octet_length(g.tgargs)=0 AND g.tgqual IS NULL AND g.tgoldtable IS NULL AND g.tgnewtable IS NULL
 AND g.tgname::text=(CASE WHEN g.tgrelid=f.confrelid THEN 'RI_ConstraintTrigger_a_' ELSE 'RI_ConstraintTrigger_c_' END)||g.oid::text
 AND ((g.tgrelid=f.confrelid AND g.tgconstrrelid=f.conrelid AND ((g.tgfoid=1654 AND g.tgtype=9) OR (g.tgfoid=1655 AND g.tgtype=17))) OR (g.tgrelid=f.conrelid AND g.tgconstrrelid=f.confrelid AND ((g.tgfoid=1644 AND g.tgtype=5) OR (g.tgfoid=1645 AND g.tgtype=17))))))
 AND NOT EXISTS(SELECT 1 FROM pg_attrdef a WHERE a.adrelid IN(SELECT oid FROM t))
 AND NOT EXISTS(SELECT 1 FROM pg_inherits i WHERE i.inhrelid IN(SELECT oid FROM t) OR i.inhparent IN(SELECT oid FROM t))
 AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid IN(SELECT oid FROM t))
 AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class IN(SELECT oid FROM t))
 AND NOT EXISTS(SELECT 1 FROM pg_proc p JOIN n ON p.pronamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_operator p JOIN n ON p.oprnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_collation p JOIN n ON p.collnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_conversion p JOIN n ON p.connamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_ts_config p JOIN n ON p.cfgnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_ts_dict p JOIN n ON p.dictnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_ts_parser p JOIN n ON p.prsnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_ts_template p JOIN n ON p.tmplnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_statistic_ext p JOIN n ON p.stxnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_opclass p JOIN n ON p.opcnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_opfamily p JOIN n ON p.opfnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_extension p JOIN n ON p.extnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_default_acl p JOIN n ON p.defaclnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_description d JOIN scope s ON s.cls=d.classoid AND s.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_seclabel d JOIN scope s ON s.cls=d.classoid AND s.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_shdepend d JOIN scope s ON s.cls=d.classid AND s.id=d.objid CROSS JOIN n WHERE d.dbid=(SELECT oid FROM pg_database WHERE datname=current_database()) AND NOT(d.objsubid=0 AND d.refclassid='pg_authid'::regclass AND d.refobjid=n.nspowner AND d.deptype='o'))
 AND NOT EXISTS((SELECT * FROM observed EXCEPT ALL SELECT * FROM expected) UNION ALL (SELECT * FROM expected EXCEPT ALL SELECT * FROM observed))
""";
    internal static async Task<RelatedSchemaScope?> ObserveRelatedSchema(NpgsqlConnection db,NpgsqlTransaction tx,string schema,CancellationToken ct,bool existingParent=false)
    {
        if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel is not(IsolationLevel.RepeatableRead or IsolationLevel.Serializable)||!PlainViewName(schema))return null;
        var env=await ReadIdentityEnvironment(db,tx,schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("""
SELECT NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_proc','pg_operator','pg_collation','pg_conversion','pg_ts_config','pg_ts_dict','pg_ts_parser','pg_ts_template','pg_opclass','pg_opfamily','pg_extension']) name WHERE NOT has_table_privilege('pg_catalog.'||name,'SELECT'))
""",db,tx){CommandTimeout=10})if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        NpgsqlCommand Query(string text){var q=new NpgsqlCommand(text,db,tx){CommandTimeout=45};q.Parameters.AddWithValue("schema",schema);if(text.Contains("@existingParent",StringComparison.Ordinal))q.Parameters.AddWithValue("existingParent",existingParent);return q;}
        await using(var q=Query(RelatedSchemaScopeSql))if(await q.ExecuteScalarAsync(ct) is not true)return null;
        var tables=ImmutableArray.CreateBuilder<RelatedTable>();var columns=ImmutableArray.CreateBuilder<RelatedColumn>();var indexes=ImmutableArray.CreateBuilder<RelatedIndex>();var constraints=ImmutableArray.CreateBuilder<RelatedConstraint>();var triggers=ImmutableArray.CreateBuilder<long>();
        await using(var q=Query("SELECT t.oid::bigint,t.relfilenode::bigint,t.reltype::bigint,p.typarray::bigint,t.relname FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace JOIN pg_type p ON p.oid=t.reltype WHERE n.nspname=@schema AND t.relkind='r' ORDER BY t.relname COLLATE \"C\""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))tables.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetString(4)));
        await using(var q=Query("SELECT a.attrelid::bigint,a.attnum::int,a.attname,a.attnotnull,a.attoptions FROM pg_attribute a JOIN pg_class t ON t.oid=a.attrelid JOIN pg_namespace n ON n.oid=t.relnamespace WHERE n.nspname=@schema AND t.relkind='r' AND a.attnum>0 ORDER BY a.attrelid,a.attnum"))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))
        {var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(4)?null:r.GetFieldValue<string[]>(4));if(version is null)return null;columns.Add(new(r.GetInt64(0),r.GetInt32(1),r.GetString(2),r.GetBoolean(3),version.Value));}
        await using(var q=Query("""
SELECT x.oid::bigint,i.indrelid::bigint,x.relfilenode::bigint,x.relname,a.attname,i.indisunique,i.indisprimary,COALESCE(k.oid,0)::bigint,pg_get_indexdef(x.oid)
FROM pg_class x JOIN pg_namespace n ON n.oid=x.relnamespace JOIN pg_index i ON i.indexrelid=x.oid JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attnum=i.indkey[0] LEFT JOIN pg_constraint k ON k.conindid=x.oid AND k.contype IN ('p','u') WHERE n.nspname=@schema AND x.relkind='i' ORDER BY i.indrelid,x.relname COLLATE "C"
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))indexes.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetBoolean(5),r.GetBoolean(6),r.GetInt64(7),r.GetString(8)));
        await using(var q=Query("""
SELECT k.oid::bigint,k.conrelid::bigint,k.conname,k.contype::text,a.attname,k.conindid::bigint,k.confrelid::bigint,b.attname,pg_get_constraintdef(k.oid,true)
FROM pg_constraint k JOIN pg_namespace n ON n.oid=k.connamespace JOIN pg_attribute a ON a.attrelid=k.conrelid AND a.attnum=k.conkey[1] LEFT JOIN pg_attribute b ON b.attrelid=k.confrelid AND b.attnum=k.confkey[1] WHERE n.nspname=@schema ORDER BY k.conrelid,k.conname COLLATE "C"
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))constraints.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetInt64(5),r.GetInt64(6),r.IsDBNull(7)?null:r.GetString(7),r.GetString(8)));
        await using(var q=Query("SELECT g.oid::bigint FROM pg_trigger g JOIN pg_class t ON t.oid=g.tgrelid JOIN pg_namespace n ON n.oid=t.relnamespace WHERE n.nspname=@schema ORDER BY g.oid"))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))triggers.Add(r.GetInt64(0));
        if((existingParent?(tables.Count!=1||indexes.Count is <1 or >2||constraints.Count!=indexes.Count||triggers.Count!=0):tables.Count is <2 or >32)||columns.Count is <2 or >1024||indexes.Count is <1 or >128||constraints.Count is <1 or >128||
            tables.Any(t=>!PlainViewName(t.Name)||!ValidIdentityName("_"+t.Name))||columns.Any(c=>!PlainViewName(c.Name))||indexes.Any(i=>!PlainViewName(i.Name)||!PlainViewName(i.Column))||constraints.Any(k=>!PlainViewName(k.Name)||!PlainViewName(k.Column)||k.ReferenceColumn is not null&&!PlainViewName(k.ReferenceColumn))||triggers.Count!=4*constraints.Count(c=>c.Kind=="f"))return null;
        return new(env,tables.ToImmutable(),columns.ToImmutable(),indexes.ToImmutable(),constraints.ToImmutable(),triggers.ToImmutable());
    }
}
