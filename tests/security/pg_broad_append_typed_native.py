#!/usr/bin/env python3
"""Frozen broad PG nullable append driver, independent native rows/TOAST oracle."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

from column_family_native_reference import ColumnLab, PG_CASES
from column_append_typed_native import seed
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_PG_BROAD_APPEND_NATIVE_ONLY'
DRIVER='--broad-append-native-lab'
EXPECTED_COMMIT='9887a1c9fbaf1ac2401f8884165617ef6580bc1a'
EXPECTED_SRC='56e0c5966d3aa0ea7295f0515dad448cad1885f4'
EXPECTED_PASSES=9
CASE='bg_col_append_other'

def toast(lab,node,name):
    table=lab.qname(name)
    return json.loads(lab.admin(node,f"""
SELECT jsonb_build_object('main',m.oid::bigint,'mainFile',m.relfilenode::bigint,'rowType',m.reltype::bigint,
 'toast',m.reltoastrelid::bigint,'toastFile',t.relfilenode::bigint,'toastOwner',pg_get_userbyid(t.relowner),'mainOwner',pg_get_userbyid(m.relowner),
 'toastKind',t.relkind,'index',x.oid::bigint,'indexFile',x.relfilenode::bigint,'indexValid',i.indisvalid AND i.indisready AND i.indislive AND i.indisunique,
 'indexKeys',i.indkey::text,
 'indexCount',(SELECT count(*) FROM pg_index z WHERE z.indrelid=t.oid),
 'nativeDependencies',COALESCE((SELECT jsonb_agg(jsonb_build_array(d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype)
   ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype) FROM pg_depend d WHERE (d.classid='pg_class'::regclass AND d.objid IN(t.oid,x.oid))
   OR (d.refclassid='pg_class'::regclass AND d.refobjid IN(t.oid,x.oid))),'[]'::jsonb),
 'ownerEdge',(SELECT count(*) FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=t.oid AND d.objsubid=0 AND
 d.refclassid='pg_class'::regclass AND d.refobjid=m.oid AND d.refobjsubid=0 AND d.deptype='i'),
 'nativeToastFields',COALESCE((SELECT jsonb_agg(jsonb_build_array(a.attnum,a.attname,a.atttypid::bigint,a.attnotnull) ORDER BY a.attnum)
 FROM pg_attribute a WHERE a.attrelid=t.oid AND a.attnum>0),'[]'::jsonb))
FROM pg_class m LEFT JOIN pg_class t ON t.oid=m.reltoastrelid
LEFT JOIN pg_index i ON i.indrelid=t.oid LEFT JOIN pg_class x ON x.oid=i.indexrelid WHERE m.oid='{table}'::regclass;
"""))
def ordinary_toast(t):
    return (t['toast']>0 and t['toastFile']>0 and t['index']>0 and t['indexFile']>0 and t['toast']!=t['index'] and
            t['toastKind']=='t' and t['mainOwner']==t['toastOwner']==OWNER and t['indexValid'] is True and t['indexKeys']=='1 2' and
            t['indexCount']==1 and t['ownerEdge']==1 and [(a[0],a[1],a[2]) for a in t['nativeToastFields']]==[(1,'chunk_id',26),(2,'chunk_seq',23),(3,'chunk_data',17)])
def no_toast(t):
    return t['toast']==0 and t['index'] is None and t['ownerEdge']==0 and t['nativeDependencies']==[]
def stable_main(a,b):
    return all(a[k]==b[k] for k in ('main','mainFile','rowType','mainOwner'))

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated broad native column selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,EXPECTED_SRC,'PostgreSql');assert frozen[0]==EXPECTED_COMMIT
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f1-pg-broad-append-native-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=ColumnLab(h,'PostgreSql');src,dst=lab.names;made=False;results=[]
    case=next(c for c in PG_CASES if c.name==CASE);sentinel=next(c for c in PG_CASES if c.name=='bg_col_append_ints');names=(case.name,sentinel.name)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,(case,sentinel),())
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        srcBefore=lab.state_columns(src,names);backupBefore=lab.state_columns(backup,names);initial=lab.state_columns(dst,names)
        srcToast=toast(lab,src,CASE);oldToast=toast(lab,dst,CASE);restoredToast=toast(lab,backup,CASE)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and
                all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restore matches old declaration and rows')
        h.check(ordinary_toast(srcToast) and no_toast(oldToast) and no_toast(restoredToast),'native source has owned TOAST/index; destination and actual restore have none')
        old=lab.old_rows(dst,case);ordinal=lab.ordinal(dst,CASE);physical=lab.physical(dst,CASE);unselected=lab.unrelated(dst,CASE,names)
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                    'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':CASE}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=420)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(CASE+'-native-driver.log');log.write_text(safe);print(safe,flush=True)
        count=sum(x.startswith('PASS ') for x in safe.splitlines())
        h.check(result.returncode==0 and count==EXPECTED_PASSES,'exact closed broad driver proof count')
        afterToast=toast(lab,dst,CASE)
        h.check(ordinary_toast(afterToast) and stable_main(oldToast,afterToast) and lab.physical(dst,CASE)==physical,'new physical TOAST/index plus native internal dependency; main relation and row type retained')
        h.check(lab.ordinal(dst,CASE)[:len(ordinal)]==ordinal and lab.ordinal(dst,CASE)==lab.ordinal(src,CASE),'all ten ordered appended columns match source')
        h.check(lab.catalog(dst,CASE)==lab.catalog(src,CASE),'independently deparsed exact native type/collation/nullability')
        predicate=' OR '.join(c.name+' IS NOT NULL' for c in case.columns)
        h.check(lab.admin(dst,f'SELECT COUNT(*) FROM {lab.qname(CASE)} WHERE {predicate};')=='0' and lab.old_rows(dst,case)==old,'all existing values unchanged and all appended historical values NULL')
        reference=lab.login(src,lab.witness_query(case));observed=lab.tx(dst,lab.witness_insert(case)+lab.witness_query(case),'ROLLBACK')
        h.check(observed==reference and lab.old_rows(dst,case)==old,'independent native value extrema/Unicode/bytes/temporal/numeric/uuid/bool roundtrip; rollback exact')
        h.check(lab.unrelated(dst,CASE,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'unselected catalog/rows, ACL and marker unchanged')
        h.check(lab.state_columns(src,names)==srcBefore and toast(lab,src,CASE)==srcToast and lab.state_columns(backup,names)==backupBefore and toast(lab,backup,CASE)==restoredToast,
                'source and actual independent restored backup exact, including native TOAST')
        (out/'native-toast.json').write_text(json.dumps({'source':srcToast,'targetBefore':oldToast,'targetAfter':afterToast,'restore':restoredToast},indent=2)+'\n')
        results.append({'case':CASE,'driverPassLines':count,'driverLogSha256':sha(log),'toastSha256':sha(out/'native-toast.json')})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')
        receipt={'candidateCommit':frozen[0],'src':EXPECTED_SRC,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,
                 'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,EXPECTED_SRC,'PostgreSql')==frozen,
                 'scope':'Closed broad native append and independently restored backup, no Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==1 and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
