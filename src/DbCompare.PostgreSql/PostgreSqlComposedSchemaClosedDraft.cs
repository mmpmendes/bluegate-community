using System.Data;
using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;
namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Independent native bounded multi-heap contract; public Apply not admitted.
    public static bool ComposedSchemaNativeGatePassed=>false;
    internal sealed record ComposedSchemaHeap(SingleTableSchemaWitness Witness,bool NotNull);
    internal sealed record ComposedSchemaScope(IdentityEnvironment Environment,ImmutableArray<ComposedSchemaHeap> Heaps);
    internal sealed record ComposedSchemaClosedDraft(ImmutableArray<string> Commands,string Owner,ObjectKey Schema,
        ImmutableArray<ObjectKey> Tables,string SourceFingerprint,string TargetFingerprint,
        CatalogSnapshot ExpectedTarget,OrdinarySchemaGraphPlan Graph,string Digest);

    private const string ComposedSchemaObservationSql="""
SELECT n.nspname,t.relname,a.attname,ar.typname,
 pg_catalog.current_setting('server_version_num')::int,a.attoptions,n.oid::bigint,t.oid::bigint,a.attnum::int,rt.oid::bigint,ar.oid::bigint,t.relfilenode::bigint,
 (SELECT system_identifier::text FROM pg_catalog.pg_control_system()),(SELECT oid::bigint FROM pg_catalog.pg_database WHERE datname=current_database()),a.attnotnull
FROM pg_catalog.pg_namespace n JOIN pg_catalog.pg_class t ON t.relnamespace=n.oid
JOIN pg_catalog.pg_am am ON am.oid=t.relam
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=1
JOIN pg_catalog.pg_type rt ON rt.oid=t.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname=@schema AND n.nspname NOT IN ('pg_catalog','information_schema','public') AND n.nspname !~ '^pg_'
 AND n.nspacl IS NULL AND n.nspowner=t.relowner AND t.relacl IS NULL AND t.relkind='r' AND t.relpersistence='p'
 AND am.amname='heap' AND t.reltablespace=0 AND t.reloptions IS NULL AND t.relreplident='d' AND t.reltoastrelid=0
 AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers AND NOT t.relhasindex AND NOT t.relhassubclass
 AND (SELECT count(*) FROM pg_catalog.pg_class x WHERE x.relnamespace=n.oid) BETWEEN 2 AND 32
 AND (SELECT count(*) FROM pg_catalog.pg_type x WHERE x.typnamespace=n.oid)=2*(SELECT count(*) FROM pg_catalog.pg_class x WHERE x.relnamespace=n.oid)
 AND (SELECT count(*) FROM pg_catalog.pg_attribute x WHERE x.attrelid=t.oid AND x.attnum>0)=1
 AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1 AND a.attcollation=0 AND NOT a.attisdropped AND a.attacl IS NULL
 AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attidentity='' AND a.attgenerated='' AND a.attislocal AND a.attinhcount=0
 AND pg_catalog.current_setting('server_version_num')::int=170012
 AND a.attstattarget IS NULL AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
 AND a.attfdwoptions IS NULL AND a.attstorage='p' AND a.attcompression=''
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_constraint c WHERE c.conrelid=t.oid OR c.confrelid=t.oid OR c.connamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits x WHERE x.inhrelid=t.oid OR x.inhparent=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef x WHERE x.adrelid=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_proc x WHERE x.pronamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_operator x WHERE x.oprnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_collation x WHERE x.collnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_conversion x WHERE x.connamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_ts_config x WHERE x.cfgnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_ts_dict x WHERE x.dictnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_ts_parser x WHERE x.prsnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_ts_template x WHERE x.tmplnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_statistic_ext x WHERE x.stxnamespace=n.oid OR x.stxrelid=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_opclass x WHERE x.opcnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_opfamily x WHERE x.opfnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_extension x WHERE x.extnamespace=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_default_acl x WHERE x.defaclnamespace=n.oid)
 AND rt.typname=t.relname AND rt.typnamespace=n.oid AND rt.typrelid=t.oid AND rt.typtype='c' AND rt.typcategory='C'
 AND rt.typowner=t.relowner AND rt.typacl IS NULL AND rt.typisdefined AND rt.typlen=-1 AND rt.typelem=0 AND NOT rt.typnotnull AND rt.typdefault IS NULL AND rt.typdefaultbin IS NULL
 AND ar.typname='_'||t.relname::text AND ar.typnamespace=n.oid AND ar.typrelid=0 AND ar.typtype='b' AND ar.typcategory='A'
 AND ar.typelem=rt.oid AND ar.typarray=0 AND ar.typowner=t.relowner AND ar.typacl IS NULL AND ar.typisdefined AND ar.typlen=-1 AND NOT ar.typnotnull AND ar.typdefault IS NULL AND ar.typdefaultbin IS NULL
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=n.oid AND d.refobjsubid=0
   AND d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND d.deptype='n')
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_namespace'::regclass AND d.objid=n.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=n.oid
   AND NOT(d.refobjsubid=0 AND d.classid='pg_catalog.pg_class'::regclass AND d.objsubid=0 AND d.deptype='n' AND EXISTS(SELECT 1 FROM pg_catalog.pg_class x WHERE x.oid=d.objid AND x.relnamespace=n.oid AND x.relkind='r')))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d WHERE (d.classoid='pg_catalog.pg_namespace'::regclass AND d.objoid=n.oid)
  OR (d.classoid='pg_catalog.pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_catalog.pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid)))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d WHERE (d.classoid='pg_catalog.pg_namespace'::regclass AND d.objoid=n.oid)
  OR (d.classoid='pg_catalog.pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_catalog.pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid)))

 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_trigger g WHERE g.tgrelid=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_policy g WHERE g.polrelid=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_rewrite g WHERE g.ev_class=t.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_index g WHERE g.indrelid=t.oid)
 AND (SELECT count(*) FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=n.oid AND d.refobjsubid=0 AND d.deptype='n')=1
 AND (SELECT count(*) FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')=1
 AND (SELECT count(*) FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')=1
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE
 ((d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid) OR (d.classid='pg_catalog.pg_type'::regclass AND d.objid IN(rt.oid,ar.oid)) OR
  (d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid) OR (d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid IN(rt.oid,ar.oid)))
 AND NOT (d.objsubid=0 AND d.refobjsubid=0 AND (
   (d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid AND d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=n.oid AND d.deptype='n') OR
   (d.classid='pg_catalog.pg_type'::regclass AND d.objid=rt.oid AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.deptype='i') OR
   (d.classid='pg_catalog.pg_type'::regclass AND d.objid=ar.oid AND d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid=rt.oid AND d.deptype='i'))))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_shdepend d WHERE d.dbid=(SELECT oid FROM pg_catalog.pg_database WHERE datname=current_database())
 AND ((d.classid='pg_catalog.pg_namespace'::regclass AND d.objid=n.oid) OR (d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid) OR
 (d.classid='pg_catalog.pg_type'::regclass AND d.objid IN(rt.oid,ar.oid)))
 AND NOT (d.objsubid=0 AND d.refclassid='pg_catalog.pg_authid'::regclass AND d.refobjid=t.relowner AND d.deptype='o'))
""";

    internal static async Task<ComposedSchemaScope?> ObserveComposedSchema(NpgsqlConnection db,NpgsqlTransaction tx,string schema,CancellationToken token)
    {
        if(!ReferenceEquals(db,tx.Connection)||tx.IsolationLevel is not(IsolationLevel.RepeatableRead or IsolationLevel.Serializable)||!PlainViewName(schema)||!ValidIdentityName(schema))return null;
        var env=await ReadIdentityEnvironment(db,tx,schema,token);if(env is null)return null;
        await using(var gate=new NpgsqlCommand("""
SELECT NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_proc','pg_operator','pg_collation','pg_conversion','pg_ts_config','pg_ts_dict','pg_ts_parser','pg_ts_template','pg_opclass','pg_opfamily','pg_extension']) name
 WHERE NOT has_table_privilege('pg_catalog.'||name,'SELECT'))
""",db,tx){CommandTimeout=10})
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        await using var q=new NpgsqlCommand(ComposedSchemaObservationSql,db,tx){CommandTimeout=45};
        q.Parameters.AddWithValue("schema",schema);
        await using var r=await q.ExecuteReaderAsync(token);
        var rows=new List<ComposedSchemaHeap>();
        while(await r.ReadAsync(token))
        {
            var attr=NativeIdentityAttributeVersion(r.GetInt32(4),r.IsDBNull(5)?null:r.GetFieldValue<string[]>(5));
            if(rows.Count==32||attr is null||r.IsDBNull(12)||r.IsDBNull(13)||db.Host is not {Length:>0} host)return null;
            var w=new SingleTableSchemaWitness(host,db.Port,db.Database,r.GetString(12),r.GetInt64(13),
                r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(6),r.GetInt64(7),r.GetInt32(8),
                r.GetInt64(9),r.GetInt64(10),r.GetInt64(11),r.GetInt32(4),attr.Value);
            if(!ValidSchemaWitness(w)||w.NamespaceOid!=env.NamespaceOid||w.SystemId!=env.Database.Cluster||w.DatabaseOid!=env.Database.Oid||
               w.Schema!=schema||!PlainViewName(w.Table)||!PlainViewName(w.Column)||w.ArrayName!="_"+w.Table)return null;
            rows.Add(new(w,r.GetBoolean(14)));
        }
        if(rows.Count<2||rows.Select(h=>h.Witness.Table).Distinct(StringComparer.Ordinal).Count()!=rows.Count||
           rows.Select(h=>h.Witness.TableOid).Distinct().Count()!=rows.Count||
           rows.SelectMany(h=>new[]{h.Witness.RowTypeOid,h.Witness.ArrayTypeOid}).Distinct().Count()!=2*rows.Count)return null;
        rows.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Witness.Table,b.Witness.Table));
        return new(env,rows.ToImmutableArray());
    }
    // Pure closed prediction of the whole new namespace, not an ExportPlan
    // or an execution capability. Native evidence remains endpoint-scoped.
    internal static ComposedSchemaClosedDraft? BindComposedSchemaClosedDraft(ComparisonReport report,ComposedSchemaScope? scope,SingleTableSchemaAbsence? absent)
    {
        if(scope is null||absent is null||report.Engine!=Engine.PostgreSql||
            report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql)return null;
        try
        {
            if(scope.Heaps.Length is <2 or >32)return null;
            var first=scope.Heaps[0].Witness;
            var witnesses=scope.Heaps.Select(h=>h.Witness).ToArray();
            if(!ValidSchemaDatabase(absent.Host,absent.Port,absent.Database,absent.SystemId,absent.DatabaseOid,absent.ServerVersion)||
                first.Schema!=absent.Schema||first.NamespaceOid!=scope.Environment.NamespaceOid||
                first.SystemId!=scope.Environment.Database.Cluster||first.DatabaseOid!=scope.Environment.Database.Oid||first.Database!=scope.Environment.Database.Name||
                first.SystemId==absent.SystemId&&first.DatabaseOid==absent.DatabaseOid||
                first.Host==absent.Host&&first.Port==absent.Port&&first.Database==absent.Database||
                report.SourceEndpoint!=new EndpointIdentity(first.Host+":"+first.Port,first.Database)||
                report.TargetEndpoint!=new EndpointIdentity(absent.Host+":"+absent.Port,absent.Database)||
                !PlainViewName(first.Schema)||first.Schema.StartsWith("pg_",StringComparison.Ordinal)||first.Schema is "public" or "information_schema"||
                !witnesses.Select(w=>w.Table).SequenceEqual(witnesses.Select(w=>w.Table).Order(StringComparer.Ordinal))||
                witnesses.Select(w=>w.Table).Distinct(StringComparer.Ordinal).Count()!=witnesses.Length||
                witnesses.Select(w=>w.TableOid).Distinct().Count()!=witnesses.Length||
                witnesses.SelectMany(w=>new[]{w.RowTypeOid,w.ArrayTypeOid}).Distinct().Count()!=2*witnesses.Length||
                witnesses.Any(w=>!ValidSchemaWitness(w)||w.Schema!=first.Schema||w.Host!=first.Host||w.Port!=first.Port||w.Database!=first.Database||
                    w.SystemId!=first.SystemId||w.DatabaseOid!=first.DatabaseOid||w.NamespaceOid!=first.NamespaceOid||
                    !PlainViewName(w.Table)||!PlainViewName(w.Column)||w.ArrayName!="_"+w.Table))return null;
            var sk=new ObjectKey(ObjectKind.Schema,first.Schema,first.Schema);
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var environments=new[]{SchemaEnvironmentEvidence,CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence,SingleTableSchemaEnvironmentEvidence};
            if(new[]{report.Source,report.Target}.Any(x=>environments.Any(e=>!x.CoverageLimits.Contains(e,StringComparer.Ordinal))))return null;
            var a=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(b.Values.Any(o=>o.Key.Schema==sk.Name)||!a.TryGetValue(sk.Id,out var schema)||!schema.Supported||Parse<SchemaDef>(schema.Definition).Kind!="schema"||!schema.Dependencies.IsEmpty)return null;
            var sp=new ObjectKey(ObjectKind.Permission,sk.Name,"Schema:"+sk.Name);
            if(!a.TryGetValue(sp.Id,out var schemaPermission)||!schemaPermission.Dependencies.SequenceEqual([sk.Id]))return null;
            var owner=scope.Environment.Owner;
            if(Parse<PermissionDef>(schemaPermission.Definition)!=new PermissionDef("Schema",owner,null)||
                !NoReservedRoleName(report.Source,sk.Name)||!NoReservedRoleName(report.Target,sk.Name))return null;
            var sourceRole=OwnerRole(report.Source,owner);var targetRole=OwnerRole(report.Target,owner);
            if(sourceRole is null||targetRole is null||sourceRole!=targetRole)return null;
            var created=new List<CatalogObject>{schema,schemaPermission};var coverage=new List<string>();
            var typeNames=new List<TypeNamespaceName>();var relationNames=new List<RelationNamespaceName>();var tables=new List<ObjectKey>();
            var commandById=new Dictionary<string,string>(StringComparer.Ordinal){{sk.Id,"CREATE SCHEMA "+Q(sk.Name)+" AUTHORIZATION "+Q(owner)+";"}};
            foreach(var heap in scope.Heaps)
            {
                var w=heap.Witness;
                var tk=new ObjectKey(ObjectKind.Table,sk.Name,w.Table);var ck=new ObjectKey(ObjectKind.Column,sk.Name,w.Column,w.Table);
                var tp=new ObjectKey(ObjectKind.Permission,sk.Name,"Table:"+w.Table);
                if(!a.TryGetValue(tk.Id,out var table)||!table.Supported||!table.Dependencies.SequenceEqual([sk.Id])||
                    !a.TryGetValue(ck.Id,out var column)||!column.Supported||!column.Dependencies.SequenceEqual([tk.Id])||
                    !a.TryGetValue(tp.Id,out var tablePermission)||!tablePermission.Dependencies.SequenceEqual([tk.Id]))return null;
                var c=Parse<ColumnDef>(column.Definition);var t=Parse<TableDef>(table.Definition);
                if(c.Position!=1||!OrdinaryDefaultColumn(c)||c.Default is not null||c.NotNull!=heap.NotNull||
                    t!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
                    Parse<PermissionDef>(tablePermission.Definition)!=new PermissionDef("Table",owner,null))return null;
                if(new[]{sk.Name,tk.Name,ck.Name,w.ArrayName}.Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
                created.AddRange([table,column,tablePermission]);tables.Add(tk);
                typeNames.Add(new(sk.Name,w.Table));typeNames.Add(new(sk.Name,w.ArrayName));relationNames.Add(new(sk.Name,w.Table,"r"));
                coverage.AddRange([CheckTableEvidence(tk),IndependentDefaultColumnEvidence(ck),ViewBaseEvidence(tk),UniqueTableEvidence(tk)]);
                commandById.Add(tk.Id,"CREATE TABLE "+Name(tk)+" ("+Q(ck.Name)+" integer"+(heap.NotNull?" NOT NULL":"")+") USING heap TABLESPACE pg_default;");
            }
            var ids=created.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            if(ids.Count!=2+3*scope.Heaps.Length||!a.Values.Where(o=>o.Key.Schema==sk.Name).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(ids)||
                a.Values.Any(o=>!ids.Contains(o.Id)&&o.Dependencies.Any(ids.Contains)))return null;
            var sn=NamespaceOf(report.Source);var tn=NamespaceOf(report.Target);var sr=RelationNames(report.Source);var tr=RelationNames(report.Target);
            if(sn is null||tn is null||sr is null||tr is null||!sn.Names.Where(n=>n.Schema==sk.Name).ToHashSet().SetEquals(typeNames)||
                !sr.Names.Where(n=>n.Schema==sk.Name).ToHashSet().SetEquals(relationNames)||tn.Names.Any(n=>n.Schema==sk.Name)||tr.Names.Any(n=>n.Schema==sk.Name)||
                IndexEvidence(report.Source) is null||IndexEvidence(report.Target) is null)return null;
            if(coverage.Any(e=>!report.Source.CoverageLimits.Contains(e,StringComparer.Ordinal)||report.Target.CoverageLimits.Contains(e,StringComparer.Ordinal))||
                report.Source.CoverageLimits.Contains(EmptySchemaEvidence(sk.Id),StringComparer.Ordinal)||
                report.Source.CoverageLimits.Where(e=>e.StartsWith(SingleTableSchemaPrefix,StringComparison.Ordinal)).Select(e=>Parse<SingleTableSchemaProof>(e[SingleTableSchemaPrefix.Length..])).Any(e=>e.Schema==sk.Name))return null;
            var expectedTypes=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(tn with{Names=OrderNamespace(tn.Names.AddRange(typeNames))})};
            var expectedRelations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(tr with{Names=OrderRelationNamespace(tr.Names.AddRange(relationNames))})};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,b.Values.Where(x=>x.Id!=expectedTypes.Id&&x.Id!=expectedRelations.Id).Concat(created).Append(expectedTypes).Append(expectedRelations),report.Target.CoverageLimits.Concat(coverage));
            var typed=created.Where(x=>x.Key.Kind!=ObjectKind.Permission).Select(x=>new OrdinarySchemaMember(x.Key.Kind switch
            {ObjectKind.Schema=>OrdinarySchemaKind.Schema,ObjectKind.Table=>OrdinarySchemaKind.Table,ObjectKind.Column=>OrdinarySchemaKind.Column,_=>throw new InvalidOperationException()},x.Key,x.Dependencies));
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[sk.Id],true,false,report.SourceEndpoint,report.TargetEndpoint);
            var graph=OrdinarySchemaGraph.Build(report,request,sk,typed,wholeSchema:true);
            if(graph.Ordered.Any(n=>n.State!=OrdinarySchemaState.Absent)||graph.Ordered.Length!=1+2*scope.Heaps.Length)return null;
            var commands=graph.Ordered.Where(n=>commandById.ContainsKey(n.Id)).Select(n=>commandById[n.Id]).ToImmutableArray();
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Scope=scope,Target=absent,report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,Graph=graph.ReviewSha256,Commands=commands}));
            return new(commands,owner,sk,tables.ToImmutableArray(),report.SourceFingerprint,report.TargetFingerprint,expected,graph,digest);
        }
        catch(Exception e) when(e is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException){return null;}
    }

}
