"""SQL Server 2022 automatic/manual nullability fixture, only in labelled disposable lab."""
import hashlib
import urllib.parse
import urllib.request
import threading
import time

COMMON = """
SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET NUMERIC_ROUNDABORT OFF;
GO
CREATE TABLE dbo.relax_index(n int {nullable});
CREATE INDEX IX_relax ON dbo.relax_index(n);
CREATE TABLE dbo.relax_default(n int {nullable} CONSTRAINT DF_relax DEFAULT 3);
CREATE TABLE dbo.relax_check(n int {nullable} CONSTRAINT CK_relax CHECK(n>=0));
CREATE TABLE dbo.relax_stats(n int {nullable});
CREATE STATISTICS S_relax ON dbo.relax_stats(n);
CREATE TABLE dbo.relax_ok(n int {nullable});
INSERT dbo.relax_ok VALUES(7),(11);
CREATE TABLE dbo.relax_big(n bigint {nullable});
INSERT dbo.relax_big VALUES(2147483648);
CREATE TABLE dbo.relax_stale(n int {nullable});
INSERT dbo.relax_stale VALUES(8);
CREATE TABLE dbo.relax_wrong(n int {nullable});
CREATE TABLE dbo.relax_manual(n tinyint {nullable});
INSERT dbo.relax_manual VALUES(17);
CREATE TABLE dbo.relax_ui(n int {nullable});
INSERT dbo.relax_ui VALUES(19);
CREATE TABLE dbo.relax_locked(n int {nullable});
INSERT dbo.relax_locked VALUES(23);
CREATE TABLE dbo.relax_denied(n int {nullable});
INSERT dbo.relax_denied VALUES(29);
CREATE TABLE dbo.relax_replaced(n int {nullable});
INSERT dbo.relax_replaced VALUES(31);
CREATE TABLE dbo.relax_source_stale(n int {nullable});
CREATE TABLE dbo.relax_reader(n int {nullable});
CREATE TABLE dbo.relax_trigger(n int {nullable});
CREATE TABLE dbo.relax_module(n int {nullable});
CREATE TABLE dbo.relax_tighten(n int {tighten});
CREATE TABLE dbo.relax_permission(n int {nullable});
GRANT INSERT ON dbo.relax_permission TO dbcmp_writer;
-- Disposable fixture credentials only: existing database-scope ALTER authorizes
-- the writer without changing any protected table/schema ACL during apply.
GRANT ALTER TO dbcmp_writer;
GRANT SELECT ON OBJECT::sys.synonyms TO dbcmp_reader,dbcmp_writer,dbcmp_lowwriter;
GO
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, source_writer_connection, low_writer_connection, dbcmd, check, browser):
    engine="SqlServer"
    def sql(name, statement, query=False, reviewed=False):
        return dbcmd(engine,name,statement,query=query,observed_interface=reviewed)
    sql(src,COMMON.format(nullable="NULL",tighten="NOT NULL"))
    sql(dst,COMMON.format(nullable="NOT NULL",tighten="NULL"))
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():
        api.compare("ddl")
    def lookup(name,which="Different"):
        status, page=api.req("ddl/page?filter="+which+"&offset=0&limit=100&search="+urllib.parse.quote(name))
        assert status==200
        # The table-level delta remains inventory-only; choose exact child.
        matching=[x["row"] for x in page["rows"] if x["row"]["key"]["kind"]=="Column" and x["row"]["key"]["name"]=="n" and x["row"]["key"].get("parent")==name]
        assert len(matching)==1, f"fixture expected one column delta {name}"
        return matching[0]
    def preview(name,auto=True):
        row=lookup(name)
        check(row["selectable"],"Relaxation exact column selectable "+name)
        review=api.review("ddl",[row["differenceId"]])
        check(review["eligible"]==auto,"Relaxation exact eligibility "+name)
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"Relaxation exact reviewed download "+name)
        if auto:
            check(review["ddl"]["tables"]==[{"schema":"dbo","table":name}] and "Reviewed object metadata changed" in review["ddl"]["sql"],"Relaxation exact locked table and physical proof "+name)
            check(len(p["requested"])==len(p["included"])==1 and not p["addedDependencies"],"Relaxation logical single-column selection "+name)
        else:api.apply(review,writer_connection,"export-only")
        return review,p["script"]
    def blocked(name,script,expected,reviewed=True):
        failed=False
        try:sql(name,script,reviewed=reviewed)
        except RuntimeError as err:failed=expected in str(err)
        check(failed,"Relaxation stale/unsafe script refused "+expected)
    def nullable(name,table):
        return sql(name,"SET NOCOUNT ON;SELECT is_nullable FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo."+table+"') AND name=N'n';",query=True)
    compare()
    for name in ("relax_index","relax_default","relax_check","relax_stats","relax_tighten","relax_permission"):
        check(not lookup(name)["selectable"],"Relaxation unsafe class blocked "+name)
    both=[lookup(x)["differenceId"] for x in ("relax_ok","relax_big")]
    status,_=api.req("preview",{"mode":"ddl","selected":both,"includeDependencies":True,"allowDestructive":False})
    if status==202:
        outcome=api.wait();check(outcome["state"]=="blocked" and not outcome.get("hasPreview"),"Relaxation mixed/multiple preview refused")
    else:check(status==409,"Relaxation mixed/multiple preview refused")
    # Retain exact guarded manual export for the deliberately excluded tinyint class.
    _,manual=preview("relax_manual",auto=False)
    blocked(src,manual,"Reviewed physical destination mismatch")
    blocked(dst,manual,"Reviewed physical destination mismatch",reviewed=False)
    sql(dst,manual,reviewed=True)
    check(nullable(dst,"relax_manual")=="1" and sql(dst,"SET NOCOUNT ON;SELECT SUM(n) FROM dbo.relax_manual;",query=True)=="17","Relaxation tinyint manual path unchanged")
    compare();r,script=preview("relax_ok")
    check("ALTER TABLE [dbo].[relax_ok] ALTER COLUMN [n] int NULL;" in script and "[relax_big]" not in script,"Relaxation one exact integer column only")
    def request_apply(r,writer):
        return api.req("apply",{"revisionId":r["revisionId"],"reviewHash":r["reviewHash"],"planHash":r["planHash"],"confirmation":r["confirmation"],"reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":True,"writer":writer})
    status,_=request_apply(r,source_writer_connection)
    check(status==409 and nullable(dst,"relax_ok")=="0","Relaxation source endpoint writer rejected")
    status,_=request_apply(r,target_connection)
    check(status==409 and nullable(dst,"relax_ok")=="0","Relaxation reader refused as writer")
    before=sql(dst,"SET NOCOUNT ON;SELECT n FROM dbo.relax_ok ORDER BY n;",query=True)
    table_id=sql(dst,"SET NOCOUNT ON;SELECT OBJECT_ID(N'dbo.relax_ok');",query=True)
    api.apply(r,writer_connection,"committed");compare()
    check(lookup("relax_ok","All")["state"]=="Equal" and nullable(dst,"relax_big")=="0" and nullable(src,"relax_ok")=="1","Relaxation target equal and unselected target unchanged")
    check(sql(dst,"SET NOCOUNT ON;SELECT n FROM dbo.relax_ok ORDER BY n;",query=True)==before=="7\n11" and sql(src,"SET NOCOUNT ON;SELECT n FROM dbo.relax_ok ORDER BY n;",query=True)==before,"Relaxation preserves all existing rows and source")
    check(sql(dst,"SET NOCOUNT ON;SELECT OBJECT_ID(N'dbo.relax_ok');",query=True)==table_id,"Relaxation same heap object identity")
    sql(dst,"BEGIN TRAN; INSERT dbo.relax_ok VALUES(NULL); IF NOT EXISTS(SELECT 1 FROM dbo.relax_ok WHERE n IS NULL) THROW 50000,'null unavailable',1; ROLLBACK;")
    check(sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM dbo.relax_ok;",query=True)=="2","Relaxation future NULL accepted; fixture insert rolled back")
    compare();r,big=preview("relax_big")
    check("ALTER COLUMN [n] bigint NULL;" in big,"Relaxation exact bigint no conversion")
    api.apply(r,writer_connection,"committed");compare()
    check(sql(dst,"SET NOCOUNT ON;SELECT SUM(n) FROM dbo.relax_big;",query=True)=="2147483648" and lookup("relax_big","All")["state"]=="Equal","Relaxation preserves bigint value")
    compare();r,_=preview("relax_denied")
    result=api.apply(r,low_writer_connection,"rejected")
    check("ddl_trigger_visibility" in result["code"] and nullable(dst,"relax_denied")=="0","Relaxation incomplete writer metadata denied before mutation")
    dbcmd(engine,dst,"GRANT VIEW ANY DEFINITION TO dbcmp_lowwriter;",database="master")
    compare();r,_=preview("relax_denied")
    result=api.apply(r,low_writer_connection,"rolled_back")
    check("ddl_body" in result["code"] and nullable(dst,"relax_denied")=="0" and sql(dst,"SET NOCOUNT ON;SELECT SUM(n) FROM dbo.relax_denied;",query=True)=="29","Relaxation missing ALTER permission rolls back without changing data")
    compare();r,stale=preview("relax_stale")
    sql(dst,"ALTER TABLE dbo.relax_stale ALTER COLUMN n bigint NOT NULL;")
    blocked(dst,stale,"Reviewed object metadata changed")
    api.apply(r,writer_connection,"rejected")
    check(nullable(dst,"relax_stale")=="0","Relaxation stale type not changed")
    compare();r,_=preview("relax_source_stale")
    sql(src,"ALTER TABLE dbo.relax_source_stale ALTER COLUMN n bigint NULL;")
    api.apply(r,writer_connection,"rejected");check(nullable(dst,"relax_source_stale")=="0","Relaxation stale source rejected")
    compare();r,_=preview("relax_replaced")
    oldid=sql(dst,"SET NOCOUNT ON;SELECT OBJECT_ID(N'dbo.relax_replaced');",query=True)
    sql(dst,"DROP TABLE dbo.relax_replaced;\nGO\nCREATE TABLE dbo.relax_replaced(n int NOT NULL); INSERT dbo.relax_replaced VALUES(31);\nGO")
    check(sql(dst,"SET NOCOUNT ON;SELECT OBJECT_ID(N'dbo.relax_replaced');",query=True)!=oldid,"Relaxation fixture replacement has distinct object identity")
    api.apply(r,writer_connection,"rejected");check(nullable(dst,"relax_replaced")=="0","Relaxation same logical definition/new physical table refused")
    compare();r,_=preview("relax_locked");errors=[]
    def holder():
        try:sql(dst,"BEGIN TRAN; SELECT COUNT(*) FROM dbo.relax_locked WITH(TABLOCKX,HOLDLOCK); WAITFOR DELAY '00:00:15'; ROLLBACK;")
        except Exception as e:errors.append(str(e))
    thread=threading.Thread(target=holder);thread.start()
    try:
        until=time.monotonic()+8
        while time.monotonic()<until:
            if sql(dst,"SET NOCOUNT ON;SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_associated_entity_id=OBJECT_ID(N'dbo.relax_locked') AND request_mode='X' AND request_status='GRANT';",query=True)!="0":break
            time.sleep(.1)
        else:raise RuntimeError("disposable SQL table lock not established")
        result=api.apply(r,writer_connection,"rejected")
        check("locks" in result["code"] and nullable(dst,"relax_locked")=="0","Relaxation concurrent lock timeout without mutation")
    finally:thread.join(timeout=25)
    check(not thread.is_alive() and not errors,"Relaxation disposable lock released")
    compare();r,tg=preview("relax_trigger")
    dbcmd(engine,dst,"CREATE TRIGGER bluegate_relax_block ON ALL SERVER FOR ALTER_TABLE AS BEGIN INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO\n",database="master")
    try:
        blocked(dst,tg,"Enabled DDL trigger")
        api.apply(r,writer_connection,"rejected")
        check(nullable(dst,"relax_trigger")=="0" and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","Relaxation trigger never fired")
    finally:dbcmd(engine,dst,"DROP TRIGGER bluegate_relax_block ON ALL SERVER;\nGO\n",database="master")
    compare();r,mod=preview("relax_module")
    sql(dst,"SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;\nGO\nCREATE VIEW dbo.relax_new_dep AS SELECT n FROM dbo.relax_module;\nGO\n")
    blocked(dst,mod,"Module inventory changed")
    api.apply(r,writer_connection,"rejected");compare()
    check(not lookup("relax_module")["selectable"],"Relaxation known new module dependency blocked")
    api.close();browser()
    check(nullable(dst,"relax_ui")=="1" and sql(dst,"SET NOCOUNT ON;SELECT SUM(n) FROM dbo.relax_ui;",query=True)=="19","Relaxation Chromium exact apply and data preservation")
