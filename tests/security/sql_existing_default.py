"""SQL Server 2022 disposable engine semantics + approved-review-only product observation.

Only run from run.py, which owns and labels both throwaway containers. The
DROP/ADD experiments below use the administrative fixture connection directly;
they are NOT a Bluegate execution path and never bypass a product guard.
"""
import urllib.parse
import hashlib

SETUP = """
SET NOCOUNT ON;
IF CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))<>16 OR DB_NAME()<>N'dbcmp'
    THROW 51000, 'Disposable SQL Server 2022 dbcmp fixture required', 1;
IF OBJECT_ID(N'dbo.bg_df_gate',N'U') IS NOT NULL OR OBJECT_ID(N'dbo.bg_df_sentinel',N'U') IS NOT NULL
    THROW 51001, 'Fixture already exists', 1;
CREATE TABLE dbo.bg_df_gate (n bigint NULL CONSTRAINT DF_bg_df_gate DEFAULT ({literal}));
INSERT dbo.bg_df_gate(n) VALUES (123),(NULL);
CREATE TABLE dbo.bg_df_sentinel (n int NOT NULL);
INSERT dbo.bg_df_sentinel(n) VALUES (77);
GRANT SELECT ON OBJECT::sys.synonyms TO dbcmp_reader,dbcmp_writer;
"""

# Selected table/column identity and eligible metadata. Table modify_date is
# intentionally omitted: DROP/ADD itself can change it. Constraint identity is
# observed separately, never assumed to survive the replacement.
TABLE_STATE = """
SET NOCOUNT ON;
SELECT CONCAT(t.object_id,'|',CONVERT(nvarchar(30),t.create_date,126),'|',s.schema_id,'|',USER_NAME(s.principal_id),
'|',COALESCE(CONVERT(varchar(20),t.principal_id),'NULL'),'|',c.column_id,'|',c.name,'|',c.system_type_id,'|',c.user_type_id,
'|',c.max_length,'|',c.precision,'|',c.scale,'|',c.is_nullable,'|',c.is_identity,'|',c.is_computed)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
WHERE t.object_id=OBJECT_ID(N'dbo.bg_df_gate',N'U');
"""
DEFAULT_STATE = """
SET NOCOUNT ON;
SELECT CONCAT(d.object_id,'|',CONVERT(nvarchar(30),d.create_date,126),'|',d.name,'|',d.definition,'|',d.parent_object_id,'|',d.parent_column_id,'|',d.is_system_named)
FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id AND c.default_object_id=d.object_id
WHERE d.parent_object_id=OBJECT_ID(N'dbo.bg_df_gate',N'U');
"""
ROWS = "SET NOCOUNT ON; SELECT CONCAT(COUNT(*),'|',SUM(CASE WHEN n=123 THEN 1 ELSE 0 END),'|',SUM(CASE WHEN n IS NULL THEN 1 ELSE 0 END)) FROM dbo.bg_df_gate;"
# Hash unselected catalog rows with stable ordering, including physical IDs,
# definitions, child columns, indexes, permissions and extended properties.
# This detects drift in the observed catalog, not dynamic/external consumers.
OTHER_CATALOG = """
SET NOCOUNT ON;
SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),(
 SELECT
 JSON_QUERY((SELECT o.object_id,o.schema_id,o.parent_object_id,o.name,o.type,o.create_date,o.modify_date,o.principal_id,OBJECT_DEFINITION(o.object_id) AS definition
   FROM sys.objects o WHERE o.is_ms_shipped=0 AND o.object_id<>OBJECT_ID(N'dbo.bg_df_gate')
   AND o.parent_object_id<>OBJECT_ID(N'dbo.bg_df_gate') ORDER BY o.object_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS objects,
 JSON_QUERY((SELECT c.object_id,c.column_id,c.name,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.is_nullable,c.default_object_id
   FROM sys.columns c JOIN sys.objects o ON o.object_id=c.object_id WHERE o.is_ms_shipped=0 AND o.object_id<>OBJECT_ID(N'dbo.bg_df_gate')
   ORDER BY c.object_id,c.column_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS columns,
 JSON_QUERY((SELECT i.object_id,i.index_id,i.name,i.type,i.is_unique,i.is_disabled
   FROM sys.indexes i JOIN sys.objects o ON o.object_id=i.object_id WHERE o.is_ms_shipped=0 AND o.object_id<>OBJECT_ID(N'dbo.bg_df_gate')
   ORDER BY i.object_id,i.index_id FOR JSON PATH,INCLUDE_NULL_VALUES)) AS indexes,
 JSON_QUERY((SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state
   FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH,INCLUDE_NULL_VALUES)) AS permissions,
 JSON_QUERY((SELECT class,major_id,minor_id,name,CONVERT(nvarchar(4000),value) AS value FROM sys.extended_properties
   ORDER BY class,major_id,minor_id,name FOR JSON PATH,INCLUDE_NULL_VALUES)) AS properties
 FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES))),2);
"""
DROP="ALTER TABLE dbo.bg_df_gate DROP CONSTRAINT DF_bg_df_gate;"
ADD="ALTER TABLE dbo.bg_df_gate ADD CONSTRAINT DF_bg_df_gate DEFAULT (2) FOR n;"


