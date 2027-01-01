"""Disposable PostgreSQL 17 test-only fixture. No Apply, accounts, or ACL changes."""
import hashlib
import json
import os
from pathlib import Path
import secrets
import re

ROOT=Path(__file__).resolve().parents[2]
SELECTOR='BLUEGATE_PG_GLOBAL_DEFAULT_READONLY_ONLY'
ADAPTER_SHA='17b69ab41c5abc29ba4e7edbb88c593c4fbf5e74da30afa432cf0c1bddde6d32'
DRIVER=ROOT/'tests/DbCompare.PostgreSql.Tests/bin/Debug/net10.0/DbCompare.PostgreSql.Tests.dll'
FIXTURE='''CREATE TABLE public.bg_projection_marker(marker text NOT NULL);
CREATE TABLE public.bg_projection(n integer DEFAULT 7,flag boolean DEFAULT false,opaque text DEFAULT upper('safe'::text),none integer);
CREATE TABLE public.bg_keep(n integer DEFAULT 19);
CREATE TABLE public.bg_date(day date DEFAULT make_date(2027,1,1));
CREATE TABLE public.bg_extra(n integer NOT NULL CHECK(n>=-10) CHECK(n<=30) CHECK(n<40));
CREATE INDEX bg_extra_idx ON public.bg_extra(n);
INSERT INTO public.bg_projection DEFAULT VALUES; INSERT INTO public.bg_keep DEFAULT VALUES;
INSERT INTO public.bg_date DEFAULT VALUES; INSERT INTO public.bg_extra VALUES (5);
'''
WITNESS="""SELECT jsonb_build_array(
 (SELECT jsonb_agg(jsonb_build_array(c.oid,c.relname,c.relowner,c.relacl,c.relfilenode) ORDER BY c.oid)
 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public'),
 (SELECT jsonb_agg(jsonb_build_array(d.oid,d.adrelid,d.adnum,d.adbin::text) ORDER BY d.oid)
 FROM pg_attrdef d JOIN pg_class c ON c.oid=d.adrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public'),
 (SELECT jsonb_agg(jsonb_build_array(n,flag,opaque,none)) FROM public.bg_projection),
 (SELECT jsonb_agg(n) FROM public.bg_keep),
 (SELECT jsonb_agg(day::text) FROM public.bg_date),
 (SELECT jsonb_agg(n) FROM public.bg_extra),
 (SELECT jsonb_agg(jsonb_build_array(c.oid,c.conrelid,c.contype,c.conbin::text) ORDER BY c.oid)
 FROM pg_constraint c JOIN pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='public'),
 (SELECT jsonb_agg(marker) FROM public.bg_projection_marker));"""


def admit(env):
    if env.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or env.get(SELECTOR)!='1':raise RuntimeError('dedicated selector and terms required')
    if {k for k,v in env.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}!={SELECTOR}:raise RuntimeError('mixed selectors forbidden')
    tmp=Path(env['DB_SECURITY_TMP']).resolve()
    if not tmp.is_dir() or tmp==ROOT or ROOT in tmp.parents or tmp.stat().st_dev==Path('/').stat().st_dev:raise RuntimeError('secondary temporary directory required')
    for path,minimum in ((tmp,100),(Path('/'),35)):
        fs=os.statvfs(path);available=fs.f_bavail*fs.f_frsize;used=(fs.f_blocks-fs.f_bfree)*fs.f_frsize
        if available<minimum*1024**3 or used/(used+available)>=.85:raise RuntimeError('disk admission failed')
    if next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))<8*1024**2:raise RuntimeError('memory admission failed')
    if hashlib.sha256((ROOT/'src/DbCompare.PostgreSql/PostgreSqlAdapter.cs').read_bytes()).hexdigest()!=ADAPTER_SHA:raise RuntimeError('adapter query source changed')
    if not DRIVER.is_file():raise RuntimeError('compile the test driver offline first')


def run(h):
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);names=[h.LAB+'-postgresql-'+s for s in ('src','dst')];made=False
    def sql(node,text,query=False):h.assert_own(node);return h.dbcmd('PostgreSql',node,text,query=query)
    def launch(side):
        name=h.LAB+'-postgresql-'+side;port=h.freeport()
        env={**os.environ,'POSTGRES_PASSWORD':h.PASSWORD}
        h.cmd(['docker','run','-d','--rm','--name',name,'--network',h.NETS[0],'--label',h.LABEL,'--memory','1g','--cpus','1',
               '-p',f'127.0.0.1:{port}:5432','-e','POSTGRES_PASSWORD','-e','POSTGRES_DB=dbcmp',h.PG_IMAGE],env=env)
        h.assert_own(name);h.waitfor(lambda:sql(name,'SELECT 1;',True));return name,port
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        src,sp=launch('src');dst,dp=launch('dst')
        if [src,dst]!=names or sp==dp:raise RuntimeError('invalid own lab identity')
        h.check(all(sql(n,'SHOW server_version_num;',True)=='170012' for n in names),'two fresh labelled PostgreSQL 17.12 endpoints')
        nonce=secrets.token_hex(24)
        for node,side in ((src,'source'),(dst,'target')):
            sql(node,FIXTURE+"INSERT INTO public.bg_projection_marker VALUES ('"+nonce+':'+side+"');")
        before=[sql(n,WITNESS,True) for n in names]
        h.check(all(before),'original fixture catalog and rows captured')
        def conn(port):return f'Host=127.0.0.1;Port={port};Database=dbcmp;Username=postgres;Password={h.PASSWORD};SSL Mode=Disable;Timeout=5'
        request=json.dumps({'source':conn(sp),'target':conn(dp),'nonce':nonce})+'\n'
        output=h.cmd([str(h.DOTNET),str(DRIVER),'--global-default-projection-native-lab'],input=request,timeout=150)
        expected=['PASS global native: same-row DEFAULT projections match normal catalog on both endpoints',
                  'PASS global native: opaque and unselected DEFAULTs retained',
                  'PASS global native: observations bind physical identity and catalog fingerprints',
                  'PASS global native: raw projection accessible while original relation lock held',
            'PASS global native: complete two raw DEFAULT projections match prior snapshot under original lock',
            'PASS global native: actual normal catalog query journal matches in independent read-only snapshot under original lock']
        for line in expected:h.check(line in output.splitlines(),line)
        lines=output.splitlines()
        h.check(lines[:-1]==expected and bool(re.fullmatch(r'DIAGNOSTIC deparsed=(completed|timeout|unavailable);global=(completed|timeout|unavailable);literal=(completed|timeout|unavailable);unlocked=completed',lines[-1])),'collector emits exactly the expected read-only diagnostics')
        print(lines[-1],flush=True)
        h.check(before==[sql(n,WITNESS,True) for n in names],'source, target and fixture objects unchanged by collector')
    finally:
        for n in names:h.cleanup_container(n)
        if made:
            if h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])!=h.LAB:raise RuntimeError('network label mismatch')
            h.cmd(['docker','network','rm',h.NETS[0]])
    h.check(not h.cmd(['docker','ps','-a','--filter','label='+h.LABEL,'--format','{{.Names}}']),'own labelled containers removed')
    h.check(not h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}']),'own labelled network removed')
    print(f'PostgreSQL global default projection read-only checks: {h.N}',flush=True)


def main():
    admit(os.environ)
    import run as harness
    run(harness)


if __name__=='__main__':main()
