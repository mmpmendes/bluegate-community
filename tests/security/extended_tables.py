"""Extended-table gate. The manual scripts execute ONLY in labelled disposable fixtures."""
import hashlib,json,urllib.parse,urllib.request

def run(api_url,api_type,src,dst,source_connection,target_connection,writer_connection,dbcmd,check,browser):
    engine="SqlServer"
    def sql(name,statement,query=False):return dbcmd(engine,name,statement,query=query)
    sql(src,"""
SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;
CREATE TABLE dbo.ext_table (id int IDENTITY(-3,2) NOT NULL,
 n int NULL CONSTRAINT DF_ext_n DEFAULT ((42)) CONSTRAINT CK_ext_n CHECK (n>=0),
 code int NOT NULL,
 label nvarchar(40) NULL CONSTRAINT DF_ext_label DEFAULT (N'O''Brien'),
 CONSTRAINT CK_ext_cross CHECK (n IS NULL OR n>=code),
 CONSTRAINT PK_ext PRIMARY KEY CLUSTERED(id),
 CONSTRAINT UQ_ext UNIQUE NONCLUSTERED(code));
INSERT dbo.ext_table(n,code) VALUES (10,1),(20,2);
CREATE TABLE dbo.ext_unselected (id bigint IDENTITY(100,5) NOT NULL,n int NULL CONSTRAINT DF_ext_unselected DEFAULT(7));
CREATE TABLE dbo.ext_dynamic (id int NOT NULL,n datetime2 NOT NULL CONSTRAINT DF_ext_dynamic DEFAULT (GETDATE()));
CREATE TABLE dbo.ext_untrusted(n int NULL CONSTRAINT CK_ext_untrusted CHECK(n>=0));
ALTER TABLE dbo.ext_untrusted NOCHECK CONSTRAINT CK_ext_untrusted;
CREATE TABLE dbo.ext_nfr(id int IDENTITY(1,1) NOT FOR REPLICATION NOT NULL);
CREATE TABLE dbo.ext_system(n int DEFAULT(1));
CREATE TABLE dbo.ext_unsafe_ref(n int PRIMARY KEY,r int REFERENCES dbo.ext_table(id),x int DEFAULT(1));
CREATE TABLE dbo.ext_collision (n int CONSTRAINT DF_ext_collision DEFAULT(8));
CREATE TABLE dbo.ext_context (id int IDENTITY(1,1));
CREATE TABLE dbo.ext_trigger_guard (id int IDENTITY(2,1));
CREATE TABLE dbo.ext_constraint_collision (n int CONSTRAINT DF_ext_late_name DEFAULT(9));
CREATE TABLE dbo.ext_grant_guard (id int IDENTITY(3,1));
CREATE TABLE dbo.ext_extendedprop (id int IDENTITY(1,1));
EXEC sys.sp_addextendedproperty @name=N'fixture_note',@value=N'ordinary annotation',@level0type=N'SCHEMA',@level0name=N'dbo',@level1type=N'TABLE',@level1name=N'ext_extendedprop';
CREATE TABLE dbo.ext_legacy_bound (id int IDENTITY(1,1),n int NULL);
GO
CREATE DEFAULT dbo.ext_legacy_default AS 3;
GO
EXEC sys.sp_bindefault N'dbo.ext_legacy_default',N'dbo.ext_legacy_bound.n';
GO
CREATE TABLE dbo.ext_legacy_rule_bound (id int IDENTITY(1,1),n int NULL);
GO
CREATE RULE dbo.ext_legacy_rule AS @n>=0;
GO
EXEC sys.sp_bindrule N'dbo.ext_legacy_rule',N'dbo.ext_legacy_rule_bound.n';
GO

""")
    # Browser first: select one whole table, no automatic Apply, exact SQL export.
    browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def rows(name):
        status,p=api.req("ddl/page?filter=All&offset=0&limit=100&search="+urllib.parse.quote(name));assert status==200
        return p["rows"]
    def table(name):
        matches=[x for x in rows(name) if x["row"]["key"]["kind"]=="Table" and x["row"]["key"]["name"]==name]
        assert len(matches)==1,name
        return matches[0]
    def preview(name):
        entry=table(name)
        if not entry["row"]["selectable"]:print("Fixture table details:",json.dumps(entry["detail"]),flush=True)
        check(entry["row"]["selectable"],"Extended table manually selectable "+name)
        r=api.review("ddl",[entry["row"]["differenceId"]]);check(not r["eligible"],"Extended table remains export-only")
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"Exact reviewed SQL download SHA-256")
        api.apply(r,writer_connection,"export-only");return plan["script"]
    def rejected(script,expected):
        try:sql(dst,script);raise AssertionError("Expected guarded DDL rejection")
        except RuntimeError as err:check(expected in str(err),"Manual fixture guarded rejection "+expected)
    compare()
    check(all(not table(n)["row"]["selectable"] for n in ("ext_dynamic","ext_untrusted","ext_nfr","ext_system","ext_unsafe_ref","ext_extendedprop","ext_legacy_bound","ext_legacy_rule_bound")),"Unproven default/constraint/identity/FK blocked")
    check(not any(x["row"]["selectable"] for x in rows("ext_table") if x["row"]["key"]["parent"]=="ext_table"),"Atomic children cannot be selected separately")
    script=preview("ext_table")
    check("IDENTITY(-3, 2)" in script and "DF_ext_n" in script and "CK_ext_n" in script and "CK_ext_cross" in script and "PK_ext" in script and "UQ_ext" in script and "ext_unselected" not in script,"Selected table includes exact named structure, excludes unselected table")
    sql(dst,script);compare()
    if table("ext_table")["row"]["state"]!="Equal":print("Fixture recompare table:",json.dumps(table("ext_table")),flush=True)
    check(table("ext_table")["row"]["state"]=="Equal" and all(x["row"]["state"]=="Equal" for x in rows("ext_table") if x["row"]["key"]["parent"]=="ext_table"),"Independent catalogue equality for selected table and children")
    check(table("ext_unselected")["row"]["state"]=="SourceOnly","Unselected table preserved")
    check(sql(src,"SET NOCOUNT ON;SELECT COUNT(*) FROM dbo.ext_table;",query=True)=="2" and sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM dbo.ext_table;",query=True)=="0","Source data not copied or altered")
    check(sql(src,"SET NOCOUNT ON;SELECT CONVERT(int,last_value) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.ext_table');",query=True)=="-1","Source live allocator untouched")
    check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.ext_table') AND CONVERT(int,seed_value)=-3 AND CONVERT(int,increment_value)=2 AND last_value IS NULL;",query=True)=="1","Target identity config but not source live allocator")
    check(sql(dst,"SET NOCOUNT ON;BEGIN TRAN;INSERT dbo.ext_table(code) VALUES(3);SELECT COUNT(*) FROM dbo.ext_table WHERE id=-3 AND n=42 AND label=N'O''Brien';ROLLBACK;",query=True)=="1","Destination new identity/default behavior verified with rollback")
    try:sql(dst,"INSERT dbo.ext_table(n,code) VALUES(-1,4);");raise AssertionError("CHECK expected rejection")
    except RuntimeError as err:check("CHECK constraint" in str(err),"Destination trusted CHECK enforcement")
    compare();script=preview("ext_collision")
    sql(dst,"CREATE TABLE dbo.ext_collision (other int);INSERT dbo.ext_collision VALUES(17);")
    rejected(script,"already an object named")
    check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM dbo.ext_collision WHERE other=17;",query=True)=="1","Late table collision not overwritten")
    compare();script=preview("ext_constraint_collision")
    sql(dst,"CREATE TABLE dbo.ext_collision_other (n int CONSTRAINT DF_ext_late_name DEFAULT(11));INSERT dbo.ext_collision_other DEFAULT VALUES;")
    rejected(script,"already an object named")
    check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM dbo.ext_collision_other WHERE n=11;",query=True)=="1" and sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM sys.tables WHERE name=N'ext_constraint_collision';",query=True)=="0","Late constraint collision no partial table and unselected object preserved")
    compare();script=preview("ext_grant_guard")
    sql(dst,"GRANT SELECT ON SCHEMA::dbo TO dbcmp_writer;")
    try:rejected(script,"Reviewed schema permissions changed")
    finally:sql(dst,"REVOKE SELECT ON SCHEMA::dbo FROM dbcmp_writer;")
    check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM sys.tables WHERE name=N'ext_grant_guard';",query=True)=="0","Changed schema permissions no table created")
    compare();script=preview("ext_context")
    compatibility=int(sql(dst,"SET NOCOUNT ON;SELECT compatibility_level FROM sys.databases WHERE database_id=DB_ID();",query=True))
    sql(dst,"ALTER DATABASE dbcmp SET COMPATIBILITY_LEVEL=150;")
    try:rejected(script,"Reviewed table context changed")
    finally:sql(dst,"ALTER DATABASE dbcmp SET COMPATIBILITY_LEVEL="+str(compatibility)+";")
    check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM sys.tables WHERE name=N'ext_context';",query=True)=="0","Changed context no table created")
    compare();script=preview("ext_trigger_guard")
    dbcmd(engine,dst,"CREATE TRIGGER ext_server_ddl ON ALL SERVER FOR CREATE_TABLE AS BEGIN SET NOCOUNT ON;INSERT dbcmp.dbo.audit_probe VALUES(1);END;\nGO\n",database="master")
    try:
        rejected(script,"Enabled DDL trigger")
        check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","New server DDL trigger did not run")
    finally:dbcmd(engine,dst,"DROP TRIGGER ext_server_ddl ON ALL SERVER;\nGO\n",database="master")
    api.close()
