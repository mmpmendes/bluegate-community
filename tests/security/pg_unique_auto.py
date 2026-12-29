"""Disposable PostgreSQL independent NOT NULL integer UNIQUE, backing index and rollback."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES=('one','other','ui','stale','source_stale','locked','event','rollback','late','duplicate','nullable','multi','nulls','deferrable','include','fillfactor','indexed','checked','pk','colacl','fkref','incoming','viewdep','commented','index_comment','wrongtype','collision','existing','tighten','rowdep','default_acl')
COMMON="""
CREATE SCHEMA p0_uqspace;
GRANT USAGE ON SCHEMA p0_uqspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
GRANT CREATE ON SCHEMA p0_uqspace TO dbcmp_writer;
"""
for t in TABLES:
    typ='bigint' if t=='wrongtype' else 'int'
    nullability='' if t in ('nullable','tighten') else ' NOT NULL'
    COMMON += f"CREATE TABLE p0_uqspace.{t}(id {typ}{nullability},code int); ALTER TABLE p0_uqspace.{t} OWNER TO dbcmp_writer; INSERT INTO p0_uqspace.{t} VALUES(1,10),(2,NULL);\n"
COMMON+="""
CREATE INDEX special_idx ON p0_uqspace.indexed(code);
ALTER TABLE p0_uqspace.checked ADD CONSTRAINT base_ck CHECK(id>=0);
GRANT SELECT(id) ON p0_uqspace.colacl TO dbcmp_reader;
CREATE TABLE p0_uqspace.fkparent(id int PRIMARY KEY);
INSERT INTO p0_uqspace.fkparent VALUES(1),(2);
ALTER TABLE p0_uqspace.fkref ADD CONSTRAINT base_fk FOREIGN KEY(id) REFERENCES p0_uqspace.fkparent(id);
CREATE TABLE p0_uqspace.incoming_child(id int);
INSERT INTO p0_uqspace.incoming_child VALUES(1);
CREATE VIEW p0_uqspace.dep_view AS SELECT id FROM p0_uqspace.viewdep;
ALTER VIEW p0_uqspace.dep_view OWNER TO dbcmp_writer;
CREATE FUNCTION p0_uqspace.dep_row(p0_uqspace.rowdep) RETURNS p0_uqspace.rowdep LANGUAGE sql IMMUTABLE AS 'SELECT $1';
CREATE TABLE p0_uqspace.spy(id int);
GRANT SELECT ON ALL TABLES IN SCHEMA p0_uqspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE="ALTER TABLE p0_uqspace.tighten ALTER COLUMN id SET NOT NULL;\n"
for t in TABLES:
    definition={'multi':'UNIQUE(id,code)','nulls':'UNIQUE NULLS NOT DISTINCT(id)','deferrable':'UNIQUE(id) DEFERRABLE','include':'UNIQUE(id) INCLUDE(code)','fillfactor':'UNIQUE(id) WITH(fillfactor=90)','pk':'PRIMARY KEY(id) DEFERRABLE'}.get(t,'UNIQUE(id)')
    SOURCE+=f"ALTER TABLE p0_uqspace.{t} ADD CONSTRAINT uq_{t} {definition};\n"
