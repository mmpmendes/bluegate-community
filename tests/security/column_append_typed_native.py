#!/usr/bin/env python3
"""Actual closed typed native ADD-column driver with independent fixture oracles."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

from column_family_native_reference import ColumnLab, SQL_CASES, PG_CASES, NEGATIVE
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, inventory

SELECTORS={'SqlServer':'BLUEGATE_SQL_APPEND_NULLABLE_NATIVE_ONLY','PostgreSql':'BLUEGATE_PG_COLUMN_APPEND_NATIVE_ONLY'}
DRIVERS={'SqlServer':'--append-nullable-native-lab','PostgreSql':'--nullable-append-native-lab'}

def seed(lab,positives,negative):
    src,dst=lab.names
    for c in positives:
        for node,source in ((src,True),(dst,False)):
            lab.tx(node,lab.create_case(c,source),'COMMIT');lab.insert_old(node,c,source)
        lab.tx(src,lab.witness_insert(c),'COMMIT')
    for name in negative:
        n=lab.qname(name)
        if name==NEGATIVE[0]:
            lab.tx(src,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_int int NULL, sentinel int NULL);'),'COMMIT')
            lab.tx(dst,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, sentinel int NULL);'),'COMMIT')
        elif name==NEGATIVE[1]:
            lab.tx(src,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_small smallint NULL, tail_int int NULL);'),'COMMIT')
            lab.tx(dst,lab.batch(f'CREATE TABLE {n}(id int NOT NULL);'),'COMMIT')
        else:
            lab.tx(src,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_int int NULL);'),'COMMIT')
            lab.tx(dst,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, retired int NULL); ALTER TABLE {n} DROP COLUMN retired;'),'COMMIT')

def run_batch(h,engine,positives,negative,root,driver,out,results,pg_pass):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=ColumnLab(h,engine);src,dst=lab.names;before=inventory(h);made=False
    names=tuple(c.name for c in positives)+tuple(negative)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,positives,negative)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.state_columns(backup,names);source=lab.state_columns(src,names)
        def logical_restored(name):
            if lab.pg and name==NEGATIVE[2]:
                return lab.ordinal(dst,name)==lab.ordinal(backup,name) and lab.high_water(dst,name)>lab.high_water(backup,name) and lab.all_rows(dst,name)==lab.all_rows(backup,name)
            return lab.catalog(dst,name)==lab.catalog(backup,name) and lab.all_rows(dst,name)==lab.all_rows(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(logical_restored(name) for name in names),'actual independent target restore logical visible order and data; distinct source marker')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            source_conn=h.connection(engine,sp,'dbcmp_reader',h.READ);target_conn=h.connection(engine,tp,'dbcmp_reader',h.READ);owner=h.connection(engine,tp,OWNER,h.WRITE)
            for name in (*(negative if not lab.pg else ()),*(c.name for c in positives)):
                n0=h.N;case=next((c for c in positives if c.name==name),None);is_negative=case is None
                initial=lab.state_columns(dst,names);unselected=lab.unrelated(dst,name,names)
                params={'source':source_conn,'target':target_conn,'table':name}
                if lab.pg:
                    params.update(restore=h.connection(engine,rp,'dbcmp_reader',h.READ),owner=owner,nonce=lab.nonce)
                else:
                    params.update(writer=owner,columns=[c.name for c in case.columns] if case else ['tail_int'],expectRejected=is_negative,sourceMarker=lab.markers[0],targetMarker=lab.markers[1])
                if case:
                    old=lab.old_rows(dst,case);physical=lab.physical(dst,name);ordinal=lab.ordinal(dst,name)
                result=subprocess.run([str(h.DOTNET),str(driver),DRIVERS[engine]],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(name+'-native-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                expected=pg_pass if lab.pg else (3 if is_negative else 6)
                h.check(result.returncode==0 and count==expected,name+' exact closed typed driver proof count')
                if is_negative:
                    h.check(lab.state_columns(dst,names)==initial,name+' product rejection preserves whole target raw state and data')
                else:
                    ords=lab.ordinal(dst,name);h.check(ords[:len(ordinal)]==ordinal and ords==lab.ordinal(src,name),name+' selected appended ordinals exact')
                    h.check(lab.catalog(dst,name)==lab.catalog(src,name),name+' independent native column attributes and old key/index declarations equal')
                    predicate=' OR '.join(f'{c.name} IS NOT NULL' for c in case.columns)
                    h.check(lab.admin(dst,f'SELECT COUNT(*) FROM {lab.qname(name)} WHERE {predicate};')=='0' and lab.old_rows(dst,case)==old and lab.physical(dst,name)==physical,name+' exact old values, live counter, table/index physical IDs, all new historical values NULL')
                    h.check(lab.unrelated(dst,name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],name+' unrelated native objects, ACL and sentinel unchanged')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,name+' source and physically independent restored backup exact')
                results.append({'case':name,'expectedRejected':is_negative,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=tuple(SELECTORS),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--pg-pass',type=int,help='Exact expected PG driver PASS line count from its frozen contract');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTORS[a.engine]} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed typed column driver selector required')
    if a.engine=='PostgreSql':assert a.pg_pass and 1<=a.pg_pass<=32
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,a.engine)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    eligible=PG_CASES[:1] if a.engine=='PostgreSql' else SQL_CASES
    positives=tuple(c for c in eligible if not a.case or c.name in a.case)
    # PG driver itself checks all three optional independent negative
    # scopes in the same frozen comparison, never separate mutations.
    negative=NEGATIVE if a.engine=='PostgreSql' else tuple(x for x in NEGATIVE if not a.case or x in a.case)
    assert positives or (negative and a.engine=='SqlServer')
    assert not a.case or len(positives)+(0 if a.engine=='PostgreSql' else len(negative))==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f1-column-typed-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        run_batch(h,a.engine,positives,negative,root,frozen[1],out,results,a.pg_pass)
    finally:
        receipt={'engine':a.engine,'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,a.engine)==frozen,'scope':'Closed native typed driver and independent restore only, not Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(positives)+(0 if a.engine=='PostgreSql' else len(negative)) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
