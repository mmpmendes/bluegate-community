#!/usr/bin/env python3
"""Normal Web ordered mixed DEFAULT append with independently restored native witnesses."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from sql_multi_default_append_typed_native import MultiLab,CASES
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_MULTI_DEFAULT_APPEND_WEB_ONLY'
LABEL='Independently reviewed SQL Server ordered mixed DEFAULT append'
DRAFT='Catalog-verified ordered mixed DEFAULT append (application-only review)'
EVIDENCE='sqlMultiDefaultAppendEvidenceSha256'
EFFECT='sqlMultiDefaultAppendEffectSha256'
ROWS='sqlMultiDefaultAppendHistoricalRows'
CELLS='sqlMultiDefaultAppendRequiredCells'
HISTORY='sqlMultiDefaultAppendHistoryRequired'
ITEMS='sqlMultiDefaultAppendEffects'
def literal(c):
    if c.literal is None:return None
    return '('+(('0x'+c.literal[2:].upper()) if c.literal.startswith('0x') else c.literal)+')'
def expected_sql(c):
    defs=[]
    for x in c.added:
        d=f'[{x.name}] {x.typ}'+(' COLLATE '+x.collation if x.collation else '')+(' NOT NULL' if x.required else ' NULL')
        if x.literal is not None:d+=f' CONSTRAINT [DF_{c.name}_{x.name}] DEFAULT '+literal(x)
        defs.append(d)
    return f'ALTER TABLE [dbo].[{c.name}] ADD '+', '.join(defs)+';'
def effects(c):
    return [{'column':f'dbo.{c.name}.{x.name}','futureDefaultSql':literal(x),'historicalValueSql':literal(x) if x.required else 'NULL','historicalNull':not x.required} for x in c.added]
def expected_display(c):
    return "-- Application-only exact ordered mixed DEFAULT append review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)+"\n"
def bound_body(r,writer,**overrides):
    d=r['ddl']
    return body(r,writer,**{EFFECT:d[EFFECT],ROWS:d[ROWS],CELLS:d[CELLS],'existingRowsConfirmed':d[HISTORY],**overrides})
def review(api,h,c,ids,admitted):
    status,result,p,r=preview(api,ids)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal mixed DEFAULT reviewed preview')
    h.check(set(ids)==set(p['requested'])==set(p['included']) and len(p['changes'])==len(ids)==len(c.selected) and not p['addedDependencies'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected ordinal prefix and reviewed hashes, no separate constraints or destructive mode')
    h.check(p['script'].replace('\r\n','\n')==expected_display(c),'exact guarded standalone display, literal whitespace/case/Unicode preserved, no WITH VALUES or extra command')
    h.check(all(x['selectionGranularity']==(LABEL if admitted else DRAFT) for x in p['changes']),'exact mixed group label, no generic per-column fallback')
    if not admitted:h.check(r['eligible'] is False and r.get('ddl') is None,'gate-closed scope cannot dispatch')
    else:
        d=r.get('ddl') or {}
        h.check(r['eligible'] is True and not r['destructive'] and d.get('sql')==expected_sql(c),'exact executable grouped ALTER and typed declarations')
        h.check(re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None and re.fullmatch('[0-9a-f]{64}',d.get(EFFECT,'')) is not None,'native evidence and effect digests separately bound')
        h.check(d.get(ROWS)==3 and d.get(CELLS)==c.required_cells and d.get(HISTORY) is (c.required_cells>0),'exact historical rows/cells and required-confirmation classification')
        h.check(d.get(ITEMS)==effects(c),'exact per-column future literal and historical literal/NULL effects')
        if c.required_cells:
            e=r.get('existingRowsEffect','')
            h.check(isinstance(e,str) and str(c.required_cells) in e and all(x['column']+' = '+x['historicalValueSql'] in e for x in effects(c) if not x['historicalNull']),'user-visible required cell count and literal effects')
        else:h.check(not r.get('existingRowsEffect'),'nullable-only future DEFAULT does not request historical fill')
    return r
def terminal_diagnostic(outcome,count):
    # Fixed receipt fields only; never emit the outcome message, connection
    # details, SQL or a review capability. All terminal predicates remain.
    o=outcome if isinstance(outcome,dict) else {};state=o.get('state');code=o.get('code');n=o.get('changes')
    known={'committed','rejected','rolled_back','unknown'}
    safe=code if isinstance(code,str) and re.fullmatch(r'[A-Za-z0-9_:]{1,128}',code) else None
    return {'expected':{'state':'committed','code':'ok','changes':count},
        'actual':{'state':state if isinstance(state,str) and state in known else None,'code':safe,
            'unrecognizedCodeSha256':hashlib.sha256(code.encode()).hexdigest() if isinstance(code,str) and safe is None else None,
            'changes':n if type(n) is int and 0<=n<=1024 else None}}

def exercise(api,lab,cases,names,mode,writer,reader,source,restored,backup,results=None):
    h=lab.h;src,dst=lab.names;results=[] if results is None else results
    for c in cases:
        api.compare('ddl');rows=selected_rows(api,lab,c.name,c.selected);assert all(x['state']=='SourceOnly' for x in rows.values())
        ids=[rows[x]['differenceId'] or rows[x]['id'] for x in reversed(c.selected)]
        start=h.N;initial=lab.state_columns(dst,names)
        if c.negative or (mode=='closed' and any(not x['selectable'] for x in rows.values())):
            if c.name=='bg_multi_default_varchar_trailing':h.check(not rows['tail_varchar']['selectable'] and 'trailing ASCII space' in rows['tail_varchar'].get('unsupportedReason',''),'mixed required VARCHAR trailing space explicitly blocked before dispatch')
            refused(api,h,ids,writer,c.name);h.check(lab.state_columns(dst,names)==initial,'invalid/closed group leaves existing native state intact')
            state='blocked' if c.negative else 'closed'
            if c.name=='bg_multi_default_varchar_trailing':h.check(api.req('status')[1].get('applyOutcome') is None,'mixed required VARCHAR trailing space has no native write dispatch')
        else:
            r=review(api,h,c,ids,mode=='admitted')
            if mode=='closed':
                api.apply(r,writer,'export-only');h.check(lab.state_columns(dst,names)==initial,'closed reviewed group has no mutation');state='closed'
            else:
                old=lab.all_rows(dst,c.name);expected=lab.expected_history(dst,c);original=lab.physical(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                assert len(old)==len(expected)==3
                d=r['ddl']
                for wrong in ({'backupConfirmed':False},{EFFECT:None},{EFFECT:'0'*64},{ROWS:d[ROWS]+1},{CELLS:d[CELLS]+1},{'existingRowsConfirmed':not d[HISTORY]}):
                    code,err=api.req('apply',bound_body(r,writer,**wrong));h.check(code==409 and isinstance(err.get('code'),str),'missing or mismatched exact backup/effect/count/confirmation refused')
                code,err=api.req('apply',bound_body(r,reader));h.check(code==409 and err.get('code')=='separate_writer','same reader denied before dispatch')
                h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'predispatch failures retain review and original native rows/catalogue')
                code,_=api.req('apply',bound_body(r,writer));h.check(code==202,'mixed normal Apply accepted')
                outcome=api.wait()['applyOutcome'];terminal=terminal_diagnostic(outcome,len(ids))
                if terminal['actual']!={**terminal['expected'],'unrecognizedCodeSha256':None}:
                    observed=lab.state_columns(dst,names);cutoff=len(c.prefix)+len(c.selected)
                    readback={'originalTargetExact':observed==initial,'originalSourceExact':lab.state_columns(src,names)==source,
                        'originalRestoreExact':lab.state_columns(backup,names)==restored,'historicalRowsMatchExpected':lab.all_rows(dst,c.name)==expected,
                        'physicalOriginalExact':lab.physical(dst,c.name)==original,'unrelatedExact':lab.unrelated(dst,c.name,names)==unselected,
                        'selectedCatalogMatchesExpected':lab.ordered_columns(dst,c)==list(c.prefix)+list(c.selected) and lab.typed_catalog(dst,c,cutoff)==lab.typed_catalog(src,c,cutoff) and lab.check_associations(dst,c)}
                    failure={'case':c.name,'state':'failed','terminal':terminal,'independentReadback':readback}
                    results.append(failure);print('MIXED DEFAULT WEB TERMINAL DIAGNOSTIC '+json.dumps(failure,sort_keys=True),flush=True)
                h.check(outcome['state']=='committed' and outcome['code']=='ok' and outcome['changes']==len(ids),'exact generic committed terminal and selected column count')
                code,err=api.req('apply',bound_body(r,writer));h.check(code==409 and err.get('code')=='approval_invalid','exact consumed revision and effect cannot replay')
                api.compare('ddl')
                h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,c.name,c.selected).values()),'fresh normal comparison selected column equality')
                if len(c.selected)<len(c.source_cols):
                    rest=tuple(x.name for x in c.source_cols if x.name not in c.selected)
                    h.check(all(x['state']=='SourceOnly' for x in selected_rows(api,lab,c.name,rest).values()),'unselected suffix remains source-only')
                cutoff=len(c.prefix)+len(c.selected)
                h.check(lab.ordered_columns(dst,c)==list(c.prefix)+list(c.selected) and lab.typed_catalog(dst,c,cutoff)==lab.typed_catalog(src,c,cutoff) and lab.check_associations(dst,c),'exact native selected ordinals/type/collation and default-object associations')
                h.check(lab.all_rows(dst,c.name)==expected and lab.physical(dst,c.name)==original,'complete old tuple bytes/multiplicity, historical literal or NULL and physical/native counter unchanged')
                committed=lab.state_columns(dst,names)
                h.check(lab.future_probe(dst,c),'independent native future omitted/default/explicit/NULL and original live allocator preserved')
                h.check(lab.state_columns(dst,names)==committed,'all exact committed native association and allocation identities preserved after future probes')
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'all unrelated catalog/ACL/data unchanged')
                state='committed'
        h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'original source and actual independent backup exact')
        results.append({'case':c.name,'state':state,'checks':h.N-start,'requiredHistoricalCells':c.required_cells})
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated SQL mixed DEFAULT append Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='SqlServer';h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    lab=MultiLab(h);src,dst=lab.names;cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case));names=tuple(c.name for c in cases)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-multi-default-append-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;batcher=None;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create(c,is_source),'COMMIT');lab.insert(node,c,is_source)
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
