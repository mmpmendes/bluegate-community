#!/usr/bin/env python3
"""Independent native driver qualification of variable ordinary SQL schema writer.
Not a normal Web Apply witness or gate admission. Only disposable labelled labs.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from schema_composition_variable_native import CASES, OWNER, TABLES, Lab, graph, inventory

SELECTOR='BLUEGATE_SQL_ORDINARY_SCHEMA_NATIVE_ONLY'


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()


def verify_candidate(path,expected):
    def git(*args):return subprocess.check_output(['git','-C',str(path),*args],text=True).strip()
    assert re.fullmatch('[0-9a-f]{40}',expected) and git('rev-parse','HEAD:src')==expected
    assert not git('status','--porcelain','--','src','tests/DbCompare.SqlServer.Tests')
    provider=path/'src/DbCompare.SqlServer/bin/Release/net10.0/DbCompare.SqlServer.dll'
    dll=path/'tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll'
    assert provider.is_file() and dll.is_file()
    # Verify copy used by the driver is exactly the separately built provider.
    copied=dll.parent/provider.name
    assert copied.is_file() and sha(copied)==sha(provider)
    return git('rev-parse','HEAD'),provider,dll,sha(provider),sha(dll)


def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Explicit dedicated disposable writer selector required')
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--schema',choices=[x[0] for x in CASES]);a=p.parse_args();root=a.candidate.resolve()
    head,provider,dll,provider_hash,dll_hash=verify_candidate(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before_inventory=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='schema-variable-writer-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    lab=Lab(h,'SqlServer');src,dst=lab.names;cases=tuple(x for x in CASES if a.schema is None or x[0]==a.schema)
    results=[];made=False;failure=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            # Fresh identities only; grant catalogue visibility and read access
            # before taking any observations; no runtime privilege adjustment.
            lab.admin(node,'GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;',False,'master')
            lab.admin(node,'GRANT SELECT,VIEW DEFINITION TO dbcmp_writer;',False)
        backup,backup_db,backup_before=lab.backup(dst)
        for case in cases:
            schema,n,chain=case;lab.tx(src,graph('SqlServer',case),'COMMIT')
            for i,t in enumerate(TABLES[:n]):
                values='(1,10),(2,20)' if chain and i==0 else '(1,10,1),(2,20,NULL)' if chain else '(1),(2)'
                lab.login(src,f'INSERT INTO {schema}.{t} VALUES {values};\nGO\n')
        source_before=lab.snapshot(src,cases);created=[]
        with h.relay_endpoint('SqlServer',src,h.NETS[0]) as sp,h.relay_endpoint('SqlServer',dst,h.NETS[0]) as tp:
            assert sp!=tp
            for case in cases:
                schema,n,chain=case;target_before=lab.snapshot(dst,created);assert not lab.raw(dst,schema).strip()
                payload={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'schema':schema,'owner':OWNER,'commit':True}
                result=subprocess.run([str(h.DOTNET),str(dll),'--ordinary-schema-composition-native-lab'],input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=(result.stdout+'\n'+result.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]');log=out/(schema+'.log');log.write_text(safe);print(safe,flush=True)
                checks=sum(x.startswith('PASS ') for x in safe.splitlines())
                assert result.returncode==0 and checks==7 and 'Native ordinary SQL schema rollback terminal: rolled_back ordinary_schema_rollback_verified' in safe and 'Native ordinary SQL schema commit terminal: committed ordinary_schema_commit_verified' in safe,'native typed rollback/commit driver not fully qualified'
                created.append(case);after=lab.snapshot(dst,created);idx=lab.scopes.index(schema)
                h.check(lab.logical(src,schema)==lab.logical(dst,schema),schema+' independent native normalized graph equals source')
                h.check(lab.rows(dst,case)==('',)*n,schema+' empty target tables; no source data copied')
                h.check(after[0][:idx]+after[0][idx+1:]==target_before[0][:idx]+target_before[0][idx+1:] and after[1:3]==target_before[1:3] and after[3][:-1]==target_before[3],schema+' unrelated raw objects/ACL/roles/rows unchanged')
                h.check(lab.snapshot(src,cases)==source_before,schema+' source exact native snapshot preserved')
                h.check(lab.snapshot(backup,db=backup_db)==backup_before,schema+' actual restored backup raw snapshot preserved')
                results.append({'schema':schema,'driverChecks':checks,'independentChecks':5,'driverLogSha256':sha(log),'state':'passed'})
    except Exception as e:
        failure=str(e).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]')[:500] or type(e).__name__;print('Native driver qualification failed:',failure,flush=True)
    finally:
        for node in lab.names:h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
    immutable=verify_candidate(root,a.src)==(head,provider,dll,provider_hash,dll_hash);unchanged=inventory(h)==before_inventory
    receipt={'candidateCommit':head,'src':a.src,'providerSha256':provider_hash,'driverSha256':dll_hash,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,'results':results,'failure':failure,'scope':'Native typed SQL ordinary schema writer, not normal Web Apply; independent restored target backup oracle.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True)
    assert unchanged and immutable and failure is None and len(results)==len(cases)

if __name__=='__main__':main()
