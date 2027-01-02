#!/usr/bin/env python3
"""Qualification of the frozen closed SQL typed widening writer.
Uses only the owned ColumnLab fixture and an independent restored target.
No Web admission, source changes, production endpoints or no-rewrite claim.
"""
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
from column_widen_native_reference import WidenLab, SQL_CASES, SQL_EXTRA_INTEGER_CASES, canonical_rows, digest
from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import exact_candidate, sha

SELECTOR='BLUEGATE_SQL_NATIVE_WIDENING_ONLY'
CASES=SQL_CASES[:5]
DRIVER='--native-widening-lab'

def physical(lab,node,c):
    name=lab.qname(c.name)
    return lab.physical_parts(node,c),lab.admin(node,f"""SELECT p.index_id,p.partition_number,p.partition_id,p.hobt_id,a.allocation_unit_id,a.type
FROM sys.partitions p JOIN sys.allocation_units a ON a.container_id=p.hobt_id
WHERE p.object_id=OBJECT_ID(N'{name}') AND a.type=1 ORDER BY p.index_id,p.partition_number,a.allocation_unit_id;""")

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--candidate',type=Path,required=True)
    parser.add_argument('--src',required=True)
    parser.add_argument('--case',action='append')
    parser.add_argument('--scope',choices=('first','extra-integer'),default='first')
    args=parser.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated disposable SQL typed widening selector required')
    eligible=SQL_EXTRA_INTEGER_CASES if args.scope=='extra-integer' else CASES
    cases=tuple(c for c in eligible if not args.case or c.name in args.case)
    assert cases and (not args.case or len(cases)==len(args.case))
    root=args.candidate.resolve();frozen=exact_candidate(root,args.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-widen-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    results=[];failures=[];h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=WidenLab(h,'SqlServer',include_sql_extra_integer=args.scope=='extra-integer');src,dst=lab.names;made=False;names=tuple(c.name for c in cases)
    counts={}
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_widen(c,source),'COMMIT')
                statement,count=lab.seed_rows(c,source);lab.tx(node,statement,'COMMIT')
                if not source:counts[c.name]=count
        backup,db,_=lab.backup(dst)
        assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.state_columns(backup,names);source_state=lab.state_columns(src,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(
            lab.catalog(dst,name)==lab.catalog(backup,name) and lab.all_rows(dst,name)==lab.all_rows(backup,name) for name in names),
            'physically independent actual restored target equals original logical declarations and data')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup))
            assert len({sp,tp,rp})==3
            for c in cases:
                n0=h.N;count=counts[c.name];initial=lab.state_columns(dst,names);unselected=lab.unrelated(dst,c.name,names)
                physical_before=physical(lab,dst,c)
                extra_storage=lab.sql_integer_storage(dst,c) if c in SQL_EXTRA_INTEGER_CASES else None
                if extra_storage is not None:lab.sql_integer_storage(src,c);lab.sql_integer_storage(backup,c)
                old=canonical_rows(lab.admin(dst,lab.raw_projection(c,False)),False,count)
                h.check(old==lab.witness(dst,c,False,count,roundtrip=True),c.name+' exact native old-to-new-to-old representability')
                expected=lab.witness(dst,c,True,count)
                h.check(len(set(expected))<len(expected) and (not c.nullable or 'N' in expected),c.name+' complete duplicate/NULL target typed witness')
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),
                    'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),
                    'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],
                    'rewriteConfirmed':c.family=='integer','matrixScope':args.scope}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',
                    cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                passed=sum(x.startswith('PASS ') for x in safe.splitlines())
                if result.returncode or passed!=6:
                    unchanged=lab.state_columns(dst,names)==initial
                    failures.append({'case':c.name,'driverExitCode':result.returncode,'driverPassLines':passed,
                        'driverOutputEmpty':not safe.strip(),'driverLogSha256':sha(log),'targetRawUnchanged':unchanged,
                        'selectedPhysicalUnchanged':physical(lab,dst,c)==physical_before,'sourceUnchanged':lab.state_columns(src,names)==source_state,
                        'restoreUnchanged':lab.state_columns(backup,names)==restored})
                    print('Native typed widening diagnostic:',failures[-1],flush=True)
                    h.check(unchanged,c.name+' failed closed trial preserved all target data/metadata')
                    raise AssertionError(c.name+' actual typed writer qualification failed (see redacted log)')
                h.check(passed==6,c.name+' exact typed driver rollback/review/commit/readback count')
                h.check(lab.witness(dst,c,True,count)==expected and lab.catalog(dst,c.name)==lab.catalog(src,c.name),
                    c.name+' exact native declaration and complete historical values')
                h.check(physical(lab,dst,c)==physical_before,c.name+' precise selected object creation/partition/hobt/allocation identifiers preserved; no no-rewrite claim')
                if extra_storage is not None:
                    h.check(lab.sql_integer_storage(dst,c)==extra_storage,c.name+' all native allocation unit identities and empty statistics retained')
                probe=lab.batch(f'INSERT INTO {lab.qname(c.name)}(payload) VALUES ({c.new_value});')
                actual_probe=lab.tx(dst,probe+lab.batch(lab.query_rows(c,True)),'ROLLBACK')
                h.check(canonical_rows(actual_probe,False,count+1)==tuple(sorted(expected+lab.witness(src,c,True,1))) and
                        lab.witness(dst,c,True,count)==expected,c.name+' actual wider value probe equals source reference and independently rolls back')
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and
                        lab.marker(dst)==initial[0][1],c.name+' unrelated native objects, data, ACL and markers exact')
                h.check(lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored,
                        c.name+' source and independent restored target unchanged')
                results.append({'case':c.name,'driverPassLines':passed,'harnessChecks':h.N-n0,'driverLogSha256':sha(log),
                    'oldValuesSha256':digest(expected),'physicalIdentitiesRetained':True,'noRewriteProven':False,
                    **({'allocationInventorySha256':digest(extra_storage),'statisticsCount':0} if extra_storage is not None else {})})
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'engine':'SqlServer','candidateCommit':frozen[0],'src':args.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                'fixtureSha256':sha(Path(__file__)),'matrixScope':args.scope,'matrixCases':[c.name for c in cases],'results':results,'failures':failures,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,
                'sourceAndBuildUnchanged':exact_candidate(root,args.src,'SqlServer')==frozen,
                'scope':'Closed typed native SQL widening only; actual ordinary physical identity and value evidence, not proof of no rewrite or Web admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and not failures and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
