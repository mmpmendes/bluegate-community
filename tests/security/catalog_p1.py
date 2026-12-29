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
CREATE SEQUENCE dbo.p1_alter_seq AS int START WITH 10 INCREMENT BY 2 MINVALUE 0 MAXVALUE 200 NO CYCLE CACHE 20;
CREATE SEQUENCE dbo.p1_shrink_seq AS int START WITH 10 INCREMENT BY 1 MINVALUE 0 MAXVALUE 50 NO CYCLE NO CACHE;
GO
CREATE SCHEMA p1_granted AUTHORIZATION dbo;
GO
GRANT SELECT ON SCHEMA::p1_granted TO dbcmp_reader;
CREATE TABLE dbo.p1_default(n int NULL CONSTRAINT DF_p1_default DEFAULT (42));
INSERT dbo.p1_default(n) VALUES(NULL);
CREATE TABLE dbo.p1_check(n int NOT NULL, CONSTRAINT CK_p1_positive CHECK(n>=0), CONSTRAINT CK_p1_limit CHECK(n<=100));
INSERT dbo.p1_check VALUES(11);
CREATE TABLE dbo.p1_stale(n int NULL CONSTRAINT DF_p1_stale DEFAULT (9));
CREATE TABLE dbo.p1_ui(n int NOT NULL,CONSTRAINT CK_p1_ui CHECK(n>=0));
INSERT dbo.p1_ui VALUES(1);
CREATE TABLE dbo.p1_trigger(n int NOT NULL,CONSTRAINT CK_p1_trigger CHECK(n>=0));
INSERT dbo.p1_trigger VALUES(1);
CREATE TABLE dbo.p1_rollback_a(n int NULL CONSTRAINT DF_p1_rollback_first DEFAULT (7));
CREATE TABLE dbo.p1_rollback_z(n int NOT NULL, CONSTRAINT CK_p1_rollback_after7 CHECK(n>=0));
INSERT dbo.p1_rollback_z VALUES(9);
GO
"""
DST = """
CREATE SEQUENCE dbo.p1_alter_seq AS int START WITH 10 INCREMENT BY 1 MINVALUE 0 MAXVALUE 100 NO CYCLE NO CACHE;
CREATE SEQUENCE dbo.p1_shrink_seq AS int START WITH 10 INCREMENT BY 1 MINVALUE 0 MAXVALUE 100 NO CYCLE NO CACHE;
CREATE TABLE dbo.p1_default(n int NULL);
INSERT dbo.p1_default(n) VALUES(NULL);
CREATE TABLE dbo.p1_check(n int NOT NULL);
INSERT dbo.p1_check VALUES(11);
CREATE TABLE dbo.p1_stale(n int NULL);
CREATE TABLE dbo.p1_ui(n int NOT NULL);
INSERT dbo.p1_ui VALUES(1);
CREATE TABLE dbo.p1_trigger(n int NOT NULL);
INSERT dbo.p1_trigger VALUES(1);
CREATE TABLE dbo.p1_rollback_a(n int NULL);
CREATE TABLE dbo.p1_rollback_z(n int NOT NULL);
INSERT dbo.p1_rollback_z VALUES(-9);
GRANT ALTER ON dbo.p1_default TO dbcmp_writer,dbcmp_lowwriter;
GRANT ALTER ON dbo.p1_check TO dbcmp_writer;
GRANT ALTER ON dbo.p1_rollback_a TO dbcmp_writer;
GRANT ALTER ON dbo.p1_rollback_z TO dbcmp_writer;
GRANT ALTER ON dbo.p1_stale TO dbcmp_writer;
GRANT ALTER ON dbo.p1_trigger TO dbcmp_writer;
GRANT ALTER ON dbo.p1_ui TO dbcmp_writer;
GO
"""
def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, low_writer_connection, dbcmd, check, browser):
    engine = "SqlServer"
    def sql(name, text, query=False):
        return dbcmd(engine,name,text,query=query)
    sql(src,SRC);sql(dst,DST)
    sql(src,"""
SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;

