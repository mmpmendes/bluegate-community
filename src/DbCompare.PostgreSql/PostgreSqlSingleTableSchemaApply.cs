using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

// A draft of one dependency-closed creation, not a permission migration.
public sealed partial class PostgreSqlAdapter
{
    public static bool SingleTableSchemaValidated=>true;
    internal const string SingleTableSchemaEnvironmentEvidence="PostgreSQL independent single-table schema metadata observed";
    private const string SingleTableSchemaPrefix="PostgreSQL independent single-table schema proof: ";
    private sealed record SingleTableSchemaProof(string Schema,string Table,string Column,string ArrayName);
    private sealed record SingleTableSchemaCandidate(ObjectKey Schema,ObjectKey Table,ObjectKey Column,string Owner,string Sql,
        ImmutableArray<CatalogObject> Expected,ImmutableArray<string> Coverage);
    internal static string SingleTableSchemaEvidence(string schema,string table,string column,string arrayName)=>
        SingleTableSchemaPrefix+ModelJson.Serialize(new SingleTableSchemaProof(schema,table,column,arrayName));

    // The caller has already proved full schema/table/default metadata visibility,
    // ordinary search_path and no schema/table/type default ACLs. Only exact native
    // namespace contents, a single int4 column, row/array type ownership and
    // namespace dependency are admitted. Additional ordinary heap dependency proofs
    // are checked independently by the planner. Never inspect row contents.
    internal const string SingleTableSchemaObservationSql="""
SELECT n.nspname,t.relname,a.attname,ar.typname,
 pg_catalog.current_setting('server_version_num')::int,a.attoptions,n.oid::bigint,t.oid::bigint,a.attnum::int,rt.oid::bigint,ar.oid::bigint,t.relfilenode::bigint,
 (SELECT system_identifier::text FROM pg_catalog.pg_control_system()),(SELECT oid::bigint FROM pg_catalog.pg_database WHERE datname=current_database())
FROM pg_catalog.pg_namespace n JOIN pg_catalog.pg_class t ON t.relnamespace=n.oid
JOIN pg_catalog.pg_am am ON am.oid=t.relam
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=1
JOIN pg_catalog.pg_type rt ON rt.oid=t.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema','public') AND n.nspname !~ '^pg_'
 AND n.nspacl IS NULL AND n.nspowner=t.relowner AND t.relacl IS NULL AND t.relkind='r' AND t.relpersistence='p'
 AND am.amname='heap' AND t.reltablespace=0 AND t.reloptions IS NULL AND t.relreplident='d' AND t.reltoastrelid=0
 AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers AND NOT t.relhasindex
 AND (SELECT count(*) FROM pg_catalog.pg_class x WHERE x.relnamespace=n.oid)=1
 AND (SELECT count(*) FROM pg_catalog.pg_type x WHERE x.typnamespace=n.oid)=2
 AND (SELECT count(*) FROM pg_catalog.pg_attribute x WHERE x.attrelid=t.oid AND x.attnum>0)=1
 AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1 AND a.attcollation=0 AND NOT a.attisdropped AND a.attacl IS NULL
 AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attidentity='' AND a.attgenerated='' AND a.attislocal AND a.attinhcount=0
 AND pg_catalog.current_setting('server_version_num')::int=170012
 AND a.attstattarget IS NULL AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
 AND a.attfdwoptions IS NULL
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
   AND NOT(d.refobjsubid=0 AND d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND d.deptype='n'))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d WHERE (d.classoid='pg_catalog.pg_namespace'::regclass AND d.objoid=n.oid)
  OR (d.classoid='pg_catalog.pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_catalog.pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid)))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d WHERE (d.classoid='pg_catalog.pg_namespace'::regclass AND d.objoid=n.oid)
  OR (d.classoid='pg_catalog.pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_catalog.pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid)))
""";

    // Physical evidence is retained separately from logical coverage. Tokens
    // may vary across endpoints and newly created objects: never compare them
    // for logical equality, or infer continuity beyond this scoped read.
    internal sealed record SingleTableSchemaWitness(string Host,int Port,string Database,string SystemId,long DatabaseOid,
        string Schema,string Table,string Column,string ArrayName,long NamespaceOid,long TableOid,int AttributeNumber,
        long RowTypeOid,long ArrayTypeOid,long FileNode,int ServerVersion,ulong AttributeVersion);
    internal static bool SameSingleTableSchemaWitness(SingleTableSchemaWitness? a,SingleTableSchemaWitness? b)=>a is not null&&a==b;

