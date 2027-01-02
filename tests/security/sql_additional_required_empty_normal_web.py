#!/usr/bin/env python3
"""Closed-only ordinary Web negative matrix for additional required empty suffix. No gate/route or admission proof."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from column_direct_null_normal_web import sql_diagnostic_digest
from sql_additional_required_empty_native import RequiredLab,CASES
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_ADDITIONAL_REQUIRED_EMPTY_WEB_ONLY'
DRAFT='Catalog-verified SQL Server additional native required append on empty table (application-only review)'

def expected_artifact(c):
    sql=f'ALTER TABLE [dbo].[{c.name}] ADD '+', '.join(f'[{name}] {typ} NOT NULL' for name,typ,_ in c.columns)+';'
    return ("-- Application-only additional native required empty append review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\n"
            "THROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+sql+"\n")

def closed_review(api,h,c,selected,writer):
    status,result,p,r=preview(api,selected)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'complete exact additional required application-only preview')
    h.check(set(p['requested'])==set(p['included'])==set(selected) and len(p['requested'])==len(p['included'])==len(selected)==len(p['changes']) and
        not p['addedDependencies'] and p['dependenciesAllowed'] is False and p['destructiveAllowed'] is False and p['planSha256']==r['planHash'] and
        hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'] and all(x['selectionGranularity']==DRAFT for x in p['changes']),'bound exact selected group, request hashes and closed extra required scope')
    h.check(p['script'].strip()==expected_artifact(c).strip(),'guarded exact typed extra required NOT NULL DDL, no DEFAULT or generic manual execution')
    h.check(r['eligible'] is False and r.get('ddl') is None,'closed additional required draft has no writer spec')
    code,err=api.req('apply',body(r,writer))
    h.check(code==409 and err.get('code')=='approval_invalid','normal Apply refused before dispatch despite exact draft')
    h.check(api.req('status')[1].get('applyOutcome') is None,'no terminal writer dispatch')


def exercise(api,lab,cases,names,writer,source,restored,backup,results,failures):
    h=lab.h;src,dst=lab.names
    for c in cases:
        name=c.name;start=h.N;initial=lab.state_columns(dst,names)
        alloc={n:lab.allocation(dst,n) for n in names};stage='compare'
        try:
            api.compare('ddl')
            rr=selected_rows(api,lab,name,[n for n,_,_ in c.columns])
            assert all(x['state']=='SourceOnly' for x in rr.values())
            selected=[rr[n]['differenceId'] or rr[n]['id'] for n,_,_ in reversed(c.columns)]
            stage='closed review'
            if len(selected)>1:
                refused(api,h,selected[:-1],writer,name+' partial/skipped')
                refused(api,h,selected[-1:],writer,name+' singleton')
            closed_review(api,h,c,selected,writer)
            h.check(lab.state_columns(dst,names)==initial and all(lab.allocation(dst,n)==a for n,a in alloc.items()),'closed scope whole target graph/data/ACL/allocations unchanged')
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'source and independent restored baseline unchanged')
            results.append({'case':name,'state':'closed','checks':h.N-start,'targetBeforeSha256':sql_diagnostic_digest(initial),'targetAfterSha256':sql_diagnostic_digest(lab.state_columns(dst,names))})
        except Exception as exc:
            failures.append({'case':name,'stage':stage,'errorType':type(exc).__name__})
            raise

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed',),required=True);p.add_argument('--candidate',type=Path,required=True)
    p.add_argument('--src',required=True);p.add_argument('--case',choices=tuple(c.name for c in CASES),action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable required empty normal Web selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    names=tuple(c.name for c in cases);root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-required-empty-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=RequiredLab(h);src,dst=lab.names;made=False;results=[];failures=[];log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independently restored baseline with exact initial native catalog and binary rows')
        h.check(all(lab.no_defaults(src,c.name) and lab.no_defaults(dst,c.name) and len(lab.all_rows(src,c.name))==1 and len(lab.all_rows(dst,c.name))==int(c.negative=='nonempty') for c in cases),'actual independent native source data, intended initial zero/nonzero target, no DEFAULT')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            sc=h.connection('SqlServer',sp,'dbcmp_reader',h.READ);tc=h.connection('SqlServer',tp,'dbcmp_reader',h.READ);writer=h.connection('SqlServer',tp,OWNER,h.WRITE)
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect('SqlServer',sc,tc);exercise(api,lab,cases,names,writer,source,restored,backup,results,failures)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'mode':a.mode,'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'requestedCases':names,
                     'results':results,'failures':failures,'checks':h.N,'completedMatrix':len(results)==len(cases) and not failures,
                     'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,
                     'scope':'Closed-only ordinary Web refusal; no native/Web admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedMatrix'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