CREATE TABLE dbo.p1_cluster(id int NOT NULL,code int NULL,CONSTRAINT PK_p1_cluster PRIMARY KEY CLUSTERED(id));
INSERT dbo.p1_cluster VALUES(1,10),(2,20);
CREATE TABLE dbo.p1_cluster_block(id int NOT NULL,code int NULL,CONSTRAINT PK_p1_cluster_block PRIMARY KEY CLUSTERED(id));
CREATE NONCLUSTERED INDEX IX_p1_cluster_existing ON dbo.p1_cluster_block(code);
CREATE TABLE dbo.p1_integer_widen(n bigint NOT NULL);
INSERT dbo.p1_integer_widen VALUES(2147483647),(-2147483648);
CREATE TABLE dbo.p1_decimal_widen(n decimal(14,4) NOT NULL);
INSERT dbo.p1_decimal_widen VALUES(12345678.9000),(-123.4500);
CREATE TABLE dbo.p1_integer_narrow(n int NOT NULL);
INSERT dbo.p1_integer_narrow VALUES(11);

CREATE TABLE dbo.p1_ui_key(id int NOT NULL CONSTRAINT UQ_p1_ui_key UNIQUE NONCLUSTERED(id));
INSERT dbo.p1_ui_key VALUES(3),(4);
CREATE TABLE dbo.p1_key_invalid(id int NOT NULL CONSTRAINT UQ_p1_key_invalid UNIQUE NONCLUSTERED(id));
INSERT dbo.p1_key_invalid VALUES(1),(2);
CREATE TABLE dbo.p1_keys(id int NOT NULL, code int NOT NULL, CONSTRAINT PK_p1_keys PRIMARY KEY NONCLUSTERED(id), CONSTRAINT UQ_p1_keys UNIQUE NONCLUSTERED(code));
INSERT dbo.p1_keys VALUES(1,11),(2,22);
CREATE TABLE dbo.p1_ref_parent(id int NOT NULL CONSTRAINT PK_p1_ref_parent PRIMARY KEY);
INSERT dbo.p1_ref_parent VALUES(1),(2);

CREATE TABLE dbo.p1_fk_invalid(rid int NOT NULL CONSTRAINT FK_p1_invalid FOREIGN KEY REFERENCES dbo.p1_ref_parent(id));
INSERT dbo.p1_fk_invalid VALUES(1);
CREATE TABLE dbo.p1_fk_stale(rid int NOT NULL CONSTRAINT FK_p1_stale FOREIGN KEY REFERENCES dbo.p1_ref_parent(id));
INSERT dbo.p1_fk_stale VALUES(1);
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

CREATE TABLE dbo.p1_cluster(id int NOT NULL,code int NULL);
INSERT dbo.p1_cluster VALUES(1,10),(2,20);
CREATE TABLE dbo.p1_cluster_block(id int NOT NULL,code int NULL);
CREATE NONCLUSTERED INDEX IX_p1_cluster_existing ON dbo.p1_cluster_block(code);
CREATE TABLE dbo.p1_integer_widen(n int NOT NULL);
INSERT dbo.p1_integer_widen VALUES(2147483647),(-2147483648);
CREATE TABLE dbo.p1_decimal_widen(n decimal(10,2) NOT NULL);
INSERT dbo.p1_decimal_widen VALUES(12345678.90),(-123.45);
CREATE TABLE dbo.p1_integer_narrow(n bigint NOT NULL);
INSERT dbo.p1_integer_narrow VALUES(11);

CREATE TABLE dbo.p1_ui_key(id int NOT NULL);
INSERT dbo.p1_ui_key VALUES(3),(4);
CREATE TABLE dbo.p1_key_invalid(id int NOT NULL);
INSERT dbo.p1_key_invalid VALUES(1),(1);
CREATE TABLE dbo.p1_keys(id int NOT NULL, code int NOT NULL);
INSERT dbo.p1_keys VALUES(1,11),(2,22);
CREATE TABLE dbo.p1_ref_parent(id int NOT NULL CONSTRAINT PK_p1_ref_parent PRIMARY KEY);
INSERT dbo.p1_ref_parent VALUES(1),(2);

CREATE TABLE dbo.p1_fk_invalid(rid int NOT NULL);
INSERT dbo.p1_fk_invalid VALUES(999);
CREATE TABLE dbo.p1_fk_stale(rid int NOT NULL);
INSERT dbo.p1_fk_stale VALUES(1);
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
GRANT ALTER ON dbo.p1_cross_check TO dbcmp_writer;
GRANT ALTER ON dbo.p1_index TO dbcmp_writer;

