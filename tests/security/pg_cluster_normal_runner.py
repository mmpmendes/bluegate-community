"""Run the normal PostgreSQL cluster fixture only through an admitted typed API.

The final dedicated wire adapter invokes `run_normal(protocol_type)`. There
is deliberately no standalone fallback or generic Apply route in this file.
"""
import hashlib
import json
import os
import pathlib
import secrets
import shutil
import subprocess
import tempfile
import urllib.request

from pg_cluster_normal_fixture import CASES, inventory, pair
from pg_cluster_normal_workflow import run_case

SELECTOR='BLUEGATE_PG_CLUSTER_NORMAL_APPLY_ONLY'
PHYSICAL_SELECTOR='BLUEGATE_PG_CLUSTER_NORMAL_PHYSICAL_APPLY_ONLY'
LOGICAL_SELECTOR='BLUEGATE_PG_CLUSTER_NORMAL_LOGICAL_APPLY_ONLY'
ROOT=pathlib.Path(__file__).resolve().parents[2]


def preflight(existing_only=False,missing_only=False):
    assert not (existing_only and missing_only)
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or active!={PHYSICAL_SELECTOR if existing_only else LOGICAL_SELECTOR if missing_only else SELECTOR} or os.environ.get('BLUEGATE_DML_IDENTITY_ENGINE'):
        raise SystemExit('Only the explicitly selected disposable PostgreSQL normal cluster acceptance is allowed')
    assert shutil.disk_usage(ROOT.parent).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in pathlib.Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2


def run_normal(protocol_type,existing_only=False,missing_only=False):
    preflight(existing_only,missing_only)
    expected_count=2 if existing_only or missing_only else 4
    import run as h
    def git(*args):return subprocess.check_output(['git',*args],cwd=ROOT,text=True).strip()
    def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
    app=ROOT/'src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll'
    assert h.APP==app.resolve() and app.is_file() and h.DOTNET.is_file(),'exact local Release build and SDK required'
    assert not git('status','--porcelain','--','src'),'committed exact product source tree required'
    commit,product=git('rev-parse','HEAD'),git('rev-parse','HEAD:src')
    assembly=sha(app)
    assert not h.cmd(['docker','ps','-q']),'no concurrent Docker workloads during isolated fixture'
    before=inventory(h); h.cmd(['docker','image','inspect',h.PG_IMAGE])
    out=pathlib.Path(tempfile.mkdtemp(prefix='pg-cluster-normal-evidence.',dir=ROOT.parent));print('Evidence:',out,flush=True)
    results=[]
    try:
        with tempfile.TemporaryDirectory(prefix='cluster-web-',dir=out) as work:
            port=h.freeport(); url=f'http://127.0.0.1:{port}'
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            logfile=out/'web.log'
            with logfile.open('w+') as log:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=ROOT/'src/DbCompare.Web',env=env,stdout=log,stderr=log)
                try:
                    h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20)
                    # Refuse CLOSED/missing or mismatched capability before creating any lab.
                    pre=h.Api(url)
                    try:protocol_type(pre).require_admitted()
                    finally:pre.close()
                    for case in CASES:
                        for existing in ((True,) if existing_only else (False,) if missing_only else (False,True)):
                            h.N=0;h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
                            api=h.Api(url)
                            try:
                                with pair(h,case,existing) as lab:run_case(lab,protocol_type(api))
                            finally:api.close()
                            results.append({'key':case[3],'existing':existing,'checks':h.N,'exit':0})
                finally:
                    proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
    finally:
        unchanged=inventory(h)==before
        exact=sha(app)==assembly and git('rev-parse','HEAD')==commit and git('rev-parse','HEAD:src')==product and not git('status','--porcelain','--','src')
        receipt={'sourceCommit':commit,'src':product,'assemblySha256':assembly,'results':results,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':exact,
                 'passed':len(results)==expected_count and unchanged and exact,'existingKeysOnly':existing_only,'missingKeysOnly':missing_only,'scope':'Exact normal Web typed native PostgreSQL clustering path, independent disposed labs/restored backups; no generic Apply or native SQL dispatch by fixture.'}
        p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n')
        print('Inventory unchanged:',unchanged,'receipt SHA256:',sha(p),flush=True)
        assert unchanged and exact,'fixture product tree/build/inventory changed'
    assert len(results)==expected_count and all(x['exit']==0 for x in results)
