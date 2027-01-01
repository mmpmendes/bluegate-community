#!/usr/bin/env python3
"""Independent wrapper of exact closed PG numeric and temporal widening driver.
Separate from native SQL/DDL reference; never a public Web Apply."""
import argparse
from contextlib import ExitStack
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile

from column_widen_native_reference import WidenLab, PG_CASES, digest
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, ROOT, inventory

SELECTOR='BLUEGATE_PG_SCALAR_WIDEN_NATIVE_ONLY'
DRIVER='--scalar-widen-native-lab'
ELIGIBLE=('bg_col_widen_numeric','bg_col_widen_numeric_neg','bg_col_widen_numeric_pos',
          'bg_col_widen_time','bg_col_widen_timestamp','bg_col_widen_timestamptz')

def run(h,cases,root,driver,out,results):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=WidenLab(h,'PostgreSql');src,dst=lab.names;before=inventory(h);made=False
    names=tuple(c.name for c in cases);counts={}
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_widen(c,source),'COMMIT');sql,count=lab.seed_rows(c,source);lab.tx(node,sql,'COMMIT')
                if not source:counts[c.name]=count
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.state_columns(backup,names);source_state=lab.state_columns(src,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and
                all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
                'actual independently restored target declarations and exact data; distinct source marker')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                start=h.N;count=counts[c.name]
                initial=lab.state_columns(dst,names);unselected=lab.unrelated(dst,c.name,names)
                expected=lab.witness(dst,c,True,count);old=lab.physical_parts(dst,c);ordinal=lab.ordinal(dst,c.name)
                params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),
                        'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                        'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),
                        'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':c.name}
                result=subprocess.run([str(h.DOTNET),str(driver),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=330)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-typed-driver.log');log.write_text(safe);print(safe,flush=True)
                checks=sum(x.startswith('PASS ') for x in safe.splitlines())
                h.check(result.returncode==0 and checks==8,c.name+' exact closed typed driver eight checks')
                h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.ordinal(dst,c.name)==ordinal and
                        lab.witness(dst,c,True,count)==expected,c.name+' independent exact native desired declaration, original full tuple values and ordinal')
                physical=lab.physical_parts(dst,c)
                h.check(physical[0]==old[0] and (physical[1]!=old[1])==(c.family=='numeric'),
                        c.name+' independent actual relation identity preserved, heap file observation matches recorte')
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],
                        c.name+' unrelated native objects, data, ACL and sentinel unchanged')
                h.check(lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored,
                        c.name+' source and physically independent restored backup exact')
                results.append({'case':c.name,'driverPassLines':checks,'harnessChecks':h.N-start,
                                'driverLogSha256':sha(log),'valueWitnessSha256':digest(expected),'storageIdentifierChanged':physical[1]!=old[1]})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',choices=ELIGIBLE,action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed typed PG widening driver selector required')
    root=a.candidate.resolve();assert root==ROOT;frozen=exact_candidate(root,a.src,'PostgreSql')
    cases=tuple(c for c in PG_CASES if c.name in ELIGIBLE and (not a.case or c.name in a.case));assert cases and (not a.case or len(cases)==len(a.case))
    assert not subprocess.check_output(['git','-C',str(root),'status','--porcelain','--','tests/security/pg_scalar_widen_family_typed_native.py','tests/security/column_widen_native_reference.py'],text=True).strip()
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-scalar-widen-family-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:run(h,cases,root,frozen[1],out,results)
    finally:
        clean=inventory(h)==before
        unchanged=exact_candidate(root,a.src,'PostgreSql')==frozen
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                 'fixtureSha256':sha(Path(__file__)),'referenceManifestSha256':sha(Path(__file__).with_name('column_widen_native_reference.py')),
                 'results':results,'harnessChecks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':unchanged,
                 'passed':len(results)==len(cases) and clean and unchanged,'scope':'actual closed typed native writer and independent restore, not normal Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['passed']
if __name__=='__main__':main()
