"""Disposable SQL Server ordinary index auto-apply and rollback proof."""
import hashlib, urllib.parse, urllib.request
COMMON = """
SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;
CREATE TABLE dbo.p0_index_heap(id int NOT NULL,code int NULL);
INSERT dbo.p0_index_heap VALUES (1,10),(1,NULL),(2,20);
CREATE TABLE dbo.p0_index_ui(id int NOT NULL,code int NULL);
INSERT dbo.p0_index_ui VALUES (1,10),(2,NULL);
CREATE TABLE dbo.p0_index_roll_a(id int NOT NULL);
CREATE TABLE dbo.p0_index_roll_b(id int NOT NULL);
INSERT dbo.p0_index_roll_a VALUES(10),(10);
INSERT dbo.p0_index_roll_b VALUES(20),(20);
CREATE TABLE dbo.p0_index_stale(id int NOT NULL);
CREATE TABLE dbo.p0_index_trigger(id int NOT NULL);
CREATE TABLE dbo.p0_index_unique(id int NULL); -- nullable UNIQUE has its own single-selection gate
CREATE TABLE dbo.p0_index_filtered(id int NOT NULL);
CREATE TABLE dbo.p0_index_included(id int NOT NULL,code int NULL);
GO
"""
SOURCE = """
CREATE NONCLUSTERED INDEX IX_p0_one ON dbo.p0_index_heap(id ASC);
CREATE NONCLUSTERED INDEX IX_p0_other ON dbo.p0_index_heap(code DESC);
CREATE NONCLUSTERED INDEX IX_p0_ui ON dbo.p0_index_ui(id ASC);
CREATE NONCLUSTERED INDEX IX_p0_roll_a ON dbo.p0_index_roll_a(id ASC);
CREATE NONCLUSTERED INDEX IX_p0_roll_b ON dbo.p0_index_roll_b(id ASC);
CREATE NONCLUSTERED INDEX IX_p0_stale ON dbo.p0_index_stale(id ASC);
CREATE NONCLUSTERED INDEX IX_p0_trigger ON dbo.p0_index_trigger(id ASC);
CREATE UNIQUE NONCLUSTERED INDEX IX_p0_unique ON dbo.p0_index_unique(id ASC);
CREATE NONCLUSTERED INDEX IX_p0_filtered ON dbo.p0_index_filtered(id ASC) WHERE id>0;
CREATE NONCLUSTERED INDEX IX_p0_included ON dbo.p0_index_included(id ASC) INCLUDE(code);
GO
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,dbcmd,check,browser):
    engine="SqlServer"
    def sql(name,text,query=False,database="dbcmp"):return dbcmd(engine,name,text,query=query,database=database)
    def count(name,target=dst):return sql(target,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.indexes WHERE name=N'"+name+"';",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON)
    sql(dst,"GRANT ALTER ON dbo.p0_index_ui TO dbcmp_writer; GRANT ALTER ON dbo.p0_index_trigger TO dbcmp_writer; GRANT ALTER ON dbo.p0_index_stale TO dbcmp_writer;")
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(name):
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search="+urllib.parse.quote(name))
        assert status==200
        rows=[x for x in result["rows"] if x["row"]["key"]["name"]==name]
        assert len(rows)==1,name
        return rows[0]["row"]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x["selectable"] for x in rs),"index source-only selected "+",".join(names))
        r=api.review("ddl",[x["differenceId"] for x in rs]);check(r["eligible"]==auto,"index exact application policy")
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"index exact reviewed/download SQL")
        return r,plan
    compare()
    r,p=review("IX_p0_unique")
    check("IGNORE_DUP_KEY=OFF" in p["script"] and "at most one NULL" in p["script"],"nullable UNIQUE isolated preview has native NULL semantics")
    r,_=review("IX_p0_unique","IX_p0_one",auto=False);api.apply(r,writer_connection,"export-only")
    check(count("IX_p0_unique")=="0" and count("IX_p0_one")=="0","nullable UNIQUE never executes mixed with nonunique")
    for n in ("IX_p0_filtered","IX_p0_included"):
        r,_=review(n,auto=False);api.apply(r,writer_connection,"export-only")
    r,plan=review("IX_p0_one")
    check("CREATE NONCLUSTERED INDEX [IX_p0_one]" in plan["script"] and "IX_p0_other" not in plan["script"],"index individual nonunique selection")
    denied=api.apply(r,writer_connection,"rolled_back")
    check(count("IX_p0_one")=="0","index matching writer missing ALTER cannot create index")
    sql(dst,"GRANT ALTER ON dbo.p0_index_heap TO dbcmp_writer;")
    compare();r,_=review("IX_p0_one")
    check(r["ddl"]["tables"]==[{"schema":"dbo","table":"p0_index_heap"}],"index execution spec exact locked table")
    api.apply(r,writer_connection,"committed");compare()
    check(lookup("IX_p0_one")["state"]=="Equal" and lookup("IX_p0_other")["state"]=="SourceOnly","index selected recompare equal/unselected preserved")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.indexes WHERE name=N'IX_p0_one' AND is_unique=0 AND has_filter=0;",query=True)=="1","index positive definition independently observed")
    # Atomic real two-table rollback: grant ALTER only on the table whose
    # canonical index order is first. The second index permission failure
    # must roll back the first successful CREATE; both tables can be locked.
    compare();r,plan=review("IX_p0_roll_a","IX_p0_roll_b")
    first="a" if plan["script"].index("IX_p0_roll_a")<plan["script"].index("IX_p0_roll_b") else "b"
    second="b" if first=="a" else "a"
    sql(dst,"GRANT ALTER ON dbo.p0_index_roll_"+first+" TO dbcmp_writer;")
    compare();r,plan=review("IX_p0_roll_a","IX_p0_roll_b")
    check(plan["script"].index("IX_p0_roll_"+first)<plan["script"].index("IX_p0_roll_"+second),"index rollback ordered allowed then denied mutation")
    check({(t["schema"],t["table"]) for t in r["ddl"]["tables"]}=={("dbo","p0_index_roll_a"),("dbo","p0_index_roll_b")},"index rollback locks both tables")
    outcome=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body" in outcome["code"],"index rollback follows attempted DDL")
    api.assert_consumed(r,writer_connection)
    check(count("IX_p0_roll_a")=="0" and count("IX_p0_roll_b")=="0","index second permission failure rolls back first CREATE")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p0_index_roll_a UNION ALL SELECT COUNT(*) FROM dbo.p0_index_roll_b;",query=True).splitlines()==["2","2"],"index rollback both duplicate row sets intact")
    compare();r,_=review("IX_p0_stale")
    sql(dst,"ALTER TABLE dbo.p0_index_stale ADD later int NULL;")
    api.apply(r,writer_connection,"rejected")
    check(count("IX_p0_stale")=="0","index changed target table rejects stale approval")
    compare();r,_=review("IX_p0_trigger")
    sql(dst,"CREATE TRIGGER p0_index_spy ON ALL SERVER FOR CREATE_INDEX AS BEGIN INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO",database="master")
    try:
        api.apply(r,writer_connection,"rejected")
        check(count("IX_p0_trigger")=="0" and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","index DDL trigger late fails before write")
    finally:sql(dst,"DROP TRIGGER p0_index_spy ON ALL SERVER;",database="master")
    api.close();browser()
    check(count("IX_p0_ui")=="1","index UI commits selected index")
    check(count("IX_p0_one",src)=="1" and count("IX_p0_other",src)=="1" and count("IX_p0_other")=="0","index source/unselected index intact")
    for name in (src,dst):
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p0_index_heap WHERE id=1;",query=True)=="2","index source/destination duplicate rows unchanged")
