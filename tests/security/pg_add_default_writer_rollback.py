"""Native rollback-only ADD DEFAULT writer qualification, own disposable pair."""
import os,sys,subprocess,secrets,hashlib,json,pathlib,shutil,tempfile,urllib.request
root=pathlib.Path(__file__).resolve().parents[2];lab=root.parent
selector='BLUEGATE_PG_ADD_DEFAULT_WRITER_ROLLBACK_ONLY'
if os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}!={selector}:
    raise SystemExit('Explicit dedicated ADD DEFAULT rollback-only selector and lab terms required.')
assert shutil.disk_usage(lab).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
assert next(int(x.split()[1]) for x in pathlib.Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
import run as h
def inventory():
    return {k: sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}
before=inventory();h.cmd(['docker','image','inspect',h.PG_IMAGE])
out=lab/'add-default-writer-web-contract-rollback-evidence'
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
        driver=root/'tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll'
        request={'source':conn(ports[0]),'target':conn(ports[1]),'owner':conn(ports[1],True),'nonce':nonce}
        r=subprocess.run([str(h.DOTNET),str(driver),'--add-default-writer-rollback-lab'],input=json.dumps(request)+'\n',text=True,capture_output=True,timeout=185)
        safe=(r.stdout+'\n'+r.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]')
        p=out/(case+'.log');p.write_text(safe)
        print(safe,flush=True)
        h.check(r.returncode==0 and len([s for s in r.stdout.splitlines() if s.startswith('PASS ADD DEFAULT:')])==5,"actual native rollback-only writer and captured journal checks")
        h.check(snap(a)==left and snap(b)==right and default(a)=='7' and default(b)=='ABSENT',"source and target rows, ACL, physical and historical catalog restored")
        results.append({'case':case,'exit':r.returncode,'checks':h.N,'driverChecks':5,'logSha256':hashlib.sha256(p.read_bytes()).hexdigest()})
    finally:
        for n in names:h.cleanup_container(n)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        assert not h.cmd(['docker','ps','-a','--filter','label='+h.LABEL,'--format','{{.Names}}'])
        assert not h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}'])
after=inventory()
receipt={'sourceCommit':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip(),'src':subprocess.check_output(['git','rev-parse','HEAD:src'],cwd=root,text=True).strip(),'results':results,'inventoryUnchanged':before==after,'scope':'Fixed native ADD DEFAULT writer rollback-only with actual captured journals and actual closed writer protection verifier and fresh ordinary owner catalog journal, no product Apply.'}
p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n')
print('Inventory unchanged:',before==after,'receipt SHA256:',hashlib.sha256(p.read_bytes()).hexdigest())
assert before==after and all(x['exit']==0 for x in results)
