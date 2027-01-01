#!/usr/bin/env python3
"""Normal Web empty required suffix; no native DDL substitutes for Apply."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from pg_empty_required_append_typed_native import (Lab,CASES,BROAD,INTS,NONEMPTY,LATE,SENTINEL,columns,fields,digest)
from pg_broad_append_typed_native import ordinary_toast,no_toast,stable_main
from pg_broad_append_normal_web import TYPES as BROAD_TYPES
from column_append_normal_web import body,preview,refused,selected_rows,script_contains,command_exact
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_EMPTY_REQUIRED_APPEND_WEB_ONLY'
LABEL='Independent PostgreSQL empty-table NOT NULL append (typed review)'
EVIDENCE='pgEmptyRequiredAppendEvidenceSha256'
PENDING='pgEmptyRequiredAppendOwnerRowsPending'
TYPES={**BROAD_TYPES,'timestamp(6) with time zone':'pg_catalog.timestamptz(6)','smallint':'pg_catalog.int2','bigint':'pg_catalog.int8'}

def expected_sql(lab,name):
    return '\n'.join(f'ALTER TABLE {lab.qname(name)} ADD COLUMN {c.name} {TYPES[c.typ]} NOT NULL;' for c in columns(name))

def exercise(api,lab,name,old,mode,writer,reader):
    h=lab.h;dst=lab.names[1];api.compare('ddl')
    names=[c.name for c in columns(name)]
    rows=selected_rows(api,lab,name,names)
    h.check(all(row['state']=='SourceOnly' for row in rows.values()),'all required source-only columns observed')
    ids=[rows[n]['differenceId'] or rows[n]['id'] for n in reversed(names)]
    refused(api,h,ids[:-1],writer,'incomplete suffix rejected')
    h.check(lab.raw_case(dst,name,('id',))==old,'incomplete suffix no native mutation')
    api.compare('ddl')
    if mode=='closed':
        refused(api,h,ids,writer,'closed required-empty route')
        return
    status,res,p,r=preview(api,ids)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal complete metadata review')
    expected=expected_sql(lab,name)
    h.check(set(ids)==set(p['requested'])==set(p['included']) and len(p['changes'])==len(ids) and p['requested']==sorted(ids)
            and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed']
            and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact canonical selection and immutable plan')
    h.check(script_contains(p['script'],expected,lab.engine) and all(not line.strip() or line.startswith('--') for line in p['script'].splitlines())
            and all(c['selectionGranularity']==LABEL for c in p['changes']),'ordered typed SQL, no standalone/generic fallback')
    d=r.get('ddl') or {}
    h.check(r['eligible'] is True and not r['destructive'] and d.get(PENDING) is True and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None
            and command_exact(d.get('sql',''),expected,lab.engine),'metadata-only review explicitly pending owner zero-row evidence')
    h.check(any('zero rows are NOT yet verified' in str(w) for w in p.get('warnings',[])),'visible warning: no owner row witness at preview')
    code,err=api.req('apply',body(r,writer,backupConfirmed=False));h.check(code==409 and err.get('code')=='confirmation_required','missing backup confirmation rejects')
    code,err=api.req('apply',body(r,reader));h.check(code==409 and err.get('code')=='separate_writer','metadata reader cannot apply')
    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.raw_case(dst,name,('id',))==old,'predispatch checks preserve revision/native target')
    if name==LATE:
        lab.tx(dst,f'INSERT INTO {lab.qname(name)} VALUES(777);','COMMIT')
    rejected=name in (NONEMPTY,LATE)
    result=api.apply(r,writer,'rejected' if rejected else 'committed')
    h.check(result.get('changes')==(0 if rejected else len(ids)) and result.get('code')==('pg_empty_required_append_nonempty' if rejected else 'pg_empty_required_append_commit_verified'),'exact owner preflight rejection or verified commit')
    api.assert_consumed(r,writer)
    api.compare('ddl')
    h.check(all(row['state']==('SourceOnly' if rejected else 'Equal') for row in selected_rows(api,lab,name,names).values()),'fresh normal comparison exact terminal state')

def run_case(h,root,frozen,out,name,mode,results,failures):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;backup=None;initial=None;step='provision';n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        step='initial independent native oracle'
        desired=fields(name);source=lab.raw_case(src,name,desired);old=lab.raw_case(dst,name,('id',));restored=lab.raw_case(backup,name,('id',))
        initial=(source,old,restored)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and old['catalog']==restored['catalog'] and old['rows']==restored['rows']
                and lab.all_rows(dst,SENTINEL)==lab.all_rows(backup,SENTINEL) and old['unselected'][-2]==restored['unselected'][-2],
                'actual independent restore matches target logical catalog, rows and unselected live counter')
        cluster=[lab.admin(node,'SELECT system_identifier FROM pg_catalog.pg_control_system();') for node in (src,dst,backup)]
        h.check(all(cluster) and len(set(cluster))==3,'three actual physically distinct PostgreSQL clusters')
        h.check(len(source['rows'])==2 and len(set(source['rows']))==2 and len(old['rows'])==(3 if name==NONEMPTY else 0)
                and lab.verify_no_default(src,name) and lab.verify_no_default(dst,name),'actual distinct source native values, target row count, no missing values or DEFAULT')
        h.check(no_toast(old['toast']) and no_toast(restored['toast']) and (ordinary_toast(source['toast']) if name==BROAD else no_toast(source['toast'])),
                'exact native initial TOAST scope')
        step='normal Web review and Apply'
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            log=out/(name+'-web.log')
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection('PostgreSql',tp,'dbcmp_reader',h.READ)
                        api.connect('PostgreSql',h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,name,old,mode,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        step='independent terminal readback'
        if mode=="closed" or name in (NONEMPTY,LATE):
            after=lab.raw_case(dst,name,('id',))
            if mode=="closed" or name==NONEMPTY:
                h.check(after==old,'nonempty rejection leaves complete prior raw target and binary duplicate rows unchanged')
            else:
                expected=(json.dumps(['00000309']),)
                h.check(after['rows']==expected and {k:v for k,v in after.items() if k!='rows'}=={k:v for k,v in old.items() if k!='rows'},
                        'only legitimate concurrent row 777 inserted; no native DDL, old raw catalog/ACL/physical and unselected state unchanged')
        else:
            after=lab.raw_case(dst,name,desired)
            h.check(after['catalog']==source['catalog'] and lab.ordinal(dst,name)==[f'{i+1}:{c}' for i,c in enumerate(desired)]
                    and lab.verify_no_default(dst,name),'entire source ordered required suffix, native exact declared types and no DEFAULT/atthasmissing')
            h.check(after['attributes'][:1]==old['attributes'] and after['physical']==old['physical'] and stable_main(old['toast'],after['toast'])
                    and (ordinary_toast(after['toast']) if name==BROAD else after['toast']==old['toast']),
                    'old raw attribute identity and main heap retained; exact expected new TOAST ownership/index/dependencies')
            h.check(not after['rows'] and after['unselected']==old['unselected'],'target remains empty, no source row copied, all other raw objects/data/counters/ACL untouched')
            step='independent native future insertion probes'
            lab.reject(dst,"\\set VERBOSITY verbose\n"+f'INSERT INTO {lab.qname(name)}(id) VALUES (919);',OWNER,'23502')
            h.check(lab.raw_case(dst,name,desired)==after,'future omitted native 23502 rejection leaves all original postcommit state unchanged')
            observed=lab.tx(dst,lab.witness(name)+lab.binary_query(name,desired),'ROLLBACK')
            h.check(tuple(sorted(observed.splitlines()))==source['rows'] and lab.raw_case(dst,name,desired)==after,
                    'future explicit typed boundary/Unicode/bytes/temporal values match independent native source; rollback leaves target exact and empty')
        h.check(lab.raw_case(src,name,desired)==source and lab.raw_case(backup,name,('id',))==restored,
                'source and real restored backup complete native raw metadata, values, counters and TOAST unchanged')
        results.append({'case':name,'mode':mode,'checks':h.N-n0,'webLogSha256':sha(log),
                        'sourceSha256':digest(source),'targetBeforeSha256':digest(old),'targetAfterSha256':digest(after),'restoreSha256':digest(restored)})
    except Exception as exc:
        # Never retry uncertain execution or print raw connection strings.
        info={'case':name,'stage':step,'errorType':type(exc).__name__,'checksBeforeFailure':h.N-n0,'readback':{}}
        if initial is not None:
            for key,node,prior in zip(('source','target','restore'),(src,dst,backup),initial):
                try:
                    actual=lab.diagnostic(node,name);actual['unchangedSinceBaseline']=actual['stateSha256']==digest(prior)
                    info['readback'][key]=actual
                except Exception as read_error:info['readback'][key]={'unavailable':type(read_error).__name__}
        failures.append(info);print('Failure:',info,flush=True);raise
    finally:
        log=out/(name+'-web.log')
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
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True)
    p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--case',action='append',choices=CASES,required=True);a=p.parse_args()
    assert len(set(a.case))==len(a.case)
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated normal Web empty required append selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-empty-required-append-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    results=[];failures=[]
    try:
        for name in a.case:run_case(h,root,frozen,out,name,a.mode,results,failures)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'mode':a.mode,
                 'fixtureSha256':sha(Path(__file__)),'requestedCases':a.case,'results':results,'failures':failures,'harnessChecks':h.N,
                 'completedMatrix':len(results)==len(a.case) and not failures,'inventoryUnchanged':inventory(h)==before,
                 'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,
                 'scope':'Normal Web ADD NOT NULL/no DEFAULT on empty target; independent native oracle and actual restored backup; late row inserted after review, lock-wait proof separate'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedMatrix'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
