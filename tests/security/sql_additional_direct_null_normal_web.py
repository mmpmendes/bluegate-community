#!/usr/bin/env python3
"""Normal Web additional same-type direct nullability; independent native oracle."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,shutil,secrets,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows

from column_existing_default_fill_normal_web import low_user,LOW,safe_status,state_digest
from column_widen_normal_web import command_matches
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
from native_snapshot_batch import SnapshotBatcher
from sql_additional_direct_null_typed_native import CASES,DirectLab,GUARD,requires_overflow,direct_identity_effect,all_direct_identities

SELECTOR='BLUEGATE_F1_SQL_ADDITIONAL_DIRECT_WEB_ONLY'
DRAFT='Catalog-verified additional native direct nullability (application-only review)'
LABEL='Independently reviewed SQL Server additional native direct nullability'
EVIDENCE='sqlNativeNullabilityEvidenceSha256'
PHYSICAL='sqlNativeNullabilityPhysicalEffectRequired'
def direct_body(r,writer,**changes):return body(r,writer,**{'physicalRewriteConfirmed':bool((r.get('ddl') or {}).get(PHYSICAL)),**changes})

def expected_sql(c):return f'ALTER TABLE [dbo].[{c.name}] ALTER COLUMN [n] '+c.typ+(' COLLATE '+c.coll if c.coll else '')+(' NOT NULL;' if c.required else ' NULL;')
def expected_script(c):return "-- Application-only exact additional native direct nullability review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)+'\n'
def find(api,lab,c):return selected_rows(api,lab,c.name,('n',))['n']
def review(api,lab,c,identifier,admitted):
    h=lab.h;status,res,p,r=preview(api,[identifier])
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal single additional direct nullability preview complete')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and r['planHash']==p['planSha256'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected column, no dependencies/destruction, bound review and script hashes')
    h.check(p['script'].replace('\r\n','\n')==expected_script(c),'displayed one guarded same-native-type direct ALTER; no fill or rebuild')
    h.check(p['changes'][0]['selectionGranularity']==(LABEL if admitted else DRAFT),'distinct additional direct label, never generic fallback')
    h.check(any('ROW_OVERFLOW' in x for x in p['warnings'])==requires_overflow(c),'MAX tighten only includes reviewed physical effect warning, relax and non-MAX unchanged')
    if admitted:
        d=r.get('ddl') or {}
        h.check(r['eligible'] and not r['destructive'] and command_matches(d.get('sql',''),expected_sql(c)) and not r.get('existingRowsEffect'),'normal exact executable direct scalar nullability command; no historical fill')
        h.check(bool(d.get(PHYSICAL))==requires_overflow(c),'exact MAX direct tightening only physical consent field')
        h.check(re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) and r['source'] and r['target'] and r['source']!=r['target'],'exact opaque native additional direct evidence and distinct endpoints')
    else:h.check(r['eligible'] is False and r.get('ddl') is None,'closed additional direct review has no executable Apply specification')
    return r

def diagnostic(api,lab,state,initial,source,restored,backup):
    data={}
    try:data['status']=safe_status(api.req('status')[1])
    except Exception:data['status']={}
    for role,node,before in (('target',lab.names[1],initial),('source',lab.names[0],source),('restore',backup,restored)):
        try:actual=state(node);data[role]={'observed':True,'exactEqual':actual==before,'beforeSha256':state_digest(before),'observedSha256':state_digest(actual)}
        except Exception as e:data[role]={'observed':False,'errorType':type(e).__name__}
    return data

class WebLab(DirectLab):
    def initialize(self,node,source):super().initialize(node,source);low_user(self,node)

def exercise(api,lab,cases,names,mode,writer,reader,low,source,restored,backup,results):
    h=lab.h;src,dst=lab.names;state=lambda node:lab.state_columns(node,names);auth_done=False
    for c in cases:
        start=h.N;initial=state(dst);old=lab.target_exact(dst,c);physical=lab.physical(dst,c.name);identity=lab.native_identity(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
        try:
            api.compare('ddl');rr=find(api,lab,c);h.check(rr['state']=='Different','actual one selected direct scalar nullability difference');identifier=rr['differenceId'] or rr['id']
            admitted=mode=='admitted' and not c.reject
            if not admitted and not rr['selectable']:
                refused(api,h,[identifier],writer,c.name);kind='blocked'
            else:
                r=review(api,lab,c,identifier,admitted)
                if not admitted:
                    api.apply(r,writer,'export-only');kind='blocked'
                else:
                    code,e=api.req('apply',direct_body(r,writer,physicalRewriteConfirmed=not requires_overflow(c)))
                    h.check(code==409 and e.get('code')=='physical_rewrite_confirmation_required' and api.req('review')[1]['revisionId']==r['revisionId'] and state(dst)==initial,'MAX tightening requires explicit physical effect consent; relax and non-MAX reject unexpected consent before dispatch')
                    if not auth_done:
                        code,e=api.req('apply',direct_body(r,writer,backupConfirmed=False))
                        h.check(code==409 and e.get('code')=='confirmation_required','missing backup rejected before dispatch')
                        code,e=api.req('apply',direct_body(r,reader))
                        h.check(code==409 and e.get('code')=='separate_writer','same comparison credential refused before dispatch')
                        code,e=api.req('apply',direct_body(r,writer,maintenanceConfirmed=False))
                        h.check(code==409 and isinstance(e.get('code'),str),'missing maintenance confirmation refused before dispatch')
                        h.check(api.req('review')[1]['revisionId']==r['revisionId'] and state(dst)==initial,'confirmation refusal preserves exact review and target')
                        code,e=api.req('apply',direct_body(r,low))
                        if code==202:
                            outcome=api.wait()['applyOutcome'];h.check(outcome['state'] in ('rejected','rolled_back') and outcome['changes']==0,'distinct insufficient writer rejected without mutation')
                            code,e=api.req('apply',direct_body(r,low));h.check(code==409 and e.get('code')=='approval_invalid','insufficient writer consumed exact review');api.compare('ddl');r=review(api,lab,c,identifier,True)
                        else:h.check(code==409 and isinstance(e.get('code'),str),'distinct insufficient writer denied before dispatch')
                        h.check(state(dst)==initial,'insufficient writer leaves complete actual target unchanged');auth_done=True
                    code,_=api.req('apply',direct_body(r,writer));h.check(code==202,'normal exact direct reviewed Apply accepted')
                    outcome=api.wait()['applyOutcome'];h.check(outcome['state']=='committed' and outcome['code']=='ok' and outcome['changes']==1,'exact direct native terminal committed one selected column')
                    code,e=api.req('apply',direct_body(r,writer));h.check(code==409 and e.get('code')=='approval_invalid','exact consumed revision cannot replay')
                    api.compare('ddl');h.check(find(api,lab,c)['state']=='Equal','fresh normal selected direct nullability equal')
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==old and lab.physical(dst,c.name)==physical and direct_identity_effect(c,identity,lab.native_identity(dst,c.name)) and all_direct_identities(c,initial[2],state(dst)[2]),'actual native desired declaration, original full tuple bytes and heap/allocations; only MAX tightening exact one reviewed ROW_OVERFLOW addition')
                    committed=state(dst);lab.max_direct_history(dst,c);lab.future_direct(dst,c)
                    h.check(state(dst)==committed,'future native probes preserve exact committed physical and historical state')
                    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.counter(dst)=='12' and lab.marker(dst)==initial[0][1],'unselected data, raw ACL/roles and actual allocator retained');kind='committed'
            if kind=='blocked':h.check(state(dst)==initial and api.req('status')[1].get('applyOutcome') is None,'closed or incompatible scope has no write dispatch and exact unchanged native target')
            h.check(state(src)==source and state(backup)==restored and lab.counter(src)==lab.counter(backup)=='12','exact original source and independent restored target remain intact')
            h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'complete independent statistics inventory remains unchanged')
            results.append({'case':c.name,'state':kind,'checks':h.N-start})
        except Exception as failed:
            diag=diagnostic(api,lab,state,initial,source,restored,backup);results.append({'case':c.name,'state':'failed','checks':h.N-start,'failureType':type(failed).__name__,'diagnostics':diag});print('DIAGNOSTIC additional direct nullability '+json.dumps(diag),flush=True);raise

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated additional SQL direct nullability normal Web selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=WebLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);results=[];failure=None;made=False;batcher=None
    out=Path(tempfile.mkdtemp(prefix='f103-additional-direct-null-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            lab.seed(src,c,True);lab.seed(dst,c,False);lab.source_exact(src,c);lab.target_exact(dst,c);lab.max_direct_history(dst,c)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        for c in cases:lab.max_direct_history(backup,c)
        if a.batch_snapshots:batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored native declarations, complete data and allocator')
        h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'independent fixture statistics-free inventory')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',n,h.NETS[0])) for n in (src,dst,backup));assert len({sp,tp,rp})==3
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection('SqlServer',tp,'dbcmp_reader',h.READ);writer=h.connection('SqlServer',tp,OWNER,h.WRITE);low=h.connection('SqlServer',tp,LOW,h.WRITE)
                        api.connect('SqlServer',h.connection('SqlServer',sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,cases,names,a.mode,writer,reader,low,source,restored,backup,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    except Exception as failed:failure=type(failed).__name__;raise
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact owned Docker inventory restored')
        receipt={'engine':'SqlServer','scope':'additional','mode':a.mode,'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'snapshotBatching':batcher.receipt() if batcher else None,'results':results,'failureType':failure,'completedMatrix':failure is None and len(results)==len(cases),'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedMatrix'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
