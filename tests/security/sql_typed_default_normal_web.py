#!/usr/bin/env python3
"""Normal Web single broad typed DEFAULT append, exact independent native oracle."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from sql_typed_default_native import TypedLab,CASES,GUARD
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_TYPED_DEFAULT_WEB_ONLY'
LABEL='Independently reviewed SQL Server broad typed literal DEFAULT'
DRAFT='Catalog-verified broad typed literal DEFAULT (application-only review)'
EVIDENCE='sqlTypedDefaultEvidenceSha256'
EFFECT='sqlTypedDefaultEffectSha256'
ROWS='sqlTypedDefaultHistoricalRows'
OP='sqlTypedDefaultOperation'
LITERAL='sqlTypedDefaultLiteral'
def literal(c):
    return '('+(('0x'+c.literal[2:].upper()) if c.literal.startswith('0x') else c.literal)+')'
def expected_sql(c):
    d=f'[n] {c.typ}'+(' COLLATE '+c.coll if c.coll else '')+(' NOT NULL' if c.required else ' NULL')
    return f'ALTER TABLE [dbo].[{c.name}] ADD '+d+f' CONSTRAINT [DF_{c.name}] DEFAULT '+literal(c)+';'
def expected_display(c):
    return "-- Application-only exact typed DEFAULT review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)+"\n"
def bound_body(r,writer,c,**overrides):
    d=r['ddl'];echo={EFFECT:d[EFFECT],ROWS:d[ROWS]} if c.required else {}
    return body(r,writer,**{**echo,'existingRowsConfirmed':c.required,**overrides})
def exact_review_diagnostic(r,c):
    # Fixed proof diagnostics only: never print endpoint identities, arbitrary
    # reason contents, actual SQL, connection strings or review capabilities.
    d=r.get('ddl') or {};sql=d.get('sql');expected=expected_sql(c)
    reason=r.get('reason')
    known={None:'none',
        'This DDL is export-only. Review the generated SQL and its dependencies before manual execution.':'prepare_export_only',
        'Exact native typed DEFAULT review not bound to physical endpoints.':'typed_default_physical',
        'Actual destination identity could not be established; export only.':'destination_identity',
        'Required DEFAULT effect is not bound to the exact reviewed operation.':'required_default_effect'}
    return {'eligible':r.get('eligible') is True,'destructive':r.get('destructive') is True,'ddlPresent':bool(d),
        'sqlExact':sql==expected,'expectedSqlSha256':hashlib.sha256(expected.encode()).hexdigest(),
        'actualSqlSha256':hashlib.sha256(sql.encode()).hexdigest() if isinstance(sql,str) else None,
        'typedOperationPresent':d.get(OP) in ('AppendRequired','AppendNullable'),
        'typedEvidencePresent':re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'') or '') is not None,
        'reasonClass':known.get(reason,'other_blocked') if isinstance(reason,(str,type(None))) else 'other_blocked'}

def review(api,h,c,identifier,admitted):
    status,result,p,r=preview(api,[identifier])
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal broad literal DEFAULT preview complete')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected one column plus bound named DEFAULT, no generic dependency/destruction')
    h.check(p['script'].replace('\r\n','\n')==expected_display(c),'exact guarded standalone display, literal bytes/whitespace and native type preserved')
    h.check(p['changes'][0]['selectionGranularity']==(LABEL if admitted else DRAFT),'exact typed single DEFAULT label, no generic fallback')
    if not admitted:h.check(not r['eligible'] and r.get('ddl') is None,'gate closed, no executable review')
    else:
        d=r.get('ddl') or {}
        diag=exact_review_diagnostic(r,c)
        if not (diag['eligible'] and not diag['destructive'] and diag['sqlExact']):
            print('TYPED DEFAULT WEB REVIEW DIAGNOSTIC '+json.dumps({'case':c.name,**diag},sort_keys=True),flush=True)
        h.check(r['eligible'] and not r['destructive'] and d.get('sql')==expected_sql(c),'exact typed executable ADD plus named DEFAULT, no extra SQL')
        h.check(re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None and d.get(OP)==('AppendRequired' if c.required else 'AppendNullable') and d.get(LITERAL)==literal(c),'exact type/value operation and independently bound native evidence')
        if c.required:
            h.check(d.get(ROWS)==3 and re.fullmatch('[0-9a-f]{64}',d.get(EFFECT,'')) is not None and '3 linhas históricas' in r.get('existingRowsEffect','') and literal(c) in r['existingRowsEffect'],'exact required historical count and effect digest with visible typed literal')
        else:h.check(d.get(EFFECT) is None and d.get(ROWS) is None and not r.get('existingRowsEffect'),'nullable historical NULL; future-only DEFAULT requires no historical fill confirmation')
    return r
def exercise(api,lab,cases,names,mode,writer,reader,source,restored,backup):
    h=lab.h;src,dst=lab.names;results=[]
    for c in cases:
        api.compare('ddl');rr=selected_rows(api,lab,c.name,('n',))['n'];assert rr['state']=='SourceOnly'
        identifier=rr['differenceId'] or rr['id'];start=h.N;initial=lab.state_columns(dst,names)
        if c.reject or mode=='closed' and not rr['selectable']:
            if c.reject=='trailing-space':h.check(not rr['selectable'] and 'trailing ASCII space' in rr.get('unsupportedReason',''),'required VARCHAR trailing space explicitly blocked before dispatch')
            refused(api,h,[identifier],writer,c.name);state='blocked' if c.reject else 'closed'
            h.check(lab.state_columns(dst,names)==initial,'rejected or closed broad DEFAULT target exact')
            if c.reject=='trailing-space':h.check(api.req('status')[1].get('applyOutcome') is None,'required VARCHAR trailing space has no native write dispatch')
        else:
            r=review(api,h,c,identifier,mode=='admitted')
            if mode=='closed':api.apply(r,writer,'export-only');state='closed';h.check(lab.state_columns(dst,names)==initial,'closed reviewed operation no mutation')
            else:
                identity=lab.table_identity(dst,c.name);physical=lab.physical(dst,c.name);old=lab.all_rows(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                d=r['ddl']
                wrong=({'backupConfirmed':False},{'existingRowsConfirmed':not c.required})
                wrong+=(({EFFECT:None},{EFFECT:'0'*64},{ROWS:2},{ROWS:4}) if c.required else ({EFFECT:'0'*64},{ROWS:3}))
                for change in wrong:
                    code,e=api.req('apply',bound_body(r,writer,c,**change));h.check(code==409 and isinstance(e.get('code'),str),'invalid exact backup/typed effect/count/history consent rejected')
                code,e=api.req('apply',bound_body(r,reader,c));h.check(code==409 and e.get('code')=='separate_writer','same reader refused predispatch')
                h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'predispatch refusals preserve exact review/native target')
                code,_=api.req('apply',bound_body(r,writer,c));h.check(code==202,'normal typed DEFAULT Apply accepted')
                outcome=api.wait()['applyOutcome'];h.check(outcome['state']=='committed' and outcome['code']=='ok' and outcome['changes']==1,'actual typed single append committed')
                code,e=api.req('apply',bound_body(r,writer,c));h.check(code==409 and e.get('code')=='approval_invalid','exact review effect cannot replay')
                api.compare('ddl');h.check(selected_rows(api,lab,c.name,('n',))['n']['state']=='Equal','fresh normal selected column comparison equal')
                h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.ordinal(dst,c.name)==lab.ordinal(src,c.name) and lab.table_identity(dst,c.name)==identity and lab.physical(dst,c.name)==physical and lab.association_exact(dst,c),'native exact named DEFAULT/codepage/declaration/ordinal original table identity')
                h.check(lab.historical(dst,c,old),'exact historical duplicate rows and native required literal or nullable NULL')
                committed=lab.state_columns(dst,names);association=lab.association(dst,c)
                lab.future(dst,c)
                h.check(lab.state_columns(dst,names)==committed and lab.association(dst,c)==association,'future probes preserve exact native committed state')
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.counter(dst)=='12' and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'unselected metadata/permissions/rows/live counter unchanged')
                state='committed'
        h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(src)==lab.counter(backup)=='12','actual independent original restored target and source unchanged')
        results.append({'case':c.name,'state':state,'checks':h.N-start})
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated SQL broad typed DEFAULT Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='SqlServer';h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    lab=TypedLab(h);src,dst=lab.names;cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case));names=tuple(c.name for c in cases)+(GUARD,)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-typed-default-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;batcher=None;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,is_source),'COMMIT');lab.insert_case(node,c,is_source)
            if c.reject=='collision':lab.tx(dst,lab.batch(f'ALTER TABLE dbo.{GUARD} ADD x int NULL CONSTRAINT DF_{c.name} DEFAULT(17);'),'COMMIT')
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
                        results=exercise(api,lab,cases,names,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restored,backup)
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
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
