using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Only existing DEFAULT fill needs its independent reader to observe the
    // complete historical row witness. The normal shared identity environment
    // remains NULL-ACL-only for every other operation. No permission is granted.
    private static Task<IdentityEnvironment?> ReadFillIdentityEnvironment(NpgsqlConnection db,NpgsqlTransaction tx,string schema,CancellationToken ct)=>
        ReadIdentityEnvironment(db,tx,schema,ct,fillReadSchemaAcl:true);

    internal sealed record FillSchemaAclGrant(long Owner,long Grantor,long Grantee,string Privilege,bool Grantable,
        string? RoleName,bool OrdinaryLogin,bool NotOwnerMember,bool EffectiveUsageOnly);

    // Accept only the explicit owner default entries and one pre-existing
    // USAGE-only grant by that owner to an ordinary non-owner reader. The raw
    // schema ACL remains in the full native ledger and catalog fingerprint,
    // and the writer's permission digest includes every native ACL and role.
    internal static bool FillSchemaAclProfile(long owner,string ownerName,string principal,IReadOnlyList<FillSchemaAclGrant> grants)
    {
        if(owner<=0||string.IsNullOrEmpty(ownerName)||string.IsNullOrEmpty(principal)||grants.Count!=3||
            grants.Any(g=>g.Owner!=owner||g.Grantor!=owner||g.Grantee<=0||g.Grantable))return false;
        var ownerGrants=grants.Where(g=>g.Grantee==owner).ToArray();
        var readers=grants.Where(g=>g.Grantee!=owner).ToArray();
        return ownerGrants.Length==2&&ownerGrants.All(g=>g.RoleName==ownerName)&&
            ownerGrants.Select(g=>g.Privilege).ToHashSet(StringComparer.Ordinal).SetEquals(["CREATE","USAGE"])&&
            readers is [var reader]&&reader.Privilege=="USAGE"&&reader.OrdinaryLogin&&reader.NotOwnerMember&&reader.EffectiveUsageOnly&&
            !string.IsNullOrWhiteSpace(reader.RoleName)&&reader.RoleName!=ownerName&&(principal==ownerName||principal==reader.RoleName);
    }

    private static async Task<bool> ReadFillSchemaAclProfile(NpgsqlConnection db,NpgsqlTransaction tx,IdentityEnvironment env,CancellationToken ct)
    {
        const string sql="""
SELECT n.nspowner::bigint,a.grantor::bigint,a.grantee::bigint,a.privilege_type,a.is_grantable,
       r.rolname::text,COALESCE(r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolcreaterole AND NOT r.rolcreatedb AND NOT r.rolreplication AND NOT r.rolbypassrls,false),
       CASE WHEN r.oid IS NULL THEN false ELSE NOT pg_catalog.pg_has_role(r.oid,n.nspowner,'MEMBER') END,
       CASE WHEN r.oid IS NULL THEN false ELSE pg_catalog.has_schema_privilege(r.oid,n.oid,'USAGE') AND NOT pg_catalog.has_schema_privilege(r.oid,n.oid,'CREATE') END,
       CURRENT_USER::text,pg_catalog.pg_get_userbyid(n.nspowner)::text
FROM pg_catalog.pg_namespace n CROSS JOIN LATERAL pg_catalog.aclexplode(n.nspacl) a
LEFT JOIN pg_catalog.pg_roles r ON r.oid=a.grantee
WHERE n.oid::bigint=@namespace AND n.nspacl IS NOT NULL
ORDER BY a.grantee,a.privilege_type,a.grantor
""";
        await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};q.Parameters.AddWithValue("namespace",env.NamespaceOid);
        await using var r=await q.ExecuteReaderAsync(ct);var grants=new List<FillSchemaAclGrant>();long owner=0;string? principal=null;
        while(await r.ReadAsync(ct))
        {
            if(grants.Count==3||r.GetString(10)!=env.Owner)return false;
            var actualOwner=r.GetInt64(0);var actualPrincipal=r.GetString(9);
            if(grants.Count==0){owner=actualOwner;principal=actualPrincipal;}
            if(actualOwner!=owner||actualPrincipal!=principal)return false;
            grants.Add(new(actualOwner,r.GetInt64(1),r.GetInt64(2),r.GetString(3),r.GetBoolean(4),r.IsDBNull(5)?null:r.GetString(5),r.GetBoolean(6),r.GetBoolean(7),r.GetBoolean(8)));
        }
        return principal is not null&&FillSchemaAclProfile(owner,env.Owner,principal,grants);
    }
}
