using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;
using NpgsqlTypes;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Separate native logical-key precursor for a marked constraint in the
    // source. Never fabricate the generic unclustered ReferenceKeyEvidence
    // in the original report. This closed draft cannot submit SQL or approve
    // clustering; successful logical creation needs a fresh comparison first.
    internal sealed record ClusterMissingHeapObservation(ObjectKey Table,string Column,string Owner,
        string SystemIdentifier,long DatabaseOid,long TableOid,long TableFile,CatalogSnapshot Catalog,ImmutableArray<int> Rows)
    {
        public override string ToString()=> "Native PostgreSQL missing key heap observation (redacted)";
    }
    internal sealed record ClusterKeyCreationDraft(ObjectKey Table,ObjectKey Constraint,string Column,string RequiredOwner,
        ClusterKeyKind KeyKind,string Command,CatalogSnapshot Expected,string ReviewSha256)
    {
        public bool CanApply=>false;
        public override string ToString()=> "Native PostgreSQL logical key review (closed)";
    }
    internal static bool ClusterMissingKeyWriterNativeGatePassed=>false;

    // The schema/table/column are bound to the selected constraint from the
    // server-side report. All names are parameters; only the final SELECT of
    // the eligible int4 column uses verified, quoted identifiers. The target
    // must have no PK, UNIQUE constraint, independent index, or index name
    // collision. No display-text inference is sufficient for this witness.
    private const string MissingClusterHeapSql="""
SELECT s.system_identifier::text,d.oid::bigint,t.oid::bigint,t.relfilenode::bigint,pg_get_userbyid(t.relowner)
FROM pg_catalog.pg_control_system() s CROSS JOIN pg_database d CROSS JOIN pg_class t
JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=1
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE d.datname=current_database()
AND n.nspname=@schema AND t.relname=@table AND a.attname=@column
AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(t.relname)=t.relname::text AND quote_ident(a.attname)=a.attname::text
AND t.relkind='r' AND t.relpersistence='p' AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity
AND NOT t.relhasrules AND NOT t.relhastriggers AND t.reloptions IS NULL AND t.reltablespace=0 AND t.reltoastrelid=0
AND t.relreplident='d' AND t.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384)
AND t.relfilenode>0 AND t.relnatts=1 AND NOT a.attisdropped AND a.atttypid='int4'::regtype AND a.atttypmod=-1
AND a.attnotnull AND a.attislocal AND a.attinhcount=0 AND a.attacl IS NULL AND a.attidentity='' AND a.attgenerated='' AND NOT a.atthasdef
AND (SELECT count(*) FROM pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0)=1
AND NOT EXISTS(SELECT 1 FROM pg_inherits i WHERE i.inhrelid=t.oid OR i.inhparent=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_constraint c WHERE c.conrelid=t.oid OR c.confrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index i WHERE i.indrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_class x WHERE x.relnamespace=t.relnamespace AND x.relname=@constraint)
AND NOT EXISTS(SELECT 1 FROM pg_publication)
AND NOT EXISTS(SELECT 1 FROM pg_event_trigger WHERE evtenabled<>'D')
AND rt.typtype='c' AND rt.typrelid=t.oid AND ar.typelem=rt.oid AND ar.typnamespace=rt.typnamespace
AND EXISTS(SELECT 1 FROM pg_depend p WHERE p.classid='pg_class'::regclass AND p.objid=t.oid AND p.objsubid=0
 AND p.refclassid='pg_namespace'::regclass AND p.refobjid=n.oid AND p.refobjsubid=0 AND p.deptype='n')
AND NOT EXISTS(SELECT 1 FROM pg_depend p WHERE p.classid='pg_class'::regclass AND p.objid=t.oid AND NOT
 (p.objsubid=0 AND p.refclassid='pg_namespace'::regclass AND p.refobjid=n.oid AND p.refobjsubid=0 AND p.deptype='n'))
AND EXISTS(SELECT 1 FROM pg_depend p WHERE p.classid='pg_type'::regclass AND p.objid=rt.oid AND p.objsubid=0
 AND p.refclassid='pg_class'::regclass AND p.refobjid=t.oid AND p.refobjsubid=0 AND p.deptype='i')
AND EXISTS(SELECT 1 FROM pg_depend p WHERE p.classid='pg_type'::regclass AND p.objid=ar.oid AND p.objsubid=0
 AND p.refclassid='pg_type'::regclass AND p.refobjid=rt.oid AND p.refobjsubid=0 AND p.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend p WHERE p.refclassid='pg_class'::regclass AND p.refobjid=t.oid AND NOT
 (p.classid='pg_type'::regclass AND p.objid=rt.oid AND p.objsubid=0 AND p.refobjsubid=0 AND p.deptype='i'))
AND NOT EXISTS(SELECT 1 FROM pg_depend p WHERE p.refclassid='pg_type'::regclass AND p.refobjid IN (rt.oid,ar.oid) AND NOT
 (p.classid='pg_type'::regclass AND p.objid=ar.oid AND p.objsubid=0 AND p.refobjid=rt.oid AND p.refobjsubid=0 AND p.deptype='i'))
AND NOT EXISTS(SELECT 1 FROM pg_depend p WHERE p.refclassid='pg_extension'::regclass AND
 ((p.classid='pg_class'::regclass AND p.objid=t.oid) OR (p.classid='pg_namespace'::regclass AND p.objid=n.oid)))
AND NOT EXISTS(SELECT 1 FROM pg_description p WHERE (p.classoid='pg_class'::regclass AND p.objoid=t.oid) OR
 (p.classoid='pg_namespace'::regclass AND p.objoid=n.oid) OR (p.classoid='pg_type'::regclass AND p.objoid IN (rt.oid,ar.oid)))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel p WHERE (p.classoid='pg_class'::regclass AND p.objoid=t.oid) OR
 (p.classoid='pg_namespace'::regclass AND p.objoid=n.oid) OR (p.classoid='pg_type'::regclass AND p.objoid IN (rt.oid,ar.oid)))
""";
    internal static Task<ClusterMissingHeapObservation?> ObserveClusterMissingHeap(NpgsqlConnection db,NpgsqlTransaction tx,
        ObjectKey constraint,string column,CancellationToken token)=>ObserveClusterMissingHeapCore(db,tx,constraint,column,null,token);

    private static async Task<ClusterMissingHeapObservation?> ObserveClusterMissingHeapCore(NpgsqlConnection db,NpgsqlTransaction tx,
        ObjectKey constraint,string column,ClusterMissingHeapObservation? expectedLock,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=(expectedLock is null?IsolationLevel.RepeatableRead:IsolationLevel.ReadCommitted)||constraint.Kind!=ObjectKind.Constraint||
            constraint.Parent is null||new[]{constraint.Schema,constraint.Parent,constraint.Name,column}.Any(n=>!PlainViewName(n)))return null;
        try
        {
            await using(var env=new NpgsqlCommand("""
SELECT current_setting('transaction_read_only')=CASE WHEN @writer THEN 'off' ELSE 'on' END AND current_setting('search_path')='pg_catalog'
 AND current_setting('standard_conforming_strings')='on'
 AND current_setting('server_version_num')::int BETWEEN 170000 AND 179999 AND current_setting('server_encoding')='UTF8'
 AND current_setting('wal_level') IN ('minimal','replica') AND current_setting('session_replication_role')='origin'
 AND has_function_privilege('pg_catalog.pg_control_system()','EXECUTE')
 AND NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_constraint','pg_class','pg_namespace','pg_attribute','pg_index','pg_am','pg_type','pg_depend','pg_inherits','pg_trigger','pg_policy','pg_rewrite','pg_description','pg_seclabel','pg_database','pg_publication','pg_event_trigger']) n
                WHERE NOT has_table_privilege('pg_catalog.'||n,'SELECT'))
""",db,tx){CommandTimeout=15})
                {
                env.Parameters.AddWithValue("writer",expectedLock is not null);
                if(await env.ExecuteScalarAsync(token) is not true)return null;
            }
            if(expectedLock is not null&&!await CheckMissingClusterWriterIdentity(db,tx,expectedLock,true,token))return null;
            string system,owner;long database,oid,file;
            await using(var command=new NpgsqlCommand(MissingClusterHeapSql,db,tx){CommandTimeout=45})
            {
                foreach(var (key,value) in new[]{("schema",constraint.Schema),("table",constraint.Parent),("constraint",constraint.Name),("column",column)})
                    command.Parameters.AddWithValue(key,NpgsqlDbType.Text,value);
                await using var r=await command.ExecuteReaderAsync(token);
                if(!await r.ReadAsync(token))return null;
                system=r.GetString(0);database=r.GetInt64(1);oid=r.GetInt64(2);file=r.GetInt64(3);owner=r.GetString(4);
                if(await r.ReadAsync(token))return null;
            }
            var table=new ObjectKey(ObjectKind.Table,constraint.Schema,constraint.Parent);
            var catalog=await CatalogInTransaction(db,tx,token);
            var rows=ImmutableArray.CreateBuilder<int>();
            await using(var query=new NpgsqlCommand("SELECT "+Q(column)+" FROM ONLY "+Name(table)+" ORDER BY "+Q(column)+" LIMIT "+
                (ClusterObservationRowLimit+1).ToString(CultureInfo.InvariantCulture),db,tx){CommandTimeout=15})
            await using(var r=await query.ExecuteReaderAsync(token))
            {
                while(await r.ReadAsync(token))
                {
                    if(r.IsDBNull(0)||rows.Count>=ClusterObservationRowLimit)return null;
                    rows.Add(r.GetInt32(0));
                }
            }
            var result=new ClusterMissingHeapObservation(table,column,owner,system,database,oid,file,catalog,rows.ToImmutable());
            if(expectedLock is not null&&(!SameMissingClusterHeap(expectedLock,result)||!await CheckMissingClusterWriterIdentity(db,tx,expectedLock,true,token)))return null;
            return WellFormedMissingClusterHeap(result,constraint)?result:null;
        }
        catch(Exception e) when(e is PostgresException or InvalidOperationException or InvalidCastException or ArgumentException or JsonException){return null;}
    }

    private static bool WellFormedMissingClusterHeap(ClusterMissingHeapObservation o,ObjectKey constraint)
    {
        if(o.Table.Kind!=ObjectKind.Table||o.Table.Parent is not null||constraint.Kind!=ObjectKind.Constraint||
            o.Table.Schema!=constraint.Schema||o.Table.Name!=constraint.Parent||o.Catalog.Engine!=Engine.PostgreSql||
            new[]{o.Table.Schema,o.Table.Name,constraint.Name,o.Column,o.Owner}.Any(n=>!PlainViewName(n))||
            !ulong.TryParse(o.SystemIdentifier,NumberStyles.None,CultureInfo.InvariantCulture,out var s)||s==0||
            o.DatabaseOid<=0||o.TableOid<=0||o.TableFile<=0||o.Rows.IsDefault||o.Rows.Length>ClusterObservationRowLimit||
            !o.Rows.SequenceEqual(o.Rows.Order())||o.Rows.Distinct().Count()!=o.Rows.Length)return false;
        try
        {
            var a=o.Catalog.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var sk=new ObjectKey(ObjectKind.Schema,o.Table.Schema,o.Table.Schema);
            var col=new ObjectKey(ObjectKind.Column,o.Table.Schema,o.Column,o.Table.Name);
            var perm=new ObjectKey(ObjectKind.Permission,o.Table.Schema,"Table:"+o.Table.Name);
            var schemaPerm=new ObjectKey(ObjectKind.Permission,o.Table.Schema,"Schema:"+o.Table.Schema);
            var env=SafeTypeEnvironment(o.Catalog);
            if(env is not {ServerVersionNum:>=170000 and <180000,HasActiveEventTriggers:false}||
                !a.TryGetValue(sk.Id,out var schema)||!schema.Supported||!a.TryGetValue(o.Table.Id,out var table)||!table.Supported||
                !a.TryGetValue(col.Id,out var column)||!column.Supported||!a.TryGetValue(perm.Id,out var permission)||
                !a.ContainsKey(schemaPerm.Id)||Parse<PermissionDef>(permission.Definition).Owner!=o.Owner||OwnerRole(o.Catalog,o.Owner) is null||
                !new[]{CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,ViewBaseEvidence(o.Table),
                    UniqueEnvironmentEvidence,UniqueTableEvidence(o.Table),CheckTableEvidence(o.Table),IndependentDefaultColumnEvidence(col),
                    PrimaryCreationEnvironmentEvidence}.All(marker=>o.Catalog.CoverageLimits.Count(x=>x==marker)==1))return false;
            var t=Parse<TableDef>(table.Definition);var c=Parse<ColumnDef>(column.Definition);
            if(t is not {Kind:"r",Persistence:"p",Partition:false,Rls:false,ForceRls:false,Inheritance:false,Options:null,
                Tablespace:null,AccessMethod:"heap",ReplicaIdentity:"d"}||!OrdinaryDefaultColumn(c)||!c.NotNull||c.Position!=1||c.Default is not null||
                !column.Dependencies.SequenceEqual([o.Table.Id])||
                !a.Values.Where(x=>x.Key.Schema==o.Table.Schema&&x.Key.Parent==o.Table.Name).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([col.Id])||
                a.Values.Any(x=>x.Key.Kind==ObjectKind.Constraint&&(x.Dependencies.Contains(o.Table.Id)||x.Dependencies.Contains(col.Id))))return false;
            var ix=IndexEvidence(o.Catalog);var names=RelationNames(o.Catalog);
            return ix is not null&&names is not null&&!ix.Indexes.Any(x=>x.Schema==o.Table.Schema&&x.Table==o.Table.Name)&&
                !names.Names.Any(x=>x.Schema==constraint.Schema&&x.Name==constraint.Name);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }

    internal static ClusterKeyCreationDraft? PrepareClusterPrimaryMissingDraft(ComparisonReport report,ClusterPreferenceObservation source,
        ClusterMissingHeapObservation target)=>PrepareClusterKeyCreationDraft(report,source,target,ClusterKeyKind.PrimaryKey);

    internal static ClusterKeyCreationDraft? PrepareClusterKeyCreationDraft(ComparisonReport report,ClusterPreferenceObservation source,
        ClusterMissingHeapObservation target,ClusterKeyKind requiredKind)
    {
        try
        {
            if(!System.Enum.IsDefined(requiredKind)||source.KeyKind!=requiredKind||!source.Clustered||!WellFormedClusterObservation(source)||
                !WellFormedMissingClusterHeap(target,source.Constraint)||report.Engine!=Engine.PostgreSql||report.SourceEndpoint is null||
                report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                source.Catalog.Fingerprint!=report.SourceFingerprint||target.Catalog.Fingerprint!=report.TargetFingerprint||
                source.Physical.SystemIdentifier==target.SystemIdentifier&&source.Physical.DatabaseOid==target.DatabaseOid||
                source.Table!=target.Table||source.Column!=target.Column||source.Owner!=target.Owner||
                OwnerRole(source.Catalog,source.Owner)!=OwnerRole(target.Catalog,target.Owner)||
                source.Rows.Distinct().Count()!=source.Rows.Length||
                !new[]{CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,ViewBaseEvidence(source.Table),
                    UniqueEnvironmentEvidence,UniqueTableEvidence(source.Table),PrimaryCreationEnvironmentEvidence}
                    .All(marker=>source.Catalog.CoverageLimits.Count(x=>x==marker)==1))return null;
            var kind=requiredKind==ClusterKeyKind.PrimaryKey?"p":"u";
            var evidence=ReferenceKeyEvidence(source.Constraint,source.Column,source.Constraint.Name,source.ConstraintSql,source.IndexSql,kind);
            // The marked source has intentionally NO ordinary creation proof. This
            // string describes only the expected fresh *unmarked destination*.
            if(evidence is null||source.Catalog.CoverageLimits.Contains(evidence)||target.Catalog.CoverageLimits.Contains(evidence))return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var sk=new ObjectKey(ObjectKind.Schema,target.Table.Schema,target.Table.Schema);
            var col=new ObjectKey(ObjectKind.Column,target.Table.Schema,target.Column,target.Table.Name);
            var permission=new ObjectKey(ObjectKind.Permission,target.Table.Schema,"Table:"+target.Table.Name);
            var schemaPermission=new ObjectKey(ObjectKind.Permission,target.Table.Schema,"Schema:"+target.Table.Schema);
            foreach(var key in new[]{sk,target.Table,col,permission,schemaPermission})
            {
                if(!a.TryGetValue(key.Id,out var x)||!b.TryGetValue(key.Id,out var y)||x.Key!=y.Key||
                    x.Definition!=y.Definition||x.Supported!=y.Supported||x.UnsupportedReason!=y.UnsupportedReason||!x.Dependencies.SequenceEqual(y.Dependencies))return null;
            }
            if(!a.TryGetValue(source.Constraint.Id,out var ck)||!ck.Supported||b.ContainsKey(ck.Id)||
                !ck.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([target.Table.Id,col.Id]))return null;
            var diff=report.Differences.SingleOrDefault(x=>x.Id==ck.Id);
            if(diff is null||diff.Action!=ChangeAction.Add||diff.Key!=ck.Key||diff.SourceDefinition!=ck.Definition||diff.TargetDefinition is not null)return null;
            var ai=IndexEvidence(report.Source);var bi=IndexEvidence(report.Target);var bn=RelationNames(report.Target);
            if(ai is null||bi is null||bn is null)return null;
            var index=ai.Indexes.Single(x=>x.Schema==target.Table.Schema&&x.Table==target.Table.Name);
            if(index.Name!=ck.Key.Name||index.Owner!=target.Owner||index.Ordinary!=false||
                !index.Keys.SequenceEqual([target.Column]))return null;
            var markers=new[]{CheckTableEvidence(target.Table),IndependentDefaultColumnEvidence(col)};
            if(markers.Any(x=>source.Catalog.CoverageLimits.Contains(x)))return null;
            var ip=b[IndexProofKey.Id] with{Definition=ModelJson.Serialize(bi with{Indexes=OrderIndexProof(bi.Indexes.Add(index))})};
            var rn=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(bn with{Names=OrderRelationNamespace(bn.Names.Add(new RelationNamespaceName(ck.Key.Schema,ck.Key.Name,"i")))})};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,b.Values.Where(x=>x.Id!=ip.Id&&x.Id!=rn.Id).Append(ip).Append(rn).Append(ck),
                target.Catalog.CoverageLimits.Where(x=>!markers.Contains(x,StringComparer.Ordinal)).Append(evidence));
            var command="SET LOCAL default_tablespace = '';\nALTER TABLE ONLY "+Name(target.Table)+" ADD CONSTRAINT "+Q(ck.Key.Name)+
                (requiredKind==ClusterKeyKind.PrimaryKey?" PRIMARY KEY (":" UNIQUE (")+Q(target.Column)+");";
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_cluster_logical_key_creation_draft_v1",requiredKind,Command=command,
                report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,source.Physical,
                target.SystemIdentifier,target.DatabaseOid,target.TableOid,target.TableFile,
                SourceRowsHash=ModelJson.Hash(ModelJson.Serialize(source.Rows)),TargetRowsHash=ModelJson.Hash(ModelJson.Serialize(target.Rows)),
                ExpectedFingerprint=expected.Fingerprint}));
            return new(target.Table,ck.Key,target.Column,target.Owner,requiredKind,command,expected,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    // The logical operation is verified separately from physical preference
    // and rewrite. Source after must be independently re-observed by the
    // transaction coordinator; this predicate checks expected target only.
    internal static bool CheckClusterKeyCreated(ClusterKeyCreationDraft draft,ClusterMissingHeapObservation before,
        ClusterPreferenceObservation after)
    {
        if(!WellFormedMissingClusterHeap(before,draft.Constraint)||!WellFormedClusterObservation(after)||
            after.KeyKind!=draft.KeyKind||after.Table!=draft.Table||after.Constraint!=draft.Constraint||
            after.Column!=draft.Column||after.Owner!=draft.RequiredOwner||after.Clustered||before.Table!=draft.Table||
            before.Column!=draft.Column||before.Owner!=draft.RequiredOwner||
            before.SystemIdentifier!=after.Physical.SystemIdentifier||before.DatabaseOid!=after.Physical.DatabaseOid||
            before.TableOid!=after.Physical.TableOid||before.TableFile!=after.Physical.TableFile||
            after.Physical.ConstraintOid<=0||after.Physical.IndexOid<=0||after.Physical.IndexFile<=0||
            !before.Rows.SequenceEqual(after.Rows))return false;
        return draft.Expected.Fingerprint==after.Catalog.Fingerprint;
    }
}
