using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Strict read-only observation shared by dedicated comparison/recovery review.
    // Never a writer authority or a standalone execution path.
    internal static async Task<OrdinalReorderDraft?> ObserveOrdinalReorderReviewAsync(NpgsqlConnection source,NpgsqlConnection target,ObjectKey table,CancellationToken token,Action<string>? observationStage=null)
    {
        if(ReferenceEquals(source,target)||!PlainViewName(table.Schema)||!PlainViewName(table.Name)||table.Kind!=ObjectKind.Table||table.Parent is not null)return null;
        static EndpointIdentity Ep(NpgsqlConnection db)=>new(db.Host+":"+db.Port,db.Database);
        if(Ep(source)==Ep(target))return null;
        await using var a=await source.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using var b=await target.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        async Task<CatalogSnapshot> Capture(NpgsqlConnection db,NpgsqlTransaction tx)
        {
            await using var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx);
            await setup.ExecuteNonQueryAsync(token);
            return await CatalogInTransaction(db,tx,token);
        }
        var sc=await Capture(source,a);var tc=await Capture(target,b);
        var sn=await ObserveOrdinalNative(source,a,sc,table,token);var tn=await ObserveOrdinalNative(target,b,tc,table,token);
        if(sn is null||tn is null){observationStage?.Invoke(sn is null?"native-source":"native-target");return null;}
        var selection=new SelectionRequest(sc.Fingerprint,tc.Fingerprint,[table.Id],false,false,Ep(source),Ep(target));
        if(DescribeOrdinalReorderDraft(sc,tc,selection,table,sn,tn,[]) is null){observationStage?.Invoke("logical-catalog");return null;}
        await using var cmd=new NpgsqlCommand("SELECT "+Q(tn.Columns[0])+","+Q(tn.Columns[1])+" FROM ONLY "+Name(table)+" LIMIT 10001",target,b){CommandTimeout=15};
        await using var r=await cmd.ExecuteReaderAsync(token);
        var rows=ImmutableArray.CreateBuilder<OrdinalIntRow>();
        while(await r.ReadAsync(token))
        {
            if(rows.Count>=10000||r.IsDBNull(0)||r.IsDBNull(1))return null;
            rows.Add(new(r.GetInt32(0),r.GetInt32(1)));
        }
        return DescribeOrdinalReorderDraft(sc,tc,selection,table,sn,tn,rows.ToImmutable());
    }

    private static async Task<OrdinalReorderNative?> ObserveOrdinalNative(NpgsqlConnection db,NpgsqlTransaction tx,CatalogSnapshot snapshot,ObjectKey table,CancellationToken token)
    {
        await using var cmd=new NpgsqlCommand(OrdinalReadMetadata,db,tx){CommandTimeout=20};
        cmd.Parameters.AddWithValue("schema",table.Schema);cmd.Parameters.AddWithValue("relation",table.Name);
        await using var r=await cmd.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||r.GetString(0)!=db.Database||!ulong.TryParse(r.GetString(3),out var sysid))return null;
        var raw=r.GetFieldValue<string[]>(15);if(raw.Length!=2)return null;
        var versions=raw.Select(x=>NativeIdentityAttributeVersion(r.GetInt32(14),[x])).ToArray();
        if(versions.Any(x=>x is null))return null;
        var acl=new OrdinalReaderAcl(r.GetString(2),r.GetString(11),r.GetString(12),true);
        var n=new OrdinalReorderNative(new(db.Host+":"+db.Port,db.Database),table,r.GetString(1),sysid,r.GetFieldValue<uint>(4),r.GetFieldValue<uint>(5),r.GetFieldValue<uint>(6),r.GetFieldValue<uint>(7),r.GetFieldValue<uint>(8),r.GetFieldValue<uint>(9),r.GetFieldValue<uint>(10),
            r.GetFieldValue<string[]>(13).ToImmutableArray(),snapshot.Fingerprint,true,true,r.GetInt32(14),ModelJson.Hash(ModelJson.Serialize(acl)),acl,versions.Select(x=>x!.Value).ToImmutableArray());
        return await r.ReadAsync(token)?null:n;
    }
    // Scope: independent ordinary owner, existing distinct login reader with
    // exact SELECT/USAGE only (no grant option); observe and never grant rights.
    // Full product admission requires independent fresh writer/catalog/backup
    // verification, not just this scoped observation. Nothing executes DDL here.
    private const string OrdinalReadMetadata="""
SELECT current_database(),pg_get_userbyid(c.relowner),current_user::text,sys.system_identifier::text,d.oid,n.oid,c.relowner,c.oid,
 pg_relation_filenode(c.oid),t.oid,t.typarray,c.relacl::text,n.nspacl::text,
 (SELECT array_agg(a.attname::text ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped),
 current_setting('server_version_num')::int,
 (SELECT array_agg(a.attoptions[1] ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_type t ON t.oid=c.reltype
JOIN pg_database d ON d.datname=current_database() JOIN pg_roles reader ON reader.rolname=current_user CROSS JOIN pg_control_system() sys
WHERE n.nspname::text=@schema AND c.relname::text=@relation
 AND current_user=session_user AND current_setting('transaction_read_only')='on' AND current_setting('transaction_isolation')='repeatable read'
 AND current_setting('server_version_num')::int=170012 AND current_setting('server_encoding')='UTF8'
 AND reader.oid<>c.relowner AND reader.rolcanlogin AND NOT reader.rolsuper AND NOT reader.rolcreaterole AND NOT reader.rolcreatedb AND NOT reader.rolreplication AND NOT reader.rolbypassrls
 AND NOT EXISTS(SELECT FROM pg_auth_members WHERE member=reader.oid)
 AND n.nspowner=c.relowner AND c.relacl IS NOT NULL AND n.nspacl IS NOT NULL
 AND c.relkind='r' AND c.relpersistence='p' AND c.relnatts=2 AND c.reltablespace=0 AND c.reltoastrelid=0 AND c.reloptions IS NULL AND c.relreplident='d'
 AND NOT c.relispartition AND NOT c.relrowsecurity AND NOT c.relforcerowsecurity AND NOT c.relhasindex AND NOT c.relhastriggers AND NOT c.relhasrules
 AND (SELECT count(*) FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum IN (1,2) AND NOT a.attisdropped AND a.atttypid=23 AND a.atttypmod=-1 AND a.attnotnull AND a.attacl IS NULL AND cardinality(a.attoptions)=1 AND NOT a.atthasdef AND NOT a.atthasmissing AND a.attidentity='' AND a.attgenerated='')=2
 AND NOT EXISTS(SELECT FROM pg_constraint WHERE conrelid=c.oid OR confrelid=c.oid)
 AND NOT EXISTS(SELECT FROM pg_inherits WHERE inhrelid=c.oid OR inhparent=c.oid)
 AND NOT EXISTS(SELECT FROM pg_publication) AND NOT EXISTS(SELECT FROM pg_event_trigger WHERE evtenabled<>'D')
 AND NOT EXISTS(SELECT FROM pg_default_acl x WHERE x.defaclrole=c.relowner AND x.defaclobjtype IN ('r','T') AND x.defaclnamespace IN (0,n.oid))
 AND NOT EXISTS(SELECT FROM pg_statistic_ext x WHERE x.stxrelid=c.oid)
 AND NOT EXISTS(SELECT FROM pg_stats x WHERE x.schemaname=n.nspname AND x.tablename=c.relname)
 AND NOT EXISTS(SELECT FROM pg_description x WHERE (x.classoid='pg_class'::regclass AND x.objoid=c.oid) OR (x.classoid='pg_type'::regclass AND x.objoid IN (t.oid,t.typarray)))
 AND NOT EXISTS(SELECT FROM pg_seclabel x WHERE (x.classoid='pg_class'::regclass AND x.objoid=c.oid) OR (x.classoid='pg_type'::regclass AND x.objoid IN (t.oid,t.typarray)))
 AND NOT EXISTS(SELECT FROM pg_depend x WHERE
   (x.refclassid='pg_class'::regclass AND x.refobjid=c.oid AND NOT
    (x.classid='pg_type'::regclass AND x.objid=t.oid AND x.deptype='i' AND x.objsubid=0 AND x.refobjsubid=0))
   OR (x.refclassid='pg_type'::regclass AND x.refobjid IN (t.oid,t.typarray) AND NOT
    (x.refobjid=t.oid AND x.classid='pg_type'::regclass AND x.objid=t.typarray AND x.deptype='i' AND x.objsubid=0 AND x.refobjsubid=0)))
 AND (SELECT count(*) FROM aclexplode(c.relacl) z WHERE z.grantee=reader.oid AND z.grantor=c.relowner AND z.privilege_type='SELECT' AND NOT z.is_grantable)=1
 AND (SELECT count(*) FROM aclexplode(n.nspacl) z WHERE z.grantee=reader.oid AND z.grantor=c.relowner AND z.privilege_type='USAGE' AND NOT z.is_grantable)=1
 AND NOT EXISTS(SELECT FROM aclexplode(c.relacl) z WHERE z.grantee NOT IN (c.relowner,reader.oid) OR (z.grantee=reader.oid AND (z.grantor<>c.relowner OR z.privilege_type<>'SELECT' OR z.is_grantable)))
 AND NOT EXISTS(SELECT FROM aclexplode(n.nspacl) z WHERE z.grantee NOT IN (c.relowner,reader.oid) OR (z.grantee=reader.oid AND (z.grantor<>c.relowner OR z.privilege_type<>'USAGE' OR z.is_grantable)))
 AND NOT EXISTS((SELECT * FROM aclexplode(c.relacl) WHERE grantee=c.relowner EXCEPT ALL SELECT * FROM aclexplode(acldefault('r',c.relowner))) UNION ALL (SELECT * FROM aclexplode(acldefault('r',c.relowner)) EXCEPT ALL SELECT * FROM aclexplode(c.relacl) WHERE grantee=c.relowner))
 AND NOT EXISTS((SELECT * FROM aclexplode(n.nspacl) WHERE grantee=c.relowner EXCEPT ALL SELECT * FROM aclexplode(acldefault('n',c.relowner))) UNION ALL (SELECT * FROM aclexplode(acldefault('n',c.relowner)) EXCEPT ALL SELECT * FROM aclexplode(n.nspacl) WHERE grantee=c.relowner))
 AND has_schema_privilege(current_user,n.oid,'USAGE') AND has_table_privilege(current_user,c.oid,'SELECT')
""";
}
