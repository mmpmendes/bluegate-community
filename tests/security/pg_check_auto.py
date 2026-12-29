"""Disposable PostgreSQL typed CHECK auto-apply, real validation and batch rollback."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES = ('heap','ui','stale','locked','event','bad','batch1','batch2','expression','casted','indexed','inherited','notvalid','wrongtype','colacl','commented','fkref','noinherit','source_stale','viewbase')
COMMON = """
CREATE SCHEMA p0_checkspace;
GRANT USAGE ON SCHEMA p0_checkspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
"""
for table in TABLES:
    typ = 'bigint' if table=='wrongtype' else 'int'
    COMMON += f"CREATE TABLE p0_checkspace.{table}(id {typ},code int); ALTER TABLE p0_checkspace.{table} OWNER TO dbcmp_writer; INSERT INTO p0_checkspace.{table} VALUES(1,10),(NULL,20);\n"
COMMON += """
CREATE INDEX special_idx ON p0_checkspace.indexed(id);
GRANT SELECT(id) ON p0_checkspace.colacl TO dbcmp_reader;
CREATE TABLE p0_checkspace.fkparent(id int PRIMARY KEY);
INSERT INTO p0_checkspace.fkparent VALUES(1);
ALTER TABLE p0_checkspace.fkref ADD CONSTRAINT fk_ref FOREIGN KEY(id) REFERENCES p0_checkspace.fkparent(id);
CREATE TABLE p0_checkspace.child() INHERITS(p0_checkspace.inherited);
CREATE TABLE p0_checkspace.spy(id int);
GRANT SELECT ON ALL TABLES IN SCHEMA p0_checkspace TO dbcmp_reader,dbcmp_otherwriter;
CREATE VIEW p0_checkspace.vw_preexisting AS SELECT id,code FROM p0_checkspace.viewbase;
ALTER VIEW p0_checkspace.vw_preexisting OWNER TO dbcmp_writer;
"""
SOURCE = """
ALTER TABLE p0_checkspace.heap ADD CONSTRAINT ck_one CHECK(id>=0);
ALTER TABLE p0_checkspace.viewbase ADD CONSTRAINT ck_viewbase CHECK(id>=0);
ALTER TABLE p0_checkspace.heap ADD CONSTRAINT ck_other CHECK(code>=0);
ALTER TABLE p0_checkspace.ui ADD CONSTRAINT ck_ui CHECK(id>=0);
ALTER TABLE p0_checkspace.stale ADD CONSTRAINT ck_stale CHECK(id>=0);
ALTER TABLE p0_checkspace.source_stale ADD CONSTRAINT ck_source_stale CHECK(id>=0);
ALTER TABLE p0_checkspace.locked ADD CONSTRAINT ck_locked CHECK(id>=0);
ALTER TABLE p0_checkspace.event ADD CONSTRAINT ck_event CHECK(id>=0);
ALTER TABLE p0_checkspace.bad ADD CONSTRAINT ck_bad CHECK(id>=0);
ALTER TABLE p0_checkspace.batch1 ADD CONSTRAINT ck_batch1 CHECK(id>=0);
ALTER TABLE p0_checkspace.batch2 ADD CONSTRAINT ck_batch2 CHECK(id>=0);
ALTER TABLE p0_checkspace.expression ADD CONSTRAINT ck_expression CHECK(abs(id)>=0);
ALTER TABLE p0_checkspace.casted ADD CONSTRAINT ck_casted CHECK(id::bigint>=0);
ALTER TABLE p0_checkspace.indexed ADD CONSTRAINT ck_indexed CHECK(id>=0);
ALTER TABLE p0_checkspace.inherited ADD CONSTRAINT ck_inherited CHECK(id>=0);
ALTER TABLE p0_checkspace.notvalid ADD CONSTRAINT ck_notvalid CHECK(id>=0) NOT VALID;
ALTER TABLE p0_checkspace.wrongtype ADD CONSTRAINT ck_wrongtype CHECK(id>=0);
ALTER TABLE p0_checkspace.colacl ADD CONSTRAINT ck_colacl CHECK(id>=0);
ALTER TABLE p0_checkspace.commented ADD CONSTRAINT ck_commented CHECK(id>=0);
COMMENT ON CONSTRAINT ck_commented ON p0_checkspace.commented IS 'synthetic comment not copied';
ALTER TABLE p0_checkspace.fkref ADD CONSTRAINT ck_fkref CHECK(id>=0);
ALTER TABLE p0_checkspace.noinherit ADD CONSTRAINT ck_noinherit CHECK(id>=0) NO INHERIT;
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(name,target=dst):return sql(target,"SELECT count(*) FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='p0_checkspace' AND c.conname='"+name+"';",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(name):
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search="+urllib.parse.quote(name));assert status==200
        rows=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rows)>=1,name
        return rows[0]
    def review(*names,auto=True):
        rows=[lookup(n) for n in names];check(all(x["selectable"] for x in rows),"PG CHECK source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rows]);check(r["eligible"]==auto,"PG CHECK exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG CHECK exact reviewed/download SQL")
        if auto:check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG CHECK writer and typed execution command")
        return r,p
    compare()
    for n in ("ck_expression","ck_casted","ck_indexed","ck_wrongtype","ck_colacl","ck_commented","ck_fkref","ck_noinherit"):
        r,_=review(n,auto=False);check(r["reason"].startswith("pg_check_proof:"),"PG CHECK unsafe expression/table stays manual");api.apply(r,writer_connection,"export-only")
    check(not lookup("ck_notvalid")["selectable"],"PG CHECK not valid blocked")
    r,p=review("ck_one")
    check('ADD CONSTRAINT "ck_one" CHECK ("id" >= 0)' in p["script"] and "ck_other" not in p["script"],"PG CHECK exact typed selective command")
    rejected=api.apply(r,other_writer_connection,"rejected");check("check_owner" in rejected["code"] and count("ck_one")=="0","PG CHECK wrong owner rejected")
    compare();r,_=review("ck_one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("ck_one")["state"]=="Equal" and lookup("ck_other")["state"]=="SourceOnly","PG CHECK selected equal/unselected preserved")
    check(sql(dst,"SELECT convalidated::text||'|'||pg_get_constraintdef(oid,true) FROM pg_constraint WHERE conname='ck_one';",query=True)=="true|CHECK (id >= 0)","PG CHECK verified exact native definition and validated state")
    # A previously existing ordinary direct view is unchanged by ADD CHECK.
    # This gate protects earlier automatic CHECK coverage from the new view
    # observation, while the new-view planner still rejects constrained heaps.
    view_before=sql(dst,"SELECT pg_get_viewdef('p0_checkspace.vw_preexisting'::regclass,true);",query=True)
    compare();r,_=review("ck_viewbase");api.apply(r,writer_connection,"committed");compare()
    check(count("ck_viewbase")=="1" and lookup("ck_viewbase")["state"]=="Equal" and sql(dst,"SELECT pg_get_viewdef('p0_checkspace.vw_preexisting'::regclass,true);",query=True)==view_before,"PG CHECK with preexisting direct view retains eligibility and unchanged view")
    sql(dst,"INSERT INTO p0_checkspace.bad VALUES(-1,0);")
    compare();r,_=review("ck_bad");result=api.apply(r,writer_connection,"rolled_back")
    check("pg_23514" in result["code"] and count("ck_bad")=="0","PG CHECK violating existing data rolls back")
    # Ensure first ordered command succeeds before second fails in actual transaction.
    compare();r,p=review("ck_batch1","ck_batch2");commands=r["ddl"]["sql"]
    bad="batch2" if commands.index('ck_batch1')<commands.index('ck_batch2') else "batch1"
    sql(dst,f"INSERT INTO p0_checkspace.{bad} VALUES(-1,0);")
    result=api.apply(r,writer_connection,"rolled_back")
    check("pg_23514" in result["code"] and count("ck_batch1")=="0" and count("ck_batch2")=="0","PG CHECK batch first valid then second violating row rolls back both")
    sql(dst,f"DELETE FROM p0_checkspace.{bad} WHERE id=-1;")
    compare();r,_=review("ck_batch1","ck_batch2");api.apply(r,writer_connection,"committed");compare()
    check(count("ck_batch1")=="1" and count("ck_batch2")=="1" and lookup("ck_batch1")["state"]=="Equal" and lookup("ck_batch2")["state"]=="Equal","PG CHECK new reviewed batch commits both after explicit repair")
    compare();r,_=review("ck_stale");sql(dst,"ALTER TABLE p0_checkspace.stale ADD COLUMN late int;")
    api.apply(r,writer_connection,"rejected");check(count("ck_stale")=="0","PG CHECK stale catalog rejected")
    compare();r,_=review("ck_source_stale")
    sql(src,"ALTER TABLE p0_checkspace.source_stale DROP CONSTRAINT ck_source_stale; ALTER TABLE p0_checkspace.source_stale ADD CONSTRAINT ck_source_stale CHECK(id>=1);")
    api.apply(r,writer_connection,"rejected");check(count("ck_source_stale")=="0","PG CHECK stale source rejected")
    compare();r,_=review("ck_locked")
    errors=[]
    def holder():
        try:sql(dst,"BEGIN; LOCK TABLE p0_checkspace.locked IN SHARE MODE; SELECT pg_sleep(15); ROLLBACK;")
        except Exception as e:errors.append(str(e))
    thread=threading.Thread(target=holder);thread.start()
    try:
        until=time.monotonic()+8
        while time.monotonic()<until:
            if sql(dst,"SELECT count(*) FROM pg_locks WHERE relation='p0_checkspace.locked'::regclass AND mode='ShareLock' AND granted;",query=True)!="0":break
            time.sleep(.1)
        else:raise RuntimeError("disposable table lock not established")
        result=api.apply(r,writer_connection,"rejected")
        check("locks" in result["code"] and count("ck_locked")=="0","PG CHECK concurrent lock timeout rejected")
    finally:thread.join(timeout=25)
    check(not thread.is_alive() and not errors,"PG CHECK disposable lock released")
    compare();r,_=review("ck_event")
    sql(dst,"CREATE FUNCTION public.p0_check_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_checkspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_check_spy ON ddl_command_end WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION public.p0_check_event();")
    try:
        api.apply(r,writer_connection,"rejected");check(count("ck_event")=="0" and sql(dst,"SELECT count(*) FROM p0_checkspace.spy;",query=True)=="0","PG CHECK late event trigger blocked")
    finally:sql(dst,"DROP EVENT TRIGGER p0_check_spy; DROP FUNCTION public.p0_check_event();")
    api.close();browser()
    check(count("ck_ui")=="1" and count("ck_one",src)=="1" and count("ck_other",src)=="1" and count("ck_other")=="0","PG CHECK UI source and unselected preserved")
    for side in (src,dst):
        check(sql(side,"SELECT count(*) FROM p0_checkspace.heap;",query=True)=="2","PG CHECK original data preserved including NULL")
