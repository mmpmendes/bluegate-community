#!/usr/bin/env python3
"""Normal Web additional empty required suffix, separate from nullable/finite paths."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
import pg_additional_empty_required_append_native as N
import pg_additional_nullable_append_native as P
from pg_additional_nullable_append_normal_web import TYPES
from pg_broad_append_typed_native import ordinary_toast,no_toast,stable_main
from column_append_normal_web import body,preview,refused,selected_rows
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_ADDITIONAL_EMPTY_REQUIRED_APPEND_WEB_ONLY'
LABEL='Independent ordered PostgreSQL additional empty required append (typed review)'
EVIDENCE='pgAdditionalAppendEvidenceSha256'
PENDING='pgAdditionalAppendOwnerRowsPending'
TERMINAL='pg_additional_empty_required_append_commit_verified'
REJECTED='pg_additional_empty_required_append_owner_witness'


def expected_sql(lab,name):
    return '\n'.join(f'ALTER TABLE "{lab.schema}"."{name}" ADD COLUMN "{c}" {TYPES[t]} NOT NULL;' for c,t,_ in lab.tail(name))


def exercise(api,lab,name,old,raw,mode,writer,reader):
    h=lab.h;dst=lab.names[1];api.compare('ddl')
    names=[c for c,_,_ in lab.tail(name)];rows=selected_rows(api,lab,name,names)
    h.check(all(r['state']=='SourceOnly' for r in rows.values()),'required extra source-only complete suffix visible')
    ids=[rows[n]['differenceId'] or rows[n]['id'] for n in reversed(names)]
    refused(api,h,ids[:-1],writer,'partial ordered required suffix refused')
    h.check(lab.case_state(dst,name,P.BASE)==old and lab.old_raw(dst,name)==raw,'partial request leaves exact raw target unchanged')
    api.compare('ddl')
    if mode=='closed':
        refused(api,h,ids,writer,'closed additional empty required route');return
    status,res,p,r=preview(api,ids);expected=expected_sql(lab,name)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal complete metadata-only required review')
    h.check(set(ids)==set(p['requested'])==set(p['included']) and p['requested']==sorted(ids) and len(p['changes'])==len(ids) and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact canonical full selected suffix and bound plan/SQL hashes')
    displayed=[x[3:] for x in p['script'].splitlines() if x.startswith('-- ALTER TABLE ')]
    h.check(displayed==expected.splitlines() and all(not x.strip() or x.startswith('--') for x in p['script'].splitlines()) and all(c['selectionGranularity']==LABEL for c in p['changes']),'exact ordered required SQL application-only review; no generic fallback')
    d=r.get('ddl') or {}
    h.check(r['eligible'] and not r['destructive'] and d.get(PENDING) is True and d.get('sql')==expected and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) and not d.get('pgEmptyRequiredAppendOwnerRowsPending') and d.get('requiredDatabasePrincipal')==OWNER,'independent additional evidence and explicit pending owner-zero proof, not finite append')
    h.check(not r.get('existingRowsEffect') and any('zero rows are NOT verified' in str(w) for w in p.get('warnings',[])),'visible pending zero-row warning, no fill effect')
    status,e=api.req('apply',body(r,writer,backupConfirmed=False));h.check(status==409 and e.get('code')=='confirmation_required','missing consent refuses before dispatch')
    status,e=api.req('apply',body(r,reader));h.check(status==409 and e.get('code')=='separate_writer','same metadata reader refuses before dispatch')
    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.case_state(dst,name,P.BASE)==old and lab.old_raw(dst,name)==raw,'predispatch rejects retain sealed review and raw state')
    if name==N.CASES[3]:lab.tx(dst,f'INSERT INTO {lab.qname(name)}(sentinel) VALUES(777);','COMMIT')
    rejected=name in N.CASES[2:];result=api.apply(r,writer,'rejected' if rejected else 'committed')
    h.check(result.get('changes')==(0 if rejected else len(ids)) and result.get('code')==(REJECTED if rejected else TERMINAL),'exact owner witness rejection or independently verified required commit')
    api.assert_consumed(r,writer);api.compare('ddl')
    h.check(all(x['state']==('SourceOnly' if rejected else 'Equal') for x in selected_rows(api,lab,name,names).values()),'fresh normal comparison matches terminal outcome')


def run_case(h,root,frozen,out,name,mode):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=N.Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N;log=out/(name+'-web.log')
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        desired=P.BASE+lab.tail(name);source=lab.case_state(src,name,desired);old=lab.case_state(dst,name,P.BASE);restored=lab.case_state(backup,name,P.BASE);raw=lab.old_raw(dst,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and old[2:4]==restored[2:4],'actual independently restored target values and old schema')
        clusters=[lab.admin(n,'SELECT system_identifier FROM pg_catalog.pg_control_system();') for n in (src,dst,backup)]
        h.check(len(set(clusters))==3 and all(clusters),'three physically distinct PostgreSQL clusters')
        h.check(len(source[3])==1 and len(old[3])==(1 if name==N.CASES[2] else 0) and no_toast(old[4]) and no_toast(restored[4]) and (ordinary_toast(source[4]) if name==N.CASES[1] else no_toast(source[4])),'source distinct data, exact target row count and initial TOAST scope')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection('PostgreSql',tp,'dbcmp_reader',h.READ);api.connect('PostgreSql',h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,name,old,raw,mode,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
        positive=mode=='admitted' and name in N.CASES[:2]
        after=lab.case_state(dst,name,desired if positive else P.BASE)
        h.check(lab.old_raw(dst,name)==raw and stable_main(old[4],after[4]) and old[1]==after[1],'retained raw attribute revisions, ACLs and main physical identity')
        if positive:
            h.check(after[2]==source[2] and lab.ordinal(dst,name)==lab.ordinal(src,name) and not after[3] and (ordinary_toast(after[4]) if name==N.CASES[1] else after[4]==old[4]),'exact ordered required native columns and TOAST, target stays empty')
            missing=lab.admin(dst,f"SELECT count(*) FROM pg_attribute WHERE attrelid='{lab.qname(name)}'::regclass AND attnum>0 AND (atthasdef OR atthasmissing);")
            h.check(missing=='0','no DEFAULT or historical missing values created')
            lab.reject(dst,f'INSERT INTO {lab.qname(name)}(sentinel) VALUES(1);',OWNER,'null value')
            ref=lab.admin(src,lab.binary_query(name,lab.tail(name),True)).strip()
            observed=lab.tx(dst,lab.probe_insert(name)+lab.binary_query(name,lab.tail(name),True),'ROLLBACK')
            h.check(ref in observed.splitlines() and lab.case_state(dst,name,desired)==after,'future explicit typed binary values match independent oracle, omitted values rejected and probes rolled back')
        elif mode=='admitted' and name==N.CASES[3]:
            expected=([None,None,None,None,'00000309'],)
            h.check(tuple(json.loads(r) for r in after[3])==expected and after[:3]==old[:3] and after[4:]==old[4:],'only legitimate late row 777 retained, no DDL or other raw mutation')
        else:h.check(after==old,'closed/nonempty rejection retains entire target')
        h.check(after[5]==old[5] and lab.case_state(src,name,desired)==source and lab.case_state(backup,name,P.BASE)==restored,'unselected, source, actual restored target complete data/catalogue unchanged')
        return {'case':name,'mode':mode,'checks':h.N-n0,'webLogSha256':sha(log)}
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')


def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated additional empty required normal Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-extra-required-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for name in N.CASES:results.append(run_case(h,root,frozen,out,name,a.mode))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'mode':a.mode,'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,'scope':'Normal Web closed/trial PostgreSQL additional empty required append, owner zero proof pending at review, independent physical native oracle'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(N.CASES) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
