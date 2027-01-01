#!/usr/bin/env python3
"""Dedicated SQL Server ordered composite PK/FK proof on the actual Web Apply route.

Uses exact admitted product binaries, the test-only native rollback driver, a
separately restored physical dbcmp, and independent native FK ordinal oracles.
Only fresh labelled disposable SQL Server 2022 containers.
"""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import urllib.request

from schema_composition_variable_native import OWNER, inventory
from schema_variable_normal_apply import run_case
from schema_variable_normal_web import ProductLab, ROUTE, admit_candidate, sha

SELECTOR='BLUEGATE_SQL_COMPOSITE_SCHEMA_NORMAL_APPLY_ONLY'
POSITIVE=('bg_compose_c2',2,True)
NEGATIVE=('bg_compose_c4',2,True)

class CompositeLab(ProductLab):
    def rows(self,node,case,db='dbcmp'):
        if case not in (POSITIVE,NEGATIVE):return super().rows(node,case,db)
        s=case[0]
        return (self.admin(node,f'SELECT * FROM {s}.parent ORDER BY id,code;',db=db),
                self.admin(node,f'SELECT * FROM {s}.child ORDER BY id;',db=db))

def composite_sql(case,reversed_reference=False):
    assert case in (POSITIVE,NEGATIVE)
    s=case[0]
    local='prev_code,prev_id' if reversed_reference else 'prev_id,prev_code'
    ref='code,id' if reversed_reference else 'id,code'
    return f"""CREATE SCHEMA {s} AUTHORIZATION {OWNER};
GO
CREATE TABLE {s}.child(id int NOT NULL,prev_id int NULL,prev_code int NULL);
CREATE TABLE {s}.parent(id int NOT NULL,code int NOT NULL);
ALTER TABLE {s}.parent ADD CONSTRAINT pk_parent PRIMARY KEY NONCLUSTERED(id ASC,code DESC);
ALTER TABLE {s}.child ADD CONSTRAINT pk_child PRIMARY KEY NONCLUSTERED(id ASC);
CREATE NONCLUSTERED INDEX ix_child_prev ON {s}.child(prev_id ASC,prev_code DESC);
ALTER TABLE {s}.child WITH CHECK ADD CONSTRAINT fk_child_prev FOREIGN KEY({local}) REFERENCES {s}.parent({ref}) ON DELETE NO ACTION ON UPDATE NO ACTION;
GO
"""

def exact_fk_order(lab,node,case,reverse=False):
    s=case[0];assert case in (POSITIVE,NEGATIVE)
    expected=[('prev_code','code'),('prev_id','id')] if reverse else [('prev_id','id'),('prev_code','code')]
    raw=lab.admin(node,f"""SELECT fc.constraint_column_id,COL_NAME(fc.parent_object_id,fc.parent_column_id),
COL_NAME(fc.referenced_object_id,fc.referenced_column_id),i.name,fk.is_disabled,fk.is_not_trusted,
fk.delete_referential_action,fk.update_referential_action
FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=fk.object_id
JOIN sys.indexes i ON i.object_id=fk.referenced_object_id AND i.index_id=fk.key_index_id
WHERE fk.parent_object_id=OBJECT_ID(N'{s}.child') AND fk.referenced_object_id=OBJECT_ID(N'{s}.parent')
AND fk.name=N'fk_child_prev' ORDER BY fc.constraint_column_id;""")
    pairs=[x.split() for x in raw.splitlines() if x.strip()]
    if pairs != [[str(i+1),a,b,'pk_parent','0','0','0','0'] for i,(a,b) in enumerate(expected)]:return False
    keys=lab.admin(node,f"""SELECT ic.key_ordinal,c.name,ic.is_descending_key,i.is_primary_key,i.is_unique
FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE i.object_id=OBJECT_ID(N'{s}.parent') AND i.name=N'pk_parent' AND ic.key_ordinal>0 ORDER BY ic.key_ordinal;""")
    return [line.split() for line in keys.splitlines() if line.strip()]==[['1','id','0','1','1'],['2','code','1','1','1']]

def seed(lab,src):
    h=lab.h;s=POSITIVE[0]
    lab.tx(src,composite_sql(POSITIVE),'COMMIT')
    lab.login(src,f'INSERT {s}.parent VALUES(1,10),(1,20),(2,10); INSERT {s}.child VALUES(1,1,10),(2,1,20),(3,NULL,NULL);\nGO\n')
    h.check(exact_fk_order(lab,src,POSITIVE),'source native composite ordered PK/FK and direction exact')
    before=lab.snapshot(src,[POSITIVE])
    # SQL Server may reject reversed reference order itself. Do not pretend
    # that an impossible catalogue state is a product-level rejection.
    try:
        lab.tx(src,composite_sql(NEGATIVE,True),'COMMIT')
    except RuntimeError as exc:
        if not re.search(r'\b(?:1776|1750)\b',str(exc)) or not re.search(r'(primary|candidate keys|foreign key)',str(exc),re.I):raise
        h.check(lab.snapshot(src,[POSITIVE])==before,'native wrong reference order rejected; transaction changes absent')
        return False
    h.check(exact_fk_order(lab,src,NEGATIVE,True),'engine accepted genuine reversed native FK ordinal order')
    return True

