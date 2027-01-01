using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;
using NpgsqlTypes;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Distinct native operation: CLUSTER is not a SQL Server maintained clustered key.
    // The public review/apply gate remains closed until native transaction proof.
    internal static bool ClusterPreferenceNativeGatePassed=>false;
    public enum ClusterPreferenceAction { MarkPreference, RewriteHeapOnce }
    internal enum ClusterPreferenceOutcome { Committed, RolledBack }
    public enum ClusterKeyKind { PrimaryKey, UniqueConstraint }
    internal sealed record ClusterPhysicalIdentity(string SystemIdentifier,long DatabaseOid,long TableOid,long ConstraintOid,long IndexOid,long TableFile,long IndexFile);
    internal sealed record ClusterPreferenceObservation(ObjectKey Table,ObjectKey Constraint,string Column,string Owner,string ConstraintSql,string IndexSql,
        bool Clustered,ClusterPhysicalIdentity Physical,CatalogSnapshot Catalog,ImmutableArray<int> Rows,ClusterKeyKind KeyKind=ClusterKeyKind.PrimaryKey);
    internal sealed record ClusterPreferenceDraft(ClusterPreferenceAction Action,string Command,ObjectKey Table,ObjectKey Constraint,string RequiredOwner,
        ImmutableArray<Risk> Risks,ImmutableArray<string> Warnings,string ReviewSha256,ClusterKeyKind KeyKind)
    {
        public bool CanApply=>false;
    }

    private const int ClusterObservationRowLimit=4096;
    // Read-only, one selected ordinary int4 PK or UNIQUE constraint and its implicit btree. Exact
    // local dependency graph follows the existing independent reference observation;
    // native clustered flag is observed instead of required false. No SQL
    // change command is accepted or sent by this observer.
    private const string ClusterPreferenceObservationSql="""
SELECT n.nspname,t.relname,c.conname,x.relname,a.attname,pg_get_userbyid(t.relowner),
 pg_get_constraintdef(c.oid,true),pg_get_indexdef(x.oid),i.indisclustered,
 t.oid::bigint,c.oid::bigint,x.oid::bigint,t.relfilenode::bigint,x.relfilenode::bigint,c.contype::text
FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_index i ON i.indexrelid=c.conindid AND i.indrelid=t.oid JOIN pg_class x ON x.oid=i.indexrelid
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=c.conkey[1]
JOIN pg_am am ON am.oid=x.relam JOIN pg_opclass op ON op.oid=i.indclass[0] JOIN pg_namespace ons ON ons.oid=op.opcnamespace
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r' AND t.relpersistence='p'
AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(t.relname)=t.relname::text AND quote_ident(c.conname)=c.conname::text AND quote_ident(a.attname)=a.attname::text
AND c.contype IN ('p','u') AND cardinality(c.conkey)=1 AND n.nspname=@schema AND t.relname=@table AND c.conname=@constraint AND c.convalidated AND NOT c.condeferrable AND NOT c.condeferred AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0
AND c.connoinherit AND c.connamespace=t.relnamespace AND c.contypid=0 AND c.confrelid=0 AND c.conbin IS NULL AND c.conexclop IS NULL
AND a.attnum>0 AND NOT a.attisdropped AND a.atttypid='int4'::regtype AND a.atttypmod=-1 AND a.attnotnull
AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
AND t.reloptions IS NULL AND t.reltablespace=0 AND t.reltoastrelid=0 AND t.relreplident='d'
AND t.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384)
AND t.relfilenode>0 AND x.relfilenode>0 AND t.relnatts=1 AND a.attnum=1
AND (SELECT count(*) FROM pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0)=1
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE (d.classoid='pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid))
AND NOT EXISTS(SELECT 1 FROM pg_inherits h WHERE h.inhrelid=t.oid OR h.inhparent=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_constraint k WHERE (k.conrelid=t.oid AND k.oid<>c.oid) OR k.confrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index q WHERE q.indrelid=t.oid AND q.indexrelid<>x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0 AND
 (z.attisdropped OR z.atttypid<>'int4'::regtype OR z.atttypmod<>-1 OR z.attacl IS NOT NULL OR z.attidentity<>'' OR z.attgenerated<>'' OR z.atthasdef))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass
 AND ((d.classid='pg_class'::regclass AND d.objid=t.oid) OR (d.classid='pg_namespace'::regclass AND d.objid=n.oid)))
AND x.relkind='i' AND x.relpersistence='p' AND x.relnamespace=t.relnamespace AND x.relname=c.conname AND x.relowner=t.relowner
AND x.relacl IS NULL AND x.reloptions IS NULL AND x.reltablespace=0 AND x.relreplident='n' AND NOT x.relispartition AND NOT x.relhasrules AND NOT x.relhastriggers
AND am.amname='btree' AND am.oid<16384 AND op.opcname='int4_ops' AND op.oid<16384 AND ons.nspname='pg_catalog'
AND op.opcdefault AND op.opcintype=a.atttypid AND op.opcmethod=x.relam
AND i.indisunique AND i.indisprimary=(c.contype='p') AND NOT i.indisexclusion AND NOT i.indnullsnotdistinct AND NOT i.indisreplident
AND NOT i.indcheckxmin AND t.relreplident='d'
AND i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND i.indnatts=cardinality(c.conkey) AND i.indnkeyatts=i.indnatts
AND NOT EXISTS(SELECT 1 FROM generate_subscripts(c.conkey,1) pos
 LEFT JOIN pg_attribute v ON v.attrelid=t.oid AND v.attnum=c.conkey[pos]
 WHERE v.attnum IS NULL OR v.attnum<=0 OR NOT v.attnotnull
 OR i.indkey[pos-1] IS DISTINCT FROM v.attnum OR i.indclass[pos-1] IS DISTINCT FROM op.oid
 OR i.indcollation[pos-1] IS DISTINCT FROM 0::oid OR i.indoption[pos-1] IS DISTINCT FROM 0::smallint)
AND i.indkey[0]=a.attnum AND i.indcollation[0]=0::oid AND i.indoption[0]=0::smallint AND i.indexprs IS NULL AND i.indpred IS NULL
-- Complete constraint/index ownership and dependency closure. The observed
-- PG17 ordinary unique index has only the internal backlink to its constraint.
AND NOT EXISTS(SELECT 1 FROM unnest(c.conkey) num WHERE
 (SELECT count(*) FROM pg_depend d WHERE d.classid='pg_constraint'::regclass AND d.objid=c.oid AND d.objsubid=0
 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=num AND d.deptype='a')<>1)
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_constraint'::regclass AND d.objid=c.oid AND NOT
 (d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=ANY(c.conkey) AND d.deptype='a'))
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=x.oid AND d.objsubid=0 AND d.refclassid='pg_constraint'::regclass AND d.refobjid=c.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=x.oid AND NOT
 (d.objsubid=0 AND d.refclassid='pg_constraint'::regclass AND d.refobjid=c.oid AND d.refobjsubid=0 AND d.deptype='i'))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_constraint'::regclass AND d.refobjid=c.oid AND NOT
 (d.classid='pg_class'::regclass AND d.objid=x.oid AND d.objsubid=0 AND d.refobjsubid=0 AND d.deptype='i'))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_class'::regclass AND d.refobjid=x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND NOT
 (d.objsubid=0 AND ((d.classid='pg_type'::regclass AND d.objid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
 OR (d.classid='pg_constraint'::regclass AND d.objid=c.oid AND d.refobjsubid=ANY(c.conkey) AND d.deptype='a'))))
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refclassid='pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_type'::regclass AND d.refobjid IN (rt.oid,ar.oid) AND NOT
 (d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i'))
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE (d.classoid='pg_constraint'::regclass AND d.objoid=c.oid) OR (d.classoid='pg_class'::regclass AND d.objoid=x.oid))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_constraint'::regclass AND d.objoid=c.oid) OR (d.classoid='pg_class'::regclass AND d.objoid=x.oid))
""";

    internal static Task<ClusterPreferenceObservation?> ObserveClusterPreference(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey constraint,CancellationToken token)
        =>ObserveClusterPreferenceCore(db,tx,constraint,null,token);

    // Qualification-only read of the actual ordinary owner transaction after an
    // ACCESS EXCLUSIVE lock. This never acquires locks, executes a mutation, or
    // grants Apply. Read committed avoids a pre-lock repeatable-read snapshot;
    // callers must independently compare committed global catalog/identity.
    internal static Task<ClusterPreferenceObservation?> ObserveClusterPreferenceUnderWriterLock(NpgsqlConnection db,NpgsqlTransaction tx,
        ObjectKey constraint,ClusterPhysicalIdentity expectedPhysical,CancellationToken token)
        =>ObserveClusterPreferenceCore(db,tx,constraint,expectedPhysical,token);

    private static async Task<bool> ClusterWriterLock(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey constraint,ClusterPhysicalIdentity physical,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.ReadCommitted||constraint.Parent is null)return false;
        await using var q=new NpgsqlCommand("""
SELECT current_user=session_user AND current_user=pg_get_userbyid(t.relowner)
 AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolbypassrls AND NOT r.rolreplication
 AND current_setting('transaction_read_only')='off' AND current_setting('search_path')='pg_catalog'
 AND current_setting('standard_conforming_strings')='on'
 AND s.system_identifier::text=@system AND d.oid::bigint=@database AND t.oid::bigint=@tableoid
 AND c.oid::bigint=@constraintoid AND i.indexrelid::bigint=@indexoid
 AND EXISTS(SELECT 1 FROM pg_locks l WHERE l.pid=pg_backend_pid() AND l.locktype='relation'
   AND l.database=d.oid AND l.relation=t.oid AND l.granted AND l.mode='AccessExclusiveLock')
FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace JOIN pg_constraint c ON c.conrelid=t.oid
 JOIN pg_index i ON i.indrelid=t.oid AND i.indexrelid=c.conindid JOIN pg_roles r ON r.rolname=current_user
 CROSS JOIN pg_control_system() s CROSS JOIN pg_database d
WHERE d.datname=current_database() AND n.nspname=@schema AND t.relname=@table AND c.conname=@constraint
""",db,tx){CommandTimeout=8};
        q.Parameters.AddWithValue("system",physical.SystemIdentifier);q.Parameters.AddWithValue("database",physical.DatabaseOid);
        q.Parameters.AddWithValue("tableoid",physical.TableOid);q.Parameters.AddWithValue("constraintoid",physical.ConstraintOid);q.Parameters.AddWithValue("indexoid",physical.IndexOid);
        q.Parameters.AddWithValue("schema",constraint.Schema);q.Parameters.AddWithValue("table",constraint.Parent);q.Parameters.AddWithValue("constraint",constraint.Name);
        await using var result=await q.ExecuteReaderAsync(token);
        return await result.ReadAsync(token)&&result.GetBoolean(0)&&!await result.ReadAsync(token);
    }

    private static async Task<ClusterPreferenceObservation?> ObserveClusterPreferenceCore(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey constraint,
        ClusterPhysicalIdentity? writerPhysical,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=(writerPhysical is null?IsolationLevel.RepeatableRead:IsolationLevel.ReadCommitted)||constraint.Kind!=ObjectKind.Constraint||constraint.Parent is null||
            !PlainViewName(constraint.Schema)||!PlainViewName(constraint.Parent)||!PlainViewName(constraint.Name))return null;
        try
        {
            // No metadata inference from filtered catalogs, and no elevation.
            await using(var env=new NpgsqlCommand("""
SELECT current_setting('transaction_read_only')=CASE WHEN @writer THEN 'off' ELSE 'on' END AND current_setting('search_path')='pg_catalog' AND current_setting('standard_conforming_strings')='on'
 AND current_setting('server_version_num')::int BETWEEN 170000 AND 179999 AND current_setting('server_encoding')='UTF8'
 AND current_setting('wal_level') IN ('minimal','replica') AND current_setting('session_replication_role')='origin'
 AND has_function_privilege('pg_catalog.pg_control_system()','EXECUTE')
 AND NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_constraint','pg_class','pg_namespace','pg_attribute','pg_index','pg_am','pg_opclass','pg_type','pg_depend','pg_inherits','pg_trigger','pg_policy','pg_rewrite','pg_description','pg_seclabel','pg_database','pg_publication','pg_event_trigger']) n
                WHERE NOT has_table_privilege('pg_catalog.'||n,'SELECT'))
""",db,tx){CommandTimeout=15})
            {
                env.Parameters.AddWithValue("writer",writerPhysical is not null);
                if(await env.ExecuteScalarAsync(token) is not true)return null;
            }
            if(writerPhysical is not null&&!await ClusterWriterLock(db,tx,constraint,writerPhysical,token))return null;
            string cluster;long database;
            await using(var identity=new NpgsqlCommand("SELECT s.system_identifier::text,d.oid::bigint FROM pg_catalog.pg_control_system() s CROSS JOIN pg_catalog.pg_database d WHERE d.datname=current_database() AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_publication) AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_event_trigger WHERE evtenabled<>'D')",db,tx){CommandTimeout=15})
            await using(var r=await identity.ExecuteReaderAsync(token))
            {
                if(!await r.ReadAsync(token))return null;
                cluster=r.GetString(0);database=r.GetInt64(1);if(await r.ReadAsync(token))return null;
            }
            string schema,table,name,index,column,owner,cdef,idef;bool marked;ClusterPhysicalIdentity physical;ClusterKeyKind kind;
            await using(var q=new NpgsqlCommand(ClusterPreferenceObservationSql,db,tx){CommandTimeout=45})
            {
                foreach(var (key,value) in new[]{("schema",constraint.Schema),("table",constraint.Parent),("constraint",constraint.Name)})q.Parameters.AddWithValue(key,NpgsqlDbType.Text,value);
                await using var r=await q.ExecuteReaderAsync(token);if(!await r.ReadAsync(token))return null;
                schema=r.GetString(0);table=r.GetString(1);name=r.GetString(2);index=r.GetString(3);column=r.GetString(4);owner=r.GetString(5);cdef=r.GetString(6);idef=r.GetString(7);marked=r.GetBoolean(8);
                physical=new(cluster,database,r.GetInt64(9),r.GetInt64(10),r.GetInt64(11),r.GetInt64(12),r.GetInt64(13));
                var observedKind=r.GetString(14);if(observedKind is not ("p" or "u"))return null;kind=observedKind=="p"?ClusterKeyKind.PrimaryKey:ClusterKeyKind.UniqueConstraint;
                if(await r.ReadAsync(token))return null;
            }
            if(schema!=constraint.Schema||table!=constraint.Parent||name!=constraint.Name||index!=name||!PlainViewName(column)||
                cdef!=ClusterConstraintSql(kind,column)||idef!="CREATE UNIQUE INDEX "+index+" ON "+schema+"."+table+" USING btree ("+column+")")return null;
            var tk=new ObjectKey(ObjectKind.Table,schema,table);
            var snapshot=await CatalogInTransaction(db,tx,token);
            // Exactly bounded row state; values remain in memory, not logged or
            // embedded in preview/digest as raw text. This is not a general
            // table migration mechanism and never reads outside this relation.
            var rows=ImmutableArray.CreateBuilder<int>();
            await using(var q=new NpgsqlCommand("SELECT "+Q(column)+" FROM "+Name(tk)+" ORDER BY "+Q(column)+" LIMIT "+(ClusterObservationRowLimit+1).ToString(CultureInfo.InvariantCulture),db,tx){CommandTimeout=15})
            await using(var r=await q.ExecuteReaderAsync(token))
            {
                while(await r.ReadAsync(token))
                {
                    if(r.IsDBNull(0)||rows.Count>=ClusterObservationRowLimit)return null;
                    rows.Add(r.GetInt32(0));
                }
            }
            var result=new ClusterPreferenceObservation(tk,constraint,column,owner,cdef,idef,marked,physical,snapshot,rows.ToImmutable(),kind);
            if(writerPhysical is not null&&(writerPhysical.SystemIdentifier!=physical.SystemIdentifier||writerPhysical.DatabaseOid!=physical.DatabaseOid||
                writerPhysical.TableOid!=physical.TableOid||writerPhysical.ConstraintOid!=physical.ConstraintOid||writerPhysical.IndexOid!=physical.IndexOid||
                !await ClusterWriterLock(db,tx,constraint,writerPhysical,token)))return null;
            return WellFormedClusterObservation(result)?result:null;
        }
        catch(PostgresException){return null;}
        catch(InvalidOperationException){return null;}
        catch(InvalidCastException){return null;}
        catch(ArgumentException){return null;}
    }

    private static string ClusterConstraintSql(ClusterKeyKind kind,string column)=>
        (kind==ClusterKeyKind.PrimaryKey?"PRIMARY KEY":"UNIQUE")+" ("+column+")";
    private static string? ClusterReferenceEvidence(ClusterPreferenceObservation o)=>
        ReferenceKeyEvidence(o.Constraint,o.Column,o.Constraint.Name,o.ConstraintSql,o.IndexSql,o.KeyKind==ClusterKeyKind.PrimaryKey?"p":"u");

    private static bool WellFormedClusterObservation(ClusterPreferenceObservation o)
    {
        try
        {
            if(!System.Enum.IsDefined(o.KeyKind)||o.Table.Kind!=ObjectKind.Table||o.Table.Parent is not null||o.Constraint.Kind!=ObjectKind.Constraint||o.Constraint.Schema!=o.Table.Schema||o.Constraint.Parent!=o.Table.Name||
                new[]{o.Table.Schema,o.Table.Name,o.Constraint.Name,o.Column,o.Owner}.Any(n=>!PlainViewName(n))||o.Catalog.Engine!=Engine.PostgreSql||
                o.ConstraintSql!=ClusterConstraintSql(o.KeyKind,o.Column)||o.IndexSql!="CREATE UNIQUE INDEX "+o.Constraint.Name+" ON "+o.Table.Schema+"."+o.Table.Name+" USING btree ("+o.Column+")"||
                !ulong.TryParse(o.Physical.SystemIdentifier,NumberStyles.None,CultureInfo.InvariantCulture,out var system)||system==0||o.Physical.DatabaseOid<=0||
                o.Physical.TableOid<=0||o.Physical.IndexOid<=0||o.Physical.ConstraintOid<=0||o.Physical.TableOid==o.Physical.IndexOid||
                o.Physical.TableFile<=0||o.Physical.IndexFile<=0||o.Physical.TableFile==o.Physical.IndexFile||o.Rows.IsDefault||o.Rows.Length>ClusterObservationRowLimit||
                !o.Rows.SequenceEqual(o.Rows.Distinct().Order()))return false;
            var s=SafeTypeEnvironment(o.Catalog);if(s is null||s.ServerVersionNum is not (>=170000 and <180000)||s.HasActiveEventTriggers!=false||s.ServerEncoding!="UTF8"||OwnerRole(o.Catalog,o.Owner) is null||
                s.MaxIdentifierLength is not >0||new[]{o.Table.Schema,o.Table.Name,o.Constraint.Name,o.Column}.Any(n=>n.Length>s.MaxIdentifierLength))return false;
            var a=o.Catalog.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var sk=new ObjectKey(ObjectKind.Schema,o.Table.Schema,o.Table.Schema);var col=new ObjectKey(ObjectKind.Column,o.Table.Schema,o.Column,o.Table.Name);
            var perm=new ObjectKey(ObjectKind.Permission,o.Table.Schema,"Table:"+o.Table.Name);var schemaPerm=new ObjectKey(ObjectKind.Permission,o.Table.Schema,"Schema:"+o.Table.Schema);
            if(!a.TryGetValue(sk.Id,out var schema)||!schema.Supported||!a.TryGetValue(o.Table.Id,out var table)||!table.Supported||!a.TryGetValue(o.Constraint.Id,out var ck)||!ck.Supported||
                !a.TryGetValue(col.Id,out var column)||!column.Supported||!a.TryGetValue(perm.Id,out var permission)||!a.ContainsKey(schemaPerm.Id)||Parse<PermissionDef>(permission.Definition).Owner!=o.Owner)return false;
            var t=Parse<TableDef>(table.Definition);var c=Parse<ConstraintDef>(ck.Definition);var d=Parse<ColumnDef>(column.Definition);
            if(t.Kind!="r"||t.Persistence!="p"||t.Partition||t.Rls||t.ForceRls||t.Inheritance||t.Options is not null||t.Tablespace is not null||t.AccessMethod!="heap"||t.ReplicaIdentity!="d"||
                c.Type!=(o.KeyKind==ClusterKeyKind.PrimaryKey?"p":"u")||!c.Valid||c.Sql!=o.ConstraintSql||!OrdinaryDefaultColumn(d)||!d.NotNull||d.Position!=1||d.Default is not null||
                !ck.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([o.Table.Id,col.Id])||!column.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([o.Table.Id]))return false;
            if(a.Values.Where(x=>x.Key.Schema==o.Table.Schema&&x.Key.Parent==o.Table.Name).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([col.Id,ck.Id])==false||
                a.Values.Any(x=>x.Key.Kind==ObjectKind.Constraint&&x.Id!=ck.Id&&(x.Dependencies.Contains(o.Table.Id)||x.Dependencies.Contains(col.Id))))return false;
            var keyEvidence=ClusterReferenceEvidence(o);
            // The existing independent reference proof is emitted only for an
            // unclustered index. A marked source may not pretend otherwise.
            if(keyEvidence is null||o.Catalog.CoverageLimits.Count(x=>x==keyEvidence)!=(o.Clustered?0:1))return false;
            var index=IndexEvidence(o.Catalog);var names=RelationNames(o.Catalog);
            if(index is null||names is null||!names.Names.Contains(new RelationNamespaceName(o.Table.Schema,o.Constraint.Name,"i")))return false;
            var matches=index.Indexes.Where(x=>x.Schema==o.Table.Schema&&x.Table==o.Table.Name).ToArray();
            return matches.Length==1&&matches[0].Name==o.Constraint.Name&&matches[0].Owner==o.Owner&&matches[0].Ordinary==false&&matches[0].Keys.SequenceEqual([o.Column],StringComparer.Ordinal);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }

    internal static ClusterPreferenceDraft? PrepareClusterPreferenceDraft(ComparisonReport report,ClusterPreferenceObservation source,ClusterPreferenceObservation target,ClusterPreferenceAction action)
    {
        if(!System.Enum.IsDefined(action)||report.Engine!=Engine.PostgreSql||!WellFormedClusterObservation(source)||!WellFormedClusterObservation(target)||
            source.Catalog.Fingerprint!=report.SourceFingerprint||target.Catalog.Fingerprint!=report.TargetFingerprint||!source.Clustered||(target.Clustered&&action==ClusterPreferenceAction.MarkPreference)||
            source.Physical.SystemIdentifier==target.Physical.SystemIdentifier&&source.Physical.DatabaseOid==target.Physical.DatabaseOid||
            source.KeyKind!=target.KeyKind||source.Table!=target.Table||source.Constraint!=target.Constraint||source.Column!=target.Column||source.Owner!=target.Owner||source.ConstraintSql!=target.ConstraintSql||source.IndexSql!=target.IndexSql)return null;
        var sk=new ObjectKey(ObjectKind.Schema,source.Table.Schema,source.Table.Schema);var col=new ObjectKey(ObjectKind.Column,source.Table.Schema,source.Column,source.Table.Name);
        var idSet=new[]{sk.Id,source.Table.Id,source.Constraint.Id,col.Id,new ObjectKey(ObjectKind.Permission,source.Table.Schema,"Schema:"+source.Table.Schema).Id,new ObjectKey(ObjectKind.Permission,source.Table.Schema,"Table:"+source.Table.Name).Id};
        foreach(var id in idSet)
        {
            var a=report.Source.Objects.Single(x=>x.Id==id);var b=report.Target.Objects.Single(x=>x.Id==id);
            if(a.Definition!=b.Definition||a.Supported!=b.Supported||a.UnsupportedReason!=b.UnsupportedReason||!a.Dependencies.SequenceEqual(b.Dependencies))return null;
        }
        if(OwnerRole(source.Catalog,source.Owner)!=OwnerRole(target.Catalog,target.Owner))return null;
        var command=action==ClusterPreferenceAction.MarkPreference?"ALTER TABLE "+Name(target.Table)+" CLUSTER ON "+Q(target.Constraint.Name)+";":"CLUSTER "+Name(target.Table)+" USING "+Q(target.Constraint.Name)+";";
        // Scope choice itself is part of the reviewed digest. Bind exact local
        // physical observations and row digests without leaking row data.
        var review=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_cluster_preference_draft_v3",SourceMarked=source.Clustered,TargetMarked=target.Clustered,KeyKind=target.KeyKind,Action=action,Command=command,report.SourceFingerprint,report.TargetFingerprint,
            Source=source.Physical,Target=target.Physical,SourceRowsSha256=ModelJson.Hash(ModelJson.Serialize(source.Rows)),TargetRowsSha256=ModelJson.Hash(ModelJson.Serialize(target.Rows))}));
        return new(action,command,target.Table,target.Constraint,target.Owner,[Risk.Locking,Risk.Dependency,Risk.Unknown],
            ["PostgreSQL CLUSTER is not a maintained clustered index like SQL Server. Future writes do not preserve physical order; the clustered flag records a preference only.",
             action==ClusterPreferenceAction.MarkPreference?"Marks the existing index as the preferred CLUSTER index; does not rewrite or order the heap.":"Rewrites the heap and indexes once under an exclusive lock. Physical file identity changes, row addresses/CTIDs can change, and free disk/maintenance window must be verified.",
             "No automatic apply or standalone executable export before complete catalog/lock validation and native rollback/commit proof.",
             target.KeyKind==ClusterKeyKind.UniqueConstraint?"Uses the existing constraint-owned UNIQUE btree, not an arbitrary standalone index or a PRIMARY KEY; DEFAULT replica identity remains without a primary key.":"Uses the existing PRIMARY KEY btree; DEFAULT replica identity remains bound to that key."],review,target.KeyKind);
    }

    // Intended exact snapshot and selected physical/row postcondition. This
    // is still a pure research predicate, not proof of the engine's actual
    // catalog delta or transaction durability. Do not relax it based on guess.
    internal static bool CheckClusterResult(ClusterPreferenceObservation before,ClusterPreferenceObservation after,ClusterPreferenceAction action,ClusterPreferenceOutcome outcome)
    {
        if(!System.Enum.IsDefined(action)||!System.Enum.IsDefined(outcome)||!WellFormedClusterObservation(before)||!WellFormedClusterObservation(after)||before.Table!=after.Table||before.Constraint!=after.Constraint||
            before.KeyKind!=after.KeyKind||before.Column!=after.Column||before.Owner!=after.Owner||before.ConstraintSql!=after.ConstraintSql||before.IndexSql!=after.IndexSql||!before.Rows.SequenceEqual(after.Rows))return false;
        var p=before.Physical;var q=after.Physical;
        if(p.SystemIdentifier!=q.SystemIdentifier||p.DatabaseOid!=q.DatabaseOid||p.TableOid!=q.TableOid||p.ConstraintOid!=q.ConstraintOid||p.IndexOid!=q.IndexOid)return false;
        if(outcome==ClusterPreferenceOutcome.RolledBack)return p==q&&before.Clustered==after.Clustered&&before.Catalog.Fingerprint==after.Catalog.Fingerprint;
        if(!after.Clustered||before.Clustered&&action==ClusterPreferenceAction.MarkPreference)return false;
        var keyEvidence=ClusterReferenceEvidence(before);
        if(keyEvidence is null||!(before.Clustered?before.Catalog.CoverageLimits:before.Catalog.CoverageLimits.Where(x=>x!=keyEvidence)).SequenceEqual(after.Catalog.CoverageLimits)||
            before.Catalog.Objects.Length!=after.Catalog.Objects.Length)return false;
        for(int i=0;i<before.Catalog.Objects.Length;i++)
        {
            var a=before.Catalog.Objects[i];var b=after.Catalog.Objects[i];
            if(a.Key!=b.Key||a.Definition!=b.Definition||a.Supported!=b.Supported||a.UnsupportedReason!=b.UnsupportedReason||!a.Dependencies.SequenceEqual(b.Dependencies))return false;
        }
        return action==ClusterPreferenceAction.MarkPreference?p.TableFile==q.TableFile&&p.IndexFile==q.IndexFile:p.TableFile!=q.TableFile&&p.IndexFile!=q.IndexFile;
    }
}
