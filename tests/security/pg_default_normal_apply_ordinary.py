"""Fresh labelled disposable pair; normal product SET and DROP DEFAULT apply."""
import os,sys,subprocess,secrets,hashlib,json,pathlib,shutil,tempfile,urllib.request
root=pathlib.Path(__file__).resolve().parents[2];lab=root.parent
selector='BLUEGATE_PG_DEFAULT_NORMAL_APPLY_ONLY'
os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')=='1' and {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}=={selector}
assert shutil.disk_usage(lab).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
assert next(int(x.split()[1]) for x in pathlib.Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
import run as h
def inventory():
    return {k: sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}
before=inventory();h.cmd(['docker','image','inspect',h.PG_IMAGE])
out=lab/'normal-apply-exact-selection-evidence'
out.mkdir(mode=0o700,exist_ok=False)
results=[]
for case in ('set','drop'):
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
ALTER TABLE public.bg_review_case ADD COLUMN n integer DEFAULT 1;
"""
            sql+=('ALTER TABLE public.bg_review_case ALTER COLUMN n DROP DEFAULT;\n' if case=='drop' and side=='source' else 'ALTER TABLE public.bg_review_case ALTER COLUMN n SET DEFAULT '+('7' if side=='source' else '5')+';\n')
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
(SELECT jsonb_agg(jsonb_build_array(id,n) ORDER BY id) FROM public.bg_review_case),
(SELECT jsonb_agg(n ORDER BY n) FROM public.bg_review_keep),
(SELECT jsonb_agg(marker) FROM public.bg_review_marker));""",query=True,database=database))
        def default(node,database='dbcmp'):
            return h.dbcmd('PostgreSql',node,"SELECT COALESCE((SELECT pg_get_expr(adbin,adrelid) FROM pg_attrdef WHERE adrelid='public.bg_review_case'::regclass AND adnum=2),'ABSENT');",query=True,database=database)
        a,b=names
        left,right=snap(a),snap(b)
        expect='7' if case=='set' else 'ABSENT'
        h.check(default(a)==expect and default(b)=='5' and left[4]==right[4]==[[1,1],[2,1]],"initial current DEFAULT and historical rows independently verified")
        h.assert_own(b);h.cmd(['docker','exec',b,'pg_dump','-U','postgres','-Fc','-f','/tmp/bg_default_backup.dump','dbcmp'])
        h.cmd(['docker','exec',b,'createdb','-U','postgres','bg_verify'])
        h.cmd(['docker','exec',b,'pg_restore','-U','postgres','-d','bg_verify','/tmp/bg_default_backup.dump'])
        backup=snap(b,'bg_verify')
        h.check(default(b,'bg_verify')=='5' and backup[4:]==right[4:],"restored disposable backup verified")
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
                        item=row()
                        h.check(item['state']=='Different' and item['selectable'] and item['differenceId'],"normal comparison identifies selected column")
                        chosen=[item['differenceId']]
                        # The normal UI defaults its dependency checkbox to unchecked.
                        # The operation is deliberately single and independent. Verify
                        # that a differently hashed dependency choice remains export-only.
                        wrong=api.review('ddl',chosen)
                        h.check(not wrong.get('eligible') and snap(a)==left and snap(b)==right,"non-qualified dependency selection safely remains manual")
                        h.check(api.req('preview',{'mode':'ddl','selected':chosen,'includeDependencies':False,'allowDestructive':False})[0]==202,"exact independent normal preview accepted")
                        h.check(api.wait()['state']=='complete',"exact independent preview complete")
                        review=api.req('review')[1];code,plan=api.req('preview')
                        fixed='ALTER TABLE "public"."bg_review_case" ALTER COLUMN "n" '+('SET DEFAULT 7;' if case=='set' else 'DROP DEFAULT;')
                        if not review.get('eligible'):
                            reason=review.get('reason') or 'no reason'
                            print('Ordinary review refused:',reason[:400],flush=True)
                            raise RuntimeError('normal review not eligible')
                        digest=review.get('ddl',{}).get('pgDefaultWriterProtectionSha256')
                        h.check(code==200 and plan['requested']==plan['included']==chosen and not plan['addedDependencies'] and
                                review['planHash']==plan['planSha256'] and review['ddl']['sql']==fixed and len(digest or '')==64 and
                                all(c in '0123456789abcdef' for c in digest) and snap(a)==left and snap(b)==right and default(b)=='5',
                                "exact reviewed SQL and writer protection bound before confirmation")
                        h.check(bool(review.get('destructive'))==(case=='drop'),"DROP future-insert warning requires additional confirmation")
                        api.apply(review,conn(ports[1],True),'committed')
                        api.assert_consumed(review,conn(ports[1],True))
                        h.check(row()['state']=='Equal' and default(a)==default(b)==expect,
                                "normal Apply committed and recompare equal")
                        h.check(snap(a)==left and snap(b)==right,"native row multiset, table identity, historical metadata, ACL and unrelated objects preserved")
                        after=snap(b)
                        h.assert_own(b)
                        witness=h.cmd(['docker','exec','-i','-e','PGPASSWORD',b,'psql','-X','-v','ON_ERROR_STOP=1','-Atq','-h','127.0.0.1','-U','dbcmp_owner','-d','dbcmp'],
                            input="BEGIN; INSERT INTO public.bg_review_case(id) VALUES(9) RETURNING COALESCE(n::text,'NULL'); ROLLBACK;",env={**os.environ,'PGPASSWORD':h.WRITE})
                        h.check(witness==('7' if case=='set' else 'NULL') and snap(b)==after,"future omitted insert semantics, rolled back")
                        h.check(snap(b,'bg_verify')==backup and default(b,'bg_verify')=='5',"restored backup untouched")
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
receipt={'sourceCommit':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip(),'src':subprocess.check_output(['git','rev-parse','HEAD:src'],cwd=root,text=True).strip(),'results':results,'inventoryUnchanged':before==after,'scope':'Ordinary bounded normal Web Apply in own new synthetic PostgreSQL labs; exact approval and independent verification.'}
p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n')
print('Inventory unchanged:',before==after,'receipt SHA256:',hashlib.sha256(p.read_bytes()).hexdigest())
assert before==after and all(x['exit']==0 for x in results)