def native_rollback(h,root,driver,sp,tp,bp,out):
    env={k:v for k,v in os.environ.items() if k!=SELECTOR}
    env['BLUEGATE_SQL_ORDINARY_SCHEMA_NATIVE_ONLY']='1'
    payload={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
             'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'restored':h.connection('SqlServer',bp,'dbcmp_reader',h.READ),
             'schema':POSITIVE[0],'owner':OWNER,'commit':False,'existingNamespace':False,'requireAdmitted':True}
    r=subprocess.run([str(h.DOTNET),str(driver),'--ordinary-schema-composition-native-lab'],env=env,input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
    log=(r.stdout+'\n'+r.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]')
    (out/'native-rollback.log').write_text(log);print(log,flush=True)
    h.check(r.returncode==0 and sum(x.startswith('PASS ') for x in log.splitlines())==7 and
        'Native ordinary SQL schema rollback terminal: rolled_back ordinary_schema_rollback_verified' in log,'real typed provider composite execution and rollback verified')

def wrong_order_web(api,lab,backup,db,backup_before):
    h=lab.h;src,dst=lab.names;schema=NEGATIVE[0]
    before=lab.snapshot(dst,[POSITIVE]);source=lab.snapshot(src,[POSITIVE,NEGATIVE])
    api.compare('ddl');code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={schema}')
    assert code==200
    root=next(x['row']['id'] for x in page['rows'] if x['row']['key']['kind']=='Schema' and x['row']['key']['schema']==schema)
    code,_=api.req(ROUTE+'preview',{'catalogId':root,'wholeSchema':True})
    h.check(code==409 or (code==202 and api.wait()['state']!='complete'),'real source reversed FK order rejected by closed normal Web group review')
    code,e=api.req(ROUTE+'preview')
    h.check(code in (404,409) or (code==200 and e.get('canApply') is False),'no applicable execution review on reversed FK order')
    h.check(lab.snapshot(dst,[POSITIVE])==before and lab.snapshot(src,[POSITIVE,NEGATIVE])==source and lab.snapshot(backup,db=db)==backup_before,'wrong-order review leaves source, target and restored backup exact')

def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable SQL composite schema selector required')
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args();root=a.candidate.resolve()
    head,app,binaries=admit_candidate(root,a.src)
    assert not subprocess.check_output(['git','-C',str(root),'status','--porcelain','--','tests/DbCompare.SqlServer.Tests'],text=True).strip()
    driver=root/'tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll'
    driver_hash=sha(driver)
    assert sha(driver.parent/'DbCompare.SqlServer.dll')==binaries['DbCompare.SqlServer.dll']
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='sql-composite-normal-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    lab=CompositeLab(h,'SqlServer');src,dst=lab.names;made=False;failure=None;wrong_native_accepted=None;web_log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        wrong_native_accepted=seed(lab,src);source_before=lab.snapshot(src,[POSITIVE]+([NEGATIVE] if wrong_native_accepted else []));target_before=lab.snapshot(dst)
        backup,db,backup_before=lab.backup(dst)
        with ExitStack() as stack:
            sp=stack.enter_context(h.relay_endpoint('SqlServer',src,h.NETS[0]));tp=stack.enter_context(h.relay_endpoint('SqlServer',dst,h.NETS[0]));bp=stack.enter_context(h.relay_endpoint('SqlServer',backup,h.NETS[0]))
            assert len({sp,tp,bp})==3 and db=='dbcmp'
            backup_conn=h.connection('SqlServer',bp,'dbcmp_reader',h.READ)
            native_rollback(h,root,driver,sp,tp,bp,out)
            h.check(lab.snapshot(dst)==target_before and lab.snapshot(src,[POSITIVE]+([NEGATIVE] if wrong_native_accepted else []))==source_before and lab.snapshot(backup,db=db)==backup_before,'actual rolled-back composite graph leaves all three native snapshots intact')
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with web_log.open('w') as stream:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect('SqlServer',h.connection('SqlServer',sp,'dbcmp_reader',h.READ),h.connection('SqlServer',tp,'dbcmp_reader',h.READ))
                        run_case(api,lab,POSITIVE,backup,db,backup_before,backup_conn,tp,False,False)
                        h.check(exact_fk_order(lab,dst,POSITIVE),'normal Web Apply preserves exact composite PK direction and FK column ordinals')
                        if wrong_native_accepted:wrong_order_web(api,lab,backup,db,backup_before)
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
        h.check(lab.snapshot(src,[POSITIVE]+([NEGATIVE] if wrong_native_accepted else []))==source_before and lab.snapshot(backup,db=db)==backup_before,'both source graphs and independent restore preserved')
    except Exception as e:
        failure=type(e).__name__+': '+str(e)[:500];print('Composite fixture failed:',failure.replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'),flush=True)
    finally:
        if web_log.exists():web_log.write_text(web_log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
    immutable=admit_candidate(root,a.src)==(head,app,binaries) and sha(driver)==driver_hash;unchanged=inventory(h)==before
    receipt={'candidateCommit':head,'src':a.src,'build':binaries,'driverSha256':driver_hash,'checks':h.N,'wrongOrderNativeAccepted':wrong_native_accepted,
             'passed':failure is None and immutable and unchanged,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,
             'scope':'Normal Web dedicated SQL composite PK/FK; independent native ordinal oracle and actual restored backup; direct typed rollback only.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True);assert receipt['passed']

if __name__=='__main__':main()
