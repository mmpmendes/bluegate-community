"""Disposable PostgreSQL direct projection view auto-apply and rollback."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES=('one','other','ui','stale','source_stale','locked','event','rollback','late','default_acl','alias','expression','casted','filtered','joined','agg','security','invoker','acl','wrongowner','rls','indexed','multi','collision','arraycollision','quoted','single','commented','rowdep','renamed','relcollision','replace','checked')
COMMON="""
CREATE SCHEMA p0_viewspace;
GRANT USAGE ON SCHEMA p0_viewspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
GRANT CREATE ON SCHEMA p0_viewspace TO dbcmp_writer;
CREATE SCHEMA p0_viewdeny;
GRANT USAGE ON SCHEMA p0_viewdeny TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
CREATE TABLE p0_viewdeny.denied(id int,code int);
ALTER TABLE p0_viewdeny.denied OWNER TO dbcmp_writer;
INSERT INTO p0_viewdeny.denied VALUES(1,10),(2,NULL);
GRANT SELECT ON p0_viewdeny.denied TO dbcmp_reader,dbcmp_otherwriter;
"""
for t in TABLES:
    COMMON += f"CREATE TABLE p0_viewspace.{t}(id int,code int); ALTER TABLE p0_viewspace.{t} OWNER TO dbcmp_writer; INSERT INTO p0_viewspace.{t} VALUES(1,10),(2,NULL);\n"
COMMON+="""
CREATE TABLE p0_viewspace.join_other(id int,code int);
ALTER TABLE p0_viewspace.join_other OWNER TO dbcmp_writer;
ALTER TABLE p0_viewspace.rls ENABLE ROW LEVEL SECURITY;
CREATE INDEX special_idx ON p0_viewspace.indexed(id);
ALTER TABLE p0_viewspace.checked ADD CONSTRAINT base_ck CHECK(id>=0);
CREATE TABLE p0_viewspace.spy(id int);
CREATE TYPE p0_viewspace._vw_renamed AS ENUM('x');
CREATE FUNCTION p0_viewspace.dep_row(p0_viewspace.rowdep) RETURNS p0_viewspace.rowdep LANGUAGE sql IMMUTABLE AS 'SELECT $1';
GRANT SELECT ON ALL TABLES IN SCHEMA p0_viewspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE=""
for t in TABLES:
    body={'alias':'id AS other_id,code','expression':'id+1 AS id,code','casted':'id::bigint AS id,code','agg':'count(*) AS id','quoted':'id AS "Mixed",code','single':'id'}.get(t,'id,code')
    tail={'filtered':' WHERE id>=0','joined':' JOIN p0_viewspace.join_other j USING(id,code)'}.get(t,'')
    opts={'security':' WITH (security_barrier=true)','invoker':' WITH (security_invoker=true)'}.get(t,'')
    if t=='ui':body='code,id' # ordered non-physical projection
    SOURCE += f"CREATE VIEW p0_viewspace.vw_{t}{opts} AS SELECT {body} FROM p0_viewspace.{t}{tail};\n"
    if t!='wrongowner':SOURCE+=f"ALTER VIEW p0_viewspace.vw_{t} OWNER TO dbcmp_writer;\n"
