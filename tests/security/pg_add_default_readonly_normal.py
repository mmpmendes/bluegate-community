"""Normal read-only ADD DEFAULT review, fresh owned disposable pair."""
import os,sys,subprocess,secrets,hashlib,json,pathlib,shutil,tempfile,urllib.request
root=pathlib.Path(__file__).resolve().parents[2];lab=root.parent
selector='BLUEGATE_PG_ADD_DEFAULT_READONLY_ONLY'
if os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}!={selector}:
    raise SystemExit('Explicit read-only qualification selector and lab terms required')
# Historical closed review qualifier; admitted builds must use the normal acceptance fixture.
if 'AddDefaultJournalWriterNativeGatePassed=>false;' not in (root/'src/DbCompare.PostgreSql/PostgreSqlAddDefaultWriterProtection.cs').read_text():
    raise SystemExit('Historical closed qualifier only; use pg_add_default_normal_apply_ordinary.py on admitted builds')
assert shutil.disk_usage(lab).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
assert next(int(x.split()[1]) for x in pathlib.Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
import run as h
def inventory():
    return {k: sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}
before=inventory();h.cmd(['docker','image','inspect',h.PG_IMAGE])
out=lab/'add-default-preview-evidence'
out.mkdir(mode=0o700,exist_ok=False)
results=[]
for case in ('add',):
    h.N=0
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    nonce=secrets.token_hex(24);names=[h.LAB+'-postgresql-'+s for s in ('src','dst')];ports=[]
    made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for n,side in zip(names,('source','target')):
            port=h.freeport();ports.append(port)
            h.cmd(['docker','run','-d','--rm','--name',n,'--network',h.NETS[0],'--label',h.LABEL,'--memory','1g','--cpus','1','-p',f'127.0.0.1:{port}:5432','-e','POSTGRES_PASSWORD','-e','POSTGRES_DB=dbcmp',h.PG_IMAGE],env={**os.environ,'POSTGRES_PASSWORD':h.PASSWORD})
            h.assert_own(n);h.waitfor(lambda:h.dbcmd('PostgreSql',n,'SELECT 1;',query=True))
            assert h.dbcmd('PostgreSql',n,'SHOW server_version_num;',query=True)=='170012'
            # Initial provisioning only, no role switch or changes to existing databases.
            h.dbcmd('PostgreSql',n,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_owner LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
GRANT USAGE,CREATE ON SCHEMA public TO dbcmp_owner;
GRANT USAGE ON SCHEMA public TO dbcmp_reader;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_owner;""")
            sql="""CREATE TABLE public.bg_review_marker(marker text NOT NULL);
CREATE TABLE public.bg_review_keep(n integer NOT NULL); INSERT INTO public.bg_review_keep VALUES (17),(29);
CREATE TABLE public.bg_review_case(id integer NOT NULL); INSERT INTO public.bg_review_case VALUES (1),(2);
"""
            sql+=('ALTER TABLE public.bg_review_case ADD COLUMN n integer DEFAULT 7 NOT NULL;\n' if side=='source' else '')
            sql+="INSERT INTO public.bg_review_marker VALUES ('"+nonce+':'+side+"');\nGRANT SELECT ON public.bg_review_marker,public.bg_review_keep,public.bg_review_case TO dbcmp_reader;\n"
            h.assert_own(n);h.cmd(['docker','exec','-i','-e','PGPASSWORD',n,'psql','-X','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-U','dbcmp_owner','-d','dbcmp'],input=sql,env={**os.environ,'PGPASSWORD':h.WRITE})
        assert ports[0]!=ports[1]
        def conn(p,owner=False):return f'Host=127.0.0.1;Port={p};Database=dbcmp;Username={("dbcmp_owner" if owner else "dbcmp_reader")};Password={(h.WRITE if owner else h.READ)};SSL Mode=Disable;Timeout=5'
        def snap(node,database='dbcmp'):
            return json.loads(h.dbcmd('PostgreSql',node,"""SELECT jsonb_build_array(
(SELECT jsonb_agg(jsonb_build_array(c.relname,c.relowner,c.relacl,c.relfilenode,c.reltype,c.oid) ORDER BY c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public'),
(SELECT jsonb_agg(jsonb_build_array(c.relname,a.attnum,a.attname,a.atttypid,a.attnotnull,a.attacl,a.atthasmissing,a.attmissingval::text,a.attstattarget,a.attoptions) ORDER BY c.relname,a.attnum) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum>0 WHERE n.nspname='public'),
(SELECT jsonb_agg(jsonb_build_array(n.nspname,n.nspowner,n.nspacl) ORDER BY n.nspname) FROM pg_namespace n WHERE n.nspname='public'),
(SELECT jsonb_agg(jsonb_build_array(r.oid,r.rolname,r.rolsuper,r.rolcreaterole,r.rolcreatedb,r.rolreplication,r.rolbypassrls) ORDER BY r.oid) FROM pg_roles r),
(SELECT jsonb_agg(to_jsonb(t) ORDER BY id) FROM public.bg_review_case t),
(SELECT jsonb_agg(n ORDER BY n) FROM public.bg_review_keep),
(SELECT jsonb_agg(marker) FROM public.bg_review_marker));""",query=True,database=database))
        def default(node,database='dbcmp'):
            return h.dbcmd('PostgreSql',node,"SELECT COALESCE((SELECT pg_get_expr(adbin,adrelid) FROM pg_attrdef WHERE adrelid='public.bg_review_case'::regclass AND adnum=2),'ABSENT');",query=True,database=database)
        a,b=names
        left,right=snap(a),snap(b)
        h.check(default(a)=='7' and default(b)=='ABSENT' and left[4]==[{'id':1,'n':7},{'id':2,'n':7}] and right[4]==[{'id':1},{'id':2}],
            "native source history and target absence verified")
        p=out/(case+'.log')
        with tempfile.TemporaryDirectory(prefix='bg-default-normal-',dir=out) as work:
            port=h.freeport()
            app=root/'src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll'
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            # Existing local lab entry point and ordinary authenticated Web API.
            with open(p,'w+') as log:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=log,stderr=log)
                try:
                    url=f'http://127.0.0.1:{port}'
                    h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20)
                    api=h.Api(url)
                    try:
                        api.connect('PostgreSql',conn(ports[0]),conn(ports[1]))
                        def row():
                            api.compare('ddl')
                            code,page=api.req('ddl/page?filter=All&offset=0&limit=100&search=bg_review_case')
                            assert code==200
                            matches=[x['row'] for x in page['rows'] if x['row']['key']=={'kind':'Column','schema':'public','parent':'bg_review_case','name':'n'}]
                            assert len(matches)==1
                            return matches[0]
                        # Selected column exists only in source; normal product
                        # compare promotes it for typed manual preview.
                        api.compare('ddl')
                        code,page=api.req('ddl/page?filter=All&offset=0&limit=100&search=bg_review_case')
                        assert code==200
                        item,=[x['row'] for x in page['rows'] if x['row']['key']=={'kind':'Column','schema':'public','parent':'bg_review_case','name':'n'}]
                        h.check(item['selectable'] and item['differenceId'],"normal ADD preview selects exact independent missing column")
                        chosen=[item['differenceId']]
                        h.check(api.req('preview',{'mode':'ddl','selected':chosen,'includeDependencies':False,'allowDestructive':False})[0]==202,"normal preview accepted")
                        h.check(api.wait()['state']=='complete',"normal preview complete")
                        review=api.req('review')[1];code,plan=api.req('preview')
                        fixed='ALTER TABLE "public"."bg_review_case" ADD COLUMN "n" integer DEFAULT 7 NOT NULL;'
                        h.check(code==200 and plan['requested']==plan['included']==chosen and not plan['addedDependencies'] and
                                fixed in plan['script'] and not review.get('eligible'),"exact typed ADD manual SQL remains closed")
                        import re
                        reason=review.get('reason') or ''
                        digest=re.search(r'Read-only ADD DEFAULT catalog protection SHA-256: ([0-9a-f]{64})',reason)
                        if digest is None:print('Normal ADD manual protection unavailable',flush=True)
                        h.check(digest is not None,"actual normal ADD plan captured both complete read-only journals")
                        h.check(snap(a)==left and snap(b)==right and default(a)=='7' and default(b)=='ABSENT',"source and destination rows, history, catalog and ACL unchanged")
                    finally:api.close()
                finally:
                    proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
        results.append({'case':case,'exit':0,'checks':h.N,'webLogSha256':hashlib.sha256(p.read_bytes()).hexdigest()})
    finally:
        for n in names:h.cleanup_container(n)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        assert not h.cmd(['docker','ps','-a','--filter','label='+h.LABEL,'--format','{{.Names}}'])
        assert not h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}'])
after=inventory()
receipt={'sourceCommit':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip(),'src':subprocess.check_output(['git','rev-parse','HEAD:src'],cwd=root,text=True).strip(),'results':results,'inventoryUnchanged':before==after,'scope':'Read-only exact normal ADD DEFAULT plan in own new synthetic PostgreSQL labs; no Apply.'}
p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n')
print('Inventory unchanged:',before==after,'receipt SHA256:',hashlib.sha256(p.read_bytes()).hexdigest())
assert before==after and all(x['exit']==0 for x in results)
