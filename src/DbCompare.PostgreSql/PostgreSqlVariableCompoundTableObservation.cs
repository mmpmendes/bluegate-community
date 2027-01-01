using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Separate F1-02.4 bounded one-table native scope. All exact table-local
    // objects, ordinal columns and incident dependencies are observed in one
    // native transaction. Existing fixed compound and F1-01 remain untouched.
    // Native qualification: 3/5 ordered columns, 59/59 exact real checks
    // on src 86fc3c9f5406ae95f678d205ec43bf40b2ebcd4e; normal Web
    // candidate must still pass its separately reviewed real entry-point lab.
    public static bool VariableCompoundTableReaderQualified=>true;
    public static bool VariableCompoundTableWriterQualified=>true;
    internal sealed record VariableNativeColumn(ObjectKey Key,int Ordinal,string Type,bool Nullable,ulong Version,string? IdentityMode,long? DefaultOid,int? DefaultLiteral,string? DefaultTree);
    internal sealed record VariableNativeIdentity(ObjectKey Column,ObjectKey Sequence,long Oid,long File,string Mode,long Start,long Increment,long Min,long Max,long Cache,bool Cycle);
    internal sealed record VariableNativeEdge(string Object,int SubId,string Referenced,int ReferencedSubId,string Kind);
    internal sealed record VariableNativeScope(IdentityEnvironment Environment,ObjectKey Table,long TableOid,long TableFile,long RowTypeOid,long ArrayTypeOid,string ArrayName,
        ImmutableArray<VariableNativeColumn> Columns,VariableNativeIdentity Identity,ImmutableArray<RelatedIndex> Indexes,ImmutableArray<RelatedConstraint> Keys,
        ImmutableArray<OrdinaryTableComponents.CheckInput> Checks,ImmutableArray<VariableNativeEdge> Edges,OrdinaryTableSpec Spec)
    {
        internal long[] RelationIds=>[TableOid,Identity.Oid,..Indexes.Select(i=>i.Oid)];
        internal long[] TypeIds=>[RowTypeOid,ArrayTypeOid];
        internal long[] ConstraintIds=>[..Keys.Select(k=>k.Oid),..Checks.Select(c=>c.Capture.ConstraintOid)];
        internal long[] DefaultIds=>Columns.Where(c=>c.DefaultOid is not null).Select(c=>c.DefaultOid!.Value).ToArray();
    }

    // Exactly one selected ordinary heap and its local sequence/index/default/
    // constraint graph. Unrelated objects in the existing namespace do not
    // become selected. Every condition is an actual native observation.
    private const string VariableTableShapeSql="""
WITH t AS (SELECT c.* FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=@schema AND c.relname=@table AND n.oid::bigint=@namespace),
 a AS (SELECT x.* FROM pg_attribute x JOIN t ON t.oid=x.attrelid WHERE x.attnum>0),
 df AS (SELECT x.* FROM pg_attrdef x JOIN t ON t.oid=x.adrelid),
 k AS (SELECT x.* FROM pg_constraint x JOIN t ON t.oid=x.conrelid),
 x AS (SELECT c.* FROM pg_class c JOIN pg_index i ON i.indexrelid=c.oid JOIN t ON i.indrelid=t.oid),
 s AS (SELECT c.*,d.refobjsubid AS owner_att FROM pg_class c JOIN pg_depend d ON d.classid='pg_class'::regclass AND d.objid=c.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.deptype='i' JOIN t ON t.oid=d.refobjid WHERE c.relkind='S')
SELECT t.oid::bigint,t.relfilenode::bigint,rt.oid::bigint,ar.oid::bigint,ar.typname,t.relnatts::int
FROM t JOIN pg_namespace n ON n.oid=t.relnamespace JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE (SELECT count(*) FROM t)=1
 AND t.relkind='r' AND t.relpersistence='p' AND t.relowner=n.nspowner AND t.relacl IS NULL AND t.relfilenode>0
 AND t.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384) AND t.reltablespace=0 AND t.reloptions IS NULL AND t.relreplident='d' AND t.reltoastrelid=0
 AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers AND NOT t.relhassubclass
 AND t.relnatts BETWEEN 3 AND 5 AND (SELECT count(*) FROM a)=t.relnatts
 AND (SELECT count(*) FROM a WHERE attidentity IN ('a','d'))=1
 AND (SELECT count(*) FROM df) BETWEEN 1 AND 4 AND (SELECT count(*) FROM s)=1
 AND (SELECT count(*) FROM k WHERE contype='c') BETWEEN 1 AND 4
 AND (SELECT count(*) FROM k WHERE contype='p')=1 AND (SELECT count(*) FROM k WHERE contype='u')>=1
 AND (SELECT count(*) FROM k) BETWEEN 3 AND 8
 AND NOT EXISTS(SELECT 1 FROM k WHERE contype NOT IN ('c','p','u'))
 AND (SELECT count(*) FROM x) BETWEEN 3 AND 8 AND t.relhasindex
 AND NOT EXISTS(SELECT 1 FROM a WHERE NOT(a.attnum<=t.relnatts AND a.atttypid='int4'::regtype AND a.atttypmod=-1 AND a.attcollation=0 AND NOT a.attisdropped AND a.attacl IS NULL
    AND a.attidentity IN ('','a','d') AND a.attgenerated='' AND NOT a.atthasmissing AND a.attislocal AND a.attinhcount=0
    AND a.attstattarget IS NULL AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
    AND a.attfdwoptions IS NULL AND a.attstorage='p' AND a.attcompression=''
    AND a.atthasdef=EXISTS(SELECT 1 FROM df WHERE df.adnum=a.attnum)
    AND (a.attidentity='' OR (a.attnotnull AND NOT a.atthasdef))))
 AND rt.typname=t.relname AND rt.typnamespace=n.oid AND rt.typrelid=t.oid AND rt.typtype='c' AND rt.typcategory='C' AND rt.typowner=t.relowner
 AND rt.typacl IS NULL AND rt.typisdefined AND rt.typlen=-1 AND rt.typelem=0 AND NOT rt.typnotnull AND rt.typdefault IS NULL AND rt.typdefaultbin IS NULL
 AND ar.typname=@array AND ar.typnamespace=n.oid AND ar.typrelid=0 AND ar.typtype='b' AND ar.typcategory='A'
 AND ar.typelem=rt.oid AND ar.typarray=0 AND ar.typowner=t.relowner AND ar.typacl IS NULL AND ar.typisdefined AND ar.typlen=-1 AND NOT ar.typnotnull AND ar.typdefault IS NULL AND ar.typdefaultbin IS NULL
 AND NOT EXISTS(SELECT 1 FROM s LEFT JOIN pg_sequence p ON p.seqrelid=s.oid LEFT JOIN a ON a.attnum=s.owner_att WHERE a.attidentity NOT IN('a','d') OR a.attidentity IS NULL OR NOT(
    s.relnamespace=n.oid AND s.relowner=t.relowner AND s.relacl IS NULL AND s.relpersistence='p' AND s.reloptions IS NULL AND s.reltablespace=0
    AND s.reltype=0 AND s.reltoastrelid=0 AND NOT s.relhasindex AND NOT s.relhastriggers AND NOT s.relhasrules AND s.relfilenode>0
    AND p.seqtypid='int4'::regtype AND p.seqmin>=-2147483648::bigint AND p.seqmax<=2147483647::bigint AND p.seqmin<p.seqmax
    AND p.seqstart BETWEEN p.seqmin AND p.seqmax AND p.seqincrement<>0 AND p.seqcache>0))
 AND NOT EXISTS(SELECT 1 FROM df LEFT JOIN a ON a.attnum=df.adnum WHERE a.attnum IS NULL OR a.attidentity<>'' OR NOT(a.atthasdef)
    OR strpos(df.adbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ' )<>1
    OR length(df.adbin::text)-length(replace(df.adbin::text,'{',''))<>1)
 AND NOT EXISTS(SELECT 1 FROM x LEFT JOIN pg_index i ON i.indexrelid=x.oid LEFT JOIN a ON a.attnum=i.indkey[0] LEFT JOIN pg_opclass op ON op.oid=i.indclass[0] LEFT JOIN pg_namespace ons ON ons.oid=op.opcnamespace WHERE a.attnum IS NULL OR NOT(
    x.relkind='i' AND x.relnamespace=n.oid AND x.relowner=t.relowner AND x.relacl IS NULL AND x.relpersistence='p'
    AND x.relam=(SELECT oid FROM pg_am WHERE amname='btree' AND oid<16384) AND x.relfilenode>0 AND x.reloptions IS NULL AND x.reltablespace=0
    AND x.relreplident='n' AND NOT x.relispartition AND NOT x.relhasrules AND NOT x.relhastriggers
    AND op.opcname='int4_ops' AND op.oid<16384 AND ons.nspname='pg_catalog' AND op.opcdefault AND op.opcintype='int4'::regtype AND op.opcmethod=x.relam
    AND a.atttypid='int4'::regtype AND i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND NOT i.indisexclusion AND NOT i.indnullsnotdistinct AND NOT i.indisclustered AND NOT i.indisreplident
    AND i.indnatts=1 AND i.indnkeyatts=1 AND i.indcollation[0]=0::oid AND i.indoption[0]=0::smallint AND i.indexprs IS NULL AND i.indpred IS NULL
    AND i.indisunique=EXISTS(SELECT 1 FROM k WHERE k.conindid=x.oid AND k.contype IN ('p','u'))
    AND i.indisprimary=EXISTS(SELECT 1 FROM k WHERE k.conindid=x.oid AND k.contype='p')
    AND (SELECT count(*) FROM k WHERE k.conindid=x.oid AND k.contype IN ('p','u'))<=1))
 AND NOT EXISTS(SELECT 1 FROM k c LEFT JOIN a ON a.attnum=c.conkey[1] WHERE a.attnum IS NULL OR NOT(
    c.convalidated AND NOT c.condeferrable AND NOT c.condeferred AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0 AND c.connamespace=t.relnamespace
    AND c.contypid=0 AND c.conexclop IS NULL AND cardinality(c.conkey)=1 AND c.confrelid=0
    AND ((c.contype='c' AND NOT c.connoinherit AND c.conindid=0 AND c.conbin IS NOT NULL) OR
     (c.contype IN ('p','u') AND c.connoinherit AND c.conbin IS NULL AND a.attnotnull AND EXISTS(SELECT 1 FROM x JOIN pg_index i ON i.indexrelid=x.oid WHERE x.oid=c.conindid AND i.indrelid=t.oid AND i.indkey[0]=a.attnum AND x.relname=c.conname AND i.indisunique AND i.indisprimary=(c.contype='p'))))))
 AND NOT EXISTS(SELECT 1 FROM pg_constraint c WHERE c.confrelid=t.oid OR c.contypid IN(rt.oid,ar.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_inherits i WHERE i.inhrelid=t.oid OR i.inhparent=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid OR g.tgrelid IN(SELECT oid FROM s) OR g.tgrelid IN(SELECT oid FROM x))
 AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_rewrite r WHERE r.ev_class=t.oid OR r.ev_class IN(SELECT oid FROM s) OR r.ev_class IN(SELECT oid FROM x))
 AND NOT EXISTS(SELECT 1 FROM pg_statistic_ext p WHERE p.stxrelid=t.oid)
""";

    private const string VariableNativeEdgesSql="""
WITH nodes(label,cls,id,selected) AS (
 SELECT 'table','pg_class'::regclass::oid,@table::oid,true
 UNION ALL SELECT 'sequence','pg_class'::regclass::oid,@sequence::oid,true
 UNION ALL SELECT 'row','pg_type'::regclass::oid,@rowtype::oid,true
 UNION ALL SELECT 'array','pg_type'::regclass::oid,@arraytype::oid,true
 UNION ALL SELECT 'namespace','pg_namespace'::regclass::oid,@namespace::oid,false
 UNION ALL SELECT 'index:'||c.relname,'pg_class'::regclass::oid,c.oid,true FROM pg_class c WHERE c.oid::bigint=ANY(@indexes)
 UNION ALL SELECT 'default:'||d.adnum,'pg_attrdef'::regclass::oid,d.oid,true FROM pg_attrdef d WHERE d.oid::bigint=ANY(@defaults)
 UNION ALL SELECT 'constraint:'||k.conname,'pg_constraint'::regclass::oid,k.oid,true FROM pg_constraint k WHERE k.oid::bigint=ANY(@constraints))
SELECT a.label,d.objsubid,b.label,d.refobjsubid,d.deptype::text FROM pg_depend d
LEFT JOIN nodes a ON a.cls=d.classid AND a.id=d.objid LEFT JOIN nodes b ON b.cls=d.refclassid AND b.id=d.refobjid
WHERE a.selected IS TRUE OR b.selected IS TRUE
ORDER BY a.label,d.objsubid,b.label,d.refobjsubid,d.deptype
""";
    private const string VariableNativeMetadataSql="""
WITH nodes(cls,id) AS (
 SELECT 'pg_class'::regclass::oid,@table::oid UNION ALL SELECT 'pg_class'::regclass::oid,@sequence::oid
 UNION ALL SELECT 'pg_type'::regclass::oid,@rowtype::oid UNION ALL SELECT 'pg_type'::regclass::oid,@arraytype::oid
 UNION ALL SELECT 'pg_class'::regclass::oid,c.oid FROM pg_class c WHERE c.oid::bigint=ANY(@indexes)
 UNION ALL SELECT 'pg_attrdef'::regclass::oid,d.oid FROM pg_attrdef d WHERE d.oid::bigint=ANY(@defaults)
 UNION ALL SELECT 'pg_constraint'::regclass::oid,k.oid FROM pg_constraint k WHERE k.oid::bigint=ANY(@constraints))
SELECT NOT EXISTS(SELECT 1 FROM pg_description d JOIN nodes n ON n.cls=d.classoid AND n.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_seclabel d JOIN nodes n ON n.cls=d.classoid AND n.id=d.objoid)
 AND NOT EXISTS(SELECT 1 FROM pg_shdepend d JOIN nodes n ON n.cls=d.classid AND n.id=d.objid
 WHERE d.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())
 AND NOT(n.cls IN('pg_class'::regclass,'pg_type'::regclass) AND d.objsubid=0 AND d.refclassid='pg_authid'::regclass
 AND d.refobjid=(SELECT relowner FROM pg_class WHERE oid=@table::oid) AND d.deptype='o'))
""";

    internal static bool ValidateVariableNativeEdges(VariableNativeScope scope)
    {
        var expected=new HashSet<VariableNativeEdge>{new("table",0,"namespace",0,"n"),new("row",0,"table",0,"i"),new("array",0,"row",0,"i"),
            new("sequence",0,"table",scope.Columns.Single(c=>c.Key==scope.Identity.Column).Ordinal,"i")};
        foreach(var c in scope.Columns.Where(c=>c.DefaultOid is not null))expected.Add(new("default:"+c.Ordinal,0,"table",c.Ordinal,"a"));
        foreach(var k in scope.Keys)
        {
            var position=scope.Columns.Single(c=>c.Key.Name==k.Column).Ordinal;
            var ix=scope.Indexes.Single(i=>i.Oid==k.BackingIndexOid);
            expected.Add(new("constraint:"+k.Name,0,"table",position,"a"));expected.Add(new("index:"+ix.Name,0,"constraint:"+k.Name,0,"i"));
        }
        foreach(var ix in scope.Indexes.Where(i=>i.OwnerConstraintOid==0))
            expected.Add(new("index:"+ix.Name,0,"table",scope.Columns.Single(c=>c.Key.Name==ix.Column).Ordinal,"a"));
        // CHECK may have the native normal/automatic column dependency and
        // automatic table-level edge. Preserve exact observed edge spelling.
        var optional=new HashSet<VariableNativeEdge>{new("sequence",0,"namespace",0,"n")};
        foreach(var c in scope.Checks)
        {
            var position=scope.Columns.Single(z=>z.Key==c.Column).Ordinal;var label="constraint:"+c.Constraint.Name;
            var local=scope.Edges.Where(e=>e.Object==label&&e.Referenced=="table"&&e.ReferencedSubId==position&&e.SubId==0&&e.Kind is "a" or "n").ToArray();
            if(local.Length==0)return false;
            foreach(var e in local)expected.Add(e);
            optional.Add(new(label,0,"table",0,"a"));optional.Add(new(label,0,"table",0,"n"));
        }
        var actual=scope.Edges.ToHashSet();
        return actual.Count==scope.Edges.Length&&expected.IsSubsetOf(actual)&&actual.All(e=>expected.Contains(e)||optional.Contains(e));
    }

    internal static async Task<VariableNativeScope?> ObserveVariableCompoundTable(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken ct)
    {
        if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel is not(IsolationLevel.RepeatableRead or IsolationLevel.Serializable)||table.Kind!=ObjectKind.Table||table.Parent is not null||
            !PlainViewName(table.Schema)||!PlainViewName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,ct);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("""
SELECT NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_class','pg_namespace','pg_attribute','pg_sequence','pg_depend','pg_shdepend','pg_type','pg_index','pg_constraint','pg_attrdef','pg_description','pg_seclabel','pg_proc','pg_operator','pg_language','pg_am','pg_opclass','pg_statistic_ext','pg_inherits','pg_trigger','pg_rewrite','pg_policy']) n WHERE NOT has_table_privilege('pg_catalog.'||n,'SELECT'))
""",db,tx){CommandTimeout=10})if(await gate.ExecuteScalarAsync(ct) is not true)return null;
        long tableOid,tableFile,rowType,arrayType;string arrayName;int columnCount;
        await using(var q=new NpgsqlCommand(VariableTableShapeSql,db,tx){CommandTimeout=45})
        {
            q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);q.Parameters.AddWithValue("namespace",env.NamespaceOid);q.Parameters.AddWithValue("array","_"+table.Name);
            await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct))return null;
            (tableOid,tableFile,rowType,arrayType,arrayName,columnCount)=(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetString(4),r.GetInt32(5));if(await r.ReadAsync(ct))return null;
        }
        NpgsqlCommand Query(string text){var q=new NpgsqlCommand(text,db,tx){CommandTimeout=45};q.Parameters.AddWithValue("table",tableOid);return q;}
        var columns=ImmutableArray.CreateBuilder<VariableNativeColumn>();var specColumns=ImmutableArray.CreateBuilder<OrdinaryTableColumn>();VariableNativeIdentity? identity=null;
        await using(var q=Query("""
SELECT a.attnum::int,a.attname,format_type(a.atttypid,a.atttypmod),NOT a.attnotnull,a.attoptions,a.attidentity::text,ad.oid::bigint,pg_get_expr(ad.adbin,ad.adrelid,true),ad.adbin::text,
 s.oid::bigint,s.relfilenode::bigint,s.relname,p.seqstart,p.seqincrement,p.seqmin,p.seqmax,p.seqcache,p.seqcycle
FROM pg_attribute a LEFT JOIN pg_attrdef ad ON ad.adrelid=a.attrelid AND ad.adnum=a.attnum
LEFT JOIN pg_depend o ON a.attidentity IN ('a','d') AND o.refclassid='pg_class'::regclass AND o.refobjid=a.attrelid AND o.refobjsubid=a.attnum AND o.classid='pg_class'::regclass AND o.objsubid=0 AND o.deptype='i'
LEFT JOIN pg_class s ON s.oid=o.objid AND s.relkind='S' LEFT JOIN pg_sequence p ON p.seqrelid=s.oid
WHERE a.attrelid::bigint=@table AND a.attnum>0 ORDER BY a.attnum
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))
        {
            var ordinal=r.GetInt32(0);var name=r.GetString(1);var type=r.GetString(2);var nullable=r.GetBoolean(3);var mode=r.GetString(5);
            var version=NativeIdentityAttributeVersion(170012,r.IsDBNull(4)?null:r.GetFieldValue<string[]>(4));if(version is null||!PlainViewName(name)||type!="integer"||ordinal!=columns.Count+1)return null;
            var key=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);long? defOid=null;int? literal=null;string? raw=null;OrdinaryTableIdentity? id=null;
            if(!r.IsDBNull(6))
            {
                defOid=r.GetInt64(6);if(r.IsDBNull(7)||r.IsDBNull(8)||!int.TryParse(r.GetString(7),NumberStyles.None,CultureInfo.InvariantCulture,out int lit)||lit<0)return null;
                raw=r.GetString(8);literal=lit;
                if(OrdinaryTableComponents.DecodeNativeInt4Constant(raw)!=literal)return null;
            }
            if(mode is "a" or "d")
            {
                if(identity is not null||nullable||defOid is not null||r.IsDBNull(9)||!PlainViewName(r.GetString(11)))return null;
                var sequence=new ObjectKey(ObjectKind.Sequence,table.Schema,r.GetString(11));
                identity=new(key,sequence,r.GetInt64(9),r.GetInt64(10),mode,r.GetInt64(12),r.GetInt64(13),r.GetInt64(14),r.GetInt64(15),r.GetInt64(16),r.GetBoolean(17));
                id=new(mode=="a"?OrdinaryIdentityMode.PostgreSqlAlways:OrdinaryIdentityMode.PostgreSqlByDefault,identity.Start,identity.Increment,identity.Min,identity.Max,identity.Cache,identity.Cycle,sequence);
            }
            else if(mode!=""||!r.IsDBNull(9))return null;
            columns.Add(new(key,ordinal,type,nullable,version.Value,mode,defOid,literal,raw));
            specColumns.Add(new(key,ordinal,OrdinaryIntegerType.Int,nullable,id,literal is int val?new(null,val):null));
        }
        if(identity is null||columns.Count!=columnCount)return null;
        var indexes=ImmutableArray.CreateBuilder<RelatedIndex>();
        await using(var q=Query("""
SELECT x.oid::bigint,i.indrelid::bigint,x.relfilenode::bigint,x.relname,a.attname,i.indisunique,i.indisprimary,COALESCE(k.oid,0)::bigint,pg_get_indexdef(x.oid)
FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_attribute a ON a.attrelid=i.indrelid AND a.attnum=i.indkey[0]
LEFT JOIN pg_constraint k ON k.conindid=x.oid AND k.contype IN ('p','u') WHERE i.indrelid::bigint=@table ORDER BY x.relname COLLATE "C"
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))indexes.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetInt64(2),r.GetString(3),r.GetString(4),r.GetBoolean(5),r.GetBoolean(6),r.GetInt64(7),r.GetString(8)));
        var keys=ImmutableArray.CreateBuilder<RelatedConstraint>();
        await using(var q=Query("""
SELECT k.oid::bigint,k.conrelid::bigint,k.conname,k.contype::text,a.attname,k.conindid::bigint,pg_get_constraintdef(k.oid,true)
FROM pg_constraint k JOIN pg_attribute a ON a.attrelid=k.conrelid AND a.attnum=k.conkey[1] WHERE k.conrelid::bigint=@table AND k.contype IN ('p','u') ORDER BY k.conname COLLATE "C"
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))keys.Add(new(r.GetInt64(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetInt64(5),0,null,r.GetString(6)));
        var checks=ImmutableArray.CreateBuilder<OrdinaryTableComponents.CheckInput>();var specChecks=ImmutableArray.CreateBuilder<OrdinaryTableCheck>();
        await using(var q=Query("""
SELECT k.oid::bigint,k.conname,a.attname,quote_ident(a.attname),pg_get_expr(k.conbin,k.conrelid,true),pg_get_constraintdef(k.oid,true),k.conbin::text,
 o.oid::bigint,f.oid::bigint,'pg_catalog.>=(integer,integer)'::regoperator::oid::bigint,'pg_catalog.int4ge(integer,integer)'::regprocedure::oid::bigint
FROM pg_constraint k JOIN pg_attribute a ON a.attrelid=k.conrelid AND a.attnum=k.conkey[1]
JOIN pg_operator o ON o.oid='pg_catalog.>=(integer,integer)'::regoperator
JOIN pg_proc f ON f.oid=o.oprcode JOIN pg_language l ON l.oid=f.prolang
WHERE k.conrelid::bigint=@table AND k.contype='c'
 AND o.oprnamespace='pg_catalog'::regnamespace AND o.oprleft='int4'::regtype AND o.oprright='int4'::regtype AND o.oprresult='bool'::regtype
 AND f.oid='pg_catalog.int4ge(integer,integer)'::regprocedure AND f.pronamespace='pg_catalog'::regnamespace AND f.prorettype='bool'::regtype
 AND f.proname='int4ge' AND f.prosrc='int4ge' AND f.pronargs=2 AND f.proargtypes='23 23'::oidvector AND f.prokind='f' AND NOT f.proretset AND f.proisstrict AND f.provolatile='i' AND NOT f.prosecdef AND f.provariadic=0 AND f.proconfig IS NULL AND l.lanname='internal'
 AND strpos(k.conbin::text,'{OPEXPR :opno '||o.oid||' :opfuncid '||f.oid||' :opresulttype 16 ')=1
 AND length(k.conbin::text)-length(replace(k.conbin::text,'{',''))=3
 AND strpos(k.conbin::text,'{VAR :varno 1 :varattno '||a.attnum||' :vartype 23 :vartypmod -1 :varcollid 0 ')>0
 AND strpos(k.conbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')>0
ORDER BY k.conname COLLATE "C"
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))
        {
            var name=r.GetString(1);var col=r.GetString(2);var canonical=r.GetString(3);var expr=r.GetString(4);var def=r.GetString(5);var raw=r.GetString(6);
            var prefix=canonical+" >= ";
            if(!PlainViewName(name)||!PlainViewName(col)||!expr.StartsWith(prefix,StringComparison.Ordinal)||def!="CHECK ("+expr+")"||
                !int.TryParse(expr[prefix.Length..],NumberStyles.None,CultureInfo.InvariantCulture,out var lit)||lit<0)return null;
            var k=new ObjectKey(ObjectKind.Constraint,table.Schema,name,table.Name);var c=new ObjectKey(ObjectKind.Column,table.Schema,col,table.Name);
            checks.Add(new(k,c,new(new(table.Schema,table.Name,name,col,canonical,">=",expr,def,true,true,true,true,true,true),
                tableOid,r.GetInt64(0),new(r.GetInt64(7),r.GetInt64(8),r.GetInt64(9),r.GetInt64(10),">=","int4ge","pg_catalog",23,23,16),raw)));
            specChecks.Add(new(k,c.Id,OrdinaryIntegerComparison.GreaterOrEqual,lit));
        }
        // The row count guard independently notices skipped/unknown CHECK or
        // index/column observations; a shape query cannot silently hide one.
        await using(var q=Query("SELECT (SELECT count(*) FROM pg_constraint WHERE conrelid::bigint=@table)::int,(SELECT count(*) FROM pg_index WHERE indrelid::bigint=@table)::int"))
        await using(var r=await q.ExecuteReaderAsync(ct)){if(!await r.ReadAsync(ct)||r.GetInt32(0)!=checks.Count+keys.Count||r.GetInt32(1)!=indexes.Count)return null;}
        if(checks.Count<1||keys.Count<2||indexes.Count<3||!indexes.Any(i=>i.OwnerConstraintOid==0)||indexes.Any(i=>!PlainViewName(i.Name)||!PlainViewName(i.Column))||keys.Any(k=>!PlainViewName(k.Name)||!PlainViewName(k.Column)))return null;
        ObjectKey Column(string n)=>new(ObjectKind.Column,table.Schema,n,table.Name);
        var specKeys=keys.Select(k=>new OrdinaryTableKey(new(ObjectKind.Constraint,table.Schema,k.Name,table.Name),k.Kind=="p",[Column(k.Column).Id])).ToImmutableArray();
        var specIndexes=indexes.Where(i=>i.OwnerConstraintOid==0).Select(i=>new OrdinaryTableIndex(new(ObjectKind.Index,table.Schema,i.Name,table.Name),[Column(i.Column).Id])).ToImmutableArray();
        OrdinaryTableSpec spec;try{spec=OrdinaryTableContract.Validate(new(Engine.PostgreSql,table,specColumns.ToImmutable(),specKeys,specIndexes,specChecks.ToImmutable()));}catch(PlanBlockedException){return null;}
        var state=new VariableNativeScope(env,table,tableOid,tableFile,rowType,arrayType,arrayName,columns.ToImmutable(),identity,indexes.ToImmutable(),keys.ToImmutable(),checks.ToImmutable(),[],spec);
        NpgsqlCommand GraphQuery(string text)
        {
            var q=new NpgsqlCommand(text,db,tx){CommandTimeout=45};q.Parameters.AddWithValue("table",tableOid);q.Parameters.AddWithValue("sequence",identity.Oid);q.Parameters.AddWithValue("rowtype",rowType);q.Parameters.AddWithValue("arraytype",arrayType);
            if(text.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",env.NamespaceOid);
            q.Parameters.AddWithValue("indexes",state.Indexes.Select(i=>i.Oid).ToArray());q.Parameters.AddWithValue("defaults",state.DefaultIds);q.Parameters.AddWithValue("constraints",state.ConstraintIds);return q;
        }
        var edges=ImmutableArray.CreateBuilder<VariableNativeEdge>();
        await using(var q=GraphQuery(VariableNativeEdgesSql))await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))
        {if(r.IsDBNull(0)||r.IsDBNull(2)||edges.Count>=128)return null;edges.Add(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3),r.GetString(4)));}
        state=state with{Edges=edges.ToImmutable()};
        if(!ValidateVariableNativeEdges(state))return null;
        await using(var q=GraphQuery(VariableNativeMetadataSql))if(await q.ExecuteScalarAsync(ct) is not true)return null;
        // Raw CHECK capture is independently decoded by the shared component
        // verifier against the actual source or in-transaction target catalog.
        var catalog=await CatalogInTransaction(db,tx,ct);
        foreach(var c in state.Checks)if(OrdinaryTableComponents.Check(catalog,table,c.Column,c.Constraint,c.Capture) is null)return null;
        foreach(var k in state.Keys)
        {
            var ix=state.Indexes.SingleOrDefault(i=>i.Oid==k.BackingIndexOid);
            if(ix is null||OrdinaryTableComponents.Key(catalog,table,Column(k.Column),new(ObjectKind.Constraint,table.Schema,k.Name,table.Name),k,ix) is null)return null;
        }
        foreach(var i in state.Indexes.Where(x=>x.OwnerConstraintOid==0))
            if(OrdinaryTableComponents.Index(catalog,table,Column(i.Column),new(ObjectKind.Index,table.Schema,i.Name,table.Name),i) is null)return null;
        return state;
    }
}
