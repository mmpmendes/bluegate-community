"""Disposable PostgreSQL 17 nullability approval and native catalog checks."""
import hashlib
import threading
import time
import urllib.parse
import urllib.request

TABLES = (
    "one", "other", "ui", "stale", "source_stale", "locked", "rollback",
    "event_case", "indexed", "checked", "referenced", "colacl", "defaulted",
    "big", "tightening", "tightening_nulls", "tightening_indexed", "tightening_ui",
    "tightening_late_nulls", "tightening_stale", "tightening_source_stale",
)
COMMON = """
CREATE SCHEMA p0_nullspace;
GRANT USAGE ON SCHEMA p0_nullspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
"""
for table in TABLES:
    typ = "bigint" if table == "big" else "int"
    COMMON += f"""
CREATE TABLE p0_nullspace.{table}(id int NOT NULL, value_{table} {typ} NOT NULL);
ALTER TABLE p0_nullspace.{table} OWNER TO dbcmp_writer;
INSERT INTO p0_nullspace.{table} VALUES (1,10),(2,20);
"""
COMMON += """
CREATE INDEX special_idx ON p0_nullspace.indexed(id);
CREATE INDEX tightening_idx ON p0_nullspace.tightening_indexed(id);
ALTER TABLE p0_nullspace.checked ADD CONSTRAINT base_check CHECK(value_checked>=0);
CREATE VIEW p0_nullspace.dep_view AS SELECT id FROM p0_nullspace.referenced;
GRANT SELECT(value_colacl) ON p0_nullspace.colacl TO dbcmp_otherwriter;
ALTER TABLE p0_nullspace.defaulted ALTER COLUMN value_defaulted SET DEFAULT 5;
CREATE TABLE p0_nullspace.spy(id int);
GRANT SELECT ON ALL TABLES IN SCHEMA p0_nullspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE = "\n".join(
    f"ALTER TABLE p0_nullspace.{table} ALTER COLUMN value_{table} DROP NOT NULL;"
    for table in TABLES if not table.startswith("tightening")
)
DESTINATION = "\n".join(
    f"ALTER TABLE p0_nullspace.{table} ALTER COLUMN value_{table} DROP NOT NULL;"
    for table in TABLES if table.startswith("tightening")
) + "\nINSERT INTO p0_nullspace.tightening_nulls VALUES (3,NULL);"


def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection,
        other_writer_connection, dbcmd, check, browser):
    engine = "PostgreSql"

    def sql(name, statement, query=False):
        return dbcmd(engine, name, statement, query=query)

    def state(table, target=dst):
        return sql(target, f"""
