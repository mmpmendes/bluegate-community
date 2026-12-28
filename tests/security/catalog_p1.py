"""Independent catalog coverage fixture. Invoked only by the disposable security lab."""
import hashlib
import json
import urllib.request
import urllib.parse

SRC = """
CREATE SCHEMA p1_schema AUTHORIZATION dbo;
GO
CREATE SEQUENCE p1_schema.p1_seq AS int START WITH 11 INCREMENT BY 2 MINVALUE -10 MAXVALUE 100 NO CYCLE CACHE 20;
CREATE SEQUENCE dbo.p1_nocache AS bigint START WITH -7 INCREMENT BY -2 MINVALUE -100 MAXVALUE 100 CYCLE NO CACHE;
GO
CREATE SCHEMA p1_granted AUTHORIZATION dbo;
GO
GRANT SELECT ON SCHEMA::p1_granted TO dbcmp_reader;
CREATE TABLE dbo.p1_default(n int NULL CONSTRAINT DF_p1_default DEFAULT (42));
INSERT dbo.p1_default(n) VALUES(NULL);
CREATE TABLE dbo.p1_check(n int NOT NULL, CONSTRAINT CK_p1_positive CHECK(n>=0), CONSTRAINT CK_p1_limit CHECK(n<=100));
INSERT dbo.p1_check VALUES(11);
CREATE TABLE dbo.p1_rollback_a(n int NULL CONSTRAINT DF_p1_rollback_first DEFAULT (7));
CREATE TABLE dbo.p1_rollback_z(n int NOT NULL, CONSTRAINT CK_p1_rollback_after7 CHECK(n>=0));
INSERT dbo.p1_rollback_z VALUES(9);
GO
"""
DST = """
CREATE TABLE dbo.p1_default(n int NULL);
INSERT dbo.p1_default(n) VALUES(NULL);
CREATE TABLE dbo.p1_check(n int NOT NULL);
INSERT dbo.p1_check VALUES(11);
CREATE TABLE dbo.p1_rollback_a(n int NULL);
CREATE TABLE dbo.p1_rollback_z(n int NOT NULL);
INSERT dbo.p1_rollback_z VALUES(-9);
GO
"""
def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, dbcmd, check, browser):
    engine = "SqlServer"
    def sql(name, text, query=False):
        return dbcmd(engine,name,text,query=query)
    sql(src,SRC);sql(dst,DST)
    sql(src,"""
SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;
CREATE TABLE dbo.p1_keys(id int NOT NULL, code int NOT NULL, CONSTRAINT PK_p1_keys PRIMARY KEY NONCLUSTERED(id), CONSTRAINT UQ_p1_keys UNIQUE NONCLUSTERED(code));
INSERT dbo.p1_keys VALUES(1,11),(2,22);
CREATE TABLE dbo.p1_ref_parent(id int NOT NULL CONSTRAINT PK_p1_ref_parent PRIMARY KEY);
INSERT dbo.p1_ref_parent VALUES(1),(2);
CREATE TABLE dbo.p1_ref_child(rid int NOT NULL CONSTRAINT FK_p1_ref FOREIGN KEY REFERENCES dbo.p1_ref_parent(id));
INSERT dbo.p1_ref_child VALUES(1);
CREATE TABLE dbo.p1_ref_cascade(rid int NOT NULL CONSTRAINT FK_p1_cascade FOREIGN KEY REFERENCES dbo.p1_ref_parent(id) ON DELETE CASCADE);
INSERT dbo.p1_ref_cascade VALUES(1);
CREATE TABLE dbo.p1_index(n int NOT NULL);
CREATE UNIQUE NONCLUSTERED INDEX IX_p1_index ON dbo.p1_index(n);
INSERT dbo.p1_index VALUES(3),(4);
CREATE TABLE dbo.p1_widen(label nvarchar(40) NULL);
INSERT dbo.p1_widen VALUES(N'old');

CREATE TABLE dbo.p1_stats(label nvarchar(40) NULL);
CREATE STATISTICS ST_p1_stats ON dbo.p1_stats(label);
CREATE TABLE dbo.p1_filtered(id int NOT NULL,label nvarchar(40) NULL);
CREATE INDEX IX_p1_filtered ON dbo.p1_filtered(id) WHERE label IS NOT NULL;
CREATE TABLE dbo.p1_computed(label nvarchar(40) NULL, label_bytes AS DATALENGTH(label));

CREATE TABLE dbo.p1_narrow(label nvarchar(10) NULL);
INSERT dbo.p1_narrow VALUES(N'old');
CREATE TABLE dbo.p1_cross_check(lo int NOT NULL,hi int NOT NULL,CONSTRAINT CK_p1_cross CHECK(lo<=hi));
INSERT dbo.p1_cross_check VALUES(1,2);
GO
CREATE SCHEMA p1_heap_schema AUTHORIZATION dbo;
GO
CREATE TABLE p1_heap_schema.p1_heap_only(n int NULL);
GO
""")
    sql(dst,"""
SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;
CREATE TABLE dbo.p1_keys(id int NOT NULL, code int NOT NULL);
INSERT dbo.p1_keys VALUES(1,11),(2,22);
CREATE TABLE dbo.p1_ref_parent(id int NOT NULL CONSTRAINT PK_p1_ref_parent PRIMARY KEY);
INSERT dbo.p1_ref_parent VALUES(1),(2);
CREATE TABLE dbo.p1_ref_child(rid int NOT NULL);
INSERT dbo.p1_ref_child VALUES(1);
CREATE TABLE dbo.p1_ref_cascade(rid int NOT NULL);
INSERT dbo.p1_ref_cascade VALUES(1);
CREATE TABLE dbo.p1_index(n int NOT NULL);
INSERT dbo.p1_index VALUES(3),(4);
CREATE TABLE dbo.p1_widen(label nvarchar(10) NULL);
INSERT dbo.p1_widen VALUES(N'old');

CREATE TABLE dbo.p1_stats(label nvarchar(10) NULL);
CREATE STATISTICS ST_p1_stats ON dbo.p1_stats(label);
CREATE TABLE dbo.p1_filtered(id int NOT NULL,label nvarchar(10) NULL);
CREATE INDEX IX_p1_filtered ON dbo.p1_filtered(id) WHERE label IS NOT NULL;
CREATE TABLE dbo.p1_computed(label nvarchar(10) NULL, label_bytes AS DATALENGTH(label));

CREATE TABLE dbo.p1_narrow(label nvarchar(40) NULL);
INSERT dbo.p1_narrow VALUES(N'old');
CREATE TABLE dbo.p1_cross_check(lo int NOT NULL,hi int NOT NULL);
INSERT dbo.p1_cross_check VALUES(1,2);
GO
CREATE SCHEMA p1_heap_schema AUTHORIZATION dbo;
GO
GRANT CREATE TABLE TO dbcmp_writer;
GRANT ALTER ON SCHEMA::p1_heap_schema TO dbcmp_writer;
GO
""")

    browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():
        api.compare("ddl")
    def rows(search):
        status,p=api.req("ddl/page?filter=All&offset=0&limit=100&search="+urllib.parse.quote(search))
        assert status==200
        return p["rows"]
    def lookup(name):
        matches=[x for x in rows(name) if x["row"]["key"]["name"]==name]
        if len(matches)>1:matches=[x for x in matches if x["row"]["key"]["kind"]=="Constraint"]
        assert len(matches)==1, name
        return matches[0]
    def choose(*names):
        selected=[]
        for name in names:
            r=lookup(name)
            if not r["row"]["selectable"]:
                # Safe diagnostic: this is exclusively a generated fixture, no connection string.
                print("Fixture catalog detail:",json.dumps(r["detail"]),flush=True)
            check(r["row"]["selectable"],"P1 eligible export difference "+name)
            selected.append(r["row"]["differenceId"])
        return selected
    def preview(*names):
        review=api.review("ddl",choose(*names));check(not review["eligible"],"P1 manual-only review")
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"P1 exact reviewed SQL and download SHA-256")
        api.apply(review,writer_connection,"export-only")
        return plan
    compare()
    check(not lookup("p1_granted")["row"]["selectable"],"P1 explicit schema grants block export")
    check(not lookup("Native schema comparison not included")["row"]["selectable"],"P1 no global equality")
    plan=preview("p1_schema")
    check("CREATE SCHEMA [p1_schema]" in plan["script"] and "CREATE SEQUENCE" not in plan["script"],"P1 isolated schema selection")
    plan=preview("p1_seq","p1_nocache")
    check(len(plan["addedDependencies"])==1 and plan["script"].index("CREATE SCHEMA")<plan["script"].index("CREATE SEQUENCE [p1_schema]"),"P1 explicit selected sequence dependency ordered")
    check("START WITH 11 INCREMENT BY 2 MINVALUE -10 MAXVALUE 100 NO CYCLE CACHE 20" in plan["script"] and "START WITH -7 INCREMENT BY -2 MINVALUE -100 MAXVALUE 100 CYCLE NO CACHE" in plan["script"],"P1 exact sequence settings")
    # Intentionally exercise the downloaded manual SQL only through the
    # labelled disposable target. This is never a product Apply bypass.
    sql(dst,plan["script"]);compare()
    check(all(lookup(n)["row"]["state"]=="Equal" for n in ("p1_schema","p1_seq","p1_nocache")),"P1 schema and sequences recompare equal")
    plan=preview("DF_p1_default");check("DEFAULT ((42)) FOR [n]" in plan["script"] and "WITH VALUES" not in plan["script"],"P1 default does not modify existing rows")
    sql(dst,plan["script"]);compare();check(lookup("DF_p1_default")["row"]["state"]=="Equal","P1 default recompare equal")
    # Record exact source CHECK flags when triaging a rejected real catalog predicate.
    if not lookup("CK_p1_positive")["row"]["selectable"]:
        print("Fixture CHECK flags:",sql(src,"SET NOCOUNT ON; SELECT name,parent_column_id,is_disabled,is_not_trusted,is_not_for_replication,uses_database_collation,definition FROM sys.check_constraints WHERE name LIKE N'CK_p1%';",query=True),flush=True)
    plan=preview("CK_p1_positive");check("WITH CHECK ADD CONSTRAINT [CK_p1_positive]" in plan["script"] and "CK_p1_limit" not in plan["script"],"P1 granular trusted CHECK validates existing rows")
    sql(dst,plan["script"]);compare();check(lookup("CK_p1_positive")["row"]["state"]=="Equal" and lookup("CK_p1_limit")["row"]["selectable"],"P1 unselected CHECK remains")
    plan=preview("DF_p1_rollback_first","CK_p1_rollback_after7")
    # Hash-based object IDs determine order; require first successful mutation
    # followed by validation failure, or deliberately order via individual test.
    check(plan["script"].index("[DF_p1_rollback_first]")<plan["script"].index("[CK_p1_rollback_after7]"),"P1 rollback actually executes first default before failing CHECK")
    failed=False
    try:sql(dst,plan["script"])
    except RuntimeError:failed=True
    check(failed,"P1 CHECK incompatible data aborts transaction")
    compare();check(lookup("DF_p1_rollback_first")["row"]["selectable"] and lookup("CK_p1_rollback_after7")["row"]["selectable"],"P1 both rolled-back changes still differ")
    for name,expected in ((src,1),(dst,0)):
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_default WHERE n IS NULL;",query=True)=="1","P1 existing rows unchanged")
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_p1_limit';",query=True)==str(expected),"P1 unselected CHECK independently verified")
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.default_constraints WHERE name=N'DF_p1_rollback_first';",query=True)==str(expected),"P1 source/rollback default independently verified")
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_p1_rollback_after7';",query=True)==str(expected),"P1 source/rollback CHECK independently verified")
    sql(dst,"BEGIN TRAN; INSERT dbo.p1_default DEFAULT VALUES; IF NOT EXISTS(SELECT 1 FROM dbo.p1_default WHERE n=42) THROW 50000,'default failed',1; ROLLBACK;")
    check(True,"P1 default behavior checked without changing fixture")
    # PK/UNIQUE on existing heap, named backing index belongs to the selected constraint.
    plan=preview("UQ_p1_keys");check("UNIQUE NONCLUSTERED ([code] ASC)" in plan["script"] and "PK_p1_keys" not in plan["script"],"P1 individual unique key includes backing index only")
    sql(dst,plan["script"]);compare()
    key_rows=rows("UQ_p1_keys")
    check(all(x["row"]["state"]=="Equal" for x in key_rows if x["row"]["key"]["name"]=="UQ_p1_keys") and any(x["row"]["key"]["kind"]=="Constraint" and x["row"]["selectable"] for x in rows("PK_p1_keys")),"P1 unique key and index recompare, unselected PK remains")
    plan=preview("PK_p1_keys")
    check("PRIMARY KEY NONCLUSTERED ([id] ASC)" in plan["script"],"P1 exact named PK")
    sql(dst,plan["script"]);compare()
    check(all(x["row"]["state"]=="Equal" for x in rows("PK_p1_keys")),"P1 PK and backing index recompare equal")
    check(not lookup("FK_p1_cascade")["row"]["selectable"],"P1 cascade FK blocked")
    plan=preview("FK_p1_ref");check("WITH CHECK ADD CONSTRAINT [FK_p1_ref] FOREIGN KEY ([rid]) REFERENCES [dbo].[p1_ref_parent] ([id]) ON DELETE NO ACTION ON UPDATE NO ACTION" in plan["script"],"P1 FK trusted exact actions")
    sql(dst,plan["script"]);compare();check(lookup("FK_p1_ref")["row"]["state"]=="Equal","P1 FK recompare equal")
    plan=preview("IX_p1_index");check("CREATE UNIQUE NONCLUSTERED INDEX [IX_p1_index]" in plan["script"],"P1 unique ordinary index on heap")
    sql(dst,plan["script"]);compare();check(lookup("IX_p1_index")["row"]["state"]=="Equal","P1 independent index recompare equal")
    def column(table):
        rr=[x for x in rows(table) if x["row"]["key"]["kind"]=="Column" and x["row"]["key"]["name"]=="label"]
        assert len(rr)==1;return rr[0]
    check(not column("p1_narrow")["row"]["selectable"],"P1 unsafe narrowing blocked")
    for table in ("p1_stats","p1_filtered","p1_computed"):
        check(not column(table)["row"]["selectable"],"P1 widening with explicit stats, filtered index or computed dependency blocked")
    w=column("p1_widen");check(w["row"]["selectable"],"P1 finite widening selectable")
    r=api.review("ddl",[w["row"]["differenceId"]]);check(not r["eligible"],"P1 widening is export-only")
    _,p=api.req("preview");check("ALTER COLUMN [label] nvarchar(40)" in p["script"] and "COLLATE" in p["script"],"P1 width, type and collation exact")
    api.apply(r,writer_connection,"export-only");sql(dst,p["script"]);compare();check(column("p1_widen")["row"]["state"]=="Equal","P1 widening recompare equal")
    plan=preview("CK_p1_cross");check("WITH CHECK ADD CONSTRAINT [CK_p1_cross]" in plan["script"],"P1 restricted multi-column CHECK exact")
    sql(dst,plan["script"]);compare();check(lookup("CK_p1_cross")["row"]["state"]=="Equal","P1 multi-column CHECK recompare equal")
    # Existing restricted automatic policy supports simple table creation with
    # genuinely empty constraints/indexes as well as the prior PK/unique case.
    heap=lookup("p1_heap_only");check(heap["row"]["selectable"],"P1 simple heap table selectable")
    r=api.review("ddl",[heap["row"]["differenceId"]]);check(r["eligible"],"P1 simple heap eligible under existing DDL policy")
    api.apply(r,writer_connection,"committed");compare();check(lookup("p1_heap_only")["row"]["state"]=="Equal","P1 simple heap auto-create exact postcondition")
    for side in (src,dst):
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_keys WHERE (id=1 AND code=11) OR (id=2 AND code=22);",query=True)=="2","P1 key synchronization preserves both fixture rows")
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_widen WHERE label=N'old';",query=True)=="1","P1 widening preserves data")
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_ref_child WHERE rid=1;",query=True)=="1","P1 FK preserves rows")
    api.close()
