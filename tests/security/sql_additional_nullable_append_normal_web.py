#!/usr/bin/env python3
"""SQL additional nullable append normal Web Apply, exact native witnesses."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows,exact_review,observe_post
from column_family_native_reference import Case,SQL_INTS
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
from sql_additional_nullable_append_native import AdditionalLab,POSITIVES,NEGATIVE,seed

SELECTOR='BLUEGATE_F1_SQL_ADDITIONAL_APPEND_WEB_ONLY'
LABEL='Independently reviewed SQL Server additional nullable append'
DRAFT='Catalog-verified SQL Server additional nullable append (application-only review)'
EVIDENCE='sqlAdditionalAppendEvidenceSha256'
FINITE=Case('bg_col_append_ints',SQL_INTS)
class WebLab(AdditionalLab):
    def __init__(self,h):
        super().__init__(h);self.cases=POSITIVES+(FINITE,)
    def qname(self,name):
        assert name in {c.name for c in self.cases}|set(NEGATIVE);return 'dbo.'+name
    def exact_expected_sql(self,c,legacy):
        assert c==FINITE and not legacy
        return f'ALTER TABLE dbo.{c.name} ADD '+', '.join(f'{x.name} {x.typ} NULL' for x in c.columns)+';'
def expected_sql(c):
    return f'ALTER TABLE [dbo].[{c.name}] ADD '+', '.join(f'[{x.name}] {x.typ} NULL' for x in c.columns)+';'
def expected_display(c):
    return "-- Application-only additional nullable append review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)+"\n"
def review(api,lab,c,selected,mode):
    h=lab.h;status,result,p,r=preview(api,selected)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal additional SQL nullable suffix preview complete')
    h.check(set(p['requested'])==set(p['included'])==set(selected) and len(p['changes'])==len(selected)==9 and not p['addedDependencies'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'complete exact ordered selected suffix, bound plan hashes')
    h.check(p['script'].replace('\r\n','\n')==expected_display(c),'exact guarded application-only SQL, all additional declaration types')
    h.check(all(x['selectionGranularity']==(LABEL if mode=='admitted' else DRAFT) for x in p['changes']),'exact additional native label, no generic fallback')
    if mode=='closed':h.check(not r['eligible'] and r.get('ddl') is None,'closed gate no execution')
    else:
        d=r.get('ddl') or {}
        h.check(r['eligible'] and not r['destructive'] and d.get('sql')==expected_sql(c) and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None,'exact grouped typed SQL and separate native evidence')
        h.check(not r.get('existingRowsEffect'),'new nullable old rows keep NULL, no historical fill')
    return r
def exercise(api,lab,cases,negative,names,mode,writer,reader,source,restored,backup,results):
    h=lab.h;src,dst=lab.names;auth_done=False
    for name in negative:
        api.compare('ddl');rr=selected_rows(api,lab,name,('tail_real',))['tail_real'];assert rr['state']=='SourceOnly';initial=lab.state_columns(dst,names);start=h.N
        refused(api,h,[rr['differenceId'] or rr['id']],writer,name)
        h.check(lab.state_columns(dst,names)==initial and lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'impossible middle/highwater leaves native target/source/restore unchanged')
        results.append({'case':name,'state':'blocked','checks':h.N-start})
    for c in cases:
        api.compare('ddl');rp=selected_rows(api,lab,c.name,[x.name for x in c.columns]);assert all(x['state']=='SourceOnly' for x in rp.values())
        selected=[rp[x.name]['differenceId'] or rp[x.name]['id'] for x in reversed(c.columns)];initial=lab.state_columns(dst,names);start=h.N
        finite=c==FINITE;admitted=mode=='admitted' or finite
        if not finite:
            refused(api,h,selected[:-1],writer,'skips first native additional ordinal')
            h.check(lab.state_columns(dst,names)==initial,'skipped native ordinal preserves exact target')
            api.compare('ddl')
        if not admitted and any(not x['selectable'] for x in rp.values()):
            refused(api,h,selected,writer,'closed additional suffix');kind='closed'
        else:
            r=exact_review(api,h,lab,c,selected,True,False) if finite else review(api,lab,c,selected,mode)
            if finite:h.check(not r['ddl'].get(EVIDENCE),'previous finite append does not masquerade as additional route')
            if not admitted:api.apply(r,writer,'export-only');kind='closed'
            else:
                old=lab.old_rows(dst,c);physical=lab.physical(dst,c.name);ordinal=lab.ordinal(dst,c.name);unrelated=lab.unrelated(dst,c.name,names)
                if not auth_done:
                    code,e=api.req('apply',body(r,writer,backupConfirmed=False));h.check(code==409 and e.get('code')=='confirmation_required','backup consent denied')
                    code,e=api.req('apply',body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same metadata reader refused')
                    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'predispatch rejection preserves exact state and review')
                    auth_done=True
                outcome=api.apply(r,writer,'committed');h.check(outcome['code']=='ok' and outcome['changes']==len(selected),'actual grouped nullable append committed and exact count')
                api.assert_consumed(r,writer);api.compare('ddl');h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,c.name,[col.name for col in c.columns]).values()),'fresh normal every selected ordinal equal')
                observe_post(lab,c,initial,old,physical,ordinal,unrelated,names,source,restored,backup)
                if not finite and c.prefix=='plain':
                    committed=lab.state_columns(dst,names);expected=lab.admin(src,lab.probe_query(c));actual=lab.tx(dst,lab.witness_insert(c)+lab.probe_query(c),'ROLLBACK')
                    h.check(actual==expected and len(actual.splitlines())==2,'independent native finite and >8000 MAX byte witness exact')
                    h.check(lab.state_columns(dst,names)==committed,'typed future insertion rollback leaves committed raw graph unchanged')
                kind='committed'
        if kind=='closed':h.check(lab.state_columns(dst,names)==initial,'closed grouped append exact target untouched')
        h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'source and physically independent actual restore exact')
        results.append({'case':c.name,'state':kind,'checks':h.N-start})

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in POSITIVES)+NEGATIVE+(FINITE.name,));a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated SQL additional nullable append Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='SqlServer';h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    lab=WebLab(h);src,dst=lab.names;cases=tuple(c for c in lab.cases if not a.case or c.name in a.case);negative=tuple(n for n in NEGATIVE if not a.case or n in a.case);assert cases or negative;assert not a.case or len(cases)+len(negative)==len(a.case);names=tuple(c.name for c in cases)+negative
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-append-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,cases,negative)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored target shape and old data')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection(engine,tp,'dbcmp_reader',h.READ);api.connect(engine,h.connection(engine,sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,cases,negative,names,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restored,backup,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact Docker inventory restored')
        receipt={'engine':engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases)+len(negative) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
