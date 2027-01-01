using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Separate closed contract. No planner/writer/UI registration.
    public static bool CompoundIdentityCreateNativeGatePassed => false;
    internal sealed record CompoundIdentityScope(IdentityEnvironment Environment, IdentityObservation Identity,
        ObjectKey Value, ObjectKey Check, long DefaultOid,long CheckOid,long RowTypeOid,long ArrayTypeOid,
        string ArrayName,ulong ValueVersion,string Graph,int DefaultLiteral=7,int CheckMinimum=0,string IdentityType="integer",bool Parameterized=false);
    internal sealed record CompoundIdentityDraft(string Sql,ObjectKey Table,ObjectKey Identity,ObjectKey Value,
        ObjectKey Sequence,ObjectKey Check,string Owner,string Graph,string? ContractDigest=null);

    internal static CompoundIdentityDraft? PrepareCompoundIdentityDraft(CompoundIdentityScope scope,IdentityAbsent target)
    {
        if(scope.Parameterized||scope.IdentityType!="integer"||scope.Environment.Owner!=target.Environment.Owner||!DistinctIdentityDatabases(scope.Environment.Database,target.Environment.Database)||
           scope.Identity.Table!=target.Table||scope.Identity.Sequence!=target.Sequence||scope.ArrayName!=target.ArrayName||
           scope.Value.Kind!=ObjectKind.Column||scope.Value.Parent!=scope.Identity.Table.Name||scope.Value.Schema!=scope.Identity.Table.Schema||
           scope.Check.Kind!=ObjectKind.Constraint||scope.Check.Parent!=scope.Identity.Table.Name||scope.Check.Schema!=scope.Identity.Table.Schema||
           scope.Value.Name==scope.Identity.Column.Name||!ValidIdentityName(scope.Value.Name)||!ValidIdentityName(scope.Check.Name)||
           scope.DefaultOid<=0||scope.CheckOid<=0||scope.RowTypeOid<=0||scope.ArrayTypeOid<=0||scope.ArrayTypeOid==scope.RowTypeOid||
           scope.ValueVersion==0||!ValidCompoundGraph(scope.Graph)||scope.Identity.TableOwner!=scope.Environment.Owner)return null;
        var o=scope.Identity;
        // Exactly the historical form and the two fixed ordinary engine
        // cases. These observations remain closed to product planning/apply.
        bool admitted=(o.Mode=="a"&&o.Start==1&&o.Increment==1&&o.Min==1&&o.Max==2147483647&&scope.DefaultLiteral==7&&scope.CheckMinimum==0)||
            (o.Mode=="a"&&o.Start==10&&o.Increment==2&&o.Min==1&&o.Max==100&&scope.DefaultLiteral==7&&scope.CheckMinimum==0)||
            (o.Mode=="d"&&o.Start==9&&o.Increment==-2&&o.Min==1&&o.Max==99&&scope.DefaultLiteral==5&&scope.CheckMinimum==2);
        if(!admitted||o.Cache!=1||o.Cycle||o.CompleteScopeObserved!=true||o.ServerVersionNumber!=170012||o.AttributeVersion==0||
            o.Table.Kind!=ObjectKind.Table||o.Table.Parent is not null||o.Column.Kind!=ObjectKind.Column||o.Column.Parent!=o.Table.Name||o.Column.Schema!=o.Table.Schema||
            o.Sequence.Kind!=ObjectKind.Sequence||o.Sequence.Parent is not null||o.Sequence.Schema!=o.Table.Schema||o.Table.Name==o.Sequence.Name||
            !ValidIdentityName(o.Table.Schema)||!ValidIdentityName(o.Table.Name)||!ValidIdentityName(o.Column.Name)||!ValidIdentityName(o.Sequence.Name)||
            o.TableOid<=0||o.SequenceOid<=0||o.TableOid==o.SequenceOid||o.AttributeNumber!=1||string.IsNullOrWhiteSpace(o.TableOwner)||o.SequenceOwner!=o.TableOwner)return null;
        string N(long n)=>n.ToString(CultureInfo.InvariantCulture);
        var sql="CREATE TABLE "+Name(o.Table)+" ("+Q(o.Column.Name)+" integer GENERATED "+(o.Mode=="a"?"ALWAYS":"BY DEFAULT")+
            " AS IDENTITY (SEQUENCE NAME "+Name(o.Sequence)+" START WITH "+N(o.Start)+" INCREMENT BY "+N(o.Increment)+
            " MINVALUE "+N(o.Min)+" MAXVALUE "+N(o.Max)+" CACHE 1 NO CYCLE), "+Q(scope.Value.Name)+
            " integer NOT NULL DEFAULT "+N(scope.DefaultLiteral)+", CONSTRAINT "+Q(scope.Check.Name)+" CHECK ("+Q(scope.Value.Name)+">="+N(scope.CheckMinimum)+"));";
        return new(sql,o.Table,o.Column,scope.Value,o.Sequence,scope.Check,o.TableOwner,scope.Graph);
    }

    internal static bool ValidCompoundGraph(string graph)
    {
        var edges=graph.Split(';',StringSplitOptions.None);
        string[] required=["table:0:namespace:0:n","row:0:table:0:i","array:0:row:0:i","sequence:0:table:1:i","default:0:table:2:a"];
        if(required.Any(r=>edges.Count(e=>e==r)!=1)||!edges.Any(e=>e is "check:0:table:2:a" or "check:0:table:2:n"))return false;
        return edges.All(e=>required.Contains(e)||e is "sequence:0:namespace:0:n" or "check:0:table:0:a" or "check:0:table:0:n" or "check:0:table:2:a" or "check:0:table:2:n");
    }

    // Catalog-only read; no untrusted SQL input or implicit object selection.
    // Every incident pg_depend edge is normalized and retained for later
    // equality against a separately observed fresh destination. A strict
    // allow-list excludes edges out of this fixed native graph.
    internal static Task<CompoundIdentityScope?> ReadCompoundIdentityScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
        =>ReadCompoundIdentityScopeCore(db,tx,table,token,false);
    internal static Task<CompoundIdentityScope?> ReadParameterizedCompoundIdentityScope(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
        =>ReadCompoundIdentityScopeCore(db,tx,table,token,true);
    private static async Task<CompoundIdentityScope?> ReadCompoundIdentityScopeCore(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token,bool parameterized)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null||!ValidIdentityName(table.Name)||!ValidIdentityName("_"+table.Name))return null;
        var env=await ReadIdentityEnvironment(db,tx,table.Schema,token);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("""
SELECT has_table_privilege('pg_catalog.pg_operator','SELECT')
 AND has_table_privilege('pg_catalog.pg_proc','SELECT')
 AND has_table_privilege('pg_catalog.pg_language','SELECT')
""",db,tx){CommandTimeout=45})if(await gate.ExecuteScalarAsync(token) is not true)return null;
        await using var q=new NpgsqlCommand("""
WITH shape AS (
 SELECT t.oid AS t,s.oid AS s,rt.oid AS rt,ar.oid AS ar,ad.oid AS ad,k.oid AS k,n.oid AS ns,t.relowner,
 a.attname AS identity_name,v.attname AS value_name,s.relname AS sequence_name,k.conname AS check_name,
 ar.typname AS array_name,a.attoptions AS identity_options,v.attoptions AS value_options,
 p.seqstart,p.seqincrement,p.seqmin,p.seqmax,p.seqcache,p.seqcycle,a.attidentity::text AS identity_mode,
 pg_get_expr(ad.adbin,ad.adrelid) AS default_literal,
 CASE WHEN a.attidentity='d' THEN 2 ELSE 0 END AS check_minimum,pg_catalog.format_type(a.atttypid,NULL) AS identity_type
 FROM pg_catalog.pg_class t JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
 JOIN pg_catalog.pg_am am ON am.oid=t.relam
 JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=1
 JOIN pg_catalog.pg_attribute v ON v.attrelid=t.oid AND v.attnum=2
 JOIN pg_catalog.pg_depend owned ON owned.refclassid='pg_catalog.pg_class'::regclass AND owned.refobjid=t.oid
  AND owned.refobjsubid=1 AND owned.classid='pg_catalog.pg_class'::regclass AND owned.objsubid=0 AND owned.deptype='i'
 JOIN pg_catalog.pg_class s ON s.oid=owned.objid AND s.relnamespace=n.oid
 JOIN pg_catalog.pg_sequence p ON p.seqrelid=s.oid
 JOIN pg_catalog.pg_type rt ON rt.oid=t.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
 JOIN pg_catalog.pg_attrdef ad ON ad.adrelid=t.oid AND ad.adnum=2
 JOIN pg_catalog.pg_constraint k ON k.conrelid=t.oid
 JOIN pg_catalog.pg_operator o ON o.oid='pg_catalog.>=(integer,integer)'::regoperator
 JOIN pg_catalog.pg_proc f ON f.oid=o.oprcode
 JOIN pg_catalog.pg_language l ON l.oid=f.prolang
 WHERE n.nspname=@schema AND t.relname=@table AND n.oid::bigint=@namespace
 AND t.relkind='r' AND t.relpersistence='p' AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity
 AND NOT t.relhasrules AND NOT t.relhastriggers AND NOT t.relhassubclass AND NOT t.relhasindex
 AND t.reloptions IS NULL AND t.reltablespace=0 AND t.relreplident='d' AND am.amname='heap' AND t.reltoastrelid=0
 AND t.relowner=n.nspowner AND t.relacl IS NULL
 AND s.relowner=t.relowner AND s.relkind='S' AND s.relpersistence='p' AND s.reloptions IS NULL AND s.reltablespace=0
 AND s.reltype=0 AND s.reltoastrelid=0 AND s.relacl IS NULL AND NOT s.relhasindex AND NOT s.relhastriggers AND NOT s.relhasrules
 AND ((NOT @parameterized AND p.seqtypid='pg_catalog.int4'::regtype AND p.seqcache=1 AND NOT p.seqcycle
 AND ((a.attidentity='a' AND p.seqstart=1 AND p.seqincrement=1 AND p.seqmin=1 AND p.seqmax=2147483647) OR
      (a.attidentity='a' AND p.seqstart=10 AND p.seqincrement=2 AND p.seqmin=1 AND p.seqmax=100) OR
      (a.attidentity='d' AND p.seqstart=9 AND p.seqincrement=-2 AND p.seqmin=1 AND p.seqmax=99)))
   OR (@parameterized AND p.seqtypid IN('pg_catalog.int2'::regtype,'pg_catalog.int4'::regtype,'pg_catalog.int8'::regtype)
      AND a.atttypid=p.seqtypid AND p.seqmin<p.seqmax AND p.seqstart BETWEEN p.seqmin AND p.seqmax
      AND p.seqincrement<>0 AND p.seqcache>0
      AND p.seqmin>=CASE p.seqtypid WHEN 'pg_catalog.int2'::regtype THEN '-32768'::bigint WHEN 'pg_catalog.int4'::regtype THEN '-2147483648'::bigint ELSE '-9223372036854775808'::bigint END
      AND p.seqmax<=CASE p.seqtypid WHEN 'pg_catalog.int2'::regtype THEN '32767'::bigint WHEN 'pg_catalog.int4'::regtype THEN '2147483647'::bigint ELSE '9223372036854775807'::bigint END))
 AND a.atttypid=p.seqtypid AND a.atttypmod=-1 AND a.attnotnull AND a.attidentity IN ('a','d') AND a.attgenerated=''
 AND NOT a.atthasdef AND NOT a.atthasmissing AND NOT a.attisdropped AND a.attacl IS NULL AND a.attstattarget IS NULL
 AND a.attislocal AND a.attinhcount=0 AND a.attstorage='p' AND a.attcompression='' AND a.attcollation=0
 AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
 AND v.atttypid='pg_catalog.int4'::regtype AND v.atttypmod=-1 AND v.attnotnull AND v.attidentity='' AND v.attgenerated=''
 AND v.atthasdef AND NOT v.atthasmissing AND NOT v.attisdropped AND v.attacl IS NULL AND v.attstattarget IS NULL
 AND v.attislocal AND v.attinhcount=0 AND v.attstorage='p' AND v.attcompression='' AND v.attcollation=0
 AND array_ndims(v.attoptions)=1 AND array_lower(v.attoptions,1)=1 AND cardinality(v.attoptions)=1
 AND (SELECT count(*) FROM pg_catalog.pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0)=2
 AND rt.typtype='c' AND rt.typrelid=t.oid AND rt.typname=t.relname AND rt.typnamespace=n.oid AND rt.typowner=t.relowner
 AND rt.typacl IS NULL AND rt.typisdefined AND rt.typelem=0 AND rt.typdefault IS NULL AND NOT rt.typnotnull
 AND ar.typtype='b' AND ar.typisdefined AND ar.typlen=-1 AND ar.typcategory='A' AND ar.typelem=rt.oid AND ar.typrelid=0 AND ar.typarray=0
 AND ar.typname=@array AND ar.typnamespace=n.oid AND ar.typowner=t.relowner AND ar.typacl IS NULL AND ar.typdefault IS NULL AND NOT ar.typnotnull
 AND strpos(ad.adbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')=1
 AND length(ad.adbin::text)-length(replace(ad.adbin::text,'{',''))=1 AND pg_get_expr(ad.adbin,ad.adrelid)=CASE WHEN a.attidentity='d' THEN '5' ELSE '7' END
 AND k.contype='c' AND k.convalidated AND k.conislocal AND k.coninhcount=0 AND k.conparentid=0 AND NOT k.connoinherit
 AND NOT k.condeferrable AND NOT k.condeferred AND k.connamespace=t.relnamespace AND k.conkey=ARRAY[2]::smallint[]
 AND k.conindid=0 AND k.confrelid=0 AND k.contypid=0
 AND o.oprnamespace='pg_catalog'::regnamespace AND o.oprleft='pg_catalog.int4'::regtype AND o.oprright='pg_catalog.int4'::regtype
 AND o.oprresult='pg_catalog.bool'::regtype AND f.pronamespace='pg_catalog'::regnamespace AND f.prorettype='pg_catalog.bool'::regtype
 AND f.pronargs=2 AND f.proargtypes='23 23'::oidvector AND f.prokind='f' AND NOT f.proretset AND f.proisstrict AND f.provolatile='i'
 AND NOT f.prosecdef AND f.provariadic=0 AND f.proconfig IS NULL AND l.lanname='internal' AND f.proname='int4ge' AND f.prosrc='int4ge'
 AND f.oid='pg_catalog.int4ge(integer,integer)'::regprocedure
 AND strpos(k.conbin::text,'{OPEXPR :opno '||o.oid||' :opfuncid '||f.oid||' :opresulttype 16 ')=1
 AND length(k.conbin::text)-length(replace(k.conbin::text,'{',''))=3
 AND strpos(k.conbin::text,'{VAR :varno 1 :varattno 2 :vartype 23 :vartypmod -1 :varcollid 0 ')>0
 AND strpos(k.conbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')>0
 AND pg_get_expr(k.conbin,k.conrelid)='('||quote_ident(v.attname)||(CASE WHEN a.attidentity='d' THEN ' >= 2)' ELSE ' >= 0)' END)
 AND (SELECT count(*) FROM pg_catalog.pg_constraint x WHERE x.conrelid=t.oid OR x.confrelid=t.oid OR x.contypid IN(rt.oid,ar.oid))=1
 AND (SELECT count(*) FROM pg_catalog.pg_attrdef x WHERE x.adrelid IN(t.oid,s.oid))=1
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits x WHERE x.inhrelid=t.oid OR x.inhparent=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_index x WHERE x.indrelid IN(t.oid,s.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_trigger x WHERE x.tgrelid IN(t.oid,s.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_policy x WHERE x.polrelid=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_rewrite x WHERE x.ev_class IN(t.oid,s.oid))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_statistic_ext x WHERE x.stxrelid=t.oid)
), nodes AS (
 SELECT z.* FROM shape x CROSS JOIN LATERAL (VALUES
 ('table','pg_catalog.pg_class'::regclass::oid,x.t,true),('sequence','pg_catalog.pg_class'::regclass::oid,x.s,true),
 ('row','pg_catalog.pg_type'::regclass::oid,x.rt,true),('array','pg_catalog.pg_type'::regclass::oid,x.ar,true),
 ('default','pg_catalog.pg_attrdef'::regclass::oid,x.ad,true),('check','pg_catalog.pg_constraint'::regclass::oid,x.k,true),
 ('namespace','pg_catalog.pg_namespace'::regclass::oid,x.ns,false)) z(name,cls,obj,selected)
), edges AS (
 SELECT a.name AS a,d.objsubid AS an,b.name AS b,d.refobjsubid AS bn,d.deptype::text AS kind
 FROM pg_catalog.pg_depend d LEFT JOIN nodes a ON a.cls=d.classid AND a.obj=d.objid
 LEFT JOIN nodes b ON b.cls=d.refclassid AND b.obj=d.refobjid
 WHERE a.selected IS TRUE OR b.selected IS TRUE
)
SELECT t::bigint,s::bigint,rt::bigint,ar::bigint,ad::bigint,k::bigint,
 identity_name,value_name,sequence_name,check_name,array_name,identity_options,value_options,
 seqstart,seqincrement,seqmin,seqmax,seqcache,seqcycle,
 (SELECT string_agg(a||':'||an||':'||b||':'||bn||':'||kind,';' ORDER BY a,an,b,bn,kind) FROM edges),identity_mode,default_literal,check_minimum,identity_type
FROM shape
WHERE (SELECT count(*) FROM shape)=1
 AND NOT EXISTS(SELECT 1 FROM edges WHERE a IS NULL OR b IS NULL OR an<>0 OR NOT (
 (a IN ('table','sequence') AND b='namespace' AND bn=0 AND kind='n') OR
 (a='row' AND b='table' AND bn=0 AND kind='i') OR
 (a='array' AND b='row' AND bn=0 AND kind='i') OR
 (a='sequence' AND b='table' AND bn=1 AND kind='i') OR
 (a='default' AND b='table' AND bn=2 AND kind='a') OR
 (a='check' AND b='table' AND bn IN (0,2) AND kind IN ('a','n'))))
 AND (SELECT count(*) FROM edges WHERE a='table' AND b='namespace' AND bn=0 AND kind='n')=1
 AND (SELECT count(*) FROM edges WHERE a='row' AND b='table' AND bn=0 AND kind='i')=1
 AND (SELECT count(*) FROM edges WHERE a='array' AND b='row' AND bn=0 AND kind='i')=1
 AND (SELECT count(*) FROM edges WHERE a='sequence' AND b='table' AND bn=1 AND kind='i')=1
 AND (SELECT count(*) FROM edges WHERE a='default' AND b='table' AND bn=2 AND kind='a')=1
 AND EXISTS(SELECT 1 FROM edges WHERE a='check' AND b='table' AND bn=2)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d JOIN nodes x ON x.cls=d.classoid AND x.obj=d.objoid WHERE x.selected)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d JOIN nodes x ON x.cls=d.classoid AND x.obj=d.objoid WHERE x.selected)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_shdepend d JOIN nodes x ON x.cls=d.classid AND x.obj=d.objid
 WHERE x.selected AND d.dbid=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database())
 AND NOT (x.name IN ('table','sequence','row','array') AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_authid'::regclass AND d.refobjid=shape.relowner AND d.deptype='o'))
""",db,tx){CommandTimeout=45};
        q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
        q.Parameters.AddWithValue("namespace",env.NamespaceOid);q.Parameters.AddWithValue("array","_"+table.Name);q.Parameters.AddWithValue("parameterized",parameterized);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||r.IsDBNull(19))return null;
        var identityName=r.GetString(6);var valueName=r.GetString(7);var sequenceName=r.GetString(8);var checkName=r.GetString(9);var arrayName=r.GetString(10);
        if(!ValidIdentityName(identityName)||!ValidIdentityName(valueName)||!ValidIdentityName(sequenceName)||!ValidIdentityName(checkName)||arrayName!="_"+table.Name)return null;
        var iv=NativeIdentityAttributeVersion(170012,r.GetFieldValue<string[]>(11));var vv=NativeIdentityAttributeVersion(170012,r.GetFieldValue<string[]>(12));
        if(iv is null||vv is null)return null;
        if(!int.TryParse(r.GetString(21),NumberStyles.None,CultureInfo.InvariantCulture,out var literal))return null;
        var identity=new IdentityObservation(table,new(ObjectKind.Column,table.Schema,identityName,table.Name),new(ObjectKind.Sequence,table.Schema,sequenceName),
            r.GetInt64(0),1,r.GetInt64(1),env.Owner,env.Owner,r.GetString(20),r.GetInt64(13),r.GetInt64(14),r.GetInt64(15),r.GetInt64(16),r.GetInt64(17),r.GetBoolean(18),true,170012,iv.Value);
        var scope=new CompoundIdentityScope(env,identity,new(ObjectKind.Column,table.Schema,valueName,table.Name),new(ObjectKind.Constraint,table.Schema,checkName,table.Name),
            r.GetInt64(4),r.GetInt64(5),r.GetInt64(2),r.GetInt64(3),arrayName,vv.Value,r.GetString(19),literal,r.GetInt32(22),r.GetString(23),parameterized);
        return await r.ReadAsync(token)||!ValidCompoundGraph(scope.Graph)||(parameterized&&!ValidParameterizedCompoundIdentityScope(scope))?null:scope;
    }
}