def review_only(api,current,check):
    # Product can now prepare this narrow review but this legacy native gate
    # must not exercise its apply endpoint. Inspect both exact command strings
    # and the deliberately non-executable standalone artifact.
    check(current["state"]=="Different" and current["selectable"] and current["differenceId"],
          "DEFAULT genuine typed review selectable")
    status,_=api.req("preview",{"mode":"ddl","selected":[current["differenceId"]],"includeDependencies":True,"allowDestructive":False})
    check(status==202,"DEFAULT preview request accepted for validation")
    outcome=api.wait();rs,r=api.req("review");ps,p=api.req("preview")
    commands="ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\nALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT (2) FOR [n];"
    check(outcome["state"]=="complete" and rs==ps==200 and r["eligible"] and r["ddl"]["sql"]==commands and
          r["ddl"]["existingDefault"]["sqlSha256"]==hashlib.sha256(commands.encode()).hexdigest() and r["planHash"]==p["planSha256"] and
          p["scriptSha256"]==hashlib.sha256(p["script"].encode()).hexdigest() and "THROW 50000, 'Application-only review" in p["script"] and commands in p["script"],
          "DEFAULT approved-review artifact exact; no standalone execution")


def run(*,api_url,api_type,src,dst,source_connection,target_connection,low_reader_connection,dbcmd,check):
    def sql(node,statement,query=False):
        return dbcmd("SqlServer",node,statement,query=query)
    def snapshot(node):
        return (sql(node,TABLE_STATE,True),sql(node,DEFAULT_STATE,True),sql(node,ROWS,True),
                sql(node,OTHER_CATALOG,True),sql(node,"SET NOCOUNT ON; SELECT n FROM dbo.bg_df_sentinel;",True))
    sql(src,SETUP.format(literal=2));sql(dst,SETUP.format(literal=1))
    check(sql(dst,"SET NOCOUNT ON; SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'));",True)=="16",
          "DEFAULT gate SQL Server 2022")
    original=snapshot(dst);source_before=snapshot(src)
    fields=original[1].split("|")
    check(len(fields)==7 and fields[2:4]==["DF_bg_df_gate","((1))"] and fields[5:]==["1","0"] and
          original[2]=="2|1|1" and original[4]=="77","DEFAULT native initial association and rows")
    api=api_type(api_url);api.connect("SqlServer",source_connection,target_connection);api.compare("ddl")
    def row():
        status,page=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search="+urllib.parse.quote("DF_bg_df_gate"))
        if status!=200:raise AssertionError("DDL page unavailable")
        found=[x["row"] for x in page["rows"] if x["row"]["key"]["name"]=="DF_bg_df_gate"]
        if len(found)!=1:raise AssertionError("fixture constraint not unique")
        return found[0]
    current=row()
    review_only(api,current,check)
    def preview_blocked(item,reason):
        status,_=api.req("preview",{"mode":"ddl","selected":[item["differenceId"]],"includeDependencies":True,"allowDestructive":False})
        check(status==202,"DEFAULT preview request accepted for validation")
        outcome=api.wait()
        check(outcome["state"]=="blocked" and reason in outcome["message"] and not outcome["hasPreview"],
              "DEFAULT preview rejected: "+reason)
    check(snapshot(dst)==original and snapshot(src)==source_before,"DEFAULT product review without approval changes nothing")
    api.compare("ddl");current=row()
    # Explicit fixture mutation after comparison: never a product apply.
    sql(dst,"ALTER TABLE dbo.bg_df_gate DROP CONSTRAINT DF_bg_df_gate; ALTER TABLE dbo.bg_df_gate ADD CONSTRAINT DF_bg_df_gate DEFAULT (3) FOR n;")
    drifted=snapshot(dst)
    preview_blocked(current,"stale_comparison")
    check(snapshot(dst)==drifted and drifted[1].split("|")[3]=="((3))","DEFAULT destination drift rejected without product mutation")
    # Return fixture to old literal for engine semantics; the baseline is taken
    # again because recreating the constraint changes its physical identity.
    sql(dst,"ALTER TABLE dbo.bg_df_gate DROP CONSTRAINT DF_bg_df_gate; ALTER TABLE dbo.bg_df_gate ADD CONSTRAINT DF_bg_df_gate DEFAULT (1) FOR n;")
    original=snapshot(dst)
    api.connect("SqlServer",source_connection,low_reader_connection);api.compare("ddl")
    limited=row()
    check(not limited["selectable"] and "Review fingerprint:" not in (limited.get("unsupportedReason") or ""),
          "DEFAULT insufficient server visibility yields no review evidence")
    preview_blocked(limited,"unsupported_difference")
    for checkpoint,body in (("drop",DROP),("add",DROP+ADD)):
        result=sql(dst,"SET NOCOUNT ON; BEGIN TRY BEGIN TRANSACTION; "+body+
            " THROW 51007, 'injected fixture failure', 1; END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK TRANSACTION; SELECT ERROR_NUMBER(); END CATCH;",True)
        check(result=="51007" and snapshot(dst)==original,
              "DEFAULT rollback after injected "+checkpoint+" restores identity, metadata, rows and unselected catalog")
    # Engine experiment only, committed in the labelled disposable database.
    sql(dst,"SET XACT_ABORT ON; BEGIN TRANSACTION; "+DROP+ADD+" COMMIT TRANSACTION;")
    after=snapshot(dst);new_fields=after[1].split("|")
    check(after[0]==original[0] and len(new_fields)==7 and new_fields[2:4]==["DF_bg_df_gate","((2))"] and
          new_fields[4:]==fields[4:] and new_fields[0]!=original[1].split("|")[0],
          "DEFAULT recreated constraint has new observed object_id, exact name, definition and binding")
    check(after[2:]==original[2:] and snapshot(src)==source_before,
          "DEFAULT old rows, source and all observed unselected catalog and sentinel remain intact")
    result=sql(dst,"SET NOCOUNT ON; BEGIN TRANSACTION; INSERT dbo.bg_df_gate DEFAULT VALUES; SELECT COUNT(*) FROM dbo.bg_df_gate WHERE n=2; ROLLBACK TRANSACTION;",True)
    check(result=="1" and snapshot(dst)==after,"DEFAULT future INSERT uses new value; fixture insertion rolled back")
    api.close()