GRANT ALTER ON dbo.p1_keys TO dbcmp_writer;
GRANT ALTER ON dbo.p1_ui_key TO dbcmp_writer;
GRANT ALTER ON dbo.p1_key_invalid TO dbcmp_writer;
GRANT ALTER ON dbo.p1_ref_child TO dbcmp_writer;
GRANT ALTER ON dbo.p1_fk_invalid TO dbcmp_writer;
GRANT ALTER ON dbo.p1_fk_stale TO dbcmp_writer;
GRANT REFERENCES ON OBJECT::dbo.p1_ref_parent TO dbcmp_writer;

GRANT CREATE TABLE TO dbcmp_writer;
GRANT ALTER ON SCHEMA::p1_heap_schema TO dbcmp_writer;
GO
""")

    sql(dst,"""
CREATE SCHEMA p1_drop_empty AUTHORIZATION dbo;
GO
CREATE SCHEMA p1_drop_nonempty AUTHORIZATION dbo;
GO
CREATE TABLE p1_drop_nonempty.keep(n int NULL);
GO
CREATE SCHEMA p1_drop_user_schema AUTHORIZATION dbo;
GO
CREATE USER p1_default_user WITHOUT LOGIN WITH DEFAULT_SCHEMA=p1_drop_user_schema;
CREATE SEQUENCE dbo.p1_drop_seq AS int START WITH 1 INCREMENT BY 1 NO CACHE;
CREATE SEQUENCE dbo.p1_drop_used_seq AS int START WITH 1 INCREMENT BY 1 NO CACHE;
CREATE TABLE dbo.p1_drop_consumer(n int DEFAULT NEXT VALUE FOR dbo.p1_drop_used_seq);
SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;
GO
CREATE VIEW dbo.p1_drop_view AS SELECT 1 AS n;
GO
CREATE VIEW dbo.p1_drop_used_view AS SELECT 2 AS n;
GO
CREATE VIEW dbo.p1_drop_consumer_view AS SELECT n FROM dbo.p1_drop_used_view;
GO
""")
    dbcmd(engine,dst,"BACKUP DATABASE dbcmp TO DISK=N'/var/opt/mssql/data/p1before.bak' WITH INIT,CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/p1before.bak' WITH CHECKSUM; RESTORE DATABASE p1_restore FROM DISK=N'/var/opt/mssql/data/p1before.bak' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/p1_restore.mdf', MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/p1_restore_log.ldf', CHECKSUM;",database="master")
    check(dbcmd(engine,dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_ui WHERE n=1;",database="p1_restore",query=True)=="1","P1 backup restored independent pre-apply fixture row")
    check(dbcmd(engine,dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_p1_ui';",database="p1_restore",query=True)=="0","P1 backup contains pre-apply catalog")
    dbcmd(engine,dst,"DROP DATABASE p1_restore;",database="master")
    browser()
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_p1_ui' AND is_disabled=0 AND is_not_trusted=0;",query=True)=="1","P1 browser applied trusted CHECK on destination only")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.key_constraints WHERE name=N'UQ_p1_ui_key';",query=True)=="1","P1f browser applied ordinary unique key")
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
    def preview(*names,automatic=False):
        review=api.review("ddl",choose(*names));check(review["eligible"]==automatic,"P1 exact eligible constraint policy" if automatic else "P1 manual-only review")
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"P1 exact reviewed SQL and download SHA-256")
        if not automatic:api.apply(review,writer_connection,"export-only")
        plan["executionReview"]=review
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
    plan=preview("DF_p1_default",automatic=True);check("DEFAULT ((42)) FOR [n]" in plan["script"] and "WITH VALUES" not in plan["script"],"P1 default does not modify existing rows")
    bad=api.apply(plan["executionReview"],low_writer_connection,"rejected");check("ddl_trigger_visibility" in bad["code"],"P1 actual writer missing metadata blocked")
    compare();plan=preview("DF_p1_default",automatic=True)
    api.apply(plan["executionReview"],writer_connection,"committed");compare();check(lookup("DF_p1_default")["row"]["state"]=="Equal","P1 default recompare equal")
    # Record exact source CHECK flags when triaging a rejected real catalog predicate.
    if not lookup("CK_p1_positive")["row"]["selectable"]:
        print("Fixture CHECK flags:",sql(src,"SET NOCOUNT ON; SELECT name,parent_column_id,is_disabled,is_not_trusted,is_not_for_replication,uses_database_collation,definition FROM sys.check_constraints WHERE name LIKE N'CK_p1%';",query=True),flush=True)
    plan=preview("CK_p1_positive",automatic=True);check("WITH CHECK ADD CONSTRAINT [CK_p1_positive]" in plan["script"] and "CK_p1_limit" not in plan["script"],"P1 granular trusted CHECK validates existing rows")
    api.apply(plan["executionReview"],writer_connection,"committed");compare();check(lookup("CK_p1_positive")["row"]["state"]=="Equal" and lookup("CK_p1_limit")["row"]["selectable"],"P1 unselected CHECK remains")
    plan=preview("DF_p1_rollback_first","CK_p1_rollback_after7",automatic=True)
    # Hash-based object IDs determine order; require first successful mutation
    # followed by validation failure, or deliberately order via individual test.
    check(plan["script"].index("[DF_p1_rollback_first]")<plan["script"].index("[CK_p1_rollback_after7]"),"P1 rollback actually executes first default before failing CHECK")
    rolled=api.apply(plan["executionReview"],writer_connection,"rolled_back");check("547" in rolled["code"],"P1 CHECK incompatible data aborts actual approved transaction")
    compare();check(lookup("DF_p1_rollback_first")["row"]["selectable"] and lookup("CK_p1_rollback_after7")["row"]["selectable"],"P1 both rolled-back changes still differ")
    for name,expected in ((src,1),(dst,0)):
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_default WHERE n IS NULL;",query=True)=="1","P1 existing rows unchanged")
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_p1_limit';",query=True)==str(expected),"P1 unselected CHECK independently verified")
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.default_constraints WHERE name=N'DF_p1_rollback_first';",query=True)==str(expected),"P1 source/rollback default independently verified")
        check(sql(name,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_p1_rollback_after7';",query=True)==str(expected),"P1 source/rollback CHECK independently verified")
    sql(dst,"BEGIN TRAN; INSERT dbo.p1_default DEFAULT VALUES; IF NOT EXISTS(SELECT 1 FROM dbo.p1_default WHERE n=42) THROW 50000,'default failed',1; ROLLBACK;")
    check(True,"P1 default behavior checked without changing fixture")
    # PK/UNIQUE on existing heap, named backing index belongs to the selected constraint.
    plan=preview("UQ_p1_keys",automatic=True);check("UNIQUE NONCLUSTERED ([code] ASC)" in plan["script"] and "PK_p1_keys" not in plan["script"],"P1 individual unique key includes backing index only")
    api.apply(plan["executionReview"],writer_connection,"committed");compare()
    key_rows=rows("UQ_p1_keys")
    check(all(x["row"]["state"]=="Equal" for x in key_rows if x["row"]["key"]["name"]=="UQ_p1_keys") and any(x["row"]["key"]["kind"]=="Constraint" and x["row"]["selectable"] for x in rows("PK_p1_keys")),"P1 unique key and index recompare, unselected PK remains")
    plan=preview("PK_p1_keys",automatic=True)
    check("PRIMARY KEY NONCLUSTERED ([id] ASC)" in plan["script"],"P1 exact named PK")
    api.apply(plan["executionReview"],writer_connection,"committed");compare()
    check(all(x["row"]["state"]=="Equal" for x in rows("PK_p1_keys")),"P1 PK and backing index recompare equal")
    check(not lookup("FK_p1_cascade")["row"]["selectable"],"P1 cascade FK blocked")
    plan=preview("FK_p1_ref",automatic=True);check("WITH CHECK ADD CONSTRAINT [FK_p1_ref] FOREIGN KEY ([rid]) REFERENCES [dbo].[p1_ref_parent] ([id]) ON DELETE NO ACTION ON UPDATE NO ACTION" in plan["script"],"P1 FK trusted exact actions")
    tables={(t["schema"],t["table"]) for t in plan["executionReview"]["ddl"]["tables"]}
    check(tables=={("dbo","p1_ref_child"),("dbo","p1_ref_parent")},"P1f FK approved spec locks child and referenced table")
    api.apply(plan["executionReview"],writer_connection,"committed");compare();check(lookup("FK_p1_ref")["row"]["state"]=="Equal","P1 FK recompare equal")
    plan=preview("UQ_p1_key_invalid",automatic=True);api.apply(plan["executionReview"],writer_connection,"rolled_back")
    compare();check(lookup("UQ_p1_key_invalid")["row"]["selectable"] and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_key_invalid WHERE id=1;",query=True)=="2","P1f duplicate data rolls back unique key, preserves rows")
    plan=preview("FK_p1_invalid",automatic=True);fkbad=api.apply(plan["executionReview"],writer_connection,"rolled_back");check("547" in fkbad["code"],"P1f orphan FK validation rolls back")
    compare();check(lookup("FK_p1_invalid")["row"]["selectable"] and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_fk_invalid WHERE rid=999;",query=True)=="1","P1f invalid FK leaves orphan and no partial constraint")
    plan=preview("FK_p1_stale",automatic=True)
    sql(dst,"ALTER TABLE dbo.p1_ref_parent ADD unrelated_probe int NULL;")
    api.apply(plan["executionReview"],writer_connection,"rejected");compare()
    check(not lookup("FK_p1_stale")["row"]["selectable"] and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.foreign_keys WHERE name=N'FK_p1_stale';",query=True)=="0","P1f referred parent schema mutation rejects stale FK plan")
    plan=preview("IX_p1_index",automatic=True);check("CREATE UNIQUE NONCLUSTERED INDEX [IX_p1_index]" in plan["script"] and "IGNORE_DUP_KEY=OFF" in plan["script"],"P1 unique ordinary index on heap now eligible")
    api.apply(plan["executionReview"],writer_connection,"committed");compare();check(lookup("IX_p1_index")["row"]["state"]=="Equal","P1 independent index recompare equal")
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
    plan=preview("CK_p1_cross",automatic=True);check("WITH CHECK ADD CONSTRAINT [CK_p1_cross]" in plan["script"],"P1 restricted multi-column CHECK exact")
    api.apply(plan["executionReview"],writer_connection,"committed");compare();check(lookup("CK_p1_cross")["row"]["state"]=="Equal","P1 multi-column CHECK recompare equal")
    # Source/destination live sequence state is not mirrored or restarted.
    counter=sql(src,"SET NOCOUNT ON; SELECT CONVERT(bigint,current_value) FROM sys.sequences WHERE object_id=OBJECT_ID(N'dbo.p1_alter_seq');",query=True)
    first=int(sql(dst,"SET NOCOUNT ON; SELECT NEXT VALUE FOR dbo.p1_alter_seq;",query=True))
    second=int(sql(dst,"SET NOCOUNT ON; SELECT NEXT VALUE FOR dbo.p1_alter_seq;",query=True));check(second==first+1,"P1 destination sequence active before ALTER")
    compare();check(not lookup("p1_shrink_seq")["row"]["selectable"],"P1 sequence range shrink remains blocked")
    plan=preview("p1_alter_seq")
    check("ALTER SEQUENCE [dbo].[p1_alter_seq] INCREMENT BY 2 MINVALUE 0 MAXVALUE 200 NO CYCLE CACHE 20" in plan["script"] and "RESTART" not in plan["script"] and "START WITH" not in plan["script"],"P1 existing sequence configuration exact, never restart")
    sql(dst,plan["script"]);compare();check(lookup("p1_alter_seq")["row"]["state"]=="Equal","P1 sequence configuration recompare equal")
    next1=int(sql(dst,"SET NOCOUNT ON; SELECT NEXT VALUE FOR dbo.p1_alter_seq;",query=True));next2=int(sql(dst,"SET NOCOUNT ON; SELECT NEXT VALUE FOR dbo.p1_alter_seq;",query=True))
    check(next1>second and next2==next1+2 and sql(src,"SET NOCOUNT ON; SELECT CONVERT(bigint,current_value) FROM sys.sequences WHERE object_id=OBJECT_ID(N'dbo.p1_alter_seq');",query=True)==counter,"P1 destination counter monotone, source counter untouched")
    check(not lookup("PK_p1_cluster_block")["row"]["selectable"],"P1 clustered key with existing nonclustered index blocked")
    plan=preview("PK_p1_cluster");check("PRIMARY KEY CLUSTERED ([id] ASC)" in plan["script"],"P1 new clustered key on untouched heap manual only")
    sql(dst,plan["script"]);compare();check(all(x["row"]["state"]=="Equal" for x in rows("PK_p1_cluster") if x["row"]["key"]["name"]=="PK_p1_cluster"),"P1 clustered heap key/backing index recompare equal")
    def numeric_column(table):
        rr=[x for x in rows(table) if x["row"]["key"]["kind"]=="Column" and x["row"]["key"]["name"]=="n"];assert len(rr)==1;return rr[0]
    check(not numeric_column("p1_integer_narrow")["row"]["selectable"],"P1 integer narrowing blocked")
    for table,expected_type in (("p1_integer_widen","bigint"),("p1_decimal_widen","decimal(14,4)")):
        row=numeric_column(table);check(row["row"]["selectable"],"P1 numeric lossless widening selectable "+table)
        review=api.review("ddl",[row["row"]["differenceId"]]);check(not review["eligible"],"P1 numeric widening manual only")
        _,plan=api.req("preview");check("ALTER COLUMN [n] "+expected_type+" NOT NULL" in plan["script"],"P1 exact numeric type declaration")
        api.apply(review,writer_connection,"export-only");sql(dst,plan["script"]);compare();check(numeric_column(table)["row"]["state"]=="Equal","P1 numeric definition recompare equal")
    for side in (src,dst):
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_integer_widen WHERE n IN (2147483647,-2147483648);",query=True)=="2","P1 full integer extrema preserved")
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_decimal_widen WHERE n IN (12345678.9000,-123.4500);",query=True)=="2","P1 decimal fractional/integral values preserved exactly")
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_cluster WHERE (id=1 AND code=10) OR (id=2 AND code=20);",query=True)=="2","P1 clustered key preserves data")
    # New typed auto class cannot bypass stale catalogue and server DDL-trigger guards.
    plan=preview("DF_p1_stale",automatic=True)
    sql(dst,"CREATE TABLE dbo.p1_stale_probe(id int NULL);")
    stale=api.apply(plan["executionReview"],writer_connection,"rejected")
    check("stale" in stale["code"] or "fingerprint" in stale["code"],"P1 stale approval refused")
    compare();check(lookup("DF_p1_stale")["row"]["selectable"],"P1 stale change not applied")
    plan=preview("CK_p1_trigger",automatic=True)
    dbcmd(engine,dst,"CREATE TRIGGER bluegate_p1_ddl ON ALL SERVER FOR ALTER_TABLE AS BEGIN SET NOCOUNT ON; INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO\n",database="master")
    try:
        blocked=api.apply(plan["executionReview"],writer_connection,"rejected")
        check("ddl_triggers" in blocked["code"],"P1 newly active DDL trigger rejects approved constraint")
        check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","P1 DDL trigger never fired")
    finally:
        dbcmd(engine,dst,"DROP TRIGGER bluegate_p1_ddl ON ALL SERVER;\nGO\n",database="master")
    compare();plan=preview("CK_p1_trigger",automatic=True)
    api.apply(plan["executionReview"],writer_connection,"committed");compare();check(lookup("CK_p1_trigger")["row"]["state"]=="Equal","P1 trusted CHECK eligible again only after trigger removed")
    # Existing restricted automatic policy supports simple table creation with
    # genuinely empty constraints/indexes as well as the prior PK/unique case.
    heap=lookup("p1_heap_only");check(heap["row"]["selectable"],"P1 simple heap table selectable")
    r=api.review("ddl",[heap["row"]["differenceId"]]);check(r["eligible"],"P1 simple heap eligible under existing DDL policy")
    api.apply(r,writer_connection,"committed");compare();check(lookup("p1_heap_only")["row"]["state"]=="Equal","P1 simple heap auto-create exact postcondition")
    for side in (src,dst):
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_keys WHERE (id=1 AND code=11) OR (id=2 AND code=22);",query=True)=="2","P1 key synchronization preserves both fixture rows")
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_widen WHERE label=N'old';",query=True)=="1","P1 widening preserves data")
        check(sql(side,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.p1_ref_child WHERE rid=1;",query=True)=="1","P1 FK preserves rows")
    # Destructive export deliberately separate and never eligible in product.
    compare()
    for n in ("p1_drop_nonempty","p1_drop_user_schema","p1_drop_used_seq","p1_drop_used_view"):
        check(not lookup(n)["row"]["selectable"],"P1g dependent or nonempty drop blocked "+n)
    r=lookup("p1_drop_seq");check(r["row"]["selectable"],"P1g isolated target-only sequence destructive candidate")
    status,_=api.req("preview",{"mode":"ddl","selected":[r["row"]["differenceId"]],"includeDependencies":True,"allowDestructive":False})
    if status==202:
        outcome=api.wait();check(outcome["state"]=="blocked" and not outcome.get("hasPreview"),"P1g no destructive SQL without opt-in")
    else:check(status==409,"P1g no destructive SQL without opt-in")
    compare()
    def drop_plan(name):
        review=api.review("ddl",choose(name),True);check(not review["eligible"] and review["destructive"],"P1g destructive manual only")
        status,plan=api.req("preview");assert status==200
        request=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(request,timeout=10) as response:exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"P1g exact approved destructive export SHA-256")
        api.apply(review,writer_connection,"export-only")
        return plan["script"]
    def rejected_drop(side,script,expected,interface=True):
        error=""
        try:dbcmd(engine,side,script,observed_interface=interface)
        except RuntimeError as exc:error=str(exc)
        check(any(e in error for e in expected.split("|")),"P1g wrong or stale destructive script rejected: "+expected)
    def execute_drop(script):return dbcmd(engine,dst,script,observed_interface=True)
    script=drop_plan("p1_drop_seq")
    check("DROP SEQUENCE [dbo].[p1_drop_seq]" in script and "DROP SCHEMA" not in script,"P1g individual destructive sequence only")
    rejected_drop(src,script,"Reviewed physical destination mismatch")
    rejected_drop(dst,script,"Reviewed physical destination mismatch",interface=False)
    sql(dst,"SELECT NEXT VALUE FOR dbo.p1_drop_seq;")
    compare();script=drop_plan("p1_drop_seq")
    sql(dst,"SELECT NEXT VALUE FOR dbo.p1_drop_seq;")
    rejected_drop(dst,script,"Reviewed sequence configuration or counter changed")
    compare();script=drop_plan("p1_drop_seq")
    sql(dst,"ALTER SEQUENCE dbo.p1_drop_seq INCREMENT BY 2;")
    rejected_drop(dst,script,"Reviewed object metadata changed|Reviewed sequence configuration or counter changed")
    compare();script=drop_plan("p1_drop_seq");execute_drop(script);compare()
    check(not rows("p1_drop_seq"),"P1g verified sequence drop recompare absent")
    script=drop_plan("p1_drop_view")
    sql(dst,"SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;\nGO\nCREATE VIEW dbo.p1_new_caller AS SELECT 3 AS n;")
    rejected_drop(dst,script,"Module inventory changed since review")
    compare();script=drop_plan("p1_drop_view")
    dbcmd(engine,dst,"CREATE TRIGGER bluegate_p1_drop ON ALL SERVER FOR DROP_VIEW AS BEGIN SET NOCOUNT ON; INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO\n",database="master")
    try:
        rejected_drop(dst,script,"Enabled DDL trigger")
        check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","P1g destructive guard never fires DDL trigger")
    finally:
        dbcmd(engine,dst,"DROP TRIGGER bluegate_p1_drop ON ALL SERVER;\nGO\n",database="master")
    compare();script=drop_plan("p1_drop_view");execute_drop(script);compare()
    check(not rows("p1_drop_view") and lookup("p1_new_caller")["row"]["state"]=="TargetOnly","P1g view drop recompare absent and new unselected view preserved")
    script=drop_plan("p1_drop_empty");execute_drop(script);compare()
    check(not rows("p1_drop_empty"),"P1g empty schema drop recompare absent")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.schemas WHERE name IN (N'p1_drop_nonempty',N'p1_drop_user_schema');",query=True)=="2","P1g unselected schemas independently preserved")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.sequences WHERE object_id=OBJECT_ID(N'dbo.p1_drop_used_seq');",query=True)=="1","P1g dependent sequence independently preserved")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.views WHERE name IN (N'p1_drop_used_view',N'p1_drop_consumer_view',N'p1_new_caller');",query=True)=="3","P1g dependent/unselected views independently preserved")
    api.close()
