"""Disposable PostgreSQL 17 independent PRIMARY KEY on already NOT NULL int4."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES=('one','other','ui','duplicate','deferrable','indexed','wrongtype','stale','source_stale','publication','collision','locked','nullable')
COMMON="""
CREATE SCHEMA p0_pkspace;
GRANT USAGE ON SCHEMA p0_pkspace TO dbcmp_reader,dbcmp_writer,dbcmp_otherwriter;
GRANT CREATE ON SCHEMA p0_pkspace TO dbcmp_writer;
"""
for t in TABLES:
    typ='bigint' if t=='wrongtype' else 'int'
    nullability='' if t=='nullable' else ' NOT NULL'
    COMMON+=f"CREATE TABLE p0_pkspace.{t}(id {typ}{nullability},code int); ALTER TABLE p0_pkspace.{t} OWNER TO dbcmp_writer; INSERT INTO p0_pkspace.{t} VALUES(1,10),(2,NULL);\n"
COMMON+="CREATE INDEX p0_special_idx ON p0_pkspace.indexed(code);\nGRANT SELECT ON ALL TABLES IN SCHEMA p0_pkspace TO dbcmp_reader,dbcmp_otherwriter;"
SOURCE="ALTER TABLE p0_pkspace.nullable ALTER COLUMN id SET NOT NULL;\n"+"".join(f"ALTER TABLE p0_pkspace.{t} ADD CONSTRAINT pk_{t} PRIMARY KEY(id){' DEFERRABLE' if t=='deferrable' else ''};\n" for t in TABLES)
DEST="INSERT INTO p0_pkspace.duplicate VALUES(1,30); CREATE TABLE p0_pkspace.pk_collision(id int);"
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine='PostgreSql'
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def constraint(t,target=dst):return sql(target,f"SELECT count(*) FROM pg_constraint WHERE conrelid='p0_pkspace.{t}'::regclass AND conname='pk_{t}' AND contype='p';",query=True)
    def index(t,target=dst):return sql(target,f"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='p0_pkspace' AND c.relname='pk_{t}' AND c.relkind='i';",query=True)
    def rows(t,target=dst):return sql(target,f"SELECT string_agg(id::text||':'||COALESCE(code::text,'NULL'),',' ORDER BY id,code) FROM p0_pkspace.{t};",query=True)
    def identity(t,target=dst):return sql(target,f"SELECT oid::text||'|'||relreplident::text FROM pg_class WHERE oid='p0_pkspace.{t}'::regclass;",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    check(all(sql(x,"SHOW wal_level;",query=True) in ('replica','minimal') for x in (src,dst)),"PG PK nonlogical WAL fixture verified")
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare('ddl')
    def lookup(t):
        name='pk_'+t
        status,result=api.req('ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search='+urllib.parse.quote(name));assert status==200
        rs=[x['row'] for x in result['rows'] if x['row']['key']['name']==name];assert len(rs)==1,t;return rs[0]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x['selectable'] for x in rs),'PG PK selectable source-only constraint')
        r=api.review('ddl',[x['differenceId'] for x in rs]);check(r['eligible']==auto,'PG PK eligibility: '+','.join(names))
        status,p=api.req('preview');assert status==200
        req=urllib.request.Request(api.url+'/api/export/sql?hash='+p['planSha256'],headers={'X-DbCompare-Client':'web-v1','X-DbCompare-Token':api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p['script'].encode() and hashlib.sha256(exact).hexdigest()==p['scriptSha256'],'PG PK exact reviewed/download SQL')
        if auto:
            check(r['ddl']['requiredDatabasePrincipal']=='dbcmp_writer' and r['ddl']['sql'] in p['script'],'PG PK distinct owner and typed command')
            check(len(p['requested'])==len(p['included'])==1 and not p['addedDependencies'],'PG PK logical single selection, hidden backing index')
        return r,p
    compare()
    for t in ('deferrable','indexed','wrongtype','collision'):
        r,_=review(t,auto=False);check(r['reason'].startswith('pg_primary_key_proof:'),'PG PK unproven shape/dependency stays manual');api.apply(r,writer_connection,'export-only')
    r,_=review('one','other',auto=False);api.apply(r,writer_connection,'export-only')
    r,p=review('one');check('ADD CONSTRAINT "pk_one" PRIMARY KEY ("id");' in p['script'] and 'REPLICA IDENTITY' not in p['script'] and 'SET NOT NULL' not in p['script'],'PG PK typed command without identity flag or nullability change')
    rejected=api.apply(r,other_writer_connection,'rejected');check('primary_key_owner' in rejected['code'] and constraint('one')==index('one')=='0','PG PK wrong owner rejected')
    before=rows('one');heap=identity('one');source_heap=identity('one',src);check(before==rows('one',src) and heap.endswith('|d') and source_heap.endswith('|d'),'PG PK data and configured DEFAULT identity verified')
    compare();r,_=review('one');api.apply(r,writer_connection,'committed');compare()
    check(lookup('one')['state']=='Equal' and lookup('other')['state']=='SourceOnly','PG PK selected equal, unselected preserved')
    check(constraint('one')==index('one')=='1' and constraint('other')==index('other')=='0','PG PK atomic native backing index')
    native=sql(dst,"SET search_path=pg_catalog; SELECT c.convalidated::text||'|'||c.condeferrable::text||'|'||a.attnotnull::text||'|'||i.indisprimary::text||'|'||i.indisreplident::text||'|'||i.indisunique::text||'|'||pg_get_userbyid(x.relowner)||'|'||pg_get_constraintdef(c.oid,true)||'|'||pg_get_indexdef(c.conindid) FROM pg_constraint c JOIN pg_class x ON x.oid=c.conindid JOIN pg_index i ON i.indexrelid=x.oid JOIN pg_attribute a ON a.attrelid=c.conrelid AND a.attnum=c.conkey[1] WHERE c.conname='pk_one' AND c.conrelid='p0_pkspace.one'::regclass;",query=True)
    check(native=='true|false|true|true|false|true|dbcmp_writer|PRIMARY KEY (id)|CREATE UNIQUE INDEX pk_one ON p0_pkspace.one USING btree (id)','PG PK effective DEFAULT key, explicit flag unchanged and exact native index')
    check(rows('one')==rows('one',src)==before and identity('one')==heap and identity('one',src)==source_heap,'PG PK source and destination rows, heap and configured identity intact')
    duplicate=rows('duplicate');duph=identity('duplicate');compare();r,_=review('duplicate');result=api.apply(r,writer_connection,'rolled_back')
    check('ddl_body:pg_23505' in result['code'] and constraint('duplicate')==index('duplicate')=='0' and rows('duplicate')==duplicate and identity('duplicate')==duph,'PG PK duplicate rollback data and metadata intact')
    api.assert_consumed(r,writer_connection)
    sql(dst,'DELETE FROM p0_pkspace.duplicate WHERE id=1 AND code=30;');compare();r,_=review('duplicate');api.apply(r,writer_connection,'committed');compare()
    check(lookup('duplicate')['state']=='Equal','PG PK repaired fixture and fresh review committed')
    compare();r,_=review('stale');sql(dst,'ALTER TABLE p0_pkspace.stale ADD COLUMN late int;');api.apply(r,writer_connection,'rejected');check(constraint('stale')==index('stale')=='0','PG PK stale destination rejected')
    compare();r,_=review('source_stale');sql(src,'ALTER TABLE p0_pkspace.source_stale DROP CONSTRAINT pk_source_stale; ALTER TABLE p0_pkspace.source_stale ADD CONSTRAINT pk_source_stale PRIMARY KEY(id) DEFERRABLE;');api.apply(r,writer_connection,'rejected');check(constraint('source_stale')==index('source_stale')=='0','PG PK stale source rejected')
    compare();r,_=review('publication');sql(dst,'CREATE PUBLICATION p0_pk_pub FOR TABLE p0_pkspace.publication;')
    try:
        api.apply(r,writer_connection,'rejected');check(constraint('publication')==index('publication')=='0','PG PK late publication rejected')
        compare();r,_=review('publication',auto=False);api.apply(r,writer_connection,'export-only')
    finally:sql(dst,'DROP PUBLICATION p0_pk_pub;')
    compare();row=lookup("nullable")
    status,_=api.req("preview",{"mode":"ddl","selected":[row["differenceId"]],"includeDependencies":True,"allowDestructive":False})
    if status==202:
        result=api.wait()
        if result["state"]=="complete":
            _,reviewed=api.req("review");check(not reviewed["eligible"],"PG PK never authorizes NOT NULL tightening implicitly");api.apply(reviewed,writer_connection,"export-only")
        else:check(result["state"]!="complete","PG PK unproven nullable target preview rejected")
    else:check(status>=400,"PG PK nullable target blocked")
    check(constraint("nullable")==index("nullable")=="0" and sql(dst,"SELECT attnotnull::text FROM pg_attribute WHERE attrelid='p0_pkspace.nullable'::regclass AND attname='id';",query=True)=="false","PG PK nullable target remains unchanged")
    compare();r,_=review("locked");errors=[];locked_rows=rows("locked")
    def holder():
        try:sql(dst,"BEGIN; LOCK TABLE p0_pkspace.locked IN SHARE MODE; SELECT pg_sleep(15); ROLLBACK;")
        except Exception as e:errors.append(str(e))
    thread=threading.Thread(target=holder);thread.start()
    try:
        until=time.monotonic()+8
        while time.monotonic()<until:
            if sql(dst,"SELECT count(*) FROM pg_locks WHERE relation='p0_pkspace.locked'::regclass AND mode='ShareLock' AND granted;",query=True)!="0":break
            time.sleep(.1)
        else:raise RuntimeError("disposable fixture lock not established")
        result=api.apply(r,writer_connection,"rejected")
        check("locks" in result["code"] and constraint("locked")==index("locked")=="0" and rows("locked")==locked_rows,"PG PK table lock failure leaves rows and metadata unchanged")
    finally:thread.join(timeout=25)
    check(not thread.is_alive() and not errors,"PG PK disposable table lock released")
    api.close();browser()
    check(constraint('ui')==index('ui')=='1' and rows('ui')==rows('ui',src),'PG PK browser commit and rows intact')
