namespace DbCompare.Core;

/// <summary>Shared conservative catalog visibility precondition. Do not treat
/// a database-wide grant as proof when the effective principal has a more
/// specific metadata/control DENY. The database administrator is trusted.</summary>
public static class SqlServerCatalogVisibility
{
    public const string CompleteMetadataQuery = """
SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION')=1
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions p JOIN sys.user_token tok ON tok.principal_id=p.grantee_principal_id
   WHERE p.state='D' AND p.permission_name IN ('VIEW DEFINITION','VIEW SECURITY DEFINITION','VIEW PERFORMANCE DEFINITION','CONTROL'))
 THEN 1 ELSE 0 END
""";
}
