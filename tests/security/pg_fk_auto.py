"""Disposable PG17 NO ACTION FK and native RI checks, never a real database."""
import hashlib, urllib.parse, urllib.request, threading,time
TABLES=('one','other','ui','orphan','physical','noreferences','stale','source_stale','late','event','childlock','parentlock','rollback','nullable','cascade','deferred','matchfull','setnull','multicol','primary','colacl','childindex','parentindex','childcheck','rowdep','viewdep','disabled','ri_drift','selfref','commented','different_owner','parent_changed','extra_fk')
COMMON="""
CREATE SCHEMA p0_fkspace;
GRANT USAGE ON SCHEMA p0_fkspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
GRANT CREATE ON SCHEMA p0_fkspace TO dbcmp_writer;
"""
for t in TABLES:
    childnull='' if t in ('nullable','setnull') else ' NOT NULL'
    key='PRIMARY KEY(id)' if t=='primary' else 'UNIQUE(id,code)' if t=='multicol' else 'UNIQUE(id)'
    owner='dbcmp_otherwriter' if t=='different_owner' else 'dbcmp_writer'
    COMMON+=f"""
CREATE TABLE p0_fkspace.{t}_parent(id int NOT NULL,code int NOT NULL);
ALTER TABLE p0_fkspace.{t}_parent OWNER TO {owner};
ALTER TABLE p0_fkspace.{t}_parent ADD CONSTRAINT uq_{t} {key};
CREATE TABLE p0_fkspace.{t}_child(id int{childnull},code int);
ALTER TABLE p0_fkspace.{t}_child OWNER TO dbcmp_writer;
INSERT INTO p0_fkspace.{t}_parent VALUES(1,10),(2,20);
INSERT INTO p0_fkspace.{t}_child VALUES(1,10),(2,20);
"""
COMMON+="""
GRANT SELECT(id) ON p0_fkspace.colacl_child TO dbcmp_reader;
CREATE INDEX child_extra ON p0_fkspace.childindex_child(code);
CREATE INDEX parent_extra ON p0_fkspace.parentindex_parent(code);
ALTER TABLE p0_fkspace.childcheck_child ADD CONSTRAINT ck_child CHECK(id>=0);
CREATE FUNCTION p0_fkspace.dep_row(p0_fkspace.rowdep_child) RETURNS p0_fkspace.rowdep_child LANGUAGE sql IMMUTABLE AS 'SELECT $1';
CREATE VIEW p0_fkspace.dep_view AS SELECT id FROM p0_fkspace.viewdep_parent;
ALTER VIEW p0_fkspace.dep_view OWNER TO dbcmp_writer;
ALTER TABLE p0_fkspace.selfref_child ADD CONSTRAINT uq_selfref_child UNIQUE(id);
CREATE TABLE p0_fkspace.extra_child(id int NOT NULL);
ALTER TABLE p0_fkspace.extra_child OWNER TO dbcmp_writer;
INSERT INTO p0_fkspace.extra_child VALUES(1);
ALTER TABLE p0_fkspace.extra_child ADD CONSTRAINT extra_fk_parent FOREIGN KEY(id) REFERENCES p0_fkspace.extra_fk_parent(id);
REVOKE REFERENCES ON p0_fkspace.noreferences_parent FROM dbcmp_writer;
CREATE TABLE p0_fkspace.spy(id int);
GRANT SELECT ON ALL TABLES IN SCHEMA p0_fkspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE=""
for t in TABLES:
    columns='id,code' if t=='multicol' else 'id'
    ref=t+'_child' if t=='selfref' else t+'_parent'
    suffix={'cascade':'ON DELETE CASCADE','deferred':'DEFERRABLE INITIALLY DEFERRED','matchfull':'MATCH FULL','setnull':'ON DELETE SET NULL'}.get(t,'ON UPDATE NO ACTION ON DELETE NO ACTION')
    SOURCE+=f"ALTER TABLE p0_fkspace.{t}_child ADD CONSTRAINT fk_{t} FOREIGN KEY({columns}) REFERENCES p0_fkspace.{ref}({columns}) {suffix};\n"
SOURCE+="""
ALTER TABLE p0_fkspace.disabled_child DISABLE TRIGGER ALL;
COMMENT ON CONSTRAINT fk_commented ON p0_fkspace.commented_child IS 'synthetic comment not copied';
"""
DEST="""
INSERT INTO p0_fkspace.orphan_child VALUES(3,30);
ALTER TABLE p0_fkspace.ri_drift_child ADD CONSTRAINT fk_ri_drift FOREIGN KEY(id) REFERENCES p0_fkspace.ri_drift_parent(id);
ALTER TABLE p0_fkspace.ri_drift_child DISABLE TRIGGER ALL;
ALTER TABLE p0_fkspace.parent_changed_parent DROP CONSTRAINT uq_parent_changed;
ALTER TABLE p0_fkspace.parent_changed_parent ADD CONSTRAINT uq_parent_changed UNIQUE(code);
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(t,target=dst):
        return sql(target,f"SELECT count(*) FROM pg_constraint WHERE conrelid='p0_fkspace.{t}_child'::regclass AND conname='fk_{t}';",query=True)
    def triggers(t,target=dst):
        return sql(target,f"SELECT count(*) FROM pg_trigger g JOIN pg_constraint c ON c.oid=g.tgconstraint WHERE c.conrelid='p0_fkspace.{t}_child'::regclass AND c.conname='fk_{t}';",query=True)
    def rows(t,target=dst):
        return sql(target,f"SELECT (SELECT string_agg(id::text||':'||COALESCE(code::text,'NULL'),',' ORDER BY id,code) FROM p0_fkspace.{t}_child)||'|'||(SELECT string_agg(id::text||':'||code::text,',' ORDER BY id,code) FROM p0_fkspace.{t}_parent);",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(t):
        name='fk_'+t
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search="+urllib.parse.quote(name));assert status==200
        rs=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rs)==1,t
        return rs[0]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x["selectable"] for x in rs),"PG FK source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rs]);check(r["eligible"]==auto,"PG FK exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG FK exact reviewed/download SQL")
        if auto:
            n=names[0]
            check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG FK writer and typed execution command")
            check(len(p["requested"])==len(p["included"])==1 and not p["addedDependencies"],"PG FK single selection without dependencies")
            check(r["ddl"]["tables"]==[{"schema":"p0_fkspace","table":n+"_child"},{"schema":"p0_fkspace","table":n+"_parent"}],"PG FK deterministic locks on both relations")
        return r,p
    compare()
    for t in ("nullable","cascade","deferred","matchfull","setnull","multicol","primary","colacl","childindex","parentindex","childcheck","rowdep","viewdep","selfref","commented","different_owner","extra_fk"):
        r,_=review(t,auto=False);check(r["reason"].startswith("pg_fk_proof:"),"PG FK unsafe shape/metadata/dependency stays manual");api.apply(r,writer_connection,"export-only")
    check(not lookup("disabled")["selectable"],"PG FK disabled internal RI cannot be silently exported as enforcing FK")
    row=lookup("ri_drift");check(row["state"]!="Equal" and not row["selectable"],"PG FK disabled-versus-enforcing internal RI is observed non-equality")
    # Changed pre-existing referenced key cannot be auto-selected.
    status,_=api.req("preview",{"mode":"ddl","selected":[lookup("parent_changed")["differenceId"]],"includeDependencies":False,"allowDestructive":False})
    if status==202:check(api.wait()["state"]!="complete","PG FK changed key dependency blocked")
    else:check(status>=400,"PG FK changed key dependency blocked")
    r,_=review("one","other",auto=False);api.apply(r,writer_connection,"export-only")
    r,p=review("one");check('ADD CONSTRAINT "fk_one" FOREIGN KEY ("id") REFERENCES "p0_fkspace"."one_parent" ("id") ON UPDATE NO ACTION ON DELETE NO ACTION;' in p["script"] and "fk_other" not in p["script"],"PG FK exact typed SQL selection")
    rejected=api.apply(r,other_writer_connection,"rejected");check("fk_owner" in rejected["code"] and count("one")==triggers("one")=="0","PG FK wrong owner rejected")
    before=rows("one");check(before=="1:10,2:20|1:10,2:20" and rows("one",src)==before,"PG FK both tables pre-write")
    compare();r,_=review("one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]=="SourceOnly","PG FK selected equal/unselected preserved")
    check(count("one")=="1" and triggers("one")=="4" and count("other")==triggers("other")=="0","PG FK constraint plus four native RI triggers atomic")
    native=sql(dst,"SET search_path=pg_catalog; SELECT c.convalidated::text||'|'||c.condeferrable::text||'|'||c.confupdtype::text||'|'||c.confdeltype::text||'|'||pg_get_constraintdef(c.oid,true)||'|'||(SELECT string_agg(g.tgfoid::text||':'||g.tgtype::text||':'||g.tgenabled::text||':'||g.tgisinternal::text,',' ORDER BY g.tgfoid) FROM pg_trigger g WHERE g.tgconstraint=c.oid) FROM pg_constraint c WHERE c.conname='fk_one' AND c.conrelid='p0_fkspace.one_child'::regclass;",query=True)
    check(native=="true|false|a|a|FOREIGN KEY (id) REFERENCES p0_fkspace.one_parent(id)|1644:5:O:true,1645:17:O:true,1654:9:O:true,1655:17:O:true","PG FK exact native constraint and RI functions")
    check(rows("one")==before and rows("one",src)==before,"PG FK source and both destination tables unchanged")
    # Actual RI protects both sides without cascading or changing rows.
    for stmt in ("INSERT INTO p0_fkspace.one_child VALUES(3,30)","UPDATE p0_fkspace.one_child SET id=3 WHERE id=1","DELETE FROM p0_fkspace.one_parent WHERE id=1","UPDATE p0_fkspace.one_parent SET id=3 WHERE id=1"):
        try:sql(dst,stmt+";")
        except Exception as e:check("foreign key constraint" in str(e).lower(),"PG FK rejects future offending operation")
        else:raise AssertionError("FK did not enforce immediate NO ACTION")
    check(rows("one")==before,"PG FK NO ACTION leaves both relations intact")
    compare();r,_=review("noreferences");result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_42501" in result["code"] and count("noreferences")==triggers("noreferences")=="0" and rows("noreferences")==rows("noreferences",src),"PG FK writer without REFERENCES gets real permission rollback")
    # A logical clone is not the reviewed physical database, even at the
    # same endpoint/name. All operations below are in the labelled fixture.
    compare();r,_=review("physical")
    original_oid=dbcmd(engine,dst,"SELECT oid FROM pg_database WHERE datname='dbcmp';",database="postgres",query=True)
    dbcmd(engine,dst,"ALTER DATABASE dbcmp RENAME TO bluegate_fk_original;",database="postgres")
    try:
        dbcmd(engine,dst,"CREATE DATABASE dbcmp TEMPLATE bluegate_fk_original;",database="postgres")
        try:
            clone_oid=dbcmd(engine,dst,"SELECT oid FROM pg_database WHERE datname='dbcmp';",database="postgres",query=True)
            check(original_oid!=clone_oid,"PG FK logically identical clone has different physical DB OID")
            rejected=api.apply(r,writer_connection,"rejected")
            check("endpoint_changed" in rejected["code"],"PG FK physical identity change rejected before mutation")
            check(count("physical")==triggers("physical")=="0" and rows("physical")==rows("physical",src),"PG FK unreviewed same-endpoint clone unchanged")
            check(dbcmd(engine,dst,"SELECT count(*) FROM pg_constraint WHERE conname='fk_physical';",database="bluegate_fk_original",query=True)=="0","PG FK original physical database unchanged")
        finally:dbcmd(engine,dst,"DROP DATABASE dbcmp;",database="postgres")
    finally:dbcmd(engine,dst,"ALTER DATABASE bluegate_fk_original RENAME TO dbcmp;",database="postgres")
    orphan=rows("orphan");compare();r,_=review("orphan");result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_23503" in result["code"] and count("orphan")==triggers("orphan")=="0" and rows("orphan")==orphan,"PG FK existing orphan validation rollback, no trigger or row changes")
    sql(dst,"DELETE FROM p0_fkspace.orphan_child WHERE id=3;")
    compare();r,_=review("orphan");api.apply(r,writer_connection,"committed");compare()
    check(count("orphan")=="1" and triggers("orphan")=="4" and lookup("orphan")["state"]=="Equal","PG FK retry after explicit disposable orphan correction")
    compare();r,_=review("stale");sql(dst,"ALTER TABLE p0_fkspace.stale_parent ADD COLUMN late int;")
    api.apply(r,writer_connection,"rejected");check(count("stale")==triggers("stale")=="0","PG FK stale referenced table rejected")
    compare();r,_=review("source_stale");sql(src,"ALTER TABLE p0_fkspace.source_stale_child DISABLE TRIGGER ALL;")
    api.apply(r,writer_connection,"rejected");check(count("source_stale")==triggers("source_stale")=="0","PG FK stale native source triggers rejected")
    compare();r,_=review("late");sql(dst,"ALTER TABLE p0_fkspace.late_child ADD CONSTRAINT fk_late CHECK(id>=0);")
    api.apply(r,writer_connection,"rejected");check(triggers("late")=="0","PG FK late constraint-name collision rejected")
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
            check(stage in result["code"] and count(t)==triggers(t)=="0","PG FK concurrent lock timeout leaves no mutation")
        finally:thread.join(timeout=25)
        check(not thread.is_alive() and not errors,"PG FK disposable lock released")
    with_lock("childlock","p0_fkspace.childlock_child","rejected","locks")
    with_lock("parentlock","p0_fkspace.parentlock_parent","rejected","locks")
    with_lock("rollback","pg_catalog.pg_class","rolled_back","ddl_body")
    compare();r,_=review("rollback");api.apply(r,writer_connection,"committed");check(count("rollback")=="1" and triggers("rollback")=="4","PG FK reviewed retry only after known rollback")
    compare();r,_=review("event")
    sql(dst,"CREATE FUNCTION public.p0_fk_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_fkspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_fk_spy ON ddl_command_end WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION public.p0_fk_event();")
    try:
        api.apply(r,writer_connection,"rejected");check(count("event")==triggers("event")=="0" and sql(dst,"SELECT count(*) FROM p0_fkspace.spy;",query=True)=="0","PG FK late event trigger blocked")
    finally:sql(dst,"DROP EVENT TRIGGER p0_fk_spy; DROP FUNCTION public.p0_fk_event();")
    api.close();browser()
    check(count("ui")=="1" and triggers("ui")=="4" and count("one",src)=="1" and triggers("one",src)=="4" and count("other")==triggers("other")=="0","PG FK UI source and unselected preserved")
    check(rows("ui")==rows("ui",src)=="1:10,2:20|1:10,2:20","PG FK UI data unchanged")