SELECT c.oid::text||'|'||c.relfilenode::text||'|'||c.relreplident::text||'|'||a.attnum::text||'|'||a.attnotnull::text
FROM pg_class c JOIN pg_attribute a ON a.attrelid=c.oid
WHERE c.oid='p0_nullspace.{table}'::regclass AND a.attname='value_{table}';
""",query=True)

    def rows(table, target=dst):
        return sql(target,f"SELECT string_agg(id::text||':'||COALESCE(value_{table}::text,'NULL'),',' ORDER BY id) FROM p0_nullspace.{table};",query=True)

    def still_required(table):
        return state(table).endswith("|true")

    sql(src, COMMON+SOURCE)
    sql(dst, COMMON+DESTINATION)
    api = api_type(api_url)
    api.connect(engine, source_connection, target_connection)

    def lookup(table):
        column = "value_"+table
        status,result = api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Column&search="+urllib.parse.quote(column))
        assert status==200
        matches = [x["row"] for x in result["rows"] if x["row"]["key"]["name"]==column]
        assert len(matches)==1, table
        return matches[0]

    def review(*tables, auto=True):
        changes = [lookup(table) for table in tables]
        check(all(change["selectable"] for change in changes),"PG DROP NOT NULL export is selectable")
        result = api.review("ddl",[change["differenceId"] for change in changes])
        check(result["eligible"]==auto,"PG DROP NOT NULL exact eligibility: "+",".join(tables))
        status,plan = api.req("preview")
        assert status==200
        request = urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],
            headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(request,timeout=10) as response:
            exported = response.read()
        check(exported==plan["script"].encode() and hashlib.sha256(exported).hexdigest()==plan["scriptSha256"],
              "PG DROP NOT NULL exact reviewed/download SQL")
        if auto:
            table = tables[0]
            action = "SET NOT NULL" if table.startswith("tightening") else "DROP NOT NULL"
            check(result["ddl"]["sql"]==f'ALTER TABLE "p0_nullspace"."{table}" ALTER COLUMN "value_{table}" {action};',
                  "PG nullability exact typed command: "+action)
            check(result["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and result["ddl"]["tables"]==[{"schema":"p0_nullspace","table":table}],
                  "PG DROP NOT NULL requires distinct owner and one exclusive table lock")
            check(len(plan["requested"])==len(plan["included"])==1 and not plan["addedDependencies"],
                  "PG DROP NOT NULL only selects one existing column")
        return result

    api.compare("ddl")
    for table in ("indexed","checked","referenced","colacl","defaulted","big"):
        row = lookup(table)
        if row["selectable"]:
            result = review(table,auto=False)
            check(result["reason"].startswith("pg_nullability_proof:"),"PG unsafe DROP NOT NULL remains manual")
            api.apply(result,writer_connection,"export-only")
        else:
            check(not row["selectable"],"PG unsafe DROP NOT NULL remains blocked")
    check(not lookup("tightening_indexed")["selectable"],"PG SET NOT NULL refuses an indexed destination outside the verified scope")
    api.apply(review("one","other",auto=False),writer_connection,"export-only")
    api.apply(review("one","tightening",auto=False),writer_connection,"export-only")
    check(still_required("one") and not still_required("tightening"),
          "PG mixed SET and DROP selection cannot mutate either column")
    result=api.apply(review("tightening"),other_writer_connection,"rejected")
    check("nullability_owner" in result["code"] and not still_required("tightening"),
          "PG SET NOT NULL rejects the wrong owner")
    # Accepted apply jobs invalidate the DDL report even when rejected.
    # Require a fresh comparison before reviewing the independent DROP case.
    api.compare("ddl")
    result = api.apply(review("one"),other_writer_connection,"rejected")
    check("nullability_owner" in result["code"] and still_required("one"),"PG DROP NOT NULL rejects the wrong owner")

    before_target = state("one")
    before_source = state("one",src)
    initial_rows = rows("one")
    api.compare("ddl")
    api.apply(review("one"),writer_connection,"committed")
    api.compare("ddl")
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]!="Equal" and still_required("other"),
          "PG DROP NOT NULL makes only the selected column equal")
    check(state("one")==before_target.removesuffix("|true")+"|false" and state("one",src)==before_source
          and rows("one")==rows("one",src)==initial_rows=="1:10,2:20","PG DROP NOT NULL preserves heap OID, physical file, replica identity and all rows")
    sql(dst,"BEGIN; INSERT INTO p0_nullspace.one VALUES (3,NULL); ROLLBACK;")
    check(rows("one")==initial_rows,"PG DROP NOT NULL permits future NULL and the fixture rolls it back")

    before_required = state("tightening")
    before_required_source = state("tightening",src)
    before_rows = rows("tightening")
    unselected = state("other"),rows("other")
    api.compare("ddl")
    api.apply(review("tightening"),writer_connection,"committed")
    api.compare("ddl")
    check(lookup("tightening")["state"]=="Equal" and state("tightening")==before_required.removesuffix("|false")+"|true"
          and state("tightening",src)==before_required_source and rows("tightening")==rows("tightening",src)==before_rows
          and (state("other"),rows("other"))==unselected,
          "PG SET NOT NULL preserves source, target heap identity/rows and unselected column")
    try:
        sql(dst,"INSERT INTO p0_nullspace.tightening VALUES (3,NULL);")
    except Exception as error:
        check("violates not-null constraint" in str(error).lower(),"PG SET NOT NULL rejects future NULL")
    else:
        raise AssertionError("SET NOT NULL permitted a future NULL")
    check(rows("tightening")==before_rows,"PG SET NOT NULL rejection preserves the existing rows")

    blocked_state = state("tightening_nulls")
    blocked_rows = rows("tightening_nulls")
    api.compare("ddl")
    result = api.apply(review("tightening_nulls"),writer_connection,"rolled_back")
    check("ddl_body:pg_23502" in result["code"] and state("tightening_nulls")==blocked_state
          and rows("tightening_nulls")==blocked_rows=="1:10,2:20,3:NULL","PG SET NOT NULL rolls back when destination contains NULL")
    sql(dst,"DELETE FROM p0_nullspace.tightening_nulls WHERE id=3;")
    api.compare("ddl")
    api.apply(review("tightening_nulls"),writer_connection,"committed")
    check(state("tightening_nulls")==blocked_state.removesuffix("|false")+"|true" and rows("tightening_nulls")==rows("tightening_nulls",src),
          "PG SET NOT NULL requires correction and fresh approval after validation rollback")

    # A row inserted after approval changes no catalogue metadata. The native
    # SET NOT NULL under the write lock must still validate current target rows.
    before_late_state = state("tightening_late_nulls")
    api.compare("ddl")
    approved = review("tightening_late_nulls")
    sql(dst,"INSERT INTO p0_nullspace.tightening_late_nulls VALUES (3,NULL);")
    terminal = api.apply(approved,writer_connection,"rolled_back")
    check("ddl_body:pg_23502" in terminal["code"] and state("tightening_late_nulls")==before_late_state
          and rows("tightening_late_nulls")=="1:10,2:20,3:NULL",
          "PG SET NOT NULL rejects a NULL inserted after review and preserves the late row")

    for table, target in (("stale",dst),("source_stale",src),
                          ("tightening_stale",dst),("tightening_source_stale",src)):
        api.compare("ddl")
        result = review(table)
        before=state(table),rows(table)
        sql(target,f"ALTER TABLE p0_nullspace.{table} ADD COLUMN late int;")
        api.apply(result,writer_connection,"rejected")
        check((state(table),rows(table))==before,"PG nullability stale catalog rejected: "+table)

    def locked(table, relation, outcome, stage):
        api.compare("ddl")
        result = review(table)
        before = state(table),rows(table)
        errors = []

        def hold():
            try:
                sql(dst,f"BEGIN; LOCK TABLE {relation} IN SHARE MODE; SELECT pg_sleep(15); ROLLBACK;")
            except Exception as error:
                errors.append(str(error))

        thread = threading.Thread(target=hold)
        thread.start()
        try:
            until = time.monotonic()+8
            while time.monotonic()<until:
                if sql(dst,f"SELECT count(*) FROM pg_locks WHERE relation='{relation}'::regclass AND mode='ShareLock' AND granted;",query=True)!="0":
                    break
                time.sleep(.1)
            else:
                raise RuntimeError("disposable PostgreSQL lock not established")
            terminal = api.apply(result,writer_connection,outcome)
            check(stage in terminal["code"] and (state(table),rows(table))==before,
                  "PG DROP NOT NULL lock timeout preserves physical metadata and rows")
        finally:
            thread.join(timeout=25)
        check(not thread.is_alive() and not errors,"PG DROP NOT NULL disposable lock released")

    locked("locked","p0_nullspace.locked","rejected","locks")
    locked("rollback","pg_catalog.pg_attribute","rolled_back","ddl_body")
    api.compare("ddl")
    api.apply(review("rollback"),writer_connection,"committed")
    check(not still_required("rollback"),"PG DROP NOT NULL requires fresh approval after rollback")

    api.compare("ddl")
    event = review("event_case")
    sql(dst,"""
