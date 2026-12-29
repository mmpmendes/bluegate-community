"""Disposable PostgreSQL literal DEFAULT auto-apply and actual rollback."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES=('one','other','ui','stale','source_stale','locked','event','rollback','expression','casted','negative','big','previous','indexed','colacl','fkref','extra','relax','viewdep','rowdep','viewother','removal','zero','maxval')
COMMON="""
CREATE SCHEMA p0_defspace;
GRANT USAGE ON SCHEMA p0_defspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
"""
for t in TABLES:
    typ='bigint' if t=='big' else 'int'
    nullability=' NOT NULL' if t=='relax' else ''
    values='(1,10),(2,20)' if t=='relax' else '(1,10),(2,NULL)'
    COMMON += f"CREATE TABLE p0_defspace.{t}(id int,value_{t} {typ}{nullability}); ALTER TABLE p0_defspace.{t} OWNER TO dbcmp_writer; INSERT INTO p0_defspace.{t} VALUES{values};\n"
COMMON+="""
ALTER TABLE p0_defspace.previous ALTER COLUMN value_previous SET DEFAULT 5;
ALTER TABLE p0_defspace.removal ALTER COLUMN value_removal SET DEFAULT 5;
CREATE INDEX special_idx ON p0_defspace.indexed(id);
GRANT SELECT(value_colacl) ON p0_defspace.colacl TO dbcmp_reader;
CREATE TABLE p0_defspace.fkparent(id int PRIMARY KEY);
INSERT INTO p0_defspace.fkparent VALUES(1),(2);
ALTER TABLE p0_defspace.fkref ADD CONSTRAINT fk_ref FOREIGN KEY(id) REFERENCES p0_defspace.fkparent(id);
ALTER TABLE p0_defspace.extra ALTER COLUMN id SET DEFAULT 2;
CREATE VIEW p0_defspace.dep_view AS SELECT value_viewdep FROM p0_defspace.viewdep;
CREATE VIEW p0_defspace.other_view AS SELECT id FROM p0_defspace.viewother;
CREATE FUNCTION p0_defspace.dep_row(p0_defspace.rowdep) RETURNS p0_defspace.rowdep LANGUAGE sql IMMUTABLE AS 'SELECT $1';
CREATE TABLE p0_defspace.spy(id int);
GRANT SELECT ON ALL TABLES IN SCHEMA p0_defspace TO dbcmp_reader,dbcmp_otherwriter;
"""
SOURCE=""
for t in TABLES:
    if t=='removal':
        SOURCE += 'ALTER TABLE p0_defspace.removal ALTER COLUMN value_removal DROP DEFAULT;\n'
        continue
    expression={'expression':'abs(-7)','casted':'(7::bigint)::int','negative':'-7','big':'7','zero':'0','maxval':'2147483647'}.get(t,'7')
    SOURCE += f"ALTER TABLE p0_defspace.{t} ALTER COLUMN value_{t} SET DEFAULT {expression};\n"
SOURCE += "ALTER TABLE p0_defspace.relax ALTER COLUMN value_relax DROP NOT NULL;"
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def default(t,target=dst):
        return sql(target,"SELECT COALESCE(pg_get_expr(d.adbin,d.adrelid,true),'<none>') FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum WHERE a.attrelid='p0_defspace."+t+"'::regclass AND a.attname='value_"+t+"';",query=True)
    def oracle(target=dst):
        return sql(target,"SELECT string_agg(id::text||':'||COALESCE(value_one::text,'NULL'),',' ORDER BY id) FROM p0_defspace.one;",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(t):
        name='value_'+t
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Column&search="+urllib.parse.quote(name));assert status==200
        rows=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name and x["row"]["key"].get("parent")==t];assert len(rows)==1,t
        return rows[0]
    def review(*names,auto=True):
        rows=[lookup(n) for n in names];check(all(x["selectable"] for x in rows),"PG DEFAULT source-modified selected")
        r=api.review("ddl",[x["differenceId"] for x in rows]);check(r["eligible"]==auto,"PG DEFAULT exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG DEFAULT exact reviewed/download SQL")
        if auto:check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG DEFAULT writer and typed execution command")
        return r,p
    compare()
    for t in ("expression","casted","negative","big","previous","indexed","colacl","fkref","extra","relax","viewdep","rowdep","viewother","removal"):
        r,_=review(t,auto=False);check(r["reason"].startswith("pg_default_proof:"),"PG DEFAULT unsafe/change/mixed col/table stays manual");api.apply(r,writer_connection,"export-only")
    r,_=review("one","other",auto=False);api.apply(r,writer_connection,"export-only")
    r,p=review("one");check('ALTER COLUMN "value_one" SET DEFAULT 7;' in p["script"] and "value_other" not in p["script"],"PG DEFAULT exact typed selective command")
    rejected=api.apply(r,other_writer_connection,"rejected");check("default_owner" in rejected["code"] and default("one")=="<none>","PG DEFAULT wrong owner rejected")
    before=oracle();check(before=="1:10,2:NULL" and oracle(src)==before,"PG DEFAULT source and target data before write")
    compare();r,_=review("one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]!="Equal","PG DEFAULT selected equal/unselected preserved")
    check(default("one")=="7" and default("other")=="<none>" and oracle()==before and oracle(src)==before,"PG DEFAULT exact native default, no existing data mutation")
    # Explicit fixture INSERTs validate the new metadata behaviour, not part of app apply.
    sql(dst,"INSERT INTO p0_defspace.one(id) VALUES(3); INSERT INTO p0_defspace.one VALUES(4,DEFAULT),(5,NULL),(6,99);")
    check(oracle()=="1:10,2:NULL,3:7,4:7,5:NULL,6:99" and oracle(src)==before,"PG DEFAULT only future omitted/DEFAULT values use literal; explicit NULL/value unchanged")
    for t,literal in (("zero","0"),("maxval","2147483647")):
        compare();r,_=review(t);api.apply(r,writer_connection,"committed")
        check(default(t)==literal,"PG DEFAULT int4 boundary literal exact")
    compare();r,_=review("stale");sql(dst,"ALTER TABLE p0_defspace.stale ADD COLUMN late int;")
    api.apply(r,writer_connection,"rejected");check(default("stale")=="<none>","PG DEFAULT stale destination rejected")
    compare();r,_=review("source_stale");sql(src,"ALTER TABLE p0_defspace.source_stale ALTER COLUMN value_source_stale SET DEFAULT 8;")
    api.apply(r,writer_connection,"rejected");check(default("source_stale")=="<none>","PG DEFAULT stale source rejected")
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
            check(stage in result["code"] and default(t)=="<none>","PG DEFAULT concurrent lock timeout leaves no mutation")
        finally:thread.join(timeout=25)
        check(not thread.is_alive() and not errors,"PG DEFAULT disposable lock released")
    with_lock("locked","p0_defspace.locked","rejected","locks")
    # Catalog lock allows observation and table lock but blocks actual pg_attrdef
    # insertion during ALTER TABLE. The product reports real DDL rollback.
    with_lock("rollback","pg_catalog.pg_attrdef","rolled_back","ddl_body")
    compare();r,_=review("rollback");api.apply(r,writer_connection,"committed");check(default("rollback")=="7","PG DEFAULT reviewed retry only after known rollback and fresh review")
    compare();r,_=review("event")
    sql(dst,"CREATE FUNCTION public.p0_def_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO p0_defspace.spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_def_spy ON ddl_command_end WHEN TAG IN ('ALTER TABLE') EXECUTE FUNCTION public.p0_def_event();")
    try:
        api.apply(r,writer_connection,"rejected");check(default("event")=="<none>" and sql(dst,"SELECT count(*) FROM p0_defspace.spy;",query=True)=="0","PG DEFAULT late event trigger blocked")
    finally:sql(dst,"DROP EVENT TRIGGER p0_def_spy; DROP FUNCTION public.p0_def_event();")
    api.close();browser()
    check(default("ui")=="7" and default("one",src)=="7" and default("other",src)=="7" and default("other")=="<none>","PG DEFAULT UI source and unselected preserved")
    check(sql(dst,"SELECT count(*) FROM p0_defspace.ui WHERE value_ui IS NULL;",query=True)=="1","PG DEFAULT UI existing NULL preserved")
