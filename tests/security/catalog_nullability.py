"""Manual SQL Server nullability fixture, only in labelled disposable lab."""
import hashlib
import urllib.parse
import urllib.request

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
CREATE TABLE dbo.relax_trigger(n int {nullable});
CREATE TABLE dbo.relax_module(n int {nullable});
CREATE TABLE dbo.relax_tighten(n int {tighten});
CREATE TABLE dbo.relax_permission(n int {nullable});
GRANT INSERT ON dbo.relax_permission TO dbcmp_writer;
GO
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, dbcmd, check, browser):
    engine="SqlServer"
    def sql(name, statement, query=False, reviewed=False):
        return dbcmd(engine,name,statement,query=query,observed_interface=reviewed)
    sql(src,COMMON.format(nullable="NULL",tighten="NOT NULL"))
    sql(dst,COMMON.format(nullable="NOT NULL",tighten="NULL"))
    browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():
        api.compare("ddl")
    def lookup(name):
        status, page=api.req("ddl/page?filter=Different&offset=0&limit=100&search="+urllib.parse.quote(name))
        assert status==200
        # The table-level delta remains inventory-only; choose exact child.
        matching=[x["row"] for x in page["rows"] if x["row"]["key"]["kind"]=="Column" and x["row"]["key"]["name"]=="n" and x["row"]["key"].get("parent")==name]
        assert len(matching)==1, f"fixture expected one column delta {name}"
        return matching[0]
    def preview(name):
        row=lookup(name)
        check(row["selectable"],"Relaxation exact column selectable "+name)
        review=api.review("ddl",[row["differenceId"]])
        check(not review["eligible"],"Relaxation manual-only "+name)
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"Relaxation exact reviewed download "+name)
        api.apply(review,writer_connection,"export-only")
        return p["script"]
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
    script=preview("relax_ok")
    check("ALTER TABLE [dbo].[relax_ok] ALTER COLUMN [n] int NULL;" in script and "[relax_big]" not in script,"Relaxation one exact integer column only")
    blocked(src,script,"Reviewed physical destination mismatch")
    blocked(dst,script,"Reviewed physical destination mismatch",reviewed=False)
    sql(dst,script,reviewed=True)
    check(nullable(dst,"relax_ok")=="1" and nullable(dst,"relax_big")=="0" and nullable(src,"relax_ok")=="1","Relaxation target only and unselected target unchanged")
    check(sql(dst,"SET NOCOUNT ON;SELECT SUM(n) FROM dbo.relax_ok;",query=True)=="18","Relaxation preserves existing rows")
    sql(dst,"BEGIN TRAN; INSERT dbo.relax_ok VALUES(NULL); IF NOT EXISTS(SELECT 1 FROM dbo.relax_ok WHERE n IS NULL) THROW 50000,'null unavailable',1; ROLLBACK;")
    compare()
    big=preview("relax_big")
    check("ALTER COLUMN [n] bigint NULL;" in big,"Relaxation exact bigint no conversion")
    sql(dst,big,reviewed=True)
    check(sql(dst,"SET NOCOUNT ON;SELECT SUM(n) FROM dbo.relax_big;",query=True)=="2147483648","Relaxation preserves bigint value")
    compare()
    stale=preview("relax_stale")
    sql(dst,"ALTER TABLE dbo.relax_stale ALTER COLUMN n bigint NOT NULL;")
    blocked(dst,stale,"Reviewed object metadata changed")
    check(nullable(dst,"relax_stale")=="0","Relaxation stale type not changed")
    compare()
    tg=preview("relax_trigger")
    dbcmd(engine,dst,"CREATE TRIGGER bluegate_relax_block ON ALL SERVER FOR ALTER_TABLE AS BEGIN INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO\n",database="master")
    try:
        blocked(dst,tg,"Enabled DDL trigger")
        check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","Relaxation trigger never fired")
    finally:dbcmd(engine,dst,"DROP TRIGGER bluegate_relax_block ON ALL SERVER;\nGO\n",database="master")
    compare()
    mod=preview("relax_module")
    sql(dst,"SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;\nGO\nCREATE VIEW dbo.relax_new_dep AS SELECT n FROM dbo.relax_module;\nGO\n")
    blocked(dst,mod,"Module inventory changed")
    compare()
    check(not lookup("relax_module")["selectable"],"Relaxation known new module dependency blocked")
    api.close()