CREATE FUNCTION public.p0_null_event() RETURNS event_trigger LANGUAGE plpgsql
AS $$ BEGIN INSERT INTO p0_nullspace.spy VALUES(1); END $$;
CREATE EVENT TRIGGER p0_null_spy ON ddl_command_end WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION public.p0_null_event();
""")
    try:
        api.apply(event,writer_connection,"rejected")
        check(still_required("event_case") and sql(dst,"SELECT count(*) FROM p0_nullspace.spy;",query=True)=="0",
              "PG DROP NOT NULL rejects a late event trigger")
    finally:
        sql(dst,"DROP EVENT TRIGGER p0_null_spy; DROP FUNCTION public.p0_null_event();")

    api.close()
    ui_before = state("ui")
    tightening_ui_before = state("tightening_ui")
    browser()
    check(state("ui")==ui_before.removesuffix("|true")+"|false" and rows("ui")==rows("ui",src)=="1:10,2:20" and still_required("other"),
          "PG DROP NOT NULL browser applies only its selected column and preserves rows")
    check(state("tightening_ui")==tightening_ui_before.removesuffix("|false")+"|true" and rows("tightening_ui")==rows("tightening_ui",src)=="1:10,2:20",
          "PG SET NOT NULL browser validates and preserves existing destination rows")
