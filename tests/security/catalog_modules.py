"""Manual module export fixtures. Invoked only inside the labelled disposable lab."""
import hashlib
import urllib.parse
import urllib.request

COMMON = """
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
CREATE TABLE dbo.p2_trigger_heap(id int NOT NULL);
CREATE TABLE dbo.p2_trigger_audit(id int NOT NULL);
CREATE TABLE dbo.p2_trigger_guard(id int NOT NULL);
CREATE TABLE dbo.p2_trigger_multi(id int NOT NULL);
GO
CREATE PROCEDURE dbo.p2_equal_leaf @n int AS SELECT @n+1 AS result;
GO
CREATE PROCEDURE dbo.p2_equal_middle @n int AS EXEC dbo.p2_equal_leaf @n=@n;
GO
"""
SRC = """
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE PROCEDURE dbo.p2_callee @n int AS SELECT @n AS result;
GO
CREATE PROCEDURE dbo.p2_caller @n int AS EXEC dbo.p2_callee @n=@n;
GO
CREATE PROCEDURE dbo.p2_equal_caller @n int AS EXEC dbo.p2_equal_middle @n=@n;
GO
CREATE PROCEDURE dbo.p2_changed_leaf @n int AS SELECT @n+1 AS result;
GO
CREATE PROCEDURE dbo.p2_changed_caller @n int AS EXEC dbo.p2_changed_leaf @n=@n;
GO
CREATE PROCEDURE dbo.p2_dynamic AS EXEC(N'SELECT 99');
GO
CREATE PROCEDURE dbo.p2_unqualified AS EXEC p2_callee 1;
GO
CREATE PROCEDURE dbo.p2_unresolved AS EXEC dbo.p2_missing;
GO
CREATE PROCEDURE dbo.p2_exec_as AS BEGIN EXECUTE AS USER = 'dbo'; REVERT; END;
GO
CREATE PROCEDURE dbo.p2_system AS EXEC sys.sp_executesql N'SELECT 1';
GO
CREATE PROCEDURE dbo.p2_cycle_a AS EXEC dbo.p2_cycle_b;
GO
CREATE PROCEDURE dbo.p2_cycle_b AS EXEC dbo.p2_cycle_a;
GO
CREATE PROCEDURE dbo.p2_owned AS SELECT 1;
GO
ALTER AUTHORIZATION ON OBJECT::dbo.p2_owned TO dbcmp_reader;
GO
CREATE PROCEDURE dbo.p2_late_collision AS SELECT 1;
GO
CREATE TRIGGER dbo.p2_insert_trigger ON dbo.p2_trigger_heap AFTER INSERT AS
BEGIN SET NOCOUNT ON; INSERT INTO dbo.p2_trigger_audit(id) SELECT id FROM inserted; END;
GO
CREATE TRIGGER dbo.p2_replication_guard ON dbo.p2_trigger_guard AFTER INSERT NOT FOR REPLICATION AS
BEGIN SET NOCOUNT ON; SELECT 1; END;
GO
CREATE TRIGGER dbo.p2_multi_a ON dbo.p2_trigger_multi AFTER INSERT AS
BEGIN SET NOCOUNT ON; SELECT 1; END;
GO
CREATE TRIGGER dbo.p2_multi_b ON dbo.p2_trigger_multi AFTER INSERT AS
BEGIN SET NOCOUNT ON; SELECT 2; END;
GO
"""
DST = """
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE PROCEDURE dbo.p2_changed_leaf @n int AS SELECT @n+2 AS result;
GO
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, dbcmd, check, browser):
    engine="SqlServer"
    def sql(name,text,query=False):
        return dbcmd(engine,name,text,query=query)
    sql(src,COMMON+SRC);sql(dst,COMMON+DST)
    browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():
        api.compare("ddl")
    def lookup(name):
        status,p=api.req("ddl/page?filter=All&offset=0&limit=100&search="+urllib.parse.quote(name))
        assert status==200
        matches=[x for x in p["rows"] if x["row"]["key"]["name"]==name]
        assert len(matches)==1,name
        return matches[0]
    def preview(name):
        r=lookup(name)
        if not r["row"]["selectable"]:
            # Generated fixture metadata only; never output a connection string.
            print("Module fixture catalog detail:",r["detail"],flush=True)
        check(r["row"]["selectable"],"P2 manual selectable "+name)
        review=api.review("ddl",[r["row"]["differenceId"]])
        check(not review["eligible"],"P2 manual-only review "+name)
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"P2 exact reviewed SQL download "+name)
        api.apply(review,writer_connection,"export-only")
        return plan
    def exact_recompare(*names):
        compare()
        for name in names:
            r=lookup(name)
            # Function/procedure/trigger catalog inventory may deliberately
            # remain indeterminate; do not infer global equality from no delta.
            check(r["detail"] is None and r["row"]["source"]["definition"]==r["row"]["target"]["definition"],"P2 exact observed definition no delta "+name)
    compare()
    for name in ("p2_dynamic","p2_unqualified","p2_unresolved","p2_exec_as","p2_system","p2_cycle_a","p2_cycle_b","p2_owned",
                 "p2_replication_guard","p2_multi_a","p2_multi_b"):
        check(not lookup(name)["row"]["selectable"],"P2 unsafe/unproven module blocked "+name)
    marker=lookup("Native schema comparison not included")
    check(not marker["row"]["selectable"] and marker["row"]["state"]=="Indeterminate","P2 no global equality")
    plan=preview("p2_caller")
    check(len(plan["addedDependencies"])==1 and plan["script"].index("CREATE PROCEDURE dbo.p2_callee")<plan["script"].index("CREATE PROCEDURE dbo.p2_caller"),"P2 selected caller includes ordered new callee")
    check("EXEC dbo.p2_callee @n=@n" in plan["script"] and "CREATE OR ALTER PROCEDURE" not in plan["script"],"P2 static AST body exact, never replace source-only proc")
    sql(dst,plan["script"]);exact_recompare("p2_callee","p2_caller")
    check(sql(dst,"SET NOCOUNT ON; EXEC dbo.p2_caller @n=7;",query=True)=="7","P2 static caller independent result")
    plan=preview("p2_equal_caller")
    check(not plan["addedDependencies"] and plan["script"].count("CREATE PROCEDURE")==1 and "EXEC dbo.p2_equal_middle" in plan["script"],"P2 verified equal transitive proc closure needs no extra DDL")
    sql(dst,plan["script"]);exact_recompare("p2_equal_caller")
    check(sql(dst,"SET NOCOUNT ON; EXEC dbo.p2_equal_caller @n=7;",query=True)=="8","P2 equal transitive procedure independent result")
    plan=preview("p2_changed_caller")
    check(len(plan["addedDependencies"])==1 and plan["script"].index("CREATE OR ALTER PROCEDURE dbo.p2_changed_leaf")<plan["script"].index("CREATE PROCEDURE dbo.p2_changed_caller"),"P2 adjusted compatible callee before new caller")
    sql(dst,plan["script"]);exact_recompare("p2_changed_leaf","p2_changed_caller")
    check(sql(dst,"SET NOCOUNT ON; EXEC dbo.p2_changed_caller @n=7;",query=True)=="8","P2 changed callee independent result")
    plan=preview("p2_late_collision")
    sql(dst,"CREATE PROCEDURE dbo.p2_late_collision AS SELECT 999;\nGO\n")
    blocked=False
    try:sql(dst,plan["script"])
    except RuntimeError:blocked=True
    check(blocked and sql(dst,"SET NOCOUNT ON; EXEC dbo.p2_late_collision;",query=True)=="999","P2 source-only CREATE manual script refuses late collision without overwrite")
    compare()
    plan=preview("p2_insert_trigger")
    check("CREATE TRIGGER dbo.p2_insert_trigger ON dbo.p2_trigger_heap AFTER INSERT" in plan["script"] and "INSERT INTO dbo.p2_trigger_audit(id) SELECT id FROM inserted" in plan["script"],"P2 exact trigger on known ordinary empty-child target heap")
    sql(dst,plan["script"]);exact_recompare("p2_insert_trigger")
    sql(dst,"BEGIN TRAN; INSERT dbo.p2_trigger_heap VALUES(5); IF NOT EXISTS(SELECT 1 FROM dbo.p2_trigger_audit WHERE id=5) THROW 50000,'trigger behavior wrong',1; ROLLBACK;")
    check(sql(src,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p2_trigger_audit;",query=True)=="0" and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p2_trigger_audit;",query=True)=="0","P2 trigger behavior tested transactionally; source and destination rows unchanged")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.triggers WHERE name=N'p2_insert_trigger' AND is_disabled=0 AND is_not_for_replication=0 AND is_instead_of_trigger=0;",query=True)=="1","P2 independent trigger metadata")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.triggers WHERE name IN (N'p2_replication_guard',N'p2_multi_a',N'p2_multi_b');",query=True)=="0","P2 blocked triggers not created")
    check(sql(src,"SET NOCOUNT ON; EXEC dbo.p2_changed_leaf @n=7;",query=True)=="8","P2 source body independent result unchanged")
    api.close()
