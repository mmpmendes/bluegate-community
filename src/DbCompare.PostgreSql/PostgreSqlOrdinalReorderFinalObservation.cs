using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Separate product-side native observation. This query requires the actual ordinary table/schema owner
    // and observes the original exact read ACL; it never grants permissions.
    private const string OrdinalOwnerMetadata="""
SELECT current_database(),pg_get_userbyid(c.relowner),reader.rolname::text,sys.system_identifier::text,d.oid,n.oid,c.relowner,c.oid,
 pg_relation_filenode(c.oid),t.oid,t.typarray,c.relacl::text,n.nspacl::text,
 (SELECT array_agg(a.attname::text ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped),
 current_setting('server_version_num')::int,
 (SELECT array_agg(a.attoptions[1] ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped)
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_type t ON t.oid=c.reltype
JOIN pg_database d ON d.datname=current_database() JOIN pg_roles reader ON reader.rolname=@reader JOIN pg_roles owner ON owner.oid=c.relowner CROSS JOIN pg_control_system() sys
WHERE n.nspname::text=@schema AND c.relname::text=@relation
 AND current_user=session_user AND owner.rolname=current_user AND owner.rolname=@owner AND current_setting('transaction_read_only')='off' AND current_setting('transaction_isolation')='serializable'
 AND owner.rolcanlogin AND NOT owner.rolsuper AND NOT owner.rolcreaterole AND NOT owner.rolcreatedb AND NOT owner.rolreplication AND NOT owner.rolbypassrls AND NOT EXISTS(SELECT FROM pg_auth_members WHERE member=owner.oid)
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
 AND has_schema_privilege(reader.rolname,n.oid,'USAGE') AND has_table_privilege(reader.rolname,c.oid,'SELECT')
""";
    private static async Task<OrdinalReorderNative?> ObserveOrdinalOwnerNative(NpgsqlConnection db,NpgsqlTransaction tx,CatalogSnapshot snapshot,OrdinalReorderDraft draft,CancellationToken token)
    {
        if(draft.Target.ReaderAcl is not {} reader)return null;
        await using var cmd=new NpgsqlCommand(OrdinalOwnerMetadata,db,tx){CommandTimeout=20};
        cmd.Parameters.AddWithValue("schema",draft.Table.Schema);cmd.Parameters.AddWithValue("relation",draft.Table.Name);
        cmd.Parameters.AddWithValue("owner",draft.Target.Owner);cmd.Parameters.AddWithValue("reader",reader.Reader);
        await using var r=await cmd.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||r.GetString(0)!=db.Database||!ulong.TryParse(r.GetString(3),out var sysid))return null;
        var raw=r.GetFieldValue<string[]>(15);if(raw.Length!=2)return null;
        var versions=raw.Select(x=>NativeIdentityAttributeVersion(r.GetInt32(14),[x])).ToArray();if(versions.Any(x=>x is null))return null;
        var acl=new OrdinalReaderAcl(r.GetString(2),r.GetString(11),r.GetString(12),true);
        var n=new OrdinalReorderNative(new(db.Host+":"+db.Port,db.Database),draft.Table,r.GetString(1),sysid,r.GetFieldValue<uint>(4),r.GetFieldValue<uint>(5),r.GetFieldValue<uint>(6),r.GetFieldValue<uint>(7),r.GetFieldValue<uint>(8),r.GetFieldValue<uint>(9),r.GetFieldValue<uint>(10),r.GetFieldValue<string[]>(13).ToImmutableArray(),snapshot.Fingerprint,true,true,r.GetInt32(14),ModelJson.Hash(ModelJson.Serialize(acl)),acl,versions.Select(x=>x!.Value).ToImmutableArray());
        return await r.ReadAsync(token)?null:n;
    }
    private static async Task<ImmutableArray<OrdinalIntRow>> ReadOrdinalRows(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,string first,string second,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT "+Q(first)+","+Q(second)+" FROM ONLY "+Name(table)+" LIMIT 10001",db,tx){CommandTimeout=15};
        await using var r=await q.ExecuteReaderAsync(token);var values=ImmutableArray.CreateBuilder<OrdinalIntRow>();
        while(await r.ReadAsync(token))
        {
            if(values.Count>=10000||r.IsDBNull(0)||r.IsDBNull(1))throw new PlanBlockedException("pg_ordinal_rows","Selected bounded row multiset unavailable.");
            values.Add(new(r.GetInt32(0),r.GetInt32(1)));
        }
        return values.ToImmutable();
    }
    private static async Task<bool> OrdinalHelperNamesAbsent(NpgsqlConnection db,NpgsqlTransaction tx,OrdinalReorderCommandPlan plan,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname::text=@schema AND c.relname::text IN (@new,@old,@newArray,@oldArray)) AND NOT EXISTS(SELECT FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname::text=@schema AND t.typname::text IN (@new,@old,@newArray,@oldArray));",db,tx){CommandTimeout=15};
        q.Parameters.AddWithValue("schema",plan.Table.Schema);q.Parameters.AddWithValue("new",plan.NewName);q.Parameters.AddWithValue("old",plan.OldName);q.Parameters.AddWithValue("newArray","_"+plan.NewName);q.Parameters.AddWithValue("oldArray","_"+plan.OldName);
        return await q.ExecuteScalarAsync(token) is true;
    }
    private static async Task<string> OrdinalUnselectedNative(NpgsqlConnection db,NpgsqlTransaction tx,OrdinalReorderCommandPlan plan,CancellationToken token)
    {
        const string sql="""
SELECT jsonb_build_array(
 (SELECT COALESCE(jsonb_agg(jsonb_build_array(c.oid,c.relfilenode,c.reltype,c.relowner,c.relacl,n.oid,n.nspowner,n.nspacl) ORDER BY n.nspname,c.relname),'[]') FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND c.relkind IN ('r','v','m','S','i') AND NOT(n.nspname::text=@schema AND c.relname::text IN (@table,@new,@old))),
 (SELECT COALESCE(jsonb_agg(to_jsonb(r)-'rolpassword' ORDER BY r.oid),'[]') FROM pg_roles r),
 (SELECT COALESCE(jsonb_agg(to_jsonb(m) ORDER BY m.roleid,m.member,m.grantor),'[]') FROM pg_auth_members m))::text;
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=15};q.Parameters.AddWithValue("schema",plan.Table.Schema);q.Parameters.AddWithValue("table",plan.Table.Name);q.Parameters.AddWithValue("new",plan.NewName);q.Parameters.AddWithValue("old",plan.OldName);
        return ModelJson.Hash((string)(await q.ExecuteScalarAsync(token)??throw new InvalidOperationException()));
    }
    private sealed record OrdinalState(OrdinalReorderNative Native,string Logical,string Rows,int Count,string Unselected,bool HelpersAbsent);
    private static async Task<OrdinalState?> ObserveOrdinalReaderState(NpgsqlConnection db,OrdinalReorderCommandPlan plan,CancellationToken token)
    {
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(token);
        var catalog=await CatalogInTransaction(db,tx,token);var n=await ObserveOrdinalNative(db,tx,catalog,plan.Table,token);if(n is null)return null;
        var rows=await ReadOrdinalRows(db,tx,plan.Table,n.Columns[0],n.Columns[1],token);
        return new(n,ModelJson.Hash(ModelJson.Serialize(catalog.Objects)),OrdinalRowsDigest(rows),rows.Length,await OrdinalUnselectedNative(db,tx,plan,token),await OrdinalHelperNamesAbsent(db,tx,plan,token));
    }
    private static bool OrdinalSameState(OrdinalState? a,OrdinalState? b)=>a is not null&&b is not null&&ModelJson.Serialize(a)==ModelJson.Serialize(b);
    private static bool OrdinalReplacementIdentity(OrdinalReorderDraft draft,OrdinalReorderNative n)=>
        n.SystemIdentifier==draft.Target.SystemIdentifier&&n.DatabaseOid==draft.Target.DatabaseOid&&n.NamespaceOid==draft.Target.NamespaceOid&&n.OwnerOid==draft.Target.OwnerOid&&n.Owner==draft.Target.Owner&&n.Table==draft.Table&&n.Endpoint==draft.Target.Endpoint&&
        n.ReaderAcl==draft.Target.ReaderAcl&&n.ObservedAclDigest==draft.Target.ObservedAclDigest&&n.TableOid!=draft.Target.TableOid&&n.FileNode!=draft.Target.FileNode&&n.RowTypeOid!=draft.Target.RowTypeOid&&n.ArrayTypeOid!=draft.Target.ArrayTypeOid&&n.Columns.SequenceEqual([draft.First.Name,draft.Second.Name]);
    private static bool OrdinalReplacementMatches(OrdinalState? state,OrdinalReorderDraft draft,OrdinalReorderNative inside,string untouched)=>
        state is not null&&OrdinalReplacementIdentity(draft,state.Native)&&ModelJson.Serialize(state.Native)==ModelJson.Serialize(inside)&&state.Logical==draft.ExpectedLogicalObjectsDigest&&state.Rows==draft.ExpectedRowsDigest&&state.Count==draft.Count&&state.Unselected==untouched&&state.HelpersAbsent;
}