    // The same-endpoint read is deliberately not called from planning or Apply
    // while the global/native writer proof is unqualified.
    internal static async Task<SingleTableSchemaWitness?> ObserveSingleTableSchemaWitness(
        NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null)return null;
        await using(var gate=new NpgsqlCommand("SELECT pg_catalog.has_function_privilege('pg_catalog.pg_control_system()','EXECUTE') AND pg_catalog.current_setting('server_version_num')::int=170012",db,tx))
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        await using var q=new NpgsqlCommand(SingleTableSchemaObservationSql.TrimEnd()+"\n AND n.nspname=@schema AND t.relname=@table",db,tx){CommandTimeout=45};
        q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token))return null;
        var attr=NativeIdentityAttributeVersion(r.GetInt32(4),r.IsDBNull(5)?null:r.GetFieldValue<string[]>(5));
        if(attr is null||r.IsDBNull(12)||r.IsDBNull(13)||db.Host is not {Length:>0} host)return null;
        var w=new SingleTableSchemaWitness(host,db.Port,db.Database,r.GetString(12),r.GetInt64(13),
            r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(6),r.GetInt64(7),r.GetInt32(8),
            r.GetInt64(9),r.GetInt64(10),r.GetInt64(11),r.GetInt32(4),attr.Value);
        return w.DatabaseOid>0&&w.NamespaceOid>0&&w.TableOid>0&&w.RowTypeOid>0&&w.ArrayTypeOid>0&&w.FileNode>0&&
            w.AttributeNumber==1&&!string.IsNullOrWhiteSpace(w.SystemId)&&!await r.ReadAsync(token)?w:null;
    }

    private static SingleTableSchemaCandidate? TrySingleTableSchema(ComparisonReport report,ObjectKey requestedTable)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||requestedTable.Kind!=ObjectKind.Table||requestedTable.Parent is not null||
                !PlainViewName(requestedTable.Schema)||!PlainViewName(requestedTable.Name)||requestedTable.Schema.StartsWith("pg_",StringComparison.Ordinal)||requestedTable.Schema is "public" or "information_schema")return null;
            var sk=new ObjectKey(ObjectKind.Schema,requestedTable.Schema,requestedTable.Schema);
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var environments=new[]{SchemaEnvironmentEvidence,CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence,SingleTableSchemaEnvironmentEvidence};
            if(new[]{report.Source,report.Target}.Any(s=>environments.Any(e=>!s.CoverageLimits.Contains(e,StringComparer.Ordinal))))return null;
            var a=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(b.Values.Any(o=>o.Key.Schema==sk.Name)||!a.TryGetValue(sk.Id,out var schema)||!schema.Supported||Parse<SchemaDef>(schema.Definition).Kind!="schema"||!schema.Dependencies.IsEmpty||
                !a.TryGetValue(requestedTable.Id,out var table)||!table.Supported||!table.Dependencies.SequenceEqual([sk.Id]))return null;
            var columns=a.Values.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==sk.Name&&o.Key.Parent==requestedTable.Name).ToArray();
            if(columns.Length!=1||!columns[0].Supported||!PlainViewName(columns[0].Key.Name)||!columns[0].Dependencies.SequenceEqual([requestedTable.Id]))return null;
            var column=columns[0];var c=Parse<ColumnDef>(column.Definition);var t=Parse<TableDef>(table.Definition);
            if(c.Position!=1||!OrdinaryDefaultColumn(c)||c.Default is not null||t.Kind!="r"||t.Persistence!="p"||t.Partition||t.Rls||t.ForceRls||t.Inheritance||t.Options is not null||t.PartitionKey is not null||t.PartitionBound is not null||t.AccessMethod!="heap"||t.Tablespace is not null||t.ReplicaIdentity!="d")return null;
            var sp=new ObjectKey(ObjectKind.Permission,sk.Name,"Schema:"+sk.Name);var tp=new ObjectKey(ObjectKind.Permission,sk.Name,"Table:"+requestedTable.Name);
            if(!a.TryGetValue(sp.Id,out var schemaPermission)||!a.TryGetValue(tp.Id,out var tablePermission)||!schemaPermission.Dependencies.SequenceEqual([sk.Id])||!tablePermission.Dependencies.SequenceEqual([requestedTable.Id]))return null;
            var p=Parse<PermissionDef>(schemaPermission.Definition);var pt=Parse<PermissionDef>(tablePermission.Definition);
            if(p.Kind!="Schema"||pt.Kind!="Table"||p.Acl is not null||pt.Acl is not null||p.Owner!=pt.Owner||!NoReservedRoleName(report.Source,sk.Name)||!NoReservedRoleName(report.Target,sk.Name))return null;
            var ownerSource=OwnerRole(report.Source,p.Owner);var ownerTarget=OwnerRole(report.Target,p.Owner);
            if(ownerSource is null||ownerTarget is null||ownerSource!=ownerTarget)return null;
            var created=new[]{schema,table,column,schemaPermission,tablePermission};var ids=created.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            if(!a.Values.Where(o=>o.Key.Schema==sk.Name).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(ids)||a.Values.Any(o=>!ids.Contains(o.Id)&&o.Dependencies.Any(ids.Contains)))return null;
            var proofs=report.Source.CoverageLimits.Where(x=>x.StartsWith(SingleTableSchemaPrefix,StringComparison.Ordinal)).Select(x=>Parse<SingleTableSchemaProof>(x[SingleTableSchemaPrefix.Length..])).Where(x=>x.Schema==sk.Name).ToArray();
            if(proofs.Length!=1||proofs[0].Table!=requestedTable.Name||proofs[0].Column!=column.Key.Name||proofs[0].ArrayName!="_"+requestedTable.Name||
                report.Target.CoverageLimits.Where(x=>x.StartsWith(SingleTableSchemaPrefix,StringComparison.Ordinal)).Select(x=>Parse<SingleTableSchemaProof>(x[SingleTableSchemaPrefix.Length..])).Any(x=>x.Schema==sk.Name))return null;
            if(new[]{sk.Name,requestedTable.Name,column.Key.Name,proofs[0].ArrayName}.Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
            var st=NamespaceOf(report.Source);var dt=NamespaceOf(report.Target);var sr=RelationNames(report.Source);var dr=RelationNames(report.Target);
            var rowType=new TypeNamespaceName(sk.Name,requestedTable.Name);var arrayType=new TypeNamespaceName(sk.Name,proofs[0].ArrayName);
            var relation=new RelationNamespaceName(sk.Name,requestedTable.Name,"r");
            if(st is null||dt is null||sr is null||dr is null||!st.Names.Where(n=>n.Schema==sk.Name).ToHashSet().SetEquals([rowType,arrayType])||dt.Names.Any(n=>n.Schema==sk.Name)||
                !sr.Names.Where(n=>n.Schema==sk.Name).SequenceEqual([relation])||dr.Names.Any(n=>n.Schema==sk.Name)||IndexEvidence(report.Source) is null||IndexEvidence(report.Target) is null)return null;
            var expectedTypes=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(dt with{Names=OrderNamespace(dt.Names.Add(rowType).Add(arrayType))})};
            var expectedRelations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(dr with{Names=OrderRelationNamespace(dr.Names.Add(relation))})};
            var coverage=new[]{CheckTableEvidence(requestedTable),IndependentDefaultColumnEvidence(column.Key),ViewBaseEvidence(requestedTable),UniqueTableEvidence(requestedTable),SingleTableSchemaEvidence(sk.Name,requestedTable.Name,column.Key.Name,proofs[0].ArrayName)};
            if(coverage.Any(e=>!report.Source.CoverageLimits.Contains(e,StringComparer.Ordinal)||report.Target.CoverageLimits.Contains(e,StringComparer.Ordinal))||report.Source.CoverageLimits.Contains(EmptySchemaEvidence(sk.Id),StringComparer.Ordinal))return null;
            var sql="CREATE SCHEMA "+Q(sk.Name)+" AUTHORIZATION "+Q(p.Owner)+";\nCREATE TABLE "+Name(requestedTable)+" ("+Q(column.Key.Name)+" integer"+(c.NotNull?" NOT NULL":"")+") USING heap TABLESPACE pg_default;\n";
            return new(sk,requestedTable,column.Key,p.Owner,sql,[..created,expectedTypes,expectedRelations],[..coverage]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static ExportPlan? SingleTableSchemaPlan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> included,bool allowDraft=false)
    {
        if((!SingleTableSchemaValidated&&!allowDraft)||request.ObjectIds.Length!=1||request.AllowDestructive||!request.IncludeDependencies)return null;
        var diff=report.Differences.SingleOrDefault(d=>d.Id==request.ObjectIds[0]);
        if(diff is null||TrySingleTableSchema(report,diff.Key) is not { } candidate)return null;
        var ids=new[]{candidate.Schema.Id,candidate.Table.Id,candidate.Column.Id};
        if(included.Length!=3||!included.ToHashSet(StringComparer.Ordinal).SetEquals(ids))return null;
        foreach(var id in ids)
        {
            var d=report.Differences.SingleOrDefault(x=>x.Id==id);var expected=candidate.Expected.Single(o=>o.Id==id);
            if(d is null||d.Action!=ChangeAction.Add||!d.ExportSupported||d.Key!=expected.Key||d.SourceDefinition!=expected.Definition||d.TargetDefinition is not null||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        }
        return Planning.CreatePlan(report,request,included,DdlExportHeader+candidate.Sql+"COMMIT;\n",["One reviewed new independent schema and one ordinary integer heap/column are created atomically by the distinct already-authorized owner. No source rows are copied; no grants or existing owners are changed. Confirm backup and exclusive maintenance."]);
    }
    // Test-only description of the pure typed draft; it does not return a writer spec.
    internal static ExportPlan? DescribeSingleTableSchemaPlan(ComparisonReport report,SelectionRequest request)=>
        SingleTableSchemaPlan(report,request,Planning.CloseSelection(report,request),allowDraft:true);
    // Pure predicted target for focused fixture assertions; no Apply capability.
    internal static CatalogSnapshot? DescribeSingleTableSchemaPostcondition(ComparisonReport report,ObjectKey table)
    {
        if(TrySingleTableSchema(report,table) is not { } candidate)return null;
        var selected=candidate.Expected.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        return CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Where(o=>!selected.Contains(o.Id)).Concat(candidate.Expected),report.Target.CoverageLimits.Concat(candidate.Coverage));
    }
}