SOURCE+="""
CREATE VIEW p0_viewspace.vw_multi_other AS SELECT id FROM p0_viewspace.multi;
ALTER VIEW p0_viewspace.vw_multi_other OWNER TO dbcmp_writer;
GRANT SELECT ON p0_viewspace.vw_acl TO dbcmp_reader;
COMMENT ON VIEW p0_viewspace.vw_commented IS 'synthetic comment not copied';
CREATE VIEW p0_viewdeny.vw_denied AS SELECT id,code FROM p0_viewdeny.denied;
ALTER VIEW p0_viewdeny.vw_denied OWNER TO dbcmp_writer;
"""
DEST="""
CREATE TYPE p0_viewspace.vw_collision AS ENUM('x');
CREATE TYPE p0_viewspace._vw_arraycollision AS ENUM('x');
CREATE TABLE p0_viewspace.vw_relcollision(id int);
CREATE VIEW p0_viewspace.vw_replace AS SELECT id,code FROM p0_viewspace.replace WHERE id>=0;
ALTER VIEW p0_viewspace.vw_replace OWNER TO dbcmp_writer;
"""
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(t,target=dst,space="p0_viewspace"):
        return sql(target,"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='"+space+"' AND c.relname='vw_"+t+"' AND c.relkind='v';",query=True)
    def oracle(target=dst):
        return sql(target,"SELECT string_agg(id::text||':'||COALESCE(code::text,'NULL'),',' ORDER BY id) FROM p0_viewspace.one;",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(t):
        name='vw_'+t
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=View&search="+urllib.parse.quote(name));assert status==200
        rows=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rows)==1,t
        return rows[0]
    def review(*names,auto=True):
        rows=[lookup(n) for n in names];check(all(x["selectable"] for x in rows),"PG view source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rows]);check(r["eligible"]==auto,"PG view exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG view exact reviewed/download SQL")
        if auto:
            check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG view writer and typed execution command")
            expected=1 if names==("single",) else 2
            check(len(p["requested"])==1 and len(p["included"])==expected+1 and len(p["addedDependencies"])==expected,"PG view logical selection plus exact output columns")
        return r,p
    compare()
    for t in ("alias","expression","casted","filtered","joined","agg","acl","wrongowner","rls","indexed","multi","collision","arraycollision","quoted","commented","rowdep","renamed","relcollision","replace","checked"):
        r,_=review(t,auto=False);check(r["reason"].startswith("pg_view_proof:"),"PG view unsafe shape/metadata/dependency stays manual");api.apply(r,writer_connection,"export-only")
    for t in ("security","invoker"):
        check(not lookup(t)["selectable"],"PG view nonordinary security options blocked")
    r,_=review("one","other",auto=False);api.apply(r,writer_connection,"export-only")
    status,page=api.req("ddl/page?filter=Different&offset=0&limit=100&objectKind=Column&search=vw_one");assert status==200
    output=[x["row"] for x in page["rows"] if x["row"]["key"].get("parent")=="vw_one"]
    check(len(output)==2,"PG view dependent output rows visible")
    r=api.review("ddl",[output[0]["differenceId"]]);check(not r["eligible"],"PG view output-only selection does not authorize creation");api.apply(r,writer_connection,"export-only")
    r,p=review("one");check('CREATE VIEW "p0_viewspace"."vw_one" AS SELECT "id", "code" FROM "p0_viewspace"."one";' in p["script"] and "vw_other" not in p["script"],"PG view exact typed selective command")
    rejected=api.apply(r,other_writer_connection,"rejected");check("view_owner" in rejected["code"] and count("one")=="0","PG view wrong owner rejected")
    before=oracle();check(before=="1:10,2:NULL" and oracle(src)==before,"PG view source and target data before write")
    compare();r,_=review("one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]=="SourceOnly","PG view selected equal/unselected preserved")
    check(sql(dst,"SELECT pg_get_userbyid(c.relowner)||'|'||(c.relacl IS NULL)::text||'|'||(c.reloptions IS NULL)::text||'|'||rt.typname||'|'||a.typname FROM pg_class c JOIN pg_type rt ON rt.oid=c.reltype JOIN pg_type a ON a.oid=rt.typarray WHERE c.oid='p0_viewspace.vw_one'::regclass;",query=True)=="dbcmp_writer|true|true|vw_one|_vw_one","PG view exact owner/no grants/options and implicit type names")
    check(sql(dst,"SELECT string_agg(id::text||':'||COALESCE(code::text,'NULL'),',' ORDER BY id) FROM p0_viewspace.vw_one;",query=True)==before and oracle()==before and oracle(src)==before,"PG view exact projected data and base/source unchanged")
    compare();r,_=review("single");api.apply(r,writer_connection,"committed");compare()
    check(count("single")=="1" and lookup("single")["state"]=="Equal" and sql(dst,"SELECT string_agg(attname::text,',' ORDER BY attnum) FROM pg_attribute WHERE attrelid='p0_viewspace.vw_single'::regclass AND attnum>0 AND NOT attisdropped;",query=True)=="id","PG view single direct column exact")
    compare();r,_=review("denied")
    result=api.apply(r,writer_connection,"rolled_back");check("ddl_body:pg_42501" in result["code"] and count("denied",space="p0_viewdeny")=="0","PG view writer without schema CREATE actual rollback")
    compare();r,_=review("stale");sql(dst,"ALTER TABLE p0_viewspace.stale ADD COLUMN late int;")
    api.apply(r,writer_connection,"rejected");check(count("stale")=="0","PG view stale destination rejected")
    compare();r,_=review("source_stale");sql(src,"CREATE OR REPLACE VIEW p0_viewspace.vw_source_stale AS SELECT id,code FROM p0_viewspace.source_stale WHERE id>=0;")
    api.apply(r,writer_connection,"rejected");check(count("source_stale")=="0","PG view stale source rejected")
    compare();r,_=review("late");sql(dst,"CREATE TYPE p0_viewspace._vw_late AS ENUM('x');")
    api.apply(r,writer_connection,"rejected");check(count("late")=="0","PG view late implicit array collision rejected")
    compare();r,_=review("default_acl");sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE dbcmp_writer GRANT SELECT ON TABLES TO dbcmp_reader;")
    try:
        api.apply(r,writer_connection,"rejected");check(count("default_acl")=="0","PG view late default ACL rejected")
        compare();r,_=review("default_acl",auto=False);api.apply(r,writer_connection,"export-only")
    finally:sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE dbcmp_writer REVOKE SELECT ON TABLES FROM dbcmp_reader;")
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
            check(stage in result["code"] and count(t)=="0","PG view concurrent lock timeout leaves no mutation")
        finally:thread.join(timeout=25)
        check(not thread.is_alive() and not errors,"PG view disposable lock released")
    with_lock("locked","p0_viewspace.locked","rejected","locks")
    with_lock("rollback","pg_catalog.pg_class","rolled_back","ddl_body")
    compare();r,_=review("rollback");api.apply(r,writer_connection,"committed");check(count("rollback")=="1","PG view reviewed retry only after known rollback and fresh review")
    compare();r,_=review("event")
    sql(dst,"CREATE FUNCTION public.p0_view_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_viewspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_view_spy ON ddl_command_end WHEN TAG IN ('CREATE VIEW') EXECUTE FUNCTION public.p0_view_event();")
    try:
        api.apply(r,writer_connection,"rejected");check(count("event")=="0" and sql(dst,"SELECT count(*) FROM p0_viewspace.spy;",query=True)=="0","PG view late event trigger blocked")
    finally:sql(dst,"DROP EVENT TRIGGER p0_view_spy; DROP FUNCTION public.p0_view_event();")
    api.close();browser()
    check(count("ui")=="1" and count("one",src)=="1" and count("other",src)=="1" and count("other")=="0","PG view UI source and unselected preserved")
    check(sql(dst,"SELECT string_agg(attname::text,',' ORDER BY attnum) FROM pg_attribute WHERE attrelid='p0_viewspace.vw_ui'::regclass AND attnum>0 AND NOT attisdropped;",query=True)=="code,id","PG view UI reordered projection exact")
