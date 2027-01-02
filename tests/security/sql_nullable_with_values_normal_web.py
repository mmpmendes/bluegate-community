#!/usr/bin/env python3
"""Normal Web explicit nullable historical WITH VALUES; closed by default, trial mode needs independent gates."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from sql_nullable_with_values_native import WithValuesLab,CASES,GUARD,LATE
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_NULLABLE_WITH_VALUES_WEB_ONLY'
INTENT='fill_new_nullable_rows_with_default'
DRAFT='Catalog-verified SQL Server nullable DEFAULT WITH VALUES (application-only review)'
LABEL='Independently reviewed SQL Server nullable DEFAULT WITH VALUES'
EFFECT='sqlNullableWithValuesEffectSha256'
ROWS='sqlNullableWithValuesHistoricalRows'
def literal(c):
    value=c.literal
    if value.startswith('0x'):value='0x'+value[2:].upper()
    if c.typ=='bigint' and value.endswith('.'):value=value[:-1]
    return '('+value+')'
def expected_sql(c):
    d=f'[n] {c.typ}'+(' COLLATE '+c.coll if c.coll else '')+' NULL'
    return f'ALTER TABLE [dbo].[{c.name}] ADD '+d+f' CONSTRAINT [DF_{c.name}] DEFAULT '+literal(c)+' WITH VALUES;'
def expected_display(c):
    return "-- Application-only explicit nullable DEFAULT WITH VALUES review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)+"\n"

def choice_row(api,lab,c):
    status,page=api.req('ddl/page?filter=All&offset=0&limit=100&search='+c.name);assert status==200
    rows=[x for x in page['rows'] if x['row']['key']=={'kind':'Column','schema':lab.schema,'name':'n','parent':c.name}]
    assert len(rows)==1 and rows[0]['row']['state']=='SourceOnly'
    return rows[0]

def explicit_preview(api,identifier,mode=INTENT,**overrides):
    status,response=api.req('preview',{'mode':'ddl','selected':[identifier],'historicalDefaultIntent':mode,**overrides})
    if status!=202:return status,response,None,None
    outcome=api.wait()
    if outcome.get('state')!='complete':return status,outcome,None,None
    ps,p=api.req('preview');rs,r=api.req('review');assert ps==rs==200
    return status,outcome,p,r

def explicit_review(api,h,c,identifier,admitted):
    status,outcome,p,r=explicit_preview(api,identifier)
    h.check(status==202 and outcome['state']=='complete' and p is not None and r is not None,'explicit historical mode normal preview complete')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and
        p['destructiveAllowed'] is False and p['dependenciesAllowed'] is False and p['planSha256']==r['planHash'] and
        hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'] and p['historicalDefaultIntent']==INTENT,
        'exact selected mode and reviewed plan/script hashes')
    h.check(p['script'].replace('\r\n','\n').strip()==expected_display(c).strip() and
        p['changes'][0]['selectionGranularity']==(LABEL if admitted else DRAFT),'exact guarded nullable WITH VALUES native command; separate route')
    if c.reject=='empty':
        h.check(p.get('historicalDefaultRows') is None and p.get('historicalDefaultEffectSha256') is None and not r['eligible'] and r.get('ddl') is None,'empty target no positive historical effect, remains closed')
        return p,r
    digest=p.get('historicalDefaultEffectSha256')
    h.check(p.get('historicalDefaultRows')==3 and isinstance(digest,str) and re.fullmatch('[0-9a-f]{64}',digest) and
        '3 linhas históricas' in r.get('existingRowsEffect','') and literal(c) in r['existingRowsEffect'],'actual read-only count/digest/typed effect bound even while closed')
    if admitted:
        d=r.get('ddl') or {}
        exact=r['eligible'] and d.get('sql')==expected_sql(c) and d.get('sqlNullableWithValuesIntent')==INTENT and d.get(EFFECT)==digest and d.get(ROWS)==3
        if not exact:
            print('WITH VALUES WEB REVIEW DIAGNOSTIC '+json.dumps({'case':c.name,'eligible':r.get('eligible') is True,'ddlPresent':bool(d),
                'sqlExact':d.get('sql')==expected_sql(c),'intentExact':d.get('sqlNullableWithValuesIntent')==INTENT,
                'effectExact':d.get(EFFECT)==digest,'rowsExact':d.get(ROWS)==3},sort_keys=True),flush=True)
        h.check(exact,'exact qualified executable spec and effect/count/intent echo')
    else:h.check(not r['eligible'] and r.get('ddl') is None,'closed explicit intent remains non-executable')
    return p,r

def explicit_body(r,writer,**changes):
    return body(r,writer,**{'historicalDefaultIntent':INTENT,EFFECT:r['ddl'][EFFECT],ROWS:r['ddl'][ROWS],'existingRowsConfirmed':True,**changes})

def terminal_diagnostic(outcome):
    o=outcome if isinstance(outcome,dict) else {};state=o.get('state');code=o.get('code');n=o.get('changes')
    safe=code if isinstance(code,str) and re.fullmatch(r'[A-Za-z0-9_:]{1,128}',code) else None
    return {'state':state if state in ('committed','rejected','rolled_back','unknown') else None,'code':safe,
        'unrecognizedCodeSha256':hashlib.sha256(code.encode()).hexdigest() if isinstance(code,str) and safe is None else None,
        'changes':n if type(n) is int and 0<=n<=1024 else None}

def exercise(api,lab,cases,names,mode,writer,reader,source,restored,backup,results=None):
    h=lab.h;src,dst=lab.names;results=[] if results is None else results
    for c in cases:
        api.compare('ddl');item=choice_row(api,lab,c);rr=item['row'];identifier=rr['differenceId'] or rr['id']
        n0=h.N;initial=lab.state_columns(dst,names);physical=lab.physical(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
        available=not c.reject or c.reject=='empty'
        h.check(item['canChooseHistoricalDefaultFill']==available,'server exposes alternate intention only for exact eligible logical candidate')
        h.check(item['historicalDefaultFillWebQualified']==(mode=='admitted'),'server qualification flag matches exact fixture mode, independent of actionable row/positive history evidence')
        if not available:
            status,err,_,_=explicit_preview(api,identifier)
            h.check(status==409 and err.get('code')=='historical_default_intent','invalid explicit intent selection rejected before preview/dispatch')
            state='invalid'
        else:
            status,err,_,_=explicit_preview(api,identifier,'preserve_new_nullable_rows_as_null')
            h.check(status==409 and err.get('code')=='historical_default_intent','reserved opposite engine intent cannot fall through SQL ordinary path')
            status,err,_,_=explicit_preview(api,identifier,includeDependencies=True)
            h.check(status==409 and err.get('code')=='historical_default_intent','mixed dependency intent blocked')
            # Same selected catalogue, no explicit mode: ordinary SQL default
            # must remain the previous historical NULL operation, never fill.
            status,result,op,ordinary=preview(api,[identifier])
            h.check(status==202 and result['state']=='complete' and op is not None and ordinary is not None and
                not op.get('historicalDefaultIntent') and not op.get('historicalDefaultEffectSha256') and ' WITH VALUES' not in op['script'] and
                not ordinary.get('existingRowsEffect'),'old nullable DEFAULT preview unchanged; no implicit historical fill')
            code,e=api.req('apply',body(ordinary,writer,historicalDefaultIntent=INTENT,sqlNullableWithValuesEffectSha256='0'*64,sqlNullableWithValuesHistoricalRows=3,existingRowsConfirmed=True))
            h.check(code==409 and isinstance(e.get('code'),str),'late attempt to choose fill on an ordinary preview refused')
            admitted=mode=='admitted' and c.reject!='empty'
            p,r=explicit_review(api,h,c,identifier,admitted)
            h.check(p['planSha256']!=op['planSha256'],'alternate intent has a different immutable plan identity')
            if not admitted:
                code,e=api.req('apply',body(r,writer,historicalDefaultIntent=INTENT,sqlNullableWithValuesEffectSha256=p.get('historicalDefaultEffectSha256'),sqlNullableWithValuesHistoricalRows=p.get('historicalDefaultRows'),existingRowsConfirmed=True))
                h.check(code==409 and e.get('code')=='approval_invalid' and api.req('status')[1].get('applyOutcome') is None,'closed exact intent refuses Apply and never dispatches')
                state='closed';h.check(lab.state_columns(dst,names)==initial,'closed exact native target unchanged')
            else:
                for overrides in ({'historicalDefaultIntent':None},{'historicalDefaultIntent':'preserve_new_nullable_rows_as_null'},{EFFECT:'0'*64},{ROWS:4},{'existingRowsConfirmed':False},{'backupConfirmed':False}):
                    code,e=api.req('apply',explicit_body(r,writer,**overrides));h.check(code==409 and isinstance(e.get('code'),str),'changed/missing intent, approval, effect or count denied')
                code,e=api.req('apply',explicit_body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same read principal refused')
                h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'invalid acknowledgements preserve exact usable revision and target')
                old=lab.all_rows(dst,c.name)
                if c.name==LATE:lab.tx(dst,lab.batch('INSERT dbo.bg_wv_late(seed) VALUES (17);'),'COMMIT')
                code,_=api.req('apply',explicit_body(r,writer));h.check(code==202,'normal explicit effect Apply accepted')
                terminal=api.wait()['applyOutcome']
                terminal_ok=(terminal.get('state')=='rejected' and terminal.get('changes')==0) if c.name==LATE else (terminal.get('state')=='committed' and terminal.get('changes')==1 and terminal.get('code')=='ok')
                if not terminal_ok:
                    failure={'case':c.name,'state':'failed','terminal':terminal_diagnostic(terminal),
                        'independentReadback':{'targetOriginalExact':lab.state_columns(dst,names)==initial,
                            'sourceOriginalExact':lab.state_columns(src,names)==source,'restoreOriginalExact':lab.state_columns(backup,names)==restored,
                            'physicalOriginalExact':lab.physical(dst,c.name)==physical,'unrelatedExact':lab.unrelated(dst,c.name,names)==unselected}}
                    results.append(failure);print('WITH VALUES WEB TERMINAL DIAGNOSTIC '+json.dumps(failure,sort_keys=True),flush=True)
                code,e=api.req('apply',explicit_body(r,writer));h.check(code==409 and e.get('code')=='approval_invalid','approved explicit effect cannot replay')
                if c.name==LATE:
                    h.check(terminal['state']=='rejected' and terminal['changes']==0 and lab.all_rows(dst,c.name).splitlines()==['-7','-7','9','17'] and
                        lab.physical(dst,c.name)==physical and len(lab.ordinal(dst,c.name))==1,'late historical row invalidates review before ALTER, no data change')
                    state='late-stale'
                else:
                    h.check(terminal['state']=='committed' and terminal['changes']==1 and terminal['code']=='ok','actual explicit WITH VALUES committed')
                    api.compare('ddl');h.check(selected_rows(api,lab,c.name,('n',))['n']['state']=='Equal','fresh normal comparison equal')
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.ordinal(dst,c.name)==lab.ordinal(src,c.name) and
                        lab.physical(dst,c.name)==physical and lab.association_exact(dst,c) and lab.historical(dst,c,old),'native nullable DEFAULT, layout and exact historical literal effect verified')
                    post=lab.state_columns(dst,names);lab.future(dst,c)
                    h.check(lab.state_columns(dst,names)==post,'future omit/default or explicit NULL probes rollback')
                    state='committed'
        h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1] and lab.counter(dst)=='12','unrelated native rows/ACL/counter exact')
        h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'independent source/restore unchanged')
        results.append({'case':c.name,'state':state,'checks':h.N-n0})
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated explicit nullable WITH VALUES Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='SqlServer';h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    lab=WithValuesLab(h);src,dst=lab.names;cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case));names=tuple(c.name for c in cases)+(GUARD,)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-nullable-with-values-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;batcher=None;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,is_source),'COMMIT');lab.insert_case(node,c,is_source)

        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if a.batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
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
                        results=exercise(api,lab,cases,names,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restored,backup,results)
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
        if batcher is not None:receipt['snapshotBatching']=batcher.receipt()
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and all(x.get('state')!='failed' for x in results) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
