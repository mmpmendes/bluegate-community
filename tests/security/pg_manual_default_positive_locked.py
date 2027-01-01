"""Fresh labelled disposable pair; read-only normal review + ordinary owner lock, no Apply."""
import os,sys,subprocess,secrets,hashlib,json,pathlib,shutil
root=pathlib.Path(__file__).resolve().parents[2];lab=root.parent
selector='BLUEGATE_PG_MANUAL_DEFAULT_POSITIVE_REVIEW_ONLY'
assert os.environ.get('BLUEGATE_PG_DEFAULT_WRITER_ROLLBACK_TRIAL')=='1' and os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')=='1' and {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}=={selector}
assert shutil.disk_usage(lab).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
assert next(int(x.split()[1]) for x in pathlib.Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
import run as h
def inventory():
    return {k: sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}
before=inventory();h.cmd(['docker','image','inspect',h.PG_IMAGE])
out=lab/'ordinary-writer-rollback-evidence'
out.mkdir(mode=0o700,exist_ok=False)
results=[]
for case in ('set','drop'):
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
        request={'source':conn(ports[0]),'target':conn(ports[1]),'nonce':nonce,'case':case,'TargetOwner':conn(ports[1],True)}
        driver=root/'tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll'
        r=subprocess.run([str(h.DOTNET),str(driver),'--manual-default-positive-review-lab'],input=json.dumps(request)+'\n',text=True,capture_output=True,timeout=180)
        safe=(r.stdout+'\n'+r.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]')
        path=out/(case+'.log');path.write_text(safe)
        print(case, 'exit',r.returncode, safe,flush=True)
        results.append({'case':case,'exit':r.returncode,'logSha256':hashlib.sha256(path.read_bytes()).hexdigest()})
    finally:
        for n in names:h.cleanup_container(n)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        assert not h.cmd(['docker','ps','-a','--filter','label='+h.LABEL,'--format','{{.Names}}'])
        assert not h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}'])
after=inventory()
receipt={'sourceCommit':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip(),'src':subprocess.check_output(['git','rev-parse','HEAD:src'],cwd=root,text=True).strip(),'results':results,'inventoryUnchanged':before==after,'scope':'New disposable lab initial setup only; ordinary reader; normal compare/export; lock held by actual ordinary owner; fixed native DDL always rolled back; no product Apply.'}
p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n')
print('Inventory unchanged:',before==after,'receipt SHA256:',hashlib.sha256(p.read_bytes()).hexdigest())
assert before==after and all(x['exit']==0 for x in results)
