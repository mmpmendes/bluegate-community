#!/usr/bin/env python3
"""Normal Web generic typed compound table route; gate must be separately admitted."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import urllib.request
from table_compound_variable_writer_native import ProductTableLab, SQL_DRIVER_CASES, PG_DRIVER_CASES, sha
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_F1_TABLE_VARIABLE_WEB_ONLY'

def exact_build(root,src):
    def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
    assert re.fullmatch('[0-9a-f]{40}',src) and git('rev-parse','HEAD:src')==src and not git('status','--porcelain','--','src')
    app=root/'src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll'
    return git('rev-parse','HEAD'),app,{x.name:sha(x) for x in (app,*(app.parent/f'DbCompare.{name}.dll' for name in ('Core','SqlServer','PostgreSql')))}

def reviewed_identity(sql,engine,case,schema):
    s=re.sub(r'[\s\[\]"]+','',sql.lower());n=case.name
    if f'createtable{schema}.{n}(' not in s:return False
    if engine=='SqlServer':
        return f'id{case.typ}identity({case.start},{case.step})' in s and 'df_'+n in s and 'ck_'+n in s
    return all(x in s for x in (f'id{case.typ}generated{case.mode.replace(" ","").lower()}asidentity',f'sequencename{schema}.{n}_allocator',f'startwith{case.start}',f'incrementby{case.step}',f'minvalue{case.minimum}',f'maxvalue{case.maximum}',f'cache{case.cache}',('cycle' if case.cycle else 'nocycle'),'ck_'+n+'_n'))

def exercise(api,lab,case,mode,writer):
    h=lab.h;schema=lab.schema
    def page():
        status,body=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={case.name}');assert status==200 and body['total']==len(body['rows'])
        rows=[x['row'] for x in body['rows'] if x['row']['key']['kind']=='Table' and x['row']['key']['schema']==schema and x['row']['key']['name']==case.name];assert len(rows)==1
        return rows[0]
    api.compare('ddl');row=page();assert row['state']=='SourceOnly'
    if mode=='closed' and not row['selectable']:
        h.check(True,'unqualified source-only table cannot enter normal selectable Apply')
        return
    assert row['selectable']
    selected=[row['differenceId']];r=api.review('ddl',selected);code,plan=api.req('preview')
    h.check(code==200 and plan['requested']==plan['included']==selected and not plan['addedDependencies'] and len(plan['changes'])==1 and plan['planSha256']==r['planHash'] and sha_text(plan['script'])==plan['scriptSha256'],'review binds exact single table selection, hashes and dependencies')
    h.check(reviewed_identity(plan['script'],lab.engine,case,schema),'displayed SQL includes exact declared native identity settings')
    if mode=='closed':
        h.check(r['eligible'] is False,'unqualified normal generic Apply review remains closed')
        api.apply(r,writer,'export-only');return
    h.check(r['eligible'] and not r['destructive'] and reviewed_identity(r['ddl']['sql'],lab.engine,case,schema),'independently admitted exact non-destructive executable typed review')
    if lab.pg:
        # No generic unbound execution substitute; this is the normal actual
        # API review requiring explicit backup and maintenance acknowledgement.
        assert r['ddl']
    outcome=api.apply(r,writer,'committed')
    h.check(outcome.get('changes')==1,'one typed compound table committed')
    api.assert_consumed(r,writer);api.compare('ddl');h.check(page()['state']=='Equal','fresh normal comparison equal')

def sha_text(text):
    import hashlib
    return hashlib.sha256(text.encode()).hexdigest()

def one(h,engine,case,mode,root,app,out):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias'];lab=ProductTableLab(h,engine);src,dst=lab.names
    before=inventory(h);made=False;log=out/(case.name+'.log');n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.tx(src,lab.create(case),'COMMIT');h.check(lab.omitted(src,case)==[str(case.start),str(case.default)],'source live allocator advanced')
        source=lab.snapshot_exact(src,(case,));target=lab.snapshot_exact(dst);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst);restored=lab.snapshot_exact(backup)
        h.check(lab.marker(src)!=lab.marker(dst) and lab.marker(dst)==lab.marker(backup),'actual independent restored target baseline and distinct marker')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect(engine,h.connection(engine,sp,'dbcmp_reader',h.READ),h.connection(engine,tp,'dbcmp_reader',h.READ));exercise(api,lab,case,mode,h.connection(engine,tp,OWNER,h.WRITE))
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
        if mode=='closed':h.check(lab.snapshot_exact(dst)==target,'closed normal route left exact target unchanged')
        else:
            h.check(lab.declaration(src,case)==lab.declaration(dst,case) and lab.count(dst,case)==0 and lab.allocator(dst,case)==(str(case.start)+'|false' if lab.pg else 'NULL'),'actual product created exact empty native table with fresh initial allocator')
            state=lab.snapshot_exact(dst);h.check(state[0][1:3]==target[0][1:3] and state[1]==target[1],'target unrelated rights and marker/rows unchanged')
            h.check(lab.omitted(dst,case)==[str(case.start),str(case.default)],'new target first omitted ID and DEFAULT equal declaration')
        h.check(lab.snapshot_exact(src,(case,))==source and lab.snapshot_exact(backup)==restored,'source and actual independent restored baseline exact')
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact normal Web disposable lab inventory restored')
    return {'case':case.name,'checks':h.N-n0,'webLogSha256':sha(log)}

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=('SqlServer','PostgreSql'),required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated normal Web synthetic fixture selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    cases=tuple(c for c in (PG_DRIVER_CASES if a.engine=='PostgreSql' else SQL_DRIVER_CASES) if c.name in a.case);assert cases and len(cases)==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f1-variable-table-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for c in cases:results.append(one(h,a.engine,c,a.mode,root,frozen[1],out))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'engine':a.engine,'mode':a.mode,'build':frozen[2],'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
