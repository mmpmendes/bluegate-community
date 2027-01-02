using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

/// <summary>Conservative catalog-native PostgreSQL planner. No SQL execution API.</summary>
public sealed partial class PostgreSqlAdapter : IDdlAdapter
{
    public Engine Engine => Engine.PostgreSql;
    public const string DdlExportHeader="-- PostgreSQL reviewed DDL export (not executed by export; separate approval required for Apply)\nBEGIN;\nSET LOCAL search_path TO pg_catalog;\nSET LOCAL lock_timeout='3s';\n";
    private static readonly string[] Limits =
    [
        "PostgreSQL: export subset is ordinary permanent tables, selected safe columns, PK/FK/unique/check constraints, valid ordinary indexes, ordinary views, schemas, independent sequences and standalone enum creation, verified additive enum labels and verified direct enum columns and selected parsed SQL-standard scalar functions (manual). Only proven source-only independent enums may qualify for automatic application; additive labels and enum columns remain manual.",
        "Permissions/owners, non-enum user-defined types, other functions, procedures, triggers, policies, extensions, partitions, foreign/materialized tables, identity/generated columns and owned sequences are inventory-only or blocked.",
        "Column type changes, non-null tightening, constraint/index replacement and other unproven changes are blocked rather than guessed. No global equality is certified."
    ];
    private sealed record TableDef(string Kind,string Persistence,bool Partition,bool Rls,bool ForceRls,string? Options,string? PartitionKey,string? PartitionBound,string? AccessMethod,string? Tablespace,string ReplicaIdentity,bool Inheritance);
    private sealed record ColumnDef(int Position,string Type,string TypeSchema,bool NotNull,string? Default,string Identity,string Generated,string? CollationSchema,string? Collation,bool OwnedSequence,string Storage,string TypeStorage,string Compression,int StatisticsTarget,string? Options,bool IsLocal,int InheritanceCount);
    private sealed record ConstraintDef(string Type,string Sql,bool Valid,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RiTriggers=null);
    private sealed record IndexDef(string Sql,bool Valid,string Method,bool Clustered,bool ReplicaIdentity);
    private sealed record ViewDef(string Sql,string? Options,string Kind);
    private sealed record SequenceDef(string Type,long Start,long Increment,long Min,long Max,long Cache,bool Cycle,bool Owned);
    private sealed record PermissionDef(string Kind,string Owner,string? Acl);
    private sealed record TypeDef(string Kind,string? Base,string? Enum,bool NotNull,string? Default,string Owner,string? Acl,bool? ExtensionOwned,bool? HasOtherDependencies,string? ArrayName=null,string? ArrayOwner=null,string? ArrayAcl=null,bool? ArrayOrdinary=null);
    private sealed record TypeDefaultsDef(bool? HasCustomTypeDefaults,string? ServerEncoding,int? MaxIdentifierLength,int? ServerVersionNum,bool? HasActiveEventTriggers);
    private static readonly ObjectKey TypeDefaultsKey=new(ObjectKind.Permission,"(engine)","PostgreSQL default type privileges");
    private sealed record SchemaDef(string Kind);
    private static string Q(string value) => "\"" + value.Replace("\"","\"\"") + "\"";
    private static string Name(ObjectKey key) => Q(key.Schema)+"."+Q(key.Name);
    private static string Parent(ObjectKey key) => Q(key.Schema)+"."+Q(key.Parent??throw new InvalidOperationException("Parent required"));
    private static T Parse<T>(string text) => JsonSerializer.Deserialize<T>(text,ModelJson.Options) ?? throw new InvalidOperationException("Invalid catalog definition");
    private static string SecretConnection(Endpoint endpoint)
    {
        if(endpoint.Engine!=Engine.PostgreSql) throw new PlanBlockedException("cross_engine","PostgreSQL adapter received non-PostgreSQL endpoint");
        NpgsqlConnectionStringBuilder b;
        try { b=new(endpoint.GetConnectionString()); }
        catch(ArgumentException) { throw new PlanBlockedException("invalid_connection","Invalid PostgreSQL connection options"); }
        if(string.IsNullOrWhiteSpace(b.Host)||string.IsNullOrWhiteSpace(b.Database)) throw new PlanBlockedException("explicit_database_required","Explicit host and database required");
        var local=endpoint.AllowInsecureLocalLab && b.Host=="127.0.0.1" && b.Database=="dbcmp";
        if(endpoint.AllowInsecureLocalLab&&!local) throw new PlanBlockedException("invalid_lab_endpoint","Insecure lab exception requires loopback and dbcmp");
        if(!local && b.SslMode!=SslMode.VerifyFull) throw new PlanBlockedException("tls_required","PostgreSQL TLS VerifyFull is required");
        return b.ConnectionString;
    }
    private static async Task<CatalogSnapshot> Catalog(string conn,CancellationToken token)
    {
        await using var db=new NpgsqlConnection(conn);
        await db.OpenAsync(token);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var c=db.CreateCommand()) {c.Transaction=tx;c.CommandText="SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;";await c.ExecuteNonQueryAsync(token);}
        var result=await CatalogInTransaction(db,tx,token);await tx.CommitAsync(token);return result;
    }
    public static Task<CatalogSnapshot> CatalogInTransaction(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
        =>CatalogInTransactionCore(db,tx,token,null);
    // Observation-only qualification; no plan admission or execution. Normal callers keep existing behavior.
    internal static Task<CatalogSnapshot> ObserveDateCreateCatalog(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token)
        =>CatalogInTransactionCore(db,tx,token,null,observeDateCreate:true);
    private static async Task<CatalogSnapshot> CatalogInTransactionCore(NpgsqlConnection db,NpgsqlTransaction tx,CancellationToken token,PostgreSqlAddDefaultCatalogWitness.Capture? addDefaultWitness,bool observeDateCreate=false,RemoveDefaultObservation? fillDefault=null,ReadOnlyCatalogJournal.Capture? catalogJournal=null)
    {
        var objects=new Dictionary<string,CatalogObject>(StringComparer.Ordinal);
        var relationKeys=new Dictionary<long,ObjectKey>();
        var columnKeys=new Dictionary<(long,int),ObjectKey>();
        var constraints=new Dictionary<long,ObjectKey>();
        var indexKeys=new Dictionary<long,ObjectKey>();
        var constraintIndexes=new Dictionary<long,ObjectKey>();
        var procKeys=new Dictionary<long,ObjectKey>();
        var typeKeys=new Dictionary<long,ObjectKey>();
        var defaultKeys=new Dictionary<long,ObjectKey>();
        async Task Query(string sql,Action<NpgsqlDataReader> row)
        {
            if(addDefaultWitness is not null)await addDefaultWitness.Observe(db,tx,sql,token);
            if(catalogJournal is not null)await catalogJournal.Observe(db,tx,sql,token);
            await using var c=db.CreateCommand();c.Transaction=tx;c.CommandTimeout=45;c.CommandText=sql;
            if (fillDefault is not null && PostgreSqlAddDefaultCatalogWitness.RawQuery(sql).Index >= 0)
            {
                // Both native DEFAULT projections retain every row and every predicate.
                // Only the already verified constant in this same snapshot has no Var.
                c.CommandText = sql.Replace("pg_get_expr(ad.adbin,ad.adrelid,true)",
                    "pg_get_expr(ad.adbin,CASE WHEN ad.oid::bigint=@fillOid AND ad.adrelid::bigint=@fillTable AND ad.adnum=@fillPosition THEN 0::oid ELSE ad.adrelid END,true)",
                    StringComparison.Ordinal);
                c.Parameters.AddWithValue("fillOid", fillDefault.DefaultOid!.Value);
                c.Parameters.AddWithValue("fillTable", fillDefault.Historical.RelationOid);
                c.Parameters.AddWithValue("fillPosition", fillDefault.Historical.AttributeNumber);
            }
            await using var r=await c.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token)) row(r);
        }

        string? S(NpgsqlDataReader r,int i)=>r.IsDBNull(i)?null:r.GetString(i);
        ObjectKey Schema(string name)=>new(ObjectKind.Schema,name,name);
        void Add(ObjectKey key,object definition,bool supported,string? reason,params string[] deps)
        {
            if(!objects.TryAdd(key.Id,new(key,ModelJson.Serialize(definition),supported,supported?null:reason,deps.ToImmutableArray())))
                throw new PlanBlockedException("ambiguous_catalog","Duplicate catalog identity");
        }
        void Link(ObjectKey key,ObjectKey dependency)
        {
            if(key.Id==dependency.Id||!objects.TryGetValue(key.Id,out var o))return;
            objects[key.Id]=o with {Dependencies=o.Dependencies.Add(dependency.Id)};
        }
        void Unsupported(ObjectKey key,string reason)
        {
            if(objects.TryGetValue(key.Id,out var o)) objects[key.Id]=o with {Supported=false,UnsupportedReason=reason};
        }
        void Permission(ObjectKey parent,string owner,string? acl)
        {
            var key=new ObjectKey(ObjectKind.Permission,parent.Schema,parent.Kind+":"+parent.Name,parent.Parent);
            Add(key,new PermissionDef(parent.Kind.ToString(),owner,acl),false,"Permission/owner comparison is inventory only",parent.Id);
        }
        await Query("""
SELECT n.nspname,pg_get_userbyid(n.nspowner),n.nspacl::text
FROM pg_namespace n WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
ORDER BY n.nspname
""",r=>{
            var key=Schema(r.GetString(0));Add(key,new SchemaDef("schema"),true,null);
            Permission(key,r.GetString(1),S(r,2));
        });
        await Query("""
SELECT c.oid::bigint,n.nspname,c.relname,c.relkind::text,c.relpersistence::text,c.relispartition,c.relrowsecurity,c.relforcerowsecurity,c.reloptions::text,
 CASE WHEN c.relkind='p' THEN pg_get_partkeydef(c.oid) END,
 CASE WHEN c.relispartition THEN pg_get_expr(c.relpartbound,c.oid,true) END,
 CASE WHEN c.relkind IN ('v','m') THEN pg_get_viewdef(c.oid,true) END,
 pg_get_userbyid(c.relowner),c.relacl::text,am.amname,ts.spcname,c.relreplident::text,
 EXISTS(SELECT 1 FROM pg_inherits inh WHERE inh.inhrelid=c.oid OR inh.inhparent=c.oid)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace LEFT JOIN pg_am am ON am.oid=c.relam LEFT JOIN pg_tablespace ts ON ts.oid=c.reltablespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
AND c.relkind IN ('r','p','f','v','m')
ORDER BY n.nspname,c.relname
""",r=>{
            var kind=r.GetString(3);var key=new ObjectKey(kind is "v" or "m"?ObjectKind.View:ObjectKind.Table,r.GetString(1),r.GetString(2));
            relationKeys.Add(r.GetInt64(0),key);
            if(key.Kind==ObjectKind.Table)
            {
                var def=new TableDef(kind,r.GetString(4),r.GetBoolean(5),r.GetBoolean(6),r.GetBoolean(7),S(r,8),S(r,9),S(r,10),S(r,14),S(r,15),r.GetString(16),r.GetBoolean(17));
                Add(key,def,kind=="r"&&def.Persistence=="p"&&!def.Partition&&!def.Rls&&!def.ForceRls&&def.Options is null&&def.AccessMethod=="heap"&&def.Tablespace is null&&def.ReplicaIdentity=="d"&&!def.Inheritance,
                    "Partitioned/foreign/temporary/RLS/inheritance/tablespace/replication/special table unsupported",Schema(key.Schema).Id);
            }
            else
            {
                var def=new ViewDef(S(r,11)??"",S(r,8),kind);
                Add(key,def,kind=="v"&&def.Options is null&&!string.IsNullOrWhiteSpace(def.Sql),
                    "Materialized/special view unsupported",Schema(key.Schema).Id);
            }
            Permission(key,r.GetString(12),S(r,13));
        });
        await Query("""
SELECT s.seqrelid::bigint,n.nspname,c.relname,format_type(s.seqtypid,NULL),s.seqstart,s.seqincrement,s.seqmin,s.seqmax,s.seqcache,s.seqcycle,
 EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=c.oid AND d.refclassid='pg_class'::regclass AND d.refobjsubid>0 AND d.deptype IN ('a','i')),
 pg_get_userbyid(c.relowner),c.relacl::text
FROM pg_sequence s JOIN pg_class c ON c.oid=s.seqrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
ORDER BY n.nspname,c.relname
""",r=>{
            var k=new ObjectKey(ObjectKind.Sequence,r.GetString(1),r.GetString(2));relationKeys.Add(r.GetInt64(0),k);
            var d=new SequenceDef(r.GetString(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetInt64(7),r.GetInt64(8),r.GetBoolean(9),r.GetBoolean(10));
            Add(k,d,!d.Owned,"Owned/identity sequence unsupported; sequence current value is data, not DDL",Schema(k.Schema).Id);Permission(k,r.GetString(11),S(r,12));
        });
        RoutineEnvironment? routineEnvironment=null;
        await Query("SELECT current_setting('server_version_num')::int,current_setting('server_encoding'),current_setting('max_identifier_length')::int,EXISTS(SELECT 1 FROM pg_default_acl WHERE defaclobjtype='f'),EXISTS(SELECT 1 FROM pg_event_trigger WHERE evtenabled <> 'D'),current_setting('standard_conforming_strings')='on'",r=>
        {
            routineEnvironment=new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5));
            Add(RoutineEnvironmentKey,routineEnvironment,false,"Routine creation privileges/engine metadata inventory-only");
        });
        // pg_proc.prosqlbody was introduced in PG14; reference it only within
        // the PG17 catalogue profile proved by this feature.
        var routineMetadata=RoutineEnvironmentSafe(routineEnvironment)?RoutineMetadataSql:"false";
        await Query("""
SELECT p.oid::bigint,n.nspname,p.proname,pg_get_function_identity_arguments(p.oid),p.prokind::text,
 CASE WHEN p.prokind<>'a' THEN pg_get_functiondef(p.oid) ELSE pg_get_function_arguments(p.oid) END,
 pg_get_userbyid(p.proowner),p.proacl::text,oidvectortypes(p.proargtypes),
"""+routineMetadata+"""
 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace JOIN pg_language l ON l.oid=p.prolang
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
ORDER BY n.nspname,p.proname,pg_get_function_identity_arguments(p.oid)
""",r=>{
            var k=new ObjectKey(r.GetString(4)=="p"?ObjectKind.Procedure:ObjectKind.Function,r.GetString(1),r.GetString(2),r.GetString(3));
            var definition=new RoutineDef(r.GetString(4),S(r,5),r.GetString(6),S(r,7),r.GetString(8),r.GetBoolean(9));
            procKeys.Add(r.GetInt64(0),k);
            Add(k,definition,RoutineFits(k,definition,routineEnvironment),"Only source-only parsed SQL-standard scalar functions with verified signatures and dependencies can be exported",Schema(k.Schema).Id);
        });
        if(RoutineEnvironmentSafe(routineEnvironment))
        {
            await Query("""
SELECT d.objid::bigint,d.refclassid::regclass::text,d.refobjid::bigint,d.objsubid,d.refobjsubid,d.deptype::text,
 d.refclassid='pg_namespace'::regclass AND d.refobjid=p.pronamespace
FROM pg_depend d JOIN pg_proc p ON d.classid='pg_proc'::regclass AND d.objid=p.oid
JOIN pg_namespace n ON n.oid=p.pronamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
ORDER BY d.objid,d.refclassid,d.refobjid,d.refobjsubid
""",r=>{
                if(!procKeys.TryGetValue(r.GetInt64(0),out var routine)||!objects[routine.Id].Supported)return;
                if(r.GetInt32(3)!=0||r.GetInt32(4)!=0||r.GetString(5)!="n")
                {Unsupported(routine,"Unproven routine object dependency");return;}
                if(r.GetBoolean(6))return;
                if(r.GetString(1)=="pg_proc"&&procKeys.TryGetValue(r.GetInt64(2),out var dependency)&&dependency.Id!=routine.Id)
                    Link(routine,dependency);
                else Unsupported(routine,"Unproven routine dependency (relations, custom types/operators, extensions or dynamic references are outside the verified subset)");
            });
        }
        // pg_default_acl can alter privileges at CREATE TYPE time. A manual
        // script may be applied by a different principal; any custom type
        // defaults are conservatively out of scope (global or per-schema).
        TypeDefaultsDef? typeEnvironment=null;
        await Query("SELECT EXISTS(SELECT 1 FROM pg_default_acl WHERE defaclobjtype='T'), current_setting('server_encoding'), current_setting('max_identifier_length')::int,current_setting('server_version_num')::int,EXISTS(SELECT 1 FROM pg_event_trigger WHERE evtenabled <> 'D')",r=>
        {
            typeEnvironment=new(r.GetBoolean(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetBoolean(4));
            Add(TypeDefaultsKey,typeEnvironment,false,"Default type privileges/encoding are inventory-only");
        });
        // Optional PG17 evidence for the narrow automatic enum class. Do not
        // demand elevated access or read authid/password or config contents;
        // absent catalogue permissions mean manual export only.
        var ownerRoles=new List<EnumOwnerRole>();var inboundEnums=new List<EnumInboundName>();
        bool roleEvidence=false,inboundEvidence=false;
        if(typeEnvironment?.ServerVersionNum is >=170000 and <180000)
        {
            await Query("""
SELECT has_table_privilege('pg_catalog.pg_roles','SELECT') AND has_table_privilege('pg_catalog.pg_auth_members','SELECT') AND
       has_column_privilege('pg_catalog.pg_db_role_setting','setrole','SELECT') AND has_column_privilege('pg_catalog.pg_db_role_setting','setdatabase','SELECT') AND has_table_privilege('pg_catalog.pg_database','SELECT'),
       has_table_privilege('pg_catalog.pg_type','SELECT') AND has_table_privilege('pg_catalog.pg_namespace','SELECT') AND
       has_table_privilege('pg_catalog.pg_depend','SELECT') AND has_table_privilege('pg_catalog.pg_enum','SELECT')
""",r=>{roleEvidence=r.GetBoolean(0);inboundEvidence=r.GetBoolean(1);});
            if(roleEvidence)await Query("""
SELECT r.rolname,r.rolcanlogin,r.rolinherit,r.rolsuper,r.rolcreaterole,r.rolcreatedb,r.rolreplication,r.rolbypassrls,r.rolconnlimit,r.rolvaliduntil IS NULL,
 EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.member=r.oid OR m.roleid=r.oid OR m.grantor=r.oid),
 (COALESCE(cardinality(r.rolconfig)>0,false) OR EXISTS(SELECT 1 FROM pg_db_role_setting s WHERE s.setrole=r.oid OR (s.setrole=0 AND (s.setdatabase=0 OR s.setdatabase=(SELECT d.oid FROM pg_database d WHERE d.datname=current_database()))))),
 EXISTS(SELECT 1 FROM pg_database d WHERE d.datdba=r.oid)
FROM pg_roles r WHERE r.rolname !~ '^pg_'
""",r=>ownerRoles.Add(new(r.GetString(0),r.GetBoolean(1),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),r.GetBoolean(6),r.GetBoolean(7),r.GetInt32(8),r.GetBoolean(9),r.GetBoolean(10),r.GetBoolean(11),r.GetBoolean(12))));
            if(inboundEvidence)await Query("""
SELECT n.nspname,t.typname,ar.typname,
 ar.oid IS NOT NULL AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_type'::regclass AND d.refobjid IN (t.oid,ar.oid)
 AND NOT (d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i'))
 AND NOT EXISTS(SELECT 1 FROM pg_enum e JOIN pg_depend d ON d.refclassid='pg_enum'::regclass AND d.refobjid=e.oid WHERE e.enumtypid=t.oid)
FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace LEFT JOIN pg_type ar ON ar.oid=t.typarray
WHERE t.typtype='e' AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
""",r=>inboundEnums.Add(new(r.GetString(0),r.GetString(1),S(r,2),r.GetBoolean(3))));
        }
        Add(EnumOwnerRolesKey,new EnumOwnerRoleDef(roleEvidence,OrderRoles(ownerRoles)),false,"Non-secret role attributes and presence of memberships/config/DB ownership; inventory-only");
        Add(EnumInboundKey,new EnumInboundDef(inboundEvidence,OrderInbound(inboundEnums)),false,"Complete enum and implicit-array inbound catalog dependencies; inventory-only");
        // Optional PG17 proof for new empty schema creation. Observe only
        // booleans for role/default/search_path settings (never read or expose
        // config contents, passwords or private credentials).
        var schemaProofs=new List<EmptySchemaProof>();bool schemaObserved=false,standardSearchPath=false,noSchemaDefaults=false;
        if(typeEnvironment?.ServerVersionNum is >=170000 and <180000)
        {
            await Query("""
SELECT has_table_privilege('pg_catalog.pg_namespace','SELECT') AND has_table_privilege('pg_catalog.pg_depend','SELECT') AND
 has_table_privilege('pg_catalog.pg_description','SELECT') AND has_table_privilege('pg_catalog.pg_seclabel','SELECT') AND has_table_privilege('pg_catalog.pg_default_acl','SELECT') AND
 has_table_privilege('pg_catalog.pg_roles','SELECT') AND has_table_privilege('pg_catalog.pg_settings','SELECT') AND
 has_column_privilege('pg_catalog.pg_db_role_setting','setdatabase','SELECT') AND has_table_privilege('pg_catalog.pg_database','SELECT') AND
 has_table_privilege('pg_catalog.pg_class','SELECT') AND has_table_privilege('pg_catalog.pg_type','SELECT') AND has_table_privilege('pg_catalog.pg_proc','SELECT') AND
 has_table_privilege('pg_catalog.pg_operator','SELECT') AND has_table_privilege('pg_catalog.pg_collation','SELECT') AND has_table_privilege('pg_catalog.pg_conversion','SELECT') AND
 has_table_privilege('pg_catalog.pg_ts_config','SELECT') AND has_table_privilege('pg_catalog.pg_ts_dict','SELECT') AND has_table_privilege('pg_catalog.pg_ts_parser','SELECT') AND has_table_privilege('pg_catalog.pg_ts_template','SELECT') AND
 has_table_privilege('pg_catalog.pg_statistic_ext','SELECT') AND has_table_privilege('pg_catalog.pg_constraint','SELECT') AND has_table_privilege('pg_catalog.pg_opclass','SELECT') AND
 has_table_privilege('pg_catalog.pg_opfamily','SELECT') AND has_table_privilege('pg_catalog.pg_extension','SELECT')
""",r=>{schemaObserved=r.GetBoolean(0);});
            if(schemaObserved)
            {
                await Query("""
SELECT EXISTS(SELECT 1 FROM pg_settings WHERE name='search_path' AND replace(reset_val,' ','')='"$user",public')
 AND NOT EXISTS(SELECT 1 FROM pg_roles r WHERE COALESCE(cardinality(r.rolconfig)>0,false))
 AND NOT EXISTS(SELECT 1 FROM pg_db_role_setting s WHERE s.setdatabase=0 OR s.setdatabase=(SELECT d.oid FROM pg_database d WHERE d.datname=current_database())),
 NOT EXISTS(SELECT 1 FROM pg_default_acl a WHERE a.defaclobjtype='n')
""",r=>{standardSearchPath=r.GetBoolean(0);noSchemaDefaults=r.GetBoolean(1);});
                await Query("""
SELECT n.nspname,pg_get_userbyid(n.nspowner),
 n.nspacl IS NULL AND
 NOT EXISTS(SELECT 1 FROM pg_depend d WHERE (d.refclassid='pg_namespace'::regclass AND d.refobjid=n.oid) OR (d.classid='pg_namespace'::regclass AND d.objid=n.oid)) AND
 NOT EXISTS(SELECT 1 FROM pg_description d WHERE d.classoid='pg_namespace'::regclass AND d.objoid=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE d.classoid='pg_namespace'::regclass AND d.objoid=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_default_acl a WHERE a.defaclnamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_class c WHERE c.relnamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_type t WHERE t.typnamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_proc p WHERE p.pronamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_operator o WHERE o.oprnamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_collation c WHERE c.collnamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_conversion c WHERE c.connamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_ts_config c WHERE c.cfgnamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_ts_dict d WHERE d.dictnamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_ts_parser p WHERE p.prsnamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_ts_template t WHERE t.tmplnamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_statistic_ext s WHERE s.stxnamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_constraint c WHERE c.connamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_opclass c WHERE c.opcnamespace=n.oid) AND NOT EXISTS(SELECT 1 FROM pg_opfamily f WHERE f.opfnamespace=n.oid) AND
 NOT EXISTS(SELECT 1 FROM pg_extension e WHERE e.extnamespace=n.oid)
FROM pg_namespace n WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
""",r=>schemaProofs.Add(new(r.GetString(0),r.GetString(1),r.GetBoolean(2))));
            }
        }
        // Fingerprint optional schema evidence separately from object
        // definitions. Adding a routine/enum to a previously empty schema
        // legitimately removes the empty proof, not an unselected DDL delta.
        var schemaCoverage=new List<string>();
        if(schemaObserved&&standardSearchPath&&noSchemaDefaults)
        {
            schemaCoverage.Add(SchemaEnvironmentEvidence);
            foreach(var proof in schemaProofs.Where(p=>p.Independent==true&&!string.IsNullOrEmpty(p.Owner)))
                schemaCoverage.Add(EmptySchemaEvidence(Schema(proof.Name).Id));
        }
        // A visible enum owns an implicitly created array type. Observe the
        // complete user type namespace, including hidden array/composite/shell
        // names, to prove no collision or unintended rename during Apply.
        var namespaceNames=new List<TypeNamespaceName>();
        await Query("""
SELECT n.nspname,t.typname FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
""",r=>namespaceNames.Add(new(r.GetString(0),r.GetString(1))));
        Add(TypeNamespaceKey,new TypeNamespaceDef(OrderNamespace(namespaceNames)),false,"Complete user type namespace names (including implicit types) are inventory-only");
        await Query("""
SELECT t.oid::bigint,n.nspname,t.typname,t.typtype::text,format_type(t.typbasetype,t.typtypmod),
 (SELECT jsonb_agg(e.enumlabel ORDER BY e.enumsortorder)::text FROM pg_enum e WHERE e.enumtypid=t.oid),
 t.typnotnull,t.typdefault,pg_get_userbyid(t.typowner),t.typacl::text,
 EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=t.oid AND d.refclassid='pg_extension'::regclass AND d.deptype IN ('e','x')),
 EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=t.oid AND NOT (d.refclassid='pg_namespace'::regclass AND d.refobjid=t.typnamespace)),
 ar.typname,pg_get_userbyid(ar.typowner),ar.typacl::text,
 COALESCE(ar.typtype='b' AND ar.typisdefined AND ar.typelem=t.oid AND ar.typnamespace=t.typnamespace AND ar.typlen=-1 AND ar.typcategory='A' AND ar.typrelid=0 AND ar.typarray=0 AND NOT ar.typnotnull AND ar.typdefault IS NULL AND ar.typacl IS NULL AND ar.typowner=t.typowner
  AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refclassid='pg_type'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
  AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=ar.oid AND NOT (d.objsubid=0 AND d.refobjsubid=0 AND ((d.refclassid='pg_type'::regclass AND d.refobjid=t.oid AND d.deptype='i') OR (d.refclassid='pg_namespace'::regclass AND d.refobjid=t.typnamespace AND d.deptype='n')))),false)
FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace LEFT JOIN pg_type ar ON ar.oid=t.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
AND t.typtype IN ('e','d','r','m','c','b') AND (t.typrelid=0 OR EXISTS(SELECT 1 FROM pg_class c WHERE c.oid=t.typrelid AND c.relkind='c'))
AND NOT (t.typelem<>0 AND t.typlen=-1)
ORDER BY n.nspname,t.typname
""",r=>{
            var k=new ObjectKey(ObjectKind.Type,r.GetString(1),r.GetString(2)); typeKeys.Add(r.GetInt64(0),k);
            var d=new TypeDef(r.GetString(3),S(r,4),S(r,5),r.GetBoolean(6),S(r,7),r.GetString(8),S(r,9),r.GetBoolean(10),r.GetBoolean(11),S(r,12),S(r,13),S(r,14),r.GetBoolean(15));
            var support=typeEnvironment is not null&&EnumFits(d,k,typeEnvironment);
            Add(k,d,support,"Only standalone ordinary enum creation without explicit ACL, extension/other dependencies or custom default type privileges and with verified UTF8 identifier capacity is supported",Schema(k.Schema).Id);
        });
        await Query("""
SELECT a.attrelid::bigint,a.attnum::int,a.attname,format_type(a.atttypid,a.atttypmod),tn.nspname,a.attnotnull,
 pg_get_expr(ad.adbin,ad.adrelid,true),a.attidentity::text,a.attgenerated::text,
 CASE WHEN a.attcollation<>t.typcollation THEN cn.nspname END,CASE WHEN a.attcollation<>t.typcollation THEN co.collname END,
 EXISTS(SELECT 1 FROM pg_depend d JOIN pg_class sq ON sq.oid=d.refobjid AND sq.relkind='S' WHERE d.classid='pg_attrdef'::regclass AND d.objid=ad.oid AND d.refclassid='pg_class'::regclass AND EXISTS(SELECT 1 FROM pg_depend own WHERE own.classid='pg_class'::regclass AND own.objid=sq.oid AND own.refclassid='pg_class'::regclass AND own.refobjsubid>0 AND own.deptype IN ('a','i'))),
 ad.oid::bigint,a.atttypid::bigint,a.attstorage::text,t.typstorage::text,a.attcompression::text,a.attstattarget,NULLIF(ARRAY(SELECT opt FROM unnest(a.attoptions) AS opt WHERE split_part(opt,'=',1)<>'pg_attver' ORDER BY opt)::text,'{}'),a.attislocal,a.attinhcount,a.attacl::text,pg_get_userbyid(c.relowner)
FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
JOIN pg_type t ON t.oid=a.atttypid JOIN pg_namespace tn ON tn.oid=t.typnamespace
LEFT JOIN pg_attrdef ad ON ad.adrelid=a.attrelid AND ad.adnum=a.attnum
LEFT JOIN pg_collation co ON co.oid=a.attcollation LEFT JOIN pg_namespace cn ON cn.oid=co.collnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)' AND c.relkind IN ('r','p','f','v','m')
AND a.attnum>0 AND NOT a.attisdropped ORDER BY a.attrelid,a.attnum
""",r=>{
            var oid=r.GetInt64(0);if(!relationKeys.TryGetValue(oid,out var parent))return;
            var k=new ObjectKey(ObjectKind.Column,parent.Schema,r.GetString(2),parent.Name);
            var d=new ColumnDef(r.GetInt32(1),r.GetString(3),r.GetString(4),r.GetBoolean(5),S(r,6),r.GetString(7),r.GetString(8),S(r,9),S(r,10),r.GetBoolean(11),r.GetString(14),r.GetString(15),r.GetString(16),r.IsDBNull(17)?-1:r.GetInt32(17),S(r,18),r.GetBoolean(19),r.GetInt32(20));
            columnKeys.Add((oid,d.Position),k);
            var enumType=typeKeys.TryGetValue(r.GetInt64(13),out var enumKey)&&objects[enumKey.Id].Supported&&enumKey.Kind==ObjectKind.Type&&
                EnumLabels(Parse<TypeDef>(objects[enumKey.Id].Definition)) is not null&&d.TypeSchema==enumKey.Schema&&d.Default is null&&S(r,21) is null;
            // Do not guess a type reference from text; use the actual catalog
            // identity and fully quote both identifiers for direct enum types.
            if(enumType)d=d with {Type=Name(enumKey!)};
            var support=parent.Kind==ObjectKind.Table&&objects[parent.Id].Supported&&(d.TypeSchema=="pg_catalog"||enumType)&&d.Identity==""&&d.Generated==""&&d.Collation is null&&!d.OwnedSequence&&d.Storage==d.TypeStorage&&d.Compression==""&&d.StatisticsTarget==-1&&d.Options is null&&d.IsLocal&&d.InheritanceCount==0;
            Add(k,d,support,support?null:"View output/identity/generated/unproven custom type or enum default/ACL/collation/owned sequence/storage/inherited column inventory-only",parent.Id);
            if(S(r,21) is { } acl)Permission(k,r.GetString(22),acl);
            if(!r.IsDBNull(12))defaultKeys.Add(r.GetInt64(12),k);
            if(typeKeys.TryGetValue(r.GetInt64(13),out var t))Link(k,t);
        });
        var fkReferences=new List<(ObjectKey Key,long Referenced,long Index)>();
        await Query("""
SELECT c.oid::bigint,c.conrelid::bigint,c.conname,c.contype::text,pg_get_constraintdef(c.oid,true),c.convalidated,c.confrelid::bigint,c.conindid::bigint,
 CASE WHEN c.contype='f' THEN COALESCE((SELECT string_agg(CASE WHEN g.tgisinternal THEN g.tgenabled::text ELSE '?' END, '' ORDER BY g.tgfoid,g.tgtype,g.tgenabled) FROM pg_trigger g WHERE g.tgconstraint=c.oid),'unobserved') END
FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
ORDER BY c.conrelid,c.conname
""",r=>{
            if(!relationKeys.TryGetValue(r.GetInt64(1),out var parent))return;
            var k=new ObjectKey(ObjectKind.Constraint,parent.Schema,r.GetString(2),parent.Name);var d=new ConstraintDef(r.GetString(3),r.GetString(4),r.GetBoolean(5),S(r,8));
            constraints.Add(r.GetInt64(0),k);
            // Disabled or missing internal RI is a relevant observed delta,
            // not equality with an enforcing FK. The generic manual create
            // cannot recreate non-origin trigger modes, so inventory only.
            var riEnabled=d.Type!="f"||d.RiTriggers=="OOOO";
            Add(k,d,objects[parent.Id].Supported && d.Valid && riEnabled && d.Type is "p" or "u" or "f" or "c",
                riEnabled?"Unsupported/nonvalidated constraint":"Foreign key internal RI triggers absent, disabled or nonstandard; inventory-only",parent.Id);
            if(d.Type=="f")fkReferences.Add((k,r.GetInt64(6),r.GetInt64(7)));
            else if(r.GetInt64(7)>0)constraintIndexes[r.GetInt64(7)]=k;
        });
        // A narrow PostgreSQL 17 CHECK proof. Non-pinned dependencies must
        // point only to the same table/column. Deparse under pg_catalog and
        // accept only the literal int4 >= grammar, never replay arbitrary SQL.
        var checkCoverage=new List<string>();bool checkObserved=false;
        if(typeEnvironment?.ServerVersionNum is >=170000 and <180000)
        {
            await Query("""
SELECT has_table_privilege('pg_catalog.pg_constraint','SELECT') AND has_table_privilege('pg_catalog.pg_class','SELECT') AND
 has_table_privilege('pg_catalog.pg_namespace','SELECT') AND has_table_privilege('pg_catalog.pg_attribute','SELECT') AND
 has_table_privilege('pg_catalog.pg_depend','SELECT') AND has_table_privilege('pg_catalog.pg_inherits','SELECT') AND
 has_table_privilege('pg_catalog.pg_description','SELECT') AND has_table_privilege('pg_catalog.pg_seclabel','SELECT') AND
 has_table_privilege('pg_catalog.pg_trigger','SELECT') AND has_table_privilege('pg_catalog.pg_policy','SELECT') AND
 has_table_privilege('pg_catalog.pg_index','SELECT') AND has_table_privilege('pg_catalog.pg_rewrite','SELECT') AND has_table_privilege('pg_catalog.pg_operator','SELECT') AND
 has_table_privilege('pg_catalog.pg_publication','SELECT') AND NOT EXISTS(SELECT 1 FROM pg_publication)
""",r=>checkObserved=r.GetBoolean(0));
            if(checkObserved)
            {
                checkCoverage.Add(CheckEnvironmentEvidence);
                await Query("""
SELECT t.oid::bigint FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r' AND t.relpersistence='p'
AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
AND NOT EXISTS(SELECT 1 FROM pg_inherits i WHERE i.inhrelid=t.oid OR i.inhparent=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index i WHERE i.indrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_constraint c WHERE (c.conrelid=t.oid AND c.contype<>'c') OR c.confrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0 AND (a.attisdropped OR a.attacl IS NOT NULL))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_class'::regclass AND d.objoid=t.oid)
 OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid))

AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass
 AND ((d.classid='pg_class'::regclass AND d.objid=t.oid) OR (d.classid='pg_namespace'::regclass AND d.objid=n.oid)))
""",r=>{if(relationKeys.TryGetValue(r.GetInt64(0),out var tableKey))checkCoverage.Add(CheckTableEvidence(tableKey));});
                await Query("""
SELECT c.oid::bigint,a.attname,quote_ident(a.attname),pg_get_expr(c.conbin,c.conrelid,true),pg_get_constraintdef(c.oid,true)
FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=c.conkey[1]
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
AND c.contype='c' AND c.convalidated AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0
AND NOT c.connoinherit AND NOT c.condeferrable AND NOT c.condeferred AND c.connamespace=t.relnamespace
AND cardinality(c.conkey)=1 AND a.attnum>0 AND NOT a.attisdropped AND a.atttypid='int4'::regtype AND a.atttypmod=-1
-- Require the actual pinned operator and precisely two primitive nodes.
-- A pretty-printed expression alone can hide coercions.
AND EXISTS(SELECT 1 FROM pg_operator o WHERE o.oid='pg_catalog.>=(integer,integer)'::regoperator
 AND strpos(c.conbin::text,'{OPEXPR :opno '||o.oid||' :opfuncid '||o.oprcode::oid||' :opresulttype 16 ')=1)
AND length(c.conbin::text)-length(replace(c.conbin::text,'{',''))=3
AND strpos(c.conbin::text,'{VAR :varno 1 :varattno '||a.attnum||' :vartype 23 :vartypmod -1 :varcollid 0 ' )>0
AND strpos(c.conbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ' )>0
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_constraint'::regclass AND d.refobjid=c.oid)
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_constraint'::regclass AND d.objid=c.oid
 AND NOT (d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid IN (0,a.attnum) AND d.deptype IN ('a','n')))
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE d.classoid='pg_constraint'::regclass AND d.objoid=c.oid)
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE d.classoid='pg_constraint'::regclass AND d.objoid=c.oid)
""",r=>{if(constraints.TryGetValue(r.GetInt64(0),out var key)&&CheckEvidence(key,r.GetString(1),r.GetString(2),S(r,3),r.GetString(4)) is { } proof)checkCoverage.Add(proof);});
                // The additional native comparisons use a separate observer and
                // stay off until the exact native + product gate is completed.
                // No new proof/coverage is introduced while the gate is closed.
                if(AdditionalCheckComparisonsValidated)
                {
                    bool comparisonVisible=false;
                    await Query("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_language','SELECT')",r=>comparisonVisible=r.GetBoolean(0));
                    if(comparisonVisible)
                    {
                        if(catalogJournal is not null)await catalogJournal.Observe(db,tx,PostgreSqlCheckComparisonObservation.CatalogObservationSql,token);
                        var observations=await PostgreSqlCheckComparisonObservation.ObserveCatalog(db,tx,token);
                        foreach(var group in observations.GroupBy(o=>new ObjectKey(ObjectKind.Constraint,o.Schema,o.Constraint,o.Table)))
                        {
                            var key=group.Key;
                            if(group.Count()==1&&objects.ContainsKey(key.Id)&&AdditionalCheckEvidence(key,group.Single()) is { } proof)checkCoverage.Add(proof);
                        }
                    }
                }
                // Strict < and > require their own independently validated gate.
                if(StrictCheckComparisonsValidated)
                {
                    bool comparisonVisible=false;
                    await Query("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_language','SELECT')",r=>comparisonVisible=r.GetBoolean(0));
                    if(comparisonVisible)
                    {
                        if(catalogJournal is not null)await catalogJournal.Observe(db,tx,PostgreSqlStrictCheckComparisonObservation.CatalogObservationSql,token);
                        var observations=await PostgreSqlStrictCheckComparisonObservation.ObserveCatalog(db,tx,token);
                        foreach(var group in observations.GroupBy(o=>new ObjectKey(ObjectKind.Constraint,o.Schema,o.Constraint,o.Table)))
                        {
                            var key=group.Key;
                            if(group.Count()==1&&objects.ContainsKey(key.Id)&&StrictCheckEvidence(key,group.Single()) is { } proof)checkCoverage.Add(proof);
                        }
                    }
                }
                // The signed/inequality observer emits new proof bytes only
                // after its independent ordinary native + product validation.
                if(SignedCheckComparisonsValidated)
                {
                    bool comparisonVisible=false;
                    await Query("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_language','SELECT')",r=>comparisonVisible=r.GetBoolean(0));
                    if(comparisonVisible)
                    {
                        if(catalogJournal is not null)await catalogJournal.Observe(db,tx,PostgreSqlSignedCheckComparisonObservation.CatalogObservationSql,token);
                        var observations=await PostgreSqlSignedCheckComparisonObservation.ObserveCatalog(db,tx,token);
                        foreach(var group in observations.GroupBy(o=>new ObjectKey(ObjectKind.Constraint,o.Schema,o.Constraint,o.Table)))
                        {
                            var key=group.Key;
                            if(group.Count()==1&&objects.ContainsKey(key.Id)&&SignedCheckEvidence(key,group.Single()) is { } proof)checkCoverage.Add(proof);
                        }
                    }
                }
                if(RangeCheckComparisonsValidated)
                {
                    bool comparisonVisible=false;
                    await Query("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_language','SELECT')",r=>comparisonVisible=r.GetBoolean(0));
                    if(comparisonVisible)
                        await Query("""
SELECT c.oid::bigint,a.attname,pg_get_expr(c.conbin,t.oid,true),pg_get_constraintdef(c.oid,true)
FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid
JOIN pg_namespace s ON s.oid=t.relnamespace AND s.oid=c.connamespace
JOIN pg_attribute a ON a.attrelid=t.oid AND c.conkey=ARRAY[a.attnum]
CROSS JOIN LATERAL (SELECT c.conbin::text AS tree,
 '{VAR :varno 1 :varattno '||a.attnum||' :vartype 23 :vartypmod -1 :varcollid 0 ' AS v,
 '{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ' AS k) x
WHERE s.nspname NOT IN ('pg_catalog','information_schema') AND s.nspname !~ '^pg_'
 AND current_setting('server_version_num')::int=170012
 AND current_setting('search_path')='pg_catalog' AND t.relkind='r' AND t.relpersistence='p'
 AND c.contype='c' AND c.convalidated AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0
 AND NOT c.connoinherit AND NOT c.condeferrable AND NOT c.condeferred
 AND a.attnum>0 AND NOT a.attisdropped AND a.atttypid=23 AND a.atttypmod=-1
 AND quote_ident(a.attname)=a.attname::text
 AND NOT EXISTS (SELECT FROM pg_depend WHERE refclassid='pg_constraint'::regclass AND refobjid=c.oid)
 AND (SELECT count(*)=2 AND count(DISTINCT deptype)=2 AND
      bool_and(objsubid=0 AND refclassid='pg_class'::regclass AND refobjid=t.oid
               AND refobjsubid=a.attnum AND deptype IN ('a','n'))
      FROM pg_depend WHERE classid='pg_constraint'::regclass AND objid=c.oid)
 AND NOT EXISTS (SELECT FROM pg_description WHERE classoid='pg_constraint'::regclass AND objoid=c.oid)
 AND NOT EXISTS (SELECT FROM pg_seclabel WHERE classoid='pg_constraint'::regclass AND objoid=c.oid)
 AND length(tree)-length(replace(tree,'{',''))=7
 AND tree LIKE ('{BOOLEXPR :boolop and :args ({OPEXPR :opno '||
   'pg_catalog.>=(integer,integer)'::regoperator::oid||' :opfuncid '||
   'pg_catalog.int4ge(integer,integer)'::regprocedure::oid||' :opresulttype 16 :opretset false %:args ('||
   v||'%} '||k||'%}) :location %} {OPEXPR :opno '||
   'pg_catalog.<=(integer,integer)'::regoperator::oid||' :opfuncid '||
   'pg_catalog.int4le(integer,integer)'::regprocedure::oid||' :opresulttype 16 :opretset false %:args ('||
   v||'%} '||k||'%}) :location %}) :location %}')
""",r=>{if(constraints.TryGetValue(r.GetInt64(0),out var key)&&RangeCheckEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3)) is { } proof)checkCoverage.Add(proof);});
                }
            }
        }
        // A separate proof for a primitive int4 DEFAULT on an existing
        // column. Require the actual CONST parse node and direct ownership
        // dependency, not just a pretty-printed literal that may hide a cast.
        bool defaultObserved=false;
        if(checkObserved)
        {
            await Query("SELECT has_table_privilege('pg_catalog.pg_attrdef','SELECT') AND has_table_privilege('pg_catalog.pg_type','SELECT')",r=>defaultObserved=r.GetBoolean(0));
            if(defaultObserved)
            {
                checkCoverage.Add(DefaultEnvironmentEvidence);
                // Observe both present and absent defaults on an independent
                // column. Refuse inbound dependents of the column, table or
                // its implicit composite/array type. The only allowed
                // dependencies are the row type, its implicit array and the
                // table's own defaults (if present). Local CHECKs are
                // admitted only into this base observation so that adding
                // a CHECK does not remove unrelated coverage evidence; the
                // DEFAULT planner independently refuses every constraint and
                // every other column default.
                // Index creation also consumes this context for smallint and bigint.
                // Literal DEFAULT execution still requires the separate int4 proof.
                await Query("""
SELECT a.attrelid::bigint,a.attnum::int
FROM pg_attribute a JOIN pg_class t ON t.oid=a.attrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r'
AND a.attnum>0 AND NOT a.attisdropped AND a.atttypid IN ('int2'::regtype,'int4'::regtype,'int8'::regtype) AND a.atttypmod=-1 AND a.attidentity='' AND a.attgenerated='' AND a.attacl IS NULL
AND rt.typtype='c' AND rt.typrelid=t.oid AND ar.typelem=rt.oid AND ar.typnamespace=rt.typnamespace
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0
 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0
 AND d.refclassid='pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_class'::regclass AND d.refobjid=t.oid
 AND NOT (d.objsubid=0 AND ((d.classid='pg_type'::regclass AND d.objid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
  OR (d.classid='pg_attrdef'::regclass AND d.deptype='a' AND EXISTS(SELECT 1 FROM pg_attrdef own WHERE own.oid=d.objid AND own.adrelid=t.oid AND own.adnum=d.refobjsubid))
  OR (d.classid='pg_constraint'::regclass AND d.deptype IN ('a','n') AND EXISTS(SELECT 1 FROM pg_constraint k WHERE k.oid=d.objid AND k.contype='c' AND k.conrelid=t.oid)))))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_type'::regclass AND d.refobjid IN (rt.oid,ar.oid)
 AND NOT (d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i'))
""",r=>{if(columnKeys.TryGetValue((r.GetInt64(0),r.GetInt32(1)),out var key))checkCoverage.Add(IndependentDefaultColumnEvidence(key));});
                await Query("""
SELECT ad.adrelid::bigint,ad.adnum::int,pg_get_expr(ad.adbin,ad.adrelid,true)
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
""",r=>{if(columnKeys.TryGetValue((r.GetInt64(0),r.GetInt32(1)),out var key)&&DefaultEvidence(key,S(r,2)) is { } proof)checkCoverage.Add(proof);});
                // Additional date expression proof is entirely separate from
                // the established int4 inventory/coverage and closed pending
                // exact native and approved Apply validation.
                if(DateFunctionDefaultValidated||observeDateCreate)
                {
                    bool functionVisible=false,dateEnvironment=false;
                    await Query("SELECT has_table_privilege('pg_catalog.pg_proc','SELECT') AND has_table_privilege('pg_catalog.pg_language','SELECT')",r=>functionVisible=r.GetBoolean(0));
                    if(functionVisible)await Query(DateFunctionEnvironmentSql,r=>dateEnvironment=r.GetBoolean(0));
                    if(dateEnvironment)
                    {
                        checkCoverage.Add(DateFunctionDefaultEnvironmentEvidence);
                        await Query(DateColumnIdentitySql,r=>{if(columnKeys.TryGetValue((r.GetInt64(0),r.GetInt32(1)),out var key)&&DateDefaultIdentityEvidence(key,r.GetInt64(0),r.GetInt64(2),r.GetInt64(3),r.GetInt64(4),r.GetInt64(5),r.GetInt32(1),r.GetInt32(6),r.IsDBNull(7)?null:r.GetFieldValue<string[]>(7)) is { } proof)checkCoverage.Add(proof);});
                        await Query(DateFunctionDefaultObservationSql,r=>{if(columnKeys.TryGetValue((r.GetInt64(0),r.GetInt32(1)),out var key)&&DateFunctionDefaultEvidence(key,S(r,2)) is { } proof)checkCoverage.Add(proof);});
                    }
                }
            }
        }
        // Separate PostgreSQL 17 proof for automatic ordinary index creation;
        // manual index definitions remain unchanged on other versions.
        var indexProofs=new List<OrdinaryIndexProof>();var relationNames=new List<RelationNamespaceName>();
        bool indexProofObserved=false,defaultIndexTablespace=false;
        if(typeEnvironment?.ServerVersionNum is >=170000 and <180000)
        {
            await Query("""
SELECT has_table_privilege('pg_catalog.pg_index','SELECT') AND has_table_privilege('pg_catalog.pg_class','SELECT') AND
 has_table_privilege('pg_catalog.pg_namespace','SELECT') AND has_table_privilege('pg_catalog.pg_attribute','SELECT') AND
 has_table_privilege('pg_catalog.pg_opclass','SELECT') AND has_table_privilege('pg_catalog.pg_am','SELECT') AND
 has_table_privilege('pg_catalog.pg_depend','SELECT') AND has_table_privilege('pg_catalog.pg_database','SELECT') AND has_table_privilege('pg_catalog.pg_tablespace','SELECT'),
 EXISTS(SELECT 1 FROM pg_database d JOIN pg_tablespace t ON t.oid=d.dattablespace WHERE d.datname=current_database() AND t.spcname='pg_default')
""",r=>{indexProofObserved=r.GetBoolean(0);defaultIndexTablespace=r.GetBoolean(1);});
            if(indexProofObserved)
            {
                await Query("""
SELECT n.nspname,c.relname,c.relkind::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
""",r=>relationNames.Add(new(r.GetString(0),r.GetString(1),r.GetString(2))));
                await Query("""
SELECT n.nspname,t.relname,x.relname,pg_get_userbyid(x.relowner),
 (SELECT jsonb_agg(a.attname::text ORDER BY k)::text FROM generate_series(0,i.indnkeyatts-1) k
 JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=i.indkey[k]),
 (am.amname='btree' AND x.relkind='i' AND x.relpersistence='p' AND x.relowner=t.relowner AND x.reltablespace=0 AND x.reloptions IS NULL
  AND NOT i.indisunique AND NOT i.indisprimary AND NOT i.indisexclusion AND NOT i.indnullsnotdistinct AND NOT i.indisclustered AND NOT i.indisreplident
  AND i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND i.indnatts=i.indnkeyatts AND i.indnkeyatts>0
  AND i.indexprs IS NULL AND i.indpred IS NULL
  AND NOT EXISTS(SELECT 1 FROM generate_series(0,i.indnkeyatts-1) k
   LEFT JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=i.indkey[k]
   LEFT JOIN pg_opclass op ON op.oid=i.indclass[k]
   LEFT JOIN pg_namespace ons ON ons.oid=op.opcnamespace
   WHERE a.attnum IS NULL OR a.attnum<=0 OR a.attisdropped OR a.atttypid NOT IN ('int2'::regtype,'int4'::regtype,'int8'::regtype)
    OR op.oid IS NULL OR op.opcdefault IS DISTINCT FROM true OR op.opcintype IS DISTINCT FROM a.atttypid OR op.opcmethod IS DISTINCT FROM x.relam OR ons.nspname IS DISTINCT FROM 'pg_catalog'
    OR i.indcollation[k] IS DISTINCT FROM 0::oid OR i.indoption[k] IS DISTINCT FROM 0::smallint)
  AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_class'::regclass AND d.refobjid=x.oid)
  AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=x.oid
    AND NOT (d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.deptype IN ('a','n') AND (d.refobjsubid=0 OR d.refobjsubid=ANY(i.indkey::smallint[]))))
  AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass
    AND ((d.classid='pg_class'::regclass AND d.objid=t.oid) OR (d.classid='pg_namespace'::regclass AND d.objid=n.oid)))) AS ordinary
FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_class t ON t.oid=i.indrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_am am ON am.oid=x.relam
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
""",r=>indexProofs.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),S(r,4) is { } keys?JsonSerializer.Deserialize<ImmutableArray<string>>(keys):[],r.GetBoolean(5))));
            }
        }
        Add(IndexProofKey,new OrdinaryIndexProofDef(indexProofObserved,defaultIndexTablespace,OrderIndexProof(indexProofs)),false,"Independent ordinary index proof, inventory only");
        Add(RelationNamespaceKey,new RelationNamespaceDef(indexProofObserved,OrderRelationNamespace(relationNames)),false,"Complete user relation namespace inventory only");
        await Query("""
SELECT i.indexrelid::bigint,i.indrelid::bigint,x.relname,pg_get_indexdef(i.indexrelid),i.indisvalid AND i.indisready,am.amname,i.indisclustered,i.indisreplident
FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_class t ON t.oid=i.indrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_am am ON am.oid=x.relam
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
AND NOT EXISTS(SELECT 1 FROM pg_constraint c WHERE c.conindid=i.indexrelid AND c.contype IN ('p','u','x'))
ORDER BY i.indrelid,x.relname
""",r=>{
            if(!relationKeys.TryGetValue(r.GetInt64(1),out var parent))return;
            var k=new ObjectKey(ObjectKind.Index,parent.Schema,r.GetString(2),parent.Name);var d=new IndexDef(r.GetString(3),r.GetBoolean(4),r.GetString(5),r.GetBoolean(6),r.GetBoolean(7));
            indexKeys.Add(r.GetInt64(0),k);
            Add(k,d,objects[parent.Id].Supported&&d.Valid&&d.Method=="btree"&&!d.Clustered&&!d.ReplicaIdentity,"Only valid ordinary btree indexes are exportable",parent.Id);
        });
        foreach(var f in fkReferences)
        {
            if(relationKeys.TryGetValue(f.Referenced,out var parent))Link(f.Key,parent);
            else Unsupported(f.Key,"FK referenced relation not in catalog");
            if(constraintIndexes.TryGetValue(f.Index,out var unique))Link(f.Key,unique);
            else if(indexKeys.TryGetValue(f.Index,out var idx))Link(f.Key,idx);
            else Unsupported(f.Key,"FK referenced unique key not in catalog");
        }
        // Views depend on referenced relations, columns, and user functions/types, not merely names.
        ObjectKey? Ref(string cls,long oid,int sub)
        {
            if(cls=="pg_class") {
                if(sub>0&&columnKeys.TryGetValue((oid,sub),out var column))return column;
                if(relationKeys.TryGetValue(oid,out var rel))return rel;
            }
            if(cls=="pg_proc"&&procKeys.TryGetValue(oid,out var proc))return proc;
            if(cls=="pg_type"&&typeKeys.TryGetValue(oid,out var type))return type;
            if(cls=="pg_constraint"&&constraints.TryGetValue(oid,out var constraint))return constraint;
            return null;
        }
        await Query("""
SELECT rw.ev_class::bigint,d.refclassid::regclass::text,d.refobjid::bigint,d.refobjsubid
FROM pg_rewrite rw JOIN pg_depend d ON d.classid='pg_rewrite'::regclass AND d.objid=rw.oid
JOIN pg_class c ON c.oid=rw.ev_class JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE c.relkind IN ('v','m') AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
AND NOT (d.refclassid='pg_class'::regclass AND d.refobjid=rw.ev_class)
ORDER BY rw.ev_class,d.refclassid,d.refobjid,d.refobjsubid
""",r=>{if(relationKeys.TryGetValue(r.GetInt64(0),out var view)&&Ref(r.GetString(1),r.GetInt64(2),r.GetInt32(3)) is { } dep){Link(view,dep);if(r.GetString(1)=="pg_class"&&relationKeys.TryGetValue(r.GetInt64(2),out var relation)&&relation.Kind==ObjectKind.View)Link(view,relation);}});
        await Query("""
SELECT d.classid::regclass::text,d.objid::bigint,d.refclassid::regclass::text,d.refobjid::bigint,d.refobjsubid
FROM pg_depend d
WHERE d.refclassid IN ('pg_class'::regclass,'pg_proc'::regclass,'pg_type'::regclass)
AND (
(d.classid='pg_attrdef'::regclass AND EXISTS(SELECT 1 FROM pg_attrdef ad JOIN pg_class c ON c.oid=ad.adrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE ad.oid=d.objid AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'))
OR (d.classid='pg_constraint'::regclass AND EXISTS(SELECT 1 FROM pg_constraint k JOIN pg_namespace n ON n.oid=k.connamespace WHERE k.oid=d.objid AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'))
OR (d.classid='pg_class'::regclass AND EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.oid=d.objid AND c.relkind='i' AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)')))
ORDER BY d.classid,d.objid,d.refclassid,d.refobjid,d.refobjsubid
""",r=>{
            var cls=r.GetString(0);var oid=r.GetInt64(1);
            ObjectKey? obj=cls switch {"pg_attrdef"=>defaultKeys.GetValueOrDefault(oid),"pg_constraint"=>constraints.GetValueOrDefault(oid),"pg_class"=>indexKeys.GetValueOrDefault(oid),_=>null};
            if(obj is not null&&Ref(r.GetString(2),r.GetInt64(3),r.GetInt32(4)) is { } dep)Link(obj,dep);
        });
        await Query("""
SELECT t.tgrelid::bigint,t.tgname,pg_get_triggerdef(t.oid,true),t.tgenabled::text
FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE NOT t.tgisinternal AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
ORDER BY t.tgrelid,t.tgname
""",r=>{if(relationKeys.TryGetValue(r.GetInt64(0),out var parent)){var k=new ObjectKey(ObjectKind.Trigger,parent.Schema,r.GetString(1),parent.Name);Add(k,new{Sql=r.GetString(2),Enabled=r.GetString(3)},false,"Trigger inventory only",parent.Id);}});
        await Query("""
SELECT p.polrelid::bigint,p.polname,p.polcmd::text,p.polpermissive,p.polroles::text,pg_get_expr(p.polqual,p.polrelid,true),pg_get_expr(p.polwithcheck,p.polrelid,true)
FROM pg_policy p ORDER BY p.polrelid,p.polname
""",r=>{if(relationKeys.TryGetValue(r.GetInt64(0),out var parent)){var k=new ObjectKey(ObjectKind.Policy,parent.Schema,r.GetString(1),parent.Name);Add(k,new{Command=r.GetString(2),Permissive=r.GetBoolean(3),Roles=r.GetString(4),Using=S(r,5),Check=S(r,6)},false,"RLS policy inventory only",parent.Id);}});
        await Query("SELECT n.nspname,e.extname,e.extversion FROM pg_extension e JOIN pg_namespace n ON n.oid=e.extnamespace ORDER BY n.nspname,e.extname",r=>
            Add(new(ObjectKind.Extension,r.GetString(0),r.GetString(1)),new{Version=r.GetString(2)},false,"Extension inventory-only"));
        // A direct view proof requires the complete PG17 rewrite AST,
        // primitive output shape, owner/ACL, strict dependency closure and
        // ordinary implicit composite and array type metadata.
        var viewCoverage=new List<string>();bool viewObserved=false;
        if(checkObserved&&defaultObserved)
        {
            await Query("""
SELECT has_table_privilege('pg_catalog.pg_default_acl','SELECT') AND has_table_privilege('pg_catalog.pg_rewrite','SELECT') AND
 has_table_privilege('pg_catalog.pg_type','SELECT') AND NOT EXISTS(SELECT 1 FROM pg_default_acl WHERE defaclobjtype IN ('r','T'))
""",r=>viewObserved=r.GetBoolean(0));
            if(viewObserved)
            {
                viewCoverage.Add(ViewEnvironmentEvidence);
                await Query("""
SELECT t.oid::bigint FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r'
AND rt.typtype='c' AND rt.typrelid=t.oid AND rt.typname=t.relname AND rt.typnamespace=t.relnamespace AND rt.typowner=t.relowner AND rt.typacl IS NULL
AND ar.typtype='b' AND ar.typcategory='A' AND ar.typelem=rt.oid AND ar.typrelid=0 AND ar.typarray=0 AND ar.typnamespace=t.relnamespace AND ar.typowner=t.relowner AND ar.typacl IS NULL
""",r=>{if(relationKeys.TryGetValue(r.GetInt64(0),out var tableKey))viewCoverage.Add(ViewBaseEvidence(tableKey));});
                await Query("""
SELECT v.oid::bigint,t.oid::bigint,ar.typname,rw.ev_action::text,pg_get_viewdef(v.oid,true),
 (SELECT jsonb_agg(jsonb_build_object('name',a.attname::text,'position',a.attnum) ORDER BY a.attnum)::text FROM pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0 AND NOT a.attisdropped),
 (SELECT jsonb_agg(jsonb_build_object('name',a.attname::text,'position',a.attnum) ORDER BY va.attnum)::text FROM pg_attribute va JOIN pg_attribute a ON a.attrelid=t.oid AND a.attname=va.attname AND a.attnum>0 AND NOT a.attisdropped WHERE va.attrelid=v.oid AND va.attnum>0 AND NOT va.attisdropped)
FROM pg_class v JOIN pg_namespace n ON n.oid=v.relnamespace
JOIN pg_rewrite rw ON rw.ev_class=v.oid AND rw.rulename='_RETURN'
JOIN LATERAL (SELECT d.refobjid FROM pg_depend d WHERE d.classid='pg_rewrite'::regclass AND d.objid=rw.oid AND d.refclassid='pg_class'::regclass AND d.refobjid<>v.oid GROUP BY d.refobjid) dep ON true
JOIN pg_class t ON t.oid=dep.refobjid
JOIN pg_type rt ON rt.oid=v.reltype JOIN pg_type ar ON ar.oid=rt.typarray
JOIN pg_type bt ON bt.oid=t.reltype JOIN pg_type ba ON ba.oid=bt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND v.relkind='v' AND t.relkind='r'
AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(v.relname)=v.relname::text AND quote_ident(t.relname)=t.relname::text
AND t.relnamespace=v.relnamespace AND v.relowner=t.relowner AND v.relacl IS NULL AND v.reloptions IS NULL AND v.relpersistence='p'
AND NOT v.relispartition AND NOT v.relrowsecurity AND NOT v.relforcerowsecurity AND NOT v.relhastriggers AND v.relam=0 AND v.reltablespace=0 AND v.relreplident='n' AND v.relhasrules AND NOT v.relhasindex
AND rw.ev_type='1' AND rw.ev_enabled='O' AND rw.is_instead AND rw.ev_qual::text='<>' AND (SELECT count(*) FROM pg_rewrite r WHERE r.ev_class=v.oid)=1
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=v.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=v.oid)
AND NOT EXISTS(SELECT 1 FROM pg_inherits i WHERE i.inhrelid=v.oid OR i.inhparent=v.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute a WHERE a.attrelid IN (v.oid,t.oid) AND a.attnum>0 AND
 (a.attisdropped OR a.atttypid<>'int4'::regtype OR a.atttypmod<>-1 OR a.attacl IS NOT NULL OR a.attidentity<>'' OR a.attgenerated<>'' OR a.atthasdef OR quote_ident(a.attname)<>a.attname::text))
AND NOT EXISTS(SELECT 1 FROM pg_attribute va WHERE va.attrelid=v.oid AND va.attnum>0 AND NOT EXISTS(SELECT 1 FROM pg_attribute a WHERE a.attrelid=t.oid AND a.attname=va.attname AND a.attnum>0 AND NOT a.attisdropped))
AND rt.typname=v.relname AND rt.typnamespace=v.relnamespace AND rt.typtype='c' AND rt.typcategory='C' AND rt.typrelid=v.oid AND rt.typowner=v.relowner AND rt.typacl IS NULL AND rt.typisdefined AND rt.typlen=-1 AND rt.typelem=0 AND NOT rt.typnotnull AND rt.typdefault IS NULL
AND ar.typname='_'||v.relname::text AND ar.typnamespace=v.relnamespace AND ar.typtype='b' AND ar.typcategory='A' AND ar.typelem=rt.oid AND ar.typrelid=0 AND ar.typarray=0 AND ar.typowner=v.relowner AND ar.typacl IS NULL AND ar.typisdefined AND ar.typlen=-1 AND NOT ar.typnotnull AND ar.typdefault IS NULL
-- Complete outward and inward dependency proof for the view, rewrite and implicit types.
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=v.oid AND d.objsubid=0 AND d.refclassid='pg_namespace'::regclass AND d.refobjid=v.relnamespace AND d.refobjsubid=0 AND d.deptype='n')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=v.oid AND NOT (d.objsubid=0 AND d.refclassid='pg_namespace'::regclass AND d.refobjid=v.relnamespace AND d.refobjsubid=0 AND d.deptype='n'))
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_rewrite'::regclass AND d.objid=rw.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=v.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_rewrite'::regclass AND d.objid=rw.oid AND NOT (d.objsubid=0 AND d.refclassid='pg_class'::regclass AND
 ((d.refobjid=v.oid AND d.refobjsubid=0 AND d.deptype='i') OR (d.refobjid=t.oid AND d.deptype='n' AND EXISTS(SELECT 1 FROM pg_attribute a JOIN pg_attribute va ON va.attrelid=v.oid AND va.attname=a.attname AND va.attnum>0 WHERE a.attrelid=t.oid AND a.attnum=d.refobjsubid AND a.attnum>0)))))
AND NOT EXISTS(SELECT 1 FROM pg_attribute va JOIN pg_attribute a ON a.attrelid=t.oid AND a.attname=va.attname AND a.attnum>0 WHERE va.attrelid=v.oid AND va.attnum>0
 AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_rewrite'::regclass AND d.objid=rw.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='n'))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_rewrite'::regclass AND d.refobjid=rw.oid)
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_class'::regclass AND d.refobjid=v.oid AND NOT
 (d.objsubid=0 AND d.refobjsubid=0 AND d.deptype='i' AND ((d.classid='pg_type'::regclass AND d.objid=rt.oid) OR (d.classid='pg_rewrite'::regclass AND d.objid=rw.oid))))
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=v.oid AND d.refobjsubid=0 AND d.deptype='i')
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refclassid='pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid IN (rt.oid,ar.oid) AND NOT
 (d.objsubid=0 AND d.refobjsubid=0 AND d.deptype='i' AND ((d.objid=rt.oid AND d.refclassid='pg_class'::regclass AND d.refobjid=v.oid) OR (d.objid=ar.oid AND d.refclassid='pg_type'::regclass AND d.refobjid=rt.oid))))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_type'::regclass AND d.refobjid IN (rt.oid,ar.oid) AND NOT
 (d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i'))
-- The referenced heap has no other external dependent, including
-- through its implicit row/array types. A local CHECK does not change
-- the direct rewrite fact; the view planner separately refuses any
-- constraint. Keep this observation stable for prior CHECK application.
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND NOT
 (d.objsubid=0 AND ((d.classid='pg_type'::regclass AND d.objid=bt.oid AND d.refobjsubid=0 AND d.deptype='i') OR (d.classid='pg_rewrite'::regclass AND d.objid=rw.oid AND d.deptype='n' AND d.refobjsubid>0)
 OR (d.classid='pg_constraint'::regclass AND d.deptype IN ('a','n') AND EXISTS(SELECT 1 FROM pg_constraint k WHERE k.oid=d.objid AND k.contype='c' AND k.conrelid=t.oid)))))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_type'::regclass AND d.refobjid IN (bt.oid,ba.oid) AND NOT
 (d.classid='pg_type'::regclass AND d.objid=ba.oid AND d.objsubid=0 AND d.refobjid=bt.oid AND d.refobjsubid=0 AND d.deptype='i'))
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE (d.classoid='pg_class'::regclass AND d.objoid=v.oid) OR (d.classoid='pg_type'::regclass AND d.objoid IN (rt.oid,ar.oid)) OR (d.classoid='pg_rewrite'::regclass AND d.objoid=rw.oid))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_class'::regclass AND d.objoid=v.oid) OR (d.classoid='pg_type'::regclass AND d.objoid IN (rt.oid,ar.oid)) OR (d.classoid='pg_rewrite'::regclass AND d.objoid=rw.oid))
""",r=>{
                    if(relationKeys.TryGetValue(r.GetInt64(0),out var viewKey)&&relationKeys.TryGetValue(r.GetInt64(1),out var tableKey)&&
                        S(r,5) is { } baseJson&&S(r,6) is { } selectedJson&&
                        ViewEvidence(viewKey,tableKey,r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetString(4),
                            JsonSerializer.Deserialize<ImmutableArray<ViewColumnProof>>(baseJson,ModelJson.Options),JsonSerializer.Deserialize<ImmutableArray<ViewColumnProof>>(selectedJson,ModelJson.Options)) is { } proof)
                        viewCoverage.Add(proof);
                });
            }
        }
        // A named UNIQUE or existing PK has a hidden backing index, not a separately
        // selectable object. Observe the actual constraint and native index,
        // dependency closure and ordinary existing NOT NULL integer column.
        var uniqueCoverage=new List<string>();
        if(checkObserved&&defaultObserved&&viewObserved&&indexProofObserved&&defaultIndexTablespace)
        {
            uniqueCoverage.Add(UniqueEnvironmentEvidence);
            bool primaryCreationObserved=false;
            await Query("SELECT current_setting('wal_level') IN ('minimal','replica') AND current_setting('session_replication_role')='origin'",r=>primaryCreationObserved=r.GetBoolean(0));
            if(primaryCreationObserved)uniqueCoverage.Add(PrimaryCreationEnvironmentEvidence);
            // Stable outgoing context for both endpoints. Native table
            // metadata must depend only on its namespace; row/array types
            // only on their own internal table/type. Incoming constraint
            // and index edges are proved separately below.
            await Query("""
SELECT t.oid::bigint FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r'
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND d.refclassid='pg_namespace'::regclass AND d.refobjid=t.relnamespace AND d.refobjsubid=0 AND d.deptype='n')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=t.oid AND NOT
 (d.objsubid=0 AND d.refclassid='pg_namespace'::regclass AND d.refobjid=t.relnamespace AND d.refobjsubid=0 AND d.deptype='n'))
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refclassid='pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_type'::regclass AND d.objid IN (rt.oid,ar.oid) AND NOT
 (d.objsubid=0 AND d.refobjsubid=0 AND d.deptype='i' AND ((d.objid=rt.oid AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid) OR (d.objid=ar.oid AND d.refclassid='pg_type'::regclass AND d.refobjid=rt.oid))))
""",r=>{if(relationKeys.TryGetValue(r.GetInt64(0),out var tableKey))uniqueCoverage.Add(UniqueTableEvidence(tableKey));});
            await Query("""
SELECT c.oid::bigint,(SELECT string_agg(quote_ident(v.attname),', ' ORDER BY pos)
 FROM generate_subscripts(c.conkey,1) pos JOIN pg_attribute v ON v.attrelid=t.oid AND v.attnum=c.conkey[pos]),x.relname,pg_get_constraintdef(c.oid,true),pg_get_indexdef(c.conindid),c.contype::text,
 (c.contype='u' AND cardinality(c.conkey)=2 AND NOT i.indcheckxmin AND t.relreplident='d'),
 (c.contype='u' AND cardinality(c.conkey)=3 AND NOT i.indcheckxmin AND t.relreplident='d'),
 (c.contype='p' AND cardinality(c.conkey) IN (2,3) AND NOT i.indcheckxmin AND t.relreplident='d'),
 (a.atttypid='int8'::regtype)
FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_index i ON i.indexrelid=c.conindid AND i.indrelid=t.oid JOIN pg_class x ON x.oid=i.indexrelid
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=c.conkey[1]
JOIN pg_am am ON am.oid=x.relam JOIN pg_opclass op ON op.oid=i.indclass[0] JOIN pg_namespace ons ON ons.oid=op.opcnamespace
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r' AND t.relpersistence='p'
AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(t.relname)=t.relname::text AND quote_ident(c.conname)=c.conname::text AND quote_ident(a.attname)=a.attname::text
AND c.contype IN ('u','p') AND c.convalidated AND NOT c.condeferrable AND NOT c.condeferred AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0
AND c.connoinherit AND c.connamespace=t.relnamespace AND c.contypid=0 AND c.confrelid=0 AND c.conbin IS NULL AND c.conexclop IS NULL
AND a.attnum>0 AND NOT a.attisdropped AND a.atttypmod=-1 AND a.attnotnull
AND (a.atttypid='int4'::regtype OR (a.atttypid='int8'::regtype AND cardinality(c.conkey)=1 AND NOT i.indcheckxmin AND t.relreplident='d'))
AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
AND NOT EXISTS(SELECT 1 FROM pg_inherits h WHERE h.inhrelid=t.oid OR h.inhparent=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_constraint k WHERE (k.conrelid=t.oid AND k.oid<>c.oid) OR k.confrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index q WHERE q.indrelid=t.oid AND q.indexrelid<>x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0 AND
 (z.attisdropped OR z.atttypid<>a.atttypid OR z.atttypmod<>-1 OR z.attacl IS NOT NULL OR z.attidentity<>'' OR z.attgenerated<>'' OR z.atthasdef))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_class'::regclass AND d.objoid=t.oid) OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass
 AND ((d.classid='pg_class'::regclass AND d.objid=t.oid) OR (d.classid='pg_namespace'::regclass AND d.objid=n.oid)))
AND x.relkind='i' AND x.relpersistence='p' AND x.relnamespace=t.relnamespace AND x.relname=c.conname AND x.relowner=t.relowner
AND x.relacl IS NULL AND x.reloptions IS NULL AND x.reltablespace=0 AND x.relreplident='n' AND NOT x.relispartition AND NOT x.relhasrules AND NOT x.relhastriggers
AND am.amname='btree' AND am.oid<16384 AND op.opcname=(CASE WHEN a.atttypid='int8'::regtype THEN 'int8_ops' ELSE 'int4_ops' END) AND op.oid<16384 AND ons.nspname='pg_catalog'
AND op.opcdefault AND op.opcintype=a.atttypid AND op.opcmethod=x.relam
AND i.indisunique AND i.indisprimary=(c.contype='p') AND NOT i.indisexclusion AND NOT i.indnullsnotdistinct AND NOT i.indisclustered AND NOT i.indisreplident
AND (c.contype='u' OR (NOT i.indcheckxmin AND t.relreplident='d'))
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
""",r=>{
                if(!constraints.TryGetValue(r.GetInt64(0),out var key))return;
                // Bigint creation evidence is deliberately distinct; the existing
                // int4 key-reference and FK policy does not consume this observation.
                if(r.GetBoolean(9))
                {
                    if(BigintKeyCreationEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5)) is { } bigintCreation)
                        uniqueCoverage.Add(bigintCreation);
                    return;
                }
                if(ReferenceKeyEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5)) is { } proof)
                {
                    uniqueCoverage.Add(proof);
                    if(r.GetBoolean(6)&&CompositeUniqueCreationEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4)) is { } creation)
                        uniqueCoverage.Add(creation);
                    if(r.GetBoolean(7)&&TripleUniqueCreationEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4)) is { } tripleCreation)
                        uniqueCoverage.Add(tripleCreation);
                    if(r.GetBoolean(8)&&CompositePrimaryCreationEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4)) is { } primaryCreation)
                        uniqueCoverage.Add(primaryCreation);
                }
            });
        }
        // A standalone UNIQUE index has its own attribute dependency, not
        // an implicit constraint-owned index. Only the exact independent
        // PG17 observation becomes eligible for typed execution.
        if(uniqueCoverage.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal))
        {
            await Query(StandaloneUuidIndexTargetObservationSql,r=>{
                if(columnKeys.TryGetValue((r.GetInt64(0),r.GetInt32(1)),out var columnKey))
                    uniqueCoverage.Add(r.GetBoolean(2)?StandaloneUuidIndexTargetEvidence(columnKey):StandaloneNullableUuidIndexTargetEvidence(columnKey));
            });
            await Query(StandaloneUniqueIndexObservationSql,r=>{
                if(indexKeys.TryGetValue(r.GetInt64(0),out var key)&&StandaloneUniqueIndexEvidence(key,Parse<ImmutableArray<StandaloneUniqueIndexKey>>(r.GetString(1)),r.GetString(2),r.GetBoolean(3)) is { } proof)
                {
                    uniqueCoverage.Add(proof);
                    if(r.GetBoolean(4))uniqueCoverage.Add(StandaloneNullableUuidIndexSourceEvidence(key));
                }
            });
        }
        var fkCoverage=new List<string>();
        if(uniqueCoverage.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal))
        {
            bool fkObserved=false;
            await Query("SELECT current_setting('session_replication_role')='origin' AND has_table_privilege('pg_catalog.pg_trigger','SELECT') AND has_table_privilege('pg_catalog.pg_proc','SELECT')",r=>fkObserved=r.GetBoolean(0));
            if(fkObserved)
            {
                fkCoverage.Add(ForeignKeyEnvironmentEvidence);
                await Query(ForeignKeyObservationSql,r=>{
                    if(constraints.TryGetValue(r.GetInt64(0),out var key)&&ForeignKeyEvidence(key,r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),S(r,6),r.GetString(7),r.GetString(8)) is { } proof)
                        fkCoverage.Add(proof);
                });
            }
        }
        // A populated schema is a distinct native proof; closed until exact
        // native and approved application validation. Never weaken empty-schema evidence.
        if(SingleTableSchemaValidated&&schemaCoverage.Contains(SchemaEnvironmentEvidence,StringComparer.Ordinal)&&
            checkObserved&&defaultObserved&&viewObserved&&indexProofObserved&&defaultIndexTablespace&&uniqueCoverage.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal))
        {
            bool systemIdentityVisible=false;
            await Query("SELECT pg_catalog.has_function_privilege('pg_catalog.pg_control_system()','EXECUTE') AND pg_catalog.current_setting('server_version_num')::int=170012",r=>systemIdentityVisible=r.GetBoolean(0));
            if(systemIdentityVisible)
            {
                schemaCoverage.Add(SingleTableSchemaEnvironmentEvidence);
                // Attribute version is physical, not logical coverage. Require the
                // exact known native token before admitting this logical shape.
                // The gate stays false until same-endpoint writer/creation proof.
                await Query(SingleTableSchemaObservationSql,r=>{
                    if(NativeIdentityAttributeVersion(r.GetInt32(4),r.IsDBNull(5)?null:r.GetFieldValue<string[]>(5)) is not null)
                        schemaCoverage.Add(SingleTableSchemaEvidence(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3)));
                });
            }
        }
        return CatalogSnapshot.Create(Engine.PostgreSql,objects.Values,Limits.Concat(schemaCoverage).Concat(checkCoverage).Concat(viewCoverage).Concat(uniqueCoverage).Concat(fkCoverage));
    }
    private static string[]? EnumLabels(TypeDef d)
    {
        if(d.Kind!="e"||d.Enum is null||d.NotNull||d.Default is not null||string.IsNullOrWhiteSpace(d.Owner)||d.Acl is not null||d.ExtensionOwned!=false||d.HasOtherDependencies!=false)return null;
        try
        {
            var labels=JsonSerializer.Deserialize<string[]>(d.Enum);
            return labels is {Length:>0}&&labels.All(x=>x is not null&&!x.Contains('\0'))&&labels.Distinct(StringComparer.Ordinal).Count()==labels.Length?labels:null;
        }
        catch(JsonException){return null;}
    }
    private static TypeDefaultsDef? SafeTypeEnvironment(CatalogSnapshot snap)
    {
        var o=snap.Objects.SingleOrDefault(x=>x.Id==TypeDefaultsKey.Id);
        if(o is null)return null;
        try
        {
            var d=Parse<TypeDefaultsDef>(o.Definition);
            return d.HasCustomTypeDefaults==false&&d.ServerEncoding=="UTF8"&&d.MaxIdentifierLength is >0?d:null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException){return null;}
    }
    private static bool EnumFits(TypeDef definition,ObjectKey key,TypeDefaultsDef environment)
    {
        if(environment.HasCustomTypeDefaults!=false||environment.ServerEncoding!="UTF8"||environment.MaxIdentifierLength is not >0||EnumLabels(definition) is not { } labels)return false;
        try
        {
            var encoding=new UTF8Encoding(false,true);
            return labels.Append(key.Schema).Append(key.Name).All(x=>encoding.GetByteCount(x)<=environment.MaxIdentifierLength.Value);
        }
        catch(EncoderFallbackException){return false;}
    }
    private static bool SafeEnumCreation(CatalogObject type,CatalogSnapshot source,CatalogSnapshot target,IReadOnlySet<TypeNamespaceName>? namespaceNames=null,bool namespaceObserved=false)
    {
        var src=SafeTypeEnvironment(source);var dst=SafeTypeEnvironment(target);var definition=Parse<TypeDef>(type.Definition);
        if(src is null||dst is null||!EnumFits(definition,type.Key,src)||!EnumFits(definition,type.Key,dst))return false;
        // A relation's automatically generated composite type shares the
        // type namespace. No collision or ownership/ACL copying is attempted.
        if(target.Objects.Any(x=>x.Key.Schema==type.Key.Schema&&x.Key.Name==type.Key.Name&&
            x.Key.Kind is ObjectKind.Type or ObjectKind.Table or ObjectKind.View or ObjectKind.Sequence))return false;
        // If complete namespace evidence is present, do not export a CREATE
        // that could complete/rename a hidden shell/array/composite type or
        // allocate a different implicit array name.
        if(namespaceObserved&&namespaceNames is null)return false;
        if(namespaceNames is not null&&(namespaceNames.Contains(new(type.Key.Schema,type.Key.Name))||definition.ArrayName is not null&&namespaceNames.Contains(new(type.Key.Schema,definition.ArrayName))))return false;
        var schema=new ObjectKey(ObjectKind.Schema,type.Key.Schema,type.Key.Schema);
        var permission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Schema:"+schema.Name);
        var sp=source.Objects.SingleOrDefault(o=>o.Id==permission.Id);var tp=target.Objects.SingleOrDefault(o=>o.Id==permission.Id);
        if(sp is null)return false;
        if(target.Objects.Any(o=>o.Id==schema.Id))return tp is not null&&sp.Definition==tp.Definition;
        return Parse<PermissionDef>(sp.Definition).Acl is null;
    }
    // Explicit E strings independent of standard_conforming_strings; quoted
    // identifiers and labels are never interpreted as an expression.
    private static string Literal(string value)=>"E'"+value.Replace("\\","\\\\",StringComparison.Ordinal).Replace("'","''",StringComparison.Ordinal)+"'";
    private static string EnumSql(ObjectKey k,TypeDef d)
    {
        var labels=EnumLabels(d)??throw new PlanBlockedException("enum_metadata","Unproven enum definition");
        return "CREATE TYPE "+Name(k)+" AS ENUM ("+string.Join(", ",labels.Select(Literal))+");";
    }
    private static bool AdditiveLabels(TypeDef source,TypeDef target)
    {
        var a=EnumLabels(source);var b=EnumLabels(target);
        if(a is null||b is null||a.Length<=b.Length||source with {Enum=target.Enum}!=target)return false;
        var next=0;
        foreach(var label in a)if(next<b.Length&&label==b[next])next++;
        return next==b.Length;
    }
    private static bool SafeEnumAddition(CatalogObject source,CatalogObject target,CatalogSnapshot a,CatalogSnapshot b)
    {
        var src=SafeTypeEnvironment(a);var dst=SafeTypeEnvironment(b);
        var x=Parse<TypeDef>(source.Definition);var y=Parse<TypeDef>(target.Definition);
        // Transactional ADD VALUE is proven here only for the tested PG17
        // family. Older/other versions retain inventory and existing coverage.
        if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
            src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||!target.Supported||!AdditiveLabels(x,y)||
            !EnumFits(x,source.Key,src)||!EnumFits(x,source.Key,dst)||!EnumFits(y,target.Key,dst))return false;
        var schema=new ObjectKey(ObjectKind.Schema,source.Key.Schema,source.Key.Schema);
        var permission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Schema:"+schema.Name);
        var sp=a.Objects.SingleOrDefault(o=>o.Id==permission.Id);var tp=b.Objects.SingleOrDefault(o=>o.Id==permission.Id);
        return a.Objects.Any(o=>o.Id==schema.Id)&&b.Objects.Any(o=>o.Id==schema.Id)&&sp is not null&&tp is not null&&sp.Definition==tp.Definition;
    }
    private static string EnumGuard(ObjectKey k,TypeDef expected,PermissionDef schemaPermission)
    {
        var labels=EnumLabels(expected)??throw new PlanBlockedException("enum_metadata","Unproven enum labels");
        // Read exact catalogue labels as text, never cast a new enum value in
        // the transaction which creates it. Fail if the reviewed destination
        // drifted; manual operator still needs a verified exclusive window.
        var predicate="EXISTS(SELECT 1 FROM pg_catalog.pg_type t JOIN pg_catalog.pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname::text COLLATE pg_catalog.\"C\"="+Literal(k.Schema)+" AND t.typname::text COLLATE pg_catalog.\"C\"="+Literal(k.Name)+
            " AND pg_catalog.pg_get_userbyid(n.nspowner)::text COLLATE pg_catalog.\"C\"="+Literal(schemaPermission.Owner)+" AND "+(schemaPermission.Acl is null?"n.nspacl IS NULL":"n.nspacl::text COLLATE pg_catalog.\"C\"="+Literal(schemaPermission.Acl))+
            " AND t.typtype='e' AND NOT t.typnotnull AND t.typdefault IS NULL AND t.typacl IS NULL AND pg_catalog.pg_get_userbyid(t.typowner)::text COLLATE pg_catalog.\"C\"="+Literal(expected.Owner)+
            " AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=t.oid AND NOT (d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=t.typnamespace))"+
            " AND (SELECT pg_catalog.jsonb_agg(e.enumlabel::text ORDER BY e.enumsortorder) FROM pg_catalog.pg_enum e WHERE e.enumtypid=t.oid)=pg_catalog.to_jsonb(ARRAY["+string.Join(",",labels.Select(Literal))+"]::text[]))";
        var body="BEGIN IF NOT ("+predicate+") OR EXISTS(SELECT 1 FROM pg_catalog.pg_default_acl WHERE defaclobjtype='T') OR EXISTS(SELECT 1 FROM pg_catalog.pg_event_trigger WHERE evtenabled <> 'D') OR pg_catalog.current_setting('server_encoding')<>'UTF8' OR pg_catalog.current_setting('server_version_num')::int NOT BETWEEN 170000 AND 179999 THEN RAISE EXCEPTION 'Reviewed enum pre/postcondition not met'; END IF; END;";
        return "DO LANGUAGE plpgsql "+Literal(body)+";";
    }
    private static IEnumerable<string> EnumAlterSql(ObjectKey k,TypeDef source,TypeDef target,PermissionDef schemaPermission)
    {
        if(!AdditiveLabels(source,target))throw new PlanBlockedException("enum_metadata","Unproven enum modification");
        var a=EnumLabels(source)!;var b=EnumLabels(target)!;
        // Add left-to-right before the next old anchor. Insert trailing labels
        // in reverse AFTER the last old anchor. No newly created enum
        // value is named as an anchor in this transaction.
        // No IF NOT EXISTS: stale collisions must fail instead of disappearing.
        var next=0;
        yield return EnumGuard(k,target,schemaPermission);
        for(var i=0;i<a.Length;i++)
        {
            if(next<b.Length&&a[i]==b[next]){next++;continue;}
            if(next==b.Length)
            {
                for(var j=a.Length-1;j>=i;j--)yield return "ALTER TYPE "+Name(k)+" ADD VALUE "+Literal(a[j])+" AFTER "+Literal(b[^1])+";";
                break;
            }
            yield return "ALTER TYPE "+Name(k)+" ADD VALUE "+Literal(a[i])+" BEFORE "+Literal(b[next])+";";
        }
        yield return EnumGuard(k,source,schemaPermission);
    }
    private static bool CanExport(CatalogObject? source,CatalogObject? target,out string? reason)
    {
        var item=source??target!;
        if(!item.Supported)
        { reason=item.UnsupportedReason;return false; }
        if(item.Key.Kind is ObjectKind.Function or ObjectKind.Procedure)
        {reason=source is not null&&target is null&&item.Key.Kind==ObjectKind.Function?null:"Routine replacement/removal/procedures are not proven";return reason is null;}
        if(item.Key.Kind==ObjectKind.Type)
        {
            if(source is not null&&(target is null||target.Supported&&AdditiveLabels(Parse<TypeDef>(source.Definition),Parse<TypeDef>(target.Definition)))){reason=null;return true;}
            reason="Only standalone enum creation and strictly additive labels are proven; enum removal/reorder/replacement is blocked";return false;
        }
        if(item.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(item.Definition).TypeSchema!="pg_catalog"&&(source is null||target is not null))
        {reason="Only source-only direct enum column creation is proven; modifying/removing custom-type columns is blocked";return false;}
        if(source is not null&&target is not null)
        {
            if(!target.Supported) {reason=target.UnsupportedReason;return false;}
            if(item.Key.Kind==ObjectKind.Column)
            {
                var a=Parse<ColumnDef>(source.Definition);var b=Parse<ColumnDef>(target.Definition);
                if(a with {NotNull=b.NotNull,Default=b.Default}==b && (!a.NotNull||b.NotNull))
                {reason=null;return true;}
            }
            // Same view output structure is separately verified by observed output-column inventory.
            if(item.Key.Kind==ObjectKind.View) {reason=null;return true;}
            reason="Unproven modification; no automatic replacement or type conversion";return false;
        }
        reason=null;return true;
    }
    internal static ComparisonReport Compare(CatalogSnapshot a,CatalogSnapshot b)
    {
        var am=a.Objects.ToDictionary(x=>x.Id);var bm=b.Objects.ToDictionary(x=>x.Id);
        var differences=new Dictionary<string,Difference>(StringComparer.Ordinal);
        var routines=RoutineCandidates(a,b,am,bm);
        var namespaceObserved=bm.ContainsKey(TypeNamespaceKey.Id);
        var namespaceNames=NamespaceOf(b)?.Names.ToHashSet();
        var context=new ComparisonReport(Engine.PostgreSql,a,b,[],[]);
        foreach(var id in am.Keys.Union(bm.Keys,StringComparer.Ordinal))
        {
            am.TryGetValue(id,out var src);bm.TryGetValue(id,out var dst);
            if(src?.Definition==dst?.Definition)continue;
            var item=src??dst!;var action=src is null?ChangeAction.Remove:dst is null?ChangeAction.Add:ChangeAction.Change;
            var supported=CanExport(src,dst,out var why);
            if(VarcharWideningValidated&&VarcharCandidate(item.Key,src,dst)){supported=true;why=null;}
            if(!supported&&item.Key.Kind==ObjectKind.Column&&src is {Supported:true}&&dst is {Supported:true}&&
                Parse<ColumnDef>(src.Definition).NotNull&&!Parse<ColumnDef>(dst.Definition).NotNull&&
                TryVerifiedNullability(context,item.Key) is {SetsNotNull:true})
            {supported=true;why=null;}
            if(supported&&item.Key.Kind==ObjectKind.Function&&!routines.Contains(id))
            {supported=false;why="Routine creation requires an equivalent existing schema, ordinary creation defaults, unambiguous absent signature and complete static dependency closure";}
            if(supported&&src is not null&&src.Key.Kind==ObjectKind.Type&&!(dst is null?SafeEnumCreation(src,a,b,namespaceNames,namespaceObserved):SafeEnumAddition(src,dst,a,b)))
            {supported=false;why="Enum export requires known ordinary metadata/default privileges, compatible schema permissions and UTF8 capacity; additive labels require PostgreSQL 17 and no active event triggers";}
            if(supported&&src is not null&&src.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(src.Definition).TypeSchema!="pg_catalog")
            {
                var types=src.Dependencies.Where(am.ContainsKey).Select(id=>am[id]).Where(x=>x.Key.Kind==ObjectKind.Type).DistinctBy(x=>x.Id).ToArray();
                var column=Parse<ColumnDef>(src.Definition);
                if(types.Length!=1||!types[0].Supported||EnumLabels(Parse<TypeDef>(types[0].Definition)) is null||
                    column.TypeSchema!=types[0].Key.Schema||column.Type!=Name(types[0].Key)||column.Default is not null||
                    column.Identity!=""||column.Generated!=""||column.Collation is not null||column.OwnedSequence||
                    SafeTypeEnvironment(a) is null||SafeTypeEnvironment(b) is null||
                    (bm.TryGetValue(types[0].Id,out var targetType)?(!targetType.Supported||targetType.Definition!=types[0].Definition):!SafeEnumCreation(types[0],a,b,namespaceNames,namespaceObserved)))
                {supported=false;why="Enum column requires an exactly matching ordinary destination enum or a verified selected enum creation";}
            }

            if(supported&&src is not null&&action==ChangeAction.Add&&src.Key.Kind==ObjectKind.Column)
            {
                var def=Parse<ColumnDef>(src.Definition);
                var parent=new ObjectKey(ObjectKind.Table,src.Key.Schema,src.Key.Parent!);
                if(bm.ContainsKey(parent.Id)&&(def.NotNull||def.Default is not null))
                {supported=false;why="Existing table add-column with NOT NULL/default requires a reviewed data migration";}
            }
            // Table creation requires every physical column. View output columns belong to the view,
            // not independent ALTER COLUMN statements.
            if(item.Key.Kind==ObjectKind.View&&action==ChangeAction.Change)
            {
                var key=item.Key;
                var srcCols=am.Values.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Schema==key.Schema&&x.Key.Parent==key.Name).Select(x=>x.Id+"="+x.Definition).Order(StringComparer.Ordinal);
                var dstCols=bm.Values.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Schema==key.Schema&&x.Key.Parent==key.Name).Select(x=>x.Id+"="+x.Definition).Order(StringComparer.Ordinal);
                if(!srcCols.SequenceEqual(dstCols,StringComparer.Ordinal)) {supported=false;why="View output shape changed; replacement is not proven safe";}
            }
            var deps=item.Dependencies.ToImmutableArray();
            if(item.Key.Kind==ObjectKind.Table&&action==ChangeAction.Add)
            {
                var children=am.Values.Where(x=>x.Key.Schema==item.Key.Schema&&x.Key.Parent==item.Key.Name&&x.Key.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index);
                deps=deps.Concat(children.Select(x=>x.Id)).Distinct(StringComparer.Ordinal).ToImmutableArray();
                if(children.Any(x=>!x.Supported)){supported=false;why="New table includes an unsupported physical column, constraint or index";}
            }
            var risk=ImmutableArray.CreateBuilder<Risk>();risk.Add(Risk.Locking);
            if(action==ChangeAction.Remove)risk.Add(Risk.PossibleDataLoss);
            if(!supported)risk.Add(Risk.Unsupported);
            if(deps.Length!=0)risk.Add(Risk.Dependency);
            if(item.Key.Kind is ObjectKind.Permission or ObjectKind.Type or ObjectKind.Function||item.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(item.Definition).TypeSchema!="pg_catalog")risk.Add(Risk.Security);
            differences.Add(id,new(id,item.Key,action,src?.Definition,dst?.Definition,supported,why,deps,risk.ToImmutable()));
        }
        // A new ordinary table is a single physical dependency closure. A
        // sibling may have been individually exportable when inspected above,
        // even though the whole table (or another required child) was not.
        // Expose the blocked closure before review; selecting one child cannot
        // avoid the table/other children required by the existing planner.
        // The separately reviewed single-column IDENTITY route is unchanged.
        var newTableChildren=differences.Values.Where(x=>x.Action==ChangeAction.Add&&x.Key.Parent is not null&&
            x.Key.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index).ToLookup(x=>(x.Key.Schema,x.Key.Parent));
        foreach(var table in differences.Values.Where(x=>x.Key.Kind==ObjectKind.Table&&x.Action==ChangeAction.Add).ToArray())
        {
            var children=newTableChildren[(table.Key.Schema,table.Key.Name)];
            if(table.ExportSupported&&children.All(x=>x.ExportSupported))continue;
            foreach(var member in children.Append(table).Where(x=>x.ExportSupported))
            {
                differences[member.Id]=member with{
                    ExportSupported=false,
                    UnsupportedReason="The complete new-table preview is unavailable because the table or a required physical child is unsupported",
                    Risks=member.Risks.Contains(Risk.Unsupported)?member.Risks:member.Risks.Add(Risk.Unsupported)};
            }
        }
        // View output-column changes are transparently shown but covered by new-view creation
        // (never emitted as ALTER TABLE). Ordinary view columns are dependent on view.
        foreach(var diff in differences.Values.ToArray())
        {
            if(diff.Key.Kind==ObjectKind.Column)
            {
                var view=new ObjectKey(ObjectKind.View,diff.Key.Schema,diff.Key.Parent!);
                if(differences.TryGetValue(view.Id,out var vd)&&vd.ExportSupported&&vd.Action==diff.Action&&vd.Action is ChangeAction.Add or ChangeAction.Remove)
                {
                    differences[diff.Id]=diff with {ExportSupported=true,UnsupportedReason=null,Dependencies=[view.Id],Risks=vd.Action==ChangeAction.Remove?[Risk.PossibleDataLoss,Risk.Dependency]:[Risk.Dependency]};
                    differences[view.Id]=vd with {Dependencies=vd.Dependencies.Add(diff.Id)};
                }
            }
        }
        // On removal, dependent differences must be removed first; unchanged dependent
        // objects block a hazardous selection. Never emit CASCADE.
        foreach(var removed in differences.Values.Where(x=>x.Action==ChangeAction.Remove).ToArray())
        {
            var deps=new List<string>();
            var blocked=false;
            foreach(var dependent in bm.Values.Where(x=>x.Dependencies.Contains(removed.Id,StringComparer.Ordinal)))
            {
                if(dependent.Key.Kind==ObjectKind.Permission)continue; // ACL goes with dropped object
                if(differences.TryGetValue(dependent.Id,out var dd)&&dd.Action==ChangeAction.Remove)deps.Add(dd.Id);
                else blocked=true;
            }
            differences[removed.Id]=removed with {Dependencies=deps.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray(),ExportSupported=removed.ExportSupported&&!blocked,
                UnsupportedReason=blocked?"An unchanged/unsupported dependent object prevents removal":removed.UnsupportedReason};
        }
        return PromoteAdditionalEmptyRequiredAppendCandidates(PromoteAdditionalDefaultWebCandidates(PromoteEmptyRequiredAppendWebCandidates(PromoteBroadDefaultWebCandidates(PromoteFillProductCandidates(PromoteDirectNullProductCandidates(PromoteRequiredDefaultProductCandidates(PromoteScalarWidenCandidates(new(Engine.PostgreSql,a,b,differences.Values.OrderBy(x=>x.Id,StringComparer.Ordinal).ToImmutableArray(),Limits.ToImmutableArray())))))))));
    }
    public async Task<ComparisonReport> CompareAsync(Endpoint source,Endpoint target,CancellationToken cancellationToken)
    {
        Planning.ValidateEndpoints(Engine,source,target);
        var a=await Catalog(SecretConnection(source),cancellationToken);var b=await Catalog(SecretConnection(target),cancellationToken);
        var sa=new NpgsqlConnectionStringBuilder(SecretConnection(source));var sb=new NpgsqlConnectionStringBuilder(SecretConnection(target));
        var r=Compare(a,b) with {SourceEndpoint=new(sa.Host+":"+sa.Port,sa.Database!),TargetEndpoint=new(sb.Host+":"+sb.Port,sb.Database!)};
        Planning.VerifyUnchanged(r,await Catalog(SecretConnection(source),cancellationToken),await Catalog(SecretConnection(target),cancellationToken));
        r=await ReviewIdentityCreate(r,source,target,cancellationToken);
        await ObserveSingleTableSchemaReviews(r,source,target,cancellationToken);
        await ObserveExistingDefaultDraft(r,SecretConnection(source),SecretConnection(target),cancellationToken);
        await ObserveRemoveDefaultDraft(r,SecretConnection(source),SecretConnection(target),cancellationToken);
        return await PromoteVariableCompoundManualReview(await PromoteCompoundManualReview(await PromoteOrdinalReviewAsync(r,source,target,cancellationToken),source,target,cancellationToken),source,target,cancellationToken);
    }
    private static string ColumnSql(ObjectKey k,ColumnDef d)=>Q(k.Name)+" "+d.Type+(d.Default is null?"":" DEFAULT "+d.Default)+(d.NotNull?" NOT NULL":"");
    private static int Level(Difference d)
    {
        if(d.Action==ChangeAction.Remove)return d.Key.Kind switch {ObjectKind.View=>0,ObjectKind.Constraint=>Parse<ConstraintDef>(d.TargetDefinition!).Type=="f"?1:2,ObjectKind.Index=>2,ObjectKind.Column=>3,ObjectKind.Table=>4,ObjectKind.Sequence=>5,ObjectKind.Schema=>6,_=>7};
        return d.Key.Kind switch {ObjectKind.Schema=>10,ObjectKind.Type=>11,ObjectKind.Sequence=>11,ObjectKind.Table=>12,ObjectKind.Column=>13,ObjectKind.Constraint=>Parse<ConstraintDef>(d.SourceDefinition!).Type=="f"?16:14,ObjectKind.Index=>15,ObjectKind.View=>17,_=>18};
    }
    private static IEnumerable<Difference> Order(IEnumerable<Difference> all)
    {
        // Phase order handles table/column/FK cycles; view-to-view order is topological.
        var list=all.OrderBy(Level).ThenBy(x=>x.Id,StringComparer.Ordinal).ToList();
        var nonViews=list.Where(x=>x.Key.Kind!=ObjectKind.View).ToArray();
        IEnumerable<Difference> Views(ChangeAction? remove)
        {
            var pending=list.Where(x=>x.Key.Kind==ObjectKind.View&&(remove is null?x.Action!=ChangeAction.Remove:x.Action==remove)).ToList();
            while(pending.Count!=0)
            {
                var next=pending.Find(x=>!x.Dependencies.Any(id=>pending.Any(p=>p.Id==id)));
                if(next is null)throw new PlanBlockedException("view_cycle","View dependency cycle prevents safe ordering");
                pending.Remove(next);yield return next;
            }
        }
        foreach(var view in Views(ChangeAction.Remove))yield return view;
        foreach(var x in nonViews)yield return x;
        foreach(var view in Views(null))yield return view;
    }
    public async Task<ExportPlan> ExportAsync(Endpoint source,Endpoint target,SelectionRequest selection,CancellationToken cancellationToken)
    {
        var report=await CompareAsync(source,target,cancellationToken);
        if(selection.HistoricalDefaultIntent is not null)return await PlanPreserveHistoryDefaultWeb(report,selection,source,target,cancellationToken);
        if(report.Differences.Any(d=>selection.ObjectIds.Contains(d.Id)&&d.SelectionGranularity==OrdinalReviewLabel))
            return await ReviewOrdinalPlan(report,source,target,selection,cancellationToken);
        if(await TryAdditionalDefaultWebPlan(report,selection,source,target,cancellationToken) is {} additionalDefaultPlan)return additionalDefaultPlan;
        if(await TryBroadDefaultWebPlan(report,selection,source,target,cancellationToken) is {} broadDefaultPlan)return broadDefaultPlan;
        if(await TryFillProductPlan(report,selection,source,target,cancellationToken) is {} fillProductPlan)return fillProductPlan;
        if(await TryDirectNullProductPlan(report,selection,source,target,cancellationToken) is {} directNullPlan)return directNullPlan;
        if(await TryRequiredDefaultProductPlan(report,selection,source,target,cancellationToken) is {} requiredDefaultPlan)return requiredDefaultPlan;
        if(await TryAdditionalAppendWebPlan(report,selection,source,target,cancellationToken) is {} additionalAppendPlan)return additionalAppendPlan;
        if(await TryEmptyRequiredAppendWebPlan(report,selection,source,target,cancellationToken) is {} emptyRequiredPlan)return emptyRequiredPlan;
        if(await TryBroadAppendWebPlan(report,selection,source,target,cancellationToken) is {} broadAppendPlan)return broadAppendPlan;
        if(await TryNullableAppendWebPlan(report,selection,source,target,cancellationToken) is {} appendPlan)return appendPlan;
        if(await TryScalarWidenWebPlan(report,selection,source,target,cancellationToken) is {} widenPlan)return widenPlan;
        var plan=VarcharWideningValidated&&RequestsVarchar(report,selection)
            ?await ExportVarchar(report,selection,source,target,cancellationToken):Plan(report,selection);
        await VerifyLegacyAppendHighWater(report,selection with{ObjectIds=plan.Included},source,target,cancellationToken);
        Planning.VerifyUnchanged(report,await Catalog(SecretConnection(source),cancellationToken),await Catalog(SecretConnection(target),cancellationToken));
        await RevalidateCompoundManualReview(report,plan,source,target,cancellationToken);
        await RevalidateExistingDefaultDraft(report,plan,source,target,cancellationToken);
        await RevalidateRemoveDefaultDraft(report,plan,SecretConnection(source),SecretConnection(target),cancellationToken);
        RememberRemoveDefaultPlanProtection(report,plan);
        return plan;
    }
    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest selection)
    {
        if(selection.HistoricalDefaultIntent is not null)throw new PlanBlockedException("pg_preserve_history_default_review","Explicit historical DEFAULT intent requires independent native reader review.");
        var included=Planning.CloseSelection(report,selection);
        if(report.Differences.Any(d=>included.Contains(d.Id)&&d.SelectionGranularity==OrdinalReviewLabel))
            throw new PlanBlockedException("pg_ordinal_review","A dedicated fresh ordinal reconstruction review is required.");
        if(RequestsAdditionalDefaultWeb(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_additional_default_web_review","Exact additional literal DEFAULT review required; no generic fallback.");
        if(RequestsBroadDefaultWeb(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_broad_default_web_review","Exact broad literal DEFAULT review required; no generic fallback.");
        if(RequestsFillProduct(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_fill_product_review","Exact native existing DEFAULT NULL fill review required; no generic fallback.");
        if(RequestsDirectNullProduct(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_direct_null_product_review","Exact direct nullability review required; no generic fallback.");
        if(RequestsScalarWiden(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_scalar_widen_review","Exact native scalar widening review required; no generic fallback.");
        if(VarcharWideningValidated&&RequestsVarchar(report,selection with {ObjectIds=included}))
            throw new PlanBlockedException("pg_varchar_review","Native VARCHAR review required.");
        if(report.Differences.Any(d=>included.Contains(d.Id)&&NullFillReview.Marked(d.SelectionGranularity)))
            throw new PlanBlockedException("pg_fill_review","Review the complete destination data before generating commands.");
        if(PlanVariableCompoundManualReview(report,selection,included) is { } variableManual)return variableManual;
        if(PlanCompoundManualReview(report,selection,included) is { } compoundManual)return compoundManual;
        if(PlanIdentityCreate(report,selection,included) is { } identityPlan)return identityPlan;
        if(PlanSingleTableSchemaReview(report,selection,included) is { } schemaTablePlan)return schemaTablePlan;
        if(RequestsAdditionalAppendWeb(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_additional_nullable_append_review","Exact additional native ordered append review required; no generic fallback.");
        if(RequestsEmptyRequiredAppendWeb(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_empty_required_append_web_review","Exact empty-table required append review required; no generic fallback.");
        if(RequestsBroadAppendWeb(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_broad_nullable_append_review","Exact broad native ordered append review required; no generic fallback.");
        if(RequiresNullableAppendTypedReview(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_nullable_append_review","Native ordered append review required; no generic fallback.");
        if(RequestsRequiredDefaultProduct(report,selection with{ObjectIds=included}))throw new PlanBlockedException("pg_required_default_product_review","Exact signed required ADD DEFAULT product review required; no generic fallback.");
        var set=included.ToHashSet(StringComparer.Ordinal);
        var changes=report.Differences.Where(x=>set.Contains(x.Id)).ToArray();
        if(changes.Any(IsNewIntegerDefaultPreview))return PlanNewIntegerDefaultPreview(report,selection);
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Function)&&changes.Any(x=>x.Key.Kind!=ObjectKind.Function))
            throw new PlanBlockedException("routine_separate_plan","Review new SQL functions separately and recompare before using them in other DDL");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Type&&x.Action==ChangeAction.Change)&&changes.Any(x=>x.Key.Kind!=ObjectKind.Type||x.Action!=ChangeAction.Change))
            throw new PlanBlockedException("enum_alter_separate_plan","Review additive enum changes separately; new labels cannot be used until commit");
        var addedTables=changes.Where(x=>x.Key.Kind==ObjectKind.Table&&x.Action==ChangeAction.Add).Select(x=>(x.Key.Schema,x.Key.Name)).ToHashSet();
        var removedTables=changes.Where(x=>x.Key.Kind==ObjectKind.Table&&x.Action==ChangeAction.Remove).Select(x=>(x.Key.Schema,x.Key.Name)).ToHashSet();
        var addedViews=changes.Where(x=>x.Key.Kind==ObjectKind.View&&x.Action==ChangeAction.Add).Select(x=>(x.Key.Schema,x.Key.Name)).ToHashSet();
        var removedViews=changes.Where(x=>x.Key.Kind==ObjectKind.View&&x.Action==ChangeAction.Remove).Select(x=>(x.Key.Schema,x.Key.Name)).ToHashSet();
        var text=new StringBuilder(DdlExportHeader);
        var manualCheckSelected=false;
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Function))foreach(var sql in RoutinePlanGuards(report,changes))text.AppendLine(sql);
        foreach(var d in Order(changes.Where(x=>x.Key.Kind!=ObjectKind.Function)))
        {
            var k=d.Key;var parent=(k.Schema,k.Parent??"");
            if(d.Action==ChangeAction.Remove)
            {
                if(removedTables.Contains(parent)&&k.Kind is ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index)continue;
                if(removedViews.Contains(parent)&&k.Kind==ObjectKind.Column)continue;
                var sql=k.Kind switch {
                    ObjectKind.Schema=>"DROP SCHEMA "+Q(k.Schema)+" RESTRICT",
                    ObjectKind.Table=>"DROP TABLE "+Name(k)+" RESTRICT",
                    ObjectKind.Column=>"ALTER TABLE "+Parent(k)+" DROP COLUMN "+Q(k.Name)+" RESTRICT",
                    ObjectKind.Constraint=>"ALTER TABLE "+Parent(k)+" DROP CONSTRAINT "+Q(k.Name)+" RESTRICT",
                    ObjectKind.Index=>"DROP INDEX "+Name(k)+" RESTRICT",
                    ObjectKind.View=>"DROP VIEW "+Name(k)+" RESTRICT",
                    ObjectKind.Sequence=>"DROP SEQUENCE "+Name(k)+" RESTRICT",
                    _=>throw new PlanBlockedException("unsupported_drop","Unsupported removal")
                };
                text.AppendLine(sql+";");continue;
            }
            if(d.Action==ChangeAction.Change)
            {
                if(k.Kind==ObjectKind.Type)
                {
                    var permission=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+k.Schema);
                    var observed=report.Target.Objects.SingleOrDefault(x=>x.Id==permission.Id)??throw new PlanBlockedException("enum_metadata","Reviewed destination schema permission is missing");
                    foreach(var sql in EnumAlterSql(k,Parse<TypeDef>(d.SourceDefinition!),Parse<TypeDef>(d.TargetDefinition!),Parse<PermissionDef>(observed.Definition)))text.AppendLine(sql);
                    continue;
                }
                if(k.Kind==ObjectKind.View){text.AppendLine("CREATE OR REPLACE VIEW "+Name(k)+" AS "+Parse<ViewDef>(d.SourceDefinition!).Sql.TrimEnd().TrimEnd(';')+";");continue;}
                if(k.Kind==ObjectKind.Column)
                {
                    var a=Parse<ColumnDef>(d.SourceDefinition!);var b=Parse<ColumnDef>(d.TargetDefinition!);
                    var prefix="ALTER TABLE "+Parent(k)+" ALTER COLUMN "+Q(k.Name)+" ";
                    if(a.Default!=b.Default)text.AppendLine(TryIntegerDefault(report,k)?.Sql??(DateFunctionDefaultValidated?TryDateFunctionDefault(report,k)?.Sql:null)??(prefix+(a.Default is null?"DROP DEFAULT":"SET DEFAULT "+a.Default)+";"));
                    if(!a.NotNull&&b.NotNull)text.AppendLine(prefix+"DROP NOT NULL;");
                    if(a.NotNull&&!b.NotNull)
                    {
                        var tighten=TryVerifiedNullability(report,k);
                        if(tighten is not {SetsNotNull:true})throw new PlanBlockedException("pg_nullability_proof","SET NOT NULL requires an equivalent independent heap and verified dependencies");
                        text.AppendLine(tighten.Sql);
                    }
                    continue;
                }
                throw new PlanBlockedException("unsupported_change","Unsupported modification");
            }
            var definition=d.SourceDefinition!;
            switch(k.Kind)
            {
                case ObjectKind.Schema:text.AppendLine(TryEmptySchema(report,k)?.Sql??("CREATE SCHEMA "+Q(k.Schema)+";"));break;
                case ObjectKind.Type:text.AppendLine(EnumSql(k,Parse<TypeDef>(definition)));break;
                case ObjectKind.Sequence:
                    var seq=Parse<SequenceDef>(definition);
                    text.AppendLine($"CREATE SEQUENCE {Name(k)} AS {seq.Type} INCREMENT BY {seq.Increment} MINVALUE {seq.Min} MAXVALUE {seq.Max} START WITH {seq.Start} CACHE {seq.Cache} {(seq.Cycle?"CYCLE":"NO CYCLE")};");break;
                case ObjectKind.Table:
                    var cols=changes.Where(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Schema==k.Schema&&x.Key.Parent==k.Name&&x.Action==ChangeAction.Add)
                        .OrderBy(x=>Parse<ColumnDef>(x.SourceDefinition!).Position).Select(x=>ColumnSql(x.Key,Parse<ColumnDef>(x.SourceDefinition!))).ToArray();
                    var required=report.Source.Objects.Count(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Schema==k.Schema&&x.Key.Parent==k.Name);
                    if(cols.Length!=required)throw new PlanBlockedException("table_columns_required","New table requires all physical columns");
                    text.AppendLine("CREATE TABLE "+Name(k)+" ("+string.Join(",\n  ",cols)+");");break;
                case ObjectKind.Column:
                    if(!addedTables.Contains(parent)&&!addedViews.Contains(parent))text.AppendLine("ALTER TABLE "+Parent(k)+" ADD COLUMN "+ColumnSql(k,Parse<ColumnDef>(definition))+";");break;
                case ObjectKind.Constraint:
                    var constraint=Parse<ConstraintDef>(definition);
                    var checkSql=TrySimpleCheck(report,k)?.Sql;
                    if(constraint.Type=="c"&&checkSql is null)manualCheckSelected=true;
                    text.AppendLine(checkSql??TrySimpleUnique(report,k)?.Sql??TrySimpleUnique(report,k,true)?.Sql??TrySimpleForeignKey(report,k)?.Sql??(constraint.Type=="c"?ManualIntegerCheckPreview(report,k):null)??("ALTER TABLE "+Parent(k)+" ADD CONSTRAINT "+Q(k.Name)+" "+constraint.Sql+";"));break;
                case ObjectKind.Index:
                    text.AppendLine(TryStandaloneUniqueIndex(report,k)?.Sql??TryOrdinaryIndex(report,k)?.Sql??(Parse<IndexDef>(definition).Sql.TrimEnd().TrimEnd(';')+";"));break;
                case ObjectKind.View:text.AppendLine(TryDirectView(report,k)?.Sql??("CREATE VIEW "+Name(k)+" AS "+Parse<ViewDef>(definition).Sql.TrimEnd().TrimEnd(';')+";"));break;
                default:throw new PlanBlockedException("unsupported_kind","Unsupported object");
            }
        }
        text.AppendLine("COMMIT;");
        var warnings=new List<string>{"Review the script; no changes have been applied.","Ordinary DDL transaction only. Locking, privileges and preconditions require review.","Selecting appended columns out of source ordinal order can leave ordinal drift; no rebuild is attempted."};
        if(changes.Any(IsDateCreateDifference))warnings.Add(DateCreateScopeWarning);
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Type||x.Key.Kind==ObjectKind.Column&&x.SourceDefinition is not null&&Parse<ColumnDef>(x.SourceDefinition).TypeSchema!="pg_catalog"))
            warnings.Add("Independent new enum creation may qualify for approved transactional application only when the exact ordinary type, implicit array and owner can be reproduced by the distinct writer. Other enum creation, additive labels and direct enum columns remain manual. Owners/ACLs are not copied; verify the destination identity/principal and backup, use an exclusive maintenance window, and verify resulting definitions. New labels cannot be used until the ALTER TYPE transaction commits.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Schema))
            warnings.Add("Only a single proven independent empty PostgreSQL schema may qualify for automatic application by the distinct reviewed owner. No existing ownership or grants are changed; other schema creation stays manual.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Index))
            warnings.Add("Only a single proven ordinary independent PostgreSQL btree index may qualify for automatic application. Exclusive table lock, owner, exact typed SQL, verified backup, namespace and catalogue postconditions are required. Index creation may change storage and query plans; special indexes stay manual.");

        if(changes.Any(x=>x.Key.Kind==ObjectKind.Constraint&&x.Action==ChangeAction.Add&&x.SourceDefinition is not null&&Parse<ConstraintDef>(x.SourceDefinition).Type=="u"))
            warnings.Add("Only one proven independent PostgreSQL 17 UNIQUE addition on an already NOT NULL ordinary integer column may qualify for automatic application. The backing btree index is part of the constraint, with exact namespace and ownership. Duplicate rows cause transaction rollback; no data or nullability changes. Other UNIQUE constraints remain manual.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Constraint&&x.Action==ChangeAction.Add&&x.SourceDefinition is not null&&Parse<ConstraintDef>(x.SourceDefinition).Type=="p"&&!addedTables.Contains((x.Key.Schema,x.Key.Parent!))))
            warnings.Add("Adding a PostgreSQL PRIMARY KEY activates the key under DEFAULT replica identity even without changing the configured identity flag. For an existing table, automatic application requires one, two or three distinct ordinary NOT NULL int4 columns or one ordinary NOT NULL bigint column, proven ownership/dependencies, no publications and nonlogical WAL on both endpoints. No replica identity or WAL setting is changed. Review future logical replication setup, backup and exclusive maintenance. Duplicate rows cause rollback.");
        if(changes.Any(x=>x.Action==ChangeAction.Add&&addedTables.Contains((x.Key.Schema,x.Key.Parent??""))&&
            (x.Key.Kind==ObjectKind.Column&&Parse<ColumnDef>(x.SourceDefinition!).Default is not null||
             x.Key.Kind==ObjectKind.Constraint&&Parse<ConstraintDef>(x.SourceDefinition!).Type=="c")))
            warnings.Add("A new PostgreSQL table with DEFAULT or CHECK is an export-only dependency group. The reviewed CREATE TABLE and named constraints do not copy source rows. This group cannot use the existing-table DEFAULT or CHECK Apply paths.");
        var checkChanges=changes.Where(x=>x.Key.Kind==ObjectKind.Constraint&&x.Action==ChangeAction.Add&&x.SourceDefinition is not null&&Parse<ConstraintDef>(x.SourceDefinition).Type=="c").ToArray();
        if(checkChanges.Length!=0)
        {
            var operators=new List<string>{">="};
            if(AdditionalCheckComparisonsValidated)operators.AddRange(["<=","="]);
            if(StrictCheckComparisonsValidated)operators.AddRange(["<",">"]);
            if(SignedCheckComparisonsValidated)operators.Add("<>");
            var literalScope=SignedCheckComparisonsValidated?" an int4 literal":" a nonnegative integer literal";
            warnings.Add("Only explicitly selected proven independent PostgreSQL 17 CHECK additions comparing an ordinary integer column "+string.Join(", ",operators)+literalScope+" may qualify for automatic application. A separately proven single-column inclusive range can also qualify. Existing rows are validated under exclusive table locks; a violation rolls back all changes. Verify backup, exact writer owner and maintenance window. Other CHECKs remain manual.");
            if(manualCheckSelected)
                warnings.Add("One or more selected CHECK additions are manual SQL export only. The current plan cannot apply these CHECKs automatically; review the resulting predicates and existing destination rows.");
        }
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Column&&x.Action==ChangeAction.Change))
            warnings.Add(DateFunctionDefaultValidated
                ?"Only a single proven independent PostgreSQL 17 nonnegative int4 literal DEFAULT or pinned make_date of valid positive Gregorian literals on an existing ordinary nullable date column may qualify for automatic application. Existing rows are unchanged; the default affects future INSERTs which omit the column or specify DEFAULT. Other column modifications remain manual. Verify writer owner, backup and maintenance window."
                :"Only a single proven independent PostgreSQL 17 nonnegative int4 literal DEFAULT addition to an existing equivalent ordinary column may qualify for automatic application. Existing values are not changed; the default affects future INSERTs which omit the column or specify DEFAULT. Other column modifications remain manual. Verify writer owner, backup and maintenance window.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.View&&x.Action==ChangeAction.Add))
            warnings.Add("Only one proven independent PostgreSQL 17 direct integer projection view on an existing equivalent ordinary heap may qualify for automatic application. The view output columns are included as a dependency closure. No grants/owners are copied, no replacement, expressions or joins. Verify distinct writer owner, backup, maintenance window and exact namespaces.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Column&&x.Action==ChangeAction.Change&&
            Parse<ColumnDef>(x.SourceDefinition!).NotNull&&!Parse<ColumnDef>(x.TargetDefinition!).NotNull))
            warnings.Add("SET NOT NULL validates existing destination rows under an exclusive lock. PostgreSQL rolls back if any row contains NULL.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Function))warnings.Add("SQL-standard function creation is manual only; definitions may have effects when called. Review complete definitions, verified target identity, backup, owner/default execute privileges, and exclusive maintenance window. No function is executed by Bluegate.");
        if(changes.Any(x=>x.Key.Kind==ObjectKind.Column&&x.Action==ChangeAction.Change&&Parse<ColumnDef>(x.SourceDefinition!).Default is null&&Parse<ColumnDef>(x.TargetDefinition!).Default is not null))
            warnings.Add("DROP DEFAULT does not rewrite existing rows; it changes future omitted/default INSERT values and may cause NOT NULL violations. Automatic application remains unavailable pending independently validated review and rollback. Review dependencies, backup and exclusive maintenance.");
        return BindExistingDefaultDraftPlan(report,BindRemoveDefaultDraftPlan(report,Planning.CreatePlan(report,selection,included,text.ToString(),warnings)));
    }
}