SOURCE+="""
ALTER TABLE p0_uqspace.incoming_child ADD CONSTRAINT incoming_fk FOREIGN KEY(id) REFERENCES p0_uqspace.incoming(id);
COMMENT ON CONSTRAINT uq_commented ON p0_uqspace.commented IS 'synthetic comment not copied';
COMMENT ON INDEX p0_uqspace.uq_index_comment IS 'synthetic index comment not copied';
"""
DEST="""
INSERT INTO p0_uqspace.duplicate VALUES(1,30);
CREATE TABLE p0_uqspace.uq_collision(id int);
ALTER TABLE p0_uqspace.existing ADD CONSTRAINT uq_existing UNIQUE(code);
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(t,target=dst):
        return sql(target,"SELECT count(*) FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='p0_uqspace' AND c.conname='uq_"+t+"';",query=True)
    def index(t,target=dst):
        return sql(target,"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='p0_uqspace' AND c.relname='uq_"+t+"' AND c.relkind='i';",query=True)
    def rows(t,target=dst):
        return sql(target,"SELECT string_agg(id::text||':'||COALESCE(code::text,'NULL'),',' ORDER BY id,code) FROM p0_uqspace."+t+";",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(t):
        name='uq_'+t
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search="+urllib.parse.quote(name));assert status==200
        rs=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rs)==1,t
        return rs[0]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x["selectable"] for x in rs),"PG UNIQUE source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rs]);check(r["eligible"]==auto,"PG UNIQUE exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG UNIQUE exact reviewed/download SQL")
        if auto:
            check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG UNIQUE writer and typed execution command")
            check(len(p["requested"])==len(p["included"])==1 and not p["addedDependencies"],"PG UNIQUE logical selection only; index not separate")
        return r,p
    compare()
    for t in ("nullable","multi","nulls","deferrable","include","fillfactor","indexed","checked","colacl","fkref","incoming","viewdep","commented","index_comment","wrongtype","collision","rowdep"):
        r,_=review(t,auto=False);check(r["reason"].startswith("pg_unique_proof:"),"PG UNIQUE unsafe shape/metadata/dependency stays manual");api.apply(r,writer_connection,"export-only")
    r,_=review("pk",auto=False);api.apply(r,writer_connection,"export-only")
    check(not lookup("existing")["selectable"],"PG UNIQUE replacement blocked")
    r,_=review("one","other",auto=False);api.apply(r,writer_connection,"export-only")
    r,p=review("one");check('ADD CONSTRAINT "uq_one" UNIQUE ("id");' in p["script"] and "uq_other" not in p["script"] and "SET NOT NULL" not in p["script"],"PG UNIQUE exact typed selective command without nullability alteration")
    rejected=api.apply(r,other_writer_connection,"rejected");check("unique_owner" in rejected["code"] and count("one")==index("one")=="0","PG UNIQUE wrong owner rejected")
    before=rows("one");check(before=="1:10,2:NULL" and rows("one",src)==before,"PG UNIQUE source and target data before write")
    compare();r,_=review("one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]=="SourceOnly","PG UNIQUE selected equal/unselected preserved")
    check(count("one")==index("one")=="1" and count("other")==index("other")=="0","PG UNIQUE constraint and backing index atomic")
    native=sql(dst,"SET search_path=pg_catalog; SELECT c.convalidated::text||'|'||c.condeferrable::text||'|'||a.attnotnull::text||'|'||pg_get_userbyid(x.relowner)||'|'||pg_get_constraintdef(c.oid,true)||'|'||pg_get_indexdef(c.conindid) FROM pg_constraint c JOIN pg_class x ON x.oid=c.conindid JOIN pg_attribute a ON a.attrelid=c.conrelid AND a.attnum=c.conkey[1] WHERE c.conname='uq_one' AND c.conrelid='p0_uqspace.one'::regclass;",query=True)
    check(native=="true|false|true|dbcmp_writer|UNIQUE (id)|CREATE UNIQUE INDEX uq_one ON p0_uqspace.one USING btree (id)","PG UNIQUE exact native constraint/index/owner/NOT NULL")
    check(rows("one")==before and rows("one",src)==before,"PG UNIQUE selected and original data intact")
    # Prove actual duplicate violation during ALTER TABLE (target data only).
    duplicate=rows("duplicate");compare();r,_=review("duplicate");result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_23505" in result["code"] and count("duplicate")==index("duplicate")=="0" and rows("duplicate")==duplicate,"PG UNIQUE duplicate validation rollback leaves no index or constraint, data untouched")
    sql(dst,"DELETE FROM p0_uqspace.duplicate WHERE id=1 AND code=30;")
    compare();r,_=review("duplicate");api.apply(r,writer_connection,"committed");compare()
    check(count("duplicate")==index("duplicate")=="1" and lookup("duplicate")["state"]=="Equal","PG UNIQUE fresh reviewed retry after explicit fixture data repair")
    compare();r,_=review("stale");sql(dst,"ALTER TABLE p0_uqspace.stale ADD COLUMN late int;")
    api.apply(r,writer_connection,"rejected");check(count("stale")==index("stale")=="0","PG UNIQUE stale destination rejected")
    compare();r,_=review("source_stale");sql(src,"ALTER TABLE p0_uqspace.source_stale DROP CONSTRAINT uq_source_stale; ALTER TABLE p0_uqspace.source_stale ADD CONSTRAINT uq_source_stale UNIQUE(id) DEFERRABLE;")
    api.apply(r,writer_connection,"rejected");check(count("source_stale")==index("source_stale")=="0","PG UNIQUE stale source rejected")
    compare();r,_=review("late");sql(dst,"CREATE TABLE p0_uqspace.uq_late(id int);")
    api.apply(r,writer_connection,"rejected");check(count("late")==index("late")=="0","PG UNIQUE late backing index namespace collision rejected")
    compare();r,_=review("default_acl");sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE dbcmp_writer GRANT SELECT ON TABLES TO dbcmp_reader;")
    try:
        api.apply(r,writer_connection,"rejected");check(count("default_acl")==index("default_acl")=="0","PG UNIQUE late default ACL rejected")
        compare();r,_=review("default_acl",auto=False);api.apply(r,writer_connection,"export-only")
    finally:sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE dbcmp_writer REVOKE SELECT ON TABLES FROM dbcmp_reader;")
    # NOT NULL tightening is not authorized by selecting the unique constraint.
    compare();row=lookup("tighten")
    status,_=api.req("preview",{"mode":"ddl","selected":[row["differenceId"]],"includeDependencies":True,"allowDestructive":False})
    if status==202:check(api.wait()["state"]!="complete","PG UNIQUE cannot close over unproven NOT NULL tightening")
    else:check(status>=400,"PG UNIQUE unproven NOT NULL tightening rejected")
    check(sql(dst,"SELECT attnotnull::text FROM pg_attribute WHERE attrelid='p0_uqspace.tighten'::regclass AND attname='id';",query=True)=="false" and count("tighten")==index("tighten")=="0","PG UNIQUE target remains nullable without constraint")
    def with_lock(t,relation,expected,stage):
        compare();r,_=review(t);errors=[]
        def holder():
            try:sql(dst,f"BEGIN; LOCK TABLE {relation} IN SHARE MODE; SELECT pg_sleep(15); ROLLBACK;")
            except Exception as e:errors.append(str(e))
        thread=threading.Thread(target=holder);thread.start()
        try:
            until=time.monotonic()+8
            while time.monotonic()<until:
                if sql(dst,f"SELECT count(*) FROM pg_locks WHERE relation='{relation}'::regclass AND mode='ShareLock' AND granted;",query=True)!="0":break
                time.sleep(.1)
            else:raise RuntimeError("disposable lock not established")
            result=api.apply(r,writer_connection,expected)
            check(stage in result["code"] and count(t)==index(t)=="0","PG UNIQUE concurrent lock timeout leaves no mutation")
        finally:thread.join(timeout=25)
        check(not thread.is_alive() and not errors,"PG UNIQUE disposable lock released")
    with_lock("locked","p0_uqspace.locked","rejected","locks")
    with_lock("rollback","pg_catalog.pg_class","rolled_back","ddl_body")
    compare();r,_=review("rollback");api.apply(r,writer_connection,"committed");check(count("rollback")==index("rollback")=="1","PG UNIQUE reviewed retry only after known rollback and fresh review")
    compare();r,_=review("event")
    sql(dst,"CREATE FUNCTION public.p0_uq_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_uqspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_uq_spy ON ddl_command_end WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION public.p0_uq_event();")
    try:
        api.apply(r,writer_connection,"rejected");check(count("event")==index("event")=="0" and sql(dst,"SELECT count(*) FROM p0_uqspace.spy;",query=True)=="0","PG UNIQUE late event trigger blocked")
    finally:sql(dst,"DROP EVENT TRIGGER p0_uq_spy; DROP FUNCTION public.p0_uq_event();")
    api.close();browser()
    check(count("ui")==index("ui")=="1" and count("one",src)==index("one",src)=="1" and count("other",src)==index("other",src)=="1" and count("other")==index("other")=="0","PG UNIQUE UI source and unselected preserved")
    check(rows("ui")==rows("ui",src)=="1:10,2:NULL","PG UNIQUE UI data unchanged")
