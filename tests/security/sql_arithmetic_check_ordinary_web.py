"""Ordinary positive existing typed SQL Server arithmetic CHECK in our disposable laboratory."""
from pathlib import Path
from sql_arithmetic_check_cases import CASE,EXPRESSION
import os, shutil, secrets, subprocess, tempfile, hashlib, re, urllib.request, urllib.parse

ROOT=Path(__file__).resolve().parents[2]
SELECTOR="BLUEGATE_SQL_ARITHMETIC_CHECK_WEB_ONLY"

def main():
    print("CASE",CASE,flush=True)
    assert __debug__ and os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"
    assert {k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}=={SELECTOR}
    app=(ROOT/"src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll").resolve()
    assert app.is_file() and Path(os.environ.get("DB_SECURITY_APP",str(app))).resolve()==app
    tmp=Path(os.environ["DB_SECURITY_TMP"]).resolve()
    assert tmp.is_dir() and tmp!=ROOT and ROOT not in tmp.parents
    assert shutil.disk_usage(tmp).free>=120*1024**3 and shutil.disk_usage("/").free>=35*1024**3
    available=next(int(l.split()[1]) for l in Path("/proc/meminfo").read_text().splitlines() if l.startswith("MemAvailable:"))
    assert available>=18*1024**2
    # Existing labelled lab lifecycle only; never mixed suite main.
    import run as h
    assert h.APP==app
    h.cmd(["docker","image","inspect",h.SQL_IMAGE])
    names=[h.LAB+"-sqlserver-"+side for side in ("src","dst")]
    made=False;nonce=secrets.token_hex(24)
    def sql(node,statement,query=False,database="dbcmp"):
        h.assert_own(node)
        return h.dbcmd("SqlServer",node,statement,database=database,query=query)
    def absent(node,database="dbcmp"):
        return sql(node,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.bg_range_scores');",True,database)=="0"
    def rows(node,database="dbcmp"):
        return sql(node,"SET NOCOUNT ON; SELECT COALESCE(CONVERT(varchar(12),n),'NULL') FROM dbo.bg_range_scores ORDER BY n; SELECT n FROM dbo.bg_range_keep ORDER BY n;",True,database)
    def writer(statement):
        h.assert_own(dst)
        return h.cmd(["docker","exec","-i","-e","SQLCMDPASSWORD",dst,"/opt/mssql-tools18/bin/sqlcmd",
                      "-S","127.0.0.1,1433","-U","dbcmp_writer","-C","-b","-d","dbcmp","-h","-1","-W"],
                     input=statement,env={**os.environ,"SQLCMDPASSWORD":h.WRITE})
    def catalog_identity(node):
        return sql(node,"""SET NOCOUNT ON;
SELECT t.object_id,t.create_date,c.column_id,c.system_type_id,c.user_type_id,c.is_nullable
FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE t.object_id=OBJECT_ID('dbo.bg_range_scores');
SELECT object_id,name,type,create_date,modify_date FROM sys.objects WHERE object_id IN(OBJECT_ID('dbo.bg_range_keep'),OBJECT_ID('dbo.bg_range_marker')) ORDER BY object_id;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
SELECT principal_id,name,type,owning_principal_id,default_schema_name,CONVERT(varchar(256),sid,2),authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;
""",True)
    def snapshot(node):
        return sql(node,"""SET NOCOUNT ON;
SELECT t.object_id,t.create_date,t.modify_date,c.column_id,c.system_type_id,c.user_type_id,c.is_nullable,c.default_object_id
 FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE t.object_id=OBJECT_ID('dbo.bg_range_scores');
SELECT d.object_id,d.create_date,d.name,d.definition,d.parent_column_id,d.is_system_named,d.is_disabled,d.is_not_trusted,d.is_not_for_replication,d.uses_database_collation FROM sys.check_constraints d WHERE d.parent_object_id=OBJECT_ID('dbo.bg_range_scores');
SELECT object_id,name,type,create_date,modify_date FROM sys.objects WHERE object_id IN(OBJECT_ID('dbo.bg_range_keep'),OBJECT_ID('dbo.bg_range_marker')) ORDER BY object_id;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
SELECT principal_id,name,type,owning_principal_id,default_schema_name,CONVERT(varchar(256),sid,2),authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;
""",True)
    try:
        h.cmd(["docker","network","create","--label",h.LABEL,h.NETS[0]]);made=True
        src,_=h.launch("SqlServer","src");dst,_=h.launch("SqlServer","dst")
        assert [src,dst]==names
        for node,side in ((src,"source"),(dst,"target")):
            constraint=f" CONSTRAINT CK_bg_range_n CHECK ({EXPRESSION})" if side=="source" else ""
            # Standard synthetic read profile provisioned once, before observation.
            sql(node,f"""CREATE DATABASE dbcmp;
GO
CREATE LOGIN dbcmp_writer WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_reader WITH PASSWORD='{h.READ}',CHECK_POLICY=OFF;
ALTER DATABASE dbcmp SET COMPATIBILITY_LEVEL=160;
ALTER DATABASE dbcmp SET ALLOW_SNAPSHOT_ISOLATION ON;
GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;
GO
USE dbcmp;
CREATE USER dbcmp_reader FOR LOGIN dbcmp_reader;
CREATE USER dbcmp_writer FOR LOGIN dbcmp_writer;
GRANT SELECT,VIEW DEFINITION,VIEW SECURITY DEFINITION TO dbcmp_reader,dbcmp_writer;
GRANT ALTER,INSERT TO dbcmp_writer;
GRANT SELECT ON OBJECT::sys.sql_expression_dependencies TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.synonyms TO dbcmp_reader,dbcmp_writer;
CREATE TABLE dbo.bg_range_scores(n int NULL{constraint}) ON [PRIMARY];
INSERT dbo.bg_range_scores(n) VALUES(NULL),(-2),(0),(2),(8),(8);
CREATE TABLE dbo.bg_range_keep(n int NOT NULL);
INSERT dbo.bg_range_keep VALUES(17),(29);
CREATE TABLE dbo.bg_range_marker(marker varchar(64) NOT NULL);
INSERT dbo.bg_range_marker VALUES('{nonce+":"+side}');
GO
""",database="master")
        h.check(all(sql(n,"SET NOCOUNT ON; SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'));",True)=="16" for n in names),"exact SQL Server 2022 new disposable databases")
        h.check(sql(src,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID('dbo.bg_range_scores') AND d.name='CK_bg_range_n' AND d.is_system_named=0 AND d.is_disabled=0 AND d.is_not_trusted=0 AND d.is_not_for_replication=0 AND c.system_type_id=56 AND c.is_nullable=1;",True)=="1" and absent(dst),"native named trusted range source CHECK associated with nullable int target absence")
        baseline=(rows(src),rows(dst),snapshot(src),snapshot(dst))
        h.check(baseline[0]==baseline[1] and baseline[0].splitlines()==["NULL","-2","0","2","8","8","17","29"],"exact compatible existing NULL/bounds/interior/duplicate row multiset and sentinel")
        # Actual backup and restore of disposable target only, before read-only review.
        sql(dst,"""BACKUP DATABASE dbcmp TO DISK=N'/var/opt/mssql/data/range-check-ordinary.bak' WITH INIT,CHECKSUM;
RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/range-check-ordinary.bak' WITH CHECKSUM;
RESTORE DATABASE bg_verify FROM DISK=N'/var/opt/mssql/data/range-check-ordinary.bak' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bg_verify_range.mdf', MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bg_verify_range.ldf', CHECKSUM;""",database="master")
        h.check(rows(dst,"bg_verify")==baseline[1] and absent(dst,"bg_verify"),"real target backup restored and verified")
        unchanged_identity=catalog_identity(dst)
        def_text=sql(src,"SET NOCOUNT ON; SELECT definition FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.bg_range_scores') AND name='CK_bg_range_n';",True)
        assert len(def_text)<128 and re.fullmatch(r"[()\[\]0-9A-Za-z<>= +*%!-]+",def_text) and re.sub(r"[()\[\] ]","",def_text).lower()==re.sub(r"[()\[\] ]","",EXPRESSION).lower()
        command="ALTER TABLE [dbo].[bg_range_scores] WITH CHECK ADD CONSTRAINT [CK_bg_range_n] CHECK "+def_text+";"
        with h.relay_endpoint("SqlServer",src,h.NETS[0]) as sr,h.relay_endpoint("SqlServer",dst,h.NETS[0]) as dr,tempfile.TemporaryDirectory(prefix="ordinary-range-check-",dir=tmp) as work:
            port=h.freeport()
            env={**os.environ,"DBCOMPARE_WEB_PORT":str(port),"DBCOMPARE_WEB_CONTAINER":"0","DBCOMPARE_WEB_LOCAL_LAB":"1","DBCOMPARE_REVIEW_SECONDS":"30","DBCOMPARE_WEB_WORK":work}
            with open(Path(work)/"web.log","w+") as log:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=ROOT/"src/DbCompare.Web",env=env,stdout=log,stderr=log)
                try:
                    url=f"http://127.0.0.1:{port}";h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20)
                    api=h.Api(url)
                    try:
                        api.connect("SqlServer",h.connection("SqlServer",sr,"dbcmp_reader",h.READ),h.connection("SqlServer",dr,"dbcmp_reader",h.READ))
                        def find():
                            status,page=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search=CK_bg_range_n")
                            assert status==200
                            found=[x["row"] for x in page["rows"] if x["row"]["key"]=={"kind":"Constraint","schema":"dbo","name":"CK_bg_range_n","parent":"bg_range_scores"}]
                            assert len(found)==1
                            return found[0]
                        api.compare("ddl");row=find()
                        h.check(row["state"]=="SourceOnly" and row["selectable"] and bool(row["differenceId"]),"exact source-only named arithmetic CHECK selectable")
                        selected=[row["differenceId"]]
                        h.check(api.req("preview",{"mode":"ddl","selected":selected,"includeDependencies":False,"allowDestructive":False})[0]==202,"single exact selection accepted")
                        h.check(api.wait()["state"]=="complete","review completed without mutation")
                        status,review=api.req("review");h.check(status==200 and review["eligible"] and not review["destructive"],"typed review eligible")
                        status,plan=api.req("preview")
                        h.check(status==200 and plan["requested"]==plan["included"]==selected and not plan["addedDependencies"] and len(plan["changes"])==1,"single existing typed constraint plan")
                        sha=lambda x:hashlib.sha256(x.encode()).hexdigest()
                        wrapped="EXEC sys.sp_executesql N'"+command.replace("'","''")+"';"
                        h.check(wrapped in plan["script"] and wrapped in review["ddl"]["sql"] and review["ddl"]["tables"]==[{"schema":"dbo","table":"bg_range_scores"}] and len(review["ddl"]["expectedDefinitions"])==2 and review["planHash"]==plan["planSha256"] and plan["scriptSha256"]==sha(plan["script"]),"exact typed arithmetic SQL and reviewed plan hashes")
                        h.check(any("arithmetic overflow" in w and "NULL follows" in w for w in plan["warnings"]),"review discloses native arithmetic and NULL effects")
                        h.check((rows(src),rows(dst),snapshot(src),snapshot(dst))==baseline,"review preserved both sides")
                        result=api.apply(review,h.connection("SqlServer",dr,"dbcmp_writer",h.WRITE),"committed")
                        h.check(result["state"]=="committed" and result.get("changes")==1,"one selected named trusted arithmetic CHECK committed through normal typed Web Apply")
                        api.compare("ddl");h.check(find()["state"]=="Equal" and not find()["selectable"],"fresh independent comparison equals selected constraint")
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
        definition="SET NOCOUNT ON; SELECT d.name,d.definition,d.parent_column_id,d.is_system_named,d.is_disabled,d.is_not_trusted,d.is_not_for_replication,d.uses_database_collation,c.system_type_id,c.is_nullable FROM sys.check_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id WHERE d.parent_object_id=OBJECT_ID('dbo.bg_range_scores');"
        h.check(sql(dst,definition,True)==sql(src,definition,True),"independent committed native CHECK matches source metadata")
        h.check(catalog_identity(dst)==unchanged_identity and rows(dst)==baseline[1] and snapshot(src)==baseline[2],"committed table/column identity, rows, ACL, roles and sentinel preserved")
        post=snapshot(dst)
        h.check(writer("""SET NOCOUNT ON; SET XACT_ABORT ON;
BEGIN TRANSACTION;
INSERT dbo.bg_range_scores(n) OUTPUT COALESCE(CONVERT(varchar(12),inserted.n),'NULL') VALUES(NULL),(-2),(8);
ROLLBACK TRANSACTION;
""").splitlines()==["NULL","-2","8"],"future legal NULL/boundary inserts accepted and rolled back")
        h.check(snapshot(dst)==post and rows(dst)==baseline[1] and snapshot(src)==baseline[2],"native witness rollback preserves committed state and source")
        h.check(rows(src)==baseline[0] and rows(dst)==baseline[1] and snapshot(src)==baseline[2] and not absent(dst),"final source and target rows unchanged; only selected CHECK present")
        h.check(rows(dst,"bg_verify")==baseline[1] and absent(dst,"bg_verify"),"restored backup unchanged")
    finally:
        for name in names:h.cleanup_container(name)
        if made:
            assert h.cmd(["docker","network","inspect",h.NETS[0],"--format",'{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(["docker","network","rm",h.NETS[0]])
    h.check(not h.cmd(["docker","ps","-a","--filter","label="+h.LABEL,"--format","{{.Names}}"]),"own disposable containers cleaned")
    h.check(not h.cmd(["docker","network","ls","--filter","label="+h.LABEL,"--format","{{.Name}}"]),"own disposable network cleaned")
    print(f"SQL Server bounded AND arithmetic CHECK ordinary normal Web checks: {h.N}",flush=True)
if __name__=="__main__":main()
