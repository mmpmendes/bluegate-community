"""Disposable PostgreSQL ordinary index auto-apply, lock timeout and rollback."""
import hashlib, urllib.parse, urllib.request, threading, time
COMMON = """
CREATE SCHEMA p0_idxspace;
GRANT USAGE ON SCHEMA p0_idxspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
GRANT CREATE ON SCHEMA p0_idxspace TO dbcmp_writer;
CREATE TABLE p0_idxspace.heap(id int NOT NULL,code int);
INSERT INTO p0_idxspace.heap VALUES (1,10),(1,NULL),(2,20);
CREATE TABLE p0_idxspace.ui(id int NOT NULL);
INSERT INTO p0_idxspace.ui VALUES(1),(1);
CREATE TABLE p0_idxspace.locked(id int NOT NULL);
INSERT INTO p0_idxspace.locked VALUES(10),(10);
CREATE TABLE p0_idxspace.stale(id int NOT NULL);
CREATE TABLE p0_idxspace.event(id int NOT NULL);
CREATE TABLE p0_idxspace.unique_heap(id int NOT NULL);
CREATE TABLE p0_idxspace.filtered_heap(id int NOT NULL);
CREATE TABLE p0_idxspace.included_heap(id int NOT NULL,code int);
CREATE TABLE p0_idxspace.expression_heap(id int NOT NULL);
CREATE TABLE p0_idxspace.spy(id int NOT NULL);
ALTER TABLE p0_idxspace.heap OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.ui OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.locked OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.stale OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.event OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.unique_heap OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.filtered_heap OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.included_heap OWNER TO dbcmp_writer;
ALTER TABLE p0_idxspace.expression_heap OWNER TO dbcmp_writer;
GRANT SELECT ON ALL TABLES IN SCHEMA p0_idxspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE = """
CREATE INDEX idx_pg_one ON p0_idxspace.heap USING btree(id);
CREATE INDEX idx_pg_other ON p0_idxspace.heap USING btree(code);
CREATE INDEX idx_pg_ui ON p0_idxspace.ui USING btree(id);
CREATE INDEX idx_pg_locked ON p0_idxspace.locked USING btree(id);
CREATE INDEX idx_pg_stale ON p0_idxspace.stale USING btree(id);
CREATE INDEX idx_pg_event ON p0_idxspace.event USING btree(id);
CREATE UNIQUE INDEX idx_pg_unique ON p0_idxspace.unique_heap USING btree(id);
CREATE INDEX idx_pg_filtered ON p0_idxspace.filtered_heap USING btree(id) WHERE id>0;
CREATE INDEX idx_pg_included ON p0_idxspace.included_heap USING btree(id) INCLUDE(code);
CREATE INDEX idx_pg_expression ON p0_idxspace.expression_heap USING btree((id+1));
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(name,target=dst):return sql(target,"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='p0_idxspace' AND c.relname='"+name+"' AND c.relkind='i';",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(name):
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search="+urllib.parse.quote(name));assert status==200
        rows=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rows)==1,name
        return rows[0]
    def review(*names,auto=True):
        rows=[lookup(n) for n in names];check(all(x["selectable"] for x in rows),"PG index source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rows]);check(r["eligible"]==auto,"PG index exact eligibility")
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG index exact reviewed/download SQL")
        if auto:check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG index owner and typed execution command")
        return r,p
    compare()
    for n in ("idx_pg_filtered","idx_pg_included","idx_pg_expression"):
        r,_=review(n,auto=False);check(r["reason"].startswith("pg_index_proof:"),"PG index explicit manual proof explanation");api.apply(r,writer_connection,"export-only")
    # The newly proven standalone UNIQUE subgroup is now eligible; keep
    # the explicit old fixture and verify the selective unique application.
    r,p=review("idx_pg_unique")
    check('CREATE UNIQUE INDEX "idx_pg_unique"' in p["script"],"PG index newly eligible standalone UNIQUE exact SQL")
    api.apply(r,writer_connection,"committed");compare()
    check(count("idx_pg_unique")=="1" and lookup("idx_pg_unique")["state"]=="Equal","PG index independent UNIQUE newly proven")
    r,_=review("idx_pg_one","idx_pg_other",auto=False);api.apply(r,writer_connection,"export-only")
    r,p=review("idx_pg_one")
    check("CREATE INDEX \"idx_pg_one\"" in p["script"] and "idx_pg_other" not in p["script"] and r["ddl"]["tables"]==[{"schema":"p0_idxspace","table":"heap"}],"PG index exact single selection + table lock")
    rejected=api.apply(r,other_writer_connection,"rejected")
    check("index_owner" in rejected["code"] and count("idx_pg_one")=="0","PG index wrong effective writer before exclusive lock")
    compare();r,_=review("idx_pg_one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("idx_pg_one")["state"]=="Equal" and lookup("idx_pg_other")["state"]=="SourceOnly","PG selected index equal/unselected remains")
    check(sql(dst,"SELECT pg_get_userbyid(c.relowner)||'|'||i.indisunique::text||'|'||(i.indpred IS NULL)::text FROM pg_class c JOIN pg_index i ON i.indexrelid=c.oid WHERE c.oid='p0_idxspace.idx_pg_one'::regclass;",query=True)=="dbcmp_writer|false|true","PG index exact owner/nonunique/unfiltered independent oracle")
    # A SHARE lock on the disposable target system catalogue allows reads
    # but blocks the RowExclusive needed for CREATE INDEX. Actual DDL must
    # time out in the transaction and roll back, never retry or leave an index.
    compare();r,_=review("idx_pg_locked")
    errs=[]
    def holder():
        try:sql(dst,"BEGIN; LOCK TABLE pg_catalog.pg_class IN SHARE MODE; SELECT pg_sleep(18); ROLLBACK;")
        except Exception as exc:errs.append(str(exc))
    thread=threading.Thread(target=holder);thread.start()
    try:
        until=time.monotonic()+8
        while time.monotonic()<until:
            if sql(dst,"SELECT count(*) FROM pg_locks WHERE relation='pg_catalog.pg_class'::regclass AND mode='ShareLock' AND granted;",query=True)!="0":break
            time.sleep(.1)
        else:raise RuntimeError("disposable catalog lock was not established")
        blocked=api.apply(r,writer_connection,"rolled_back")
        check("ddl_body" in blocked["code"] and count("idx_pg_locked")=="0","PG index CREATE lock timeout rollback, no index")
        api.assert_consumed(r,writer_connection)
    finally:thread.join(timeout=25)
    check(not thread.is_alive() and not errs,"PG disposable catalog lock released")
    compare();r,_=review("idx_pg_stale")
    sql(dst,"ALTER TABLE p0_idxspace.stale ADD COLUMN late int;")
    api.apply(r,writer_connection,"rejected");check(count("idx_pg_stale")=="0","PG index stale table blocked")
    compare();r,_=review("idx_pg_event")
    sql(dst,"CREATE FUNCTION public.p0_idx_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_idxspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_idx_spy ON ddl_command_end WHEN TAG IN ('CREATE INDEX') EXECUTE FUNCTION public.p0_idx_event();")
    try:
        api.apply(r,writer_connection,"rejected");check(count("idx_pg_event")=="0" and sql(dst,"SELECT count(*) FROM p0_idxspace.spy;",query=True)=="0","PG index event trigger late refuses before DDL")
    finally:sql(dst,"DROP EVENT TRIGGER p0_idx_spy; DROP FUNCTION public.p0_idx_event();")
    api.close();browser()
    check(count("idx_pg_ui")=="1" and count("idx_pg_one",src)=="1" and count("idx_pg_other",src)=="1" and count("idx_pg_other")=="0","PG UI selected/source/unselected preserved")
    for side in (src,dst):
        check(sql(side,"SELECT count(*) FROM p0_idxspace.heap WHERE id=1;",query=True)=="2","PG index duplicate rows preserved")
