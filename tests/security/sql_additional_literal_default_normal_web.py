#!/usr/bin/env python3
"""SQL additional native literal DEFAULT normal Web fixture.

The closed native driver and Web gate remain independent. This file makes no
qualification claim until an actual admitted normal Web execution succeeds.
"""
import argparse
from contextlib import ExitStack
from decimal import Decimal
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from column_direct_null_normal_web import sql_endpoint_diagnostic,sql_diagnostic_digest
from sql_additional_literal_default_typed_native import AdditionalDefaultLab,CASES,GUARD
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_ADDITIONAL_DEFAULT_WEB_ONLY'
LABEL='Independently reviewed SQL Server additional native literal DEFAULT'
DRAFT='Catalog-verified additional native literal DEFAULT (application-only review)'
EVIDENCE='sqlAdditionalDefaultEvidenceSha256'
EFFECT='sqlAdditionalDefaultEffectSha256'
ROWS='sqlAdditionalDefaultHistoricalRows'
OP='sqlAdditionalDefaultOperation'
LITERAL='sqlAdditionalDefaultLiteral'
TYPE='sqlAdditionalDefaultType'
NUMERIC_TYPES={'real','float(53)','money','smallmoney'}
def unwrap(text):
    text=text.strip()
    while text.startswith('(') and text.endswith(')'):text=text[1:-1].strip()
    return text
def canonical_literal(c,observed):
    """Use the independent native source deparser, not the product SQL.

    SQL Server may add a trailing decimal point to a large integer token.
    Admit only that exact native fixed-point spelling after independently
    comparing its mathematical value to the fixed fixture literal. For
    strings retain quotes, escaped apostrophes, Unicode and trailing space.
    """
    assert not c.reject
    raw=unwrap(observed)
    if c.typ in NUMERIC_TYPES:
        sign=''
        if raw[:1] in ('+','-'):
            sign=raw[0];raw=unwrap(raw[1:])
        assert re.fullmatch(r'(?:0|[1-9][0-9]{0,37})(?:\.[0-9]{0,38})?',raw)
        token=('-' if sign=='-' else '')+raw
        assert Decimal(token)==Decimal(c.literal)
    elif c.typ=='varbinary(max)':
        assert re.fullmatch(r'0[xX](?:[0-9A-Fa-f]{2})*',raw) and raw.lower()==c.literal.lower()
        token='0x'+raw[2:].upper()
    else:
        token=raw
        # SQL Server native source deparser may use a lowercase national N
        # prefix; its canonical retained binary text is otherwise exact.
        if token.startswith("n'"):token='N'+token[1:]
        assert token==c.literal
    return '('+token+')'
def native_literal(lab,c):
    observed=lab.admin(lab.names[0],f"SELECT definition FROM sys.default_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.{c.name}') AND name=N'DF_{c.name}';")
    return canonical_literal(c,observed)
def expected_type(c):return c.typ+(' COLLATE '+c.coll if c.coll else '')
def expected_sql(c,literal):
    return f'ALTER TABLE [dbo].[{c.name}] ADD [n] '+expected_type(c)+(' NOT NULL' if c.required else ' NULL')+f' CONSTRAINT [DF_{c.name}] DEFAULT '+literal+';'
def expected_display(c,literal):
    return "-- Application-only exact additional native DEFAULT review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c,literal)+"\n"
def expected_effect(c,literal):
    return f'Todas as 3 linhas históricas revistas passam a apresentar o literal {literal} na nova coluna dbo.{c.name}.n. Os valores são vinculados à revisão.' if c.required else None
def approved(r,writer,c,**overrides):
    d=r['ddl'];echo={EFFECT:d[EFFECT],ROWS:d[ROWS]} if c.required else {}
    return body(r,writer,**{**echo,'existingRowsConfirmed':c.required,**overrides})
def review(api,lab,c,identifier,admitted,literal):
    h=lab.h;status,result,p,r=preview(api,[identifier])
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal additional literal DEFAULT selected preview complete')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and not p['destructiveAllowed'] and not p['dependenciesAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact one selected column with implicit named DEFAULT and review hashes')
    h.check(p['script'].replace('\r\n','\n')==expected_display(c,literal),'exact application-only guarded SQL, native scalar type/collation and full literal preserved')
    h.check(p['changes'][0]['selectionGranularity']==(LABEL if admitted else DRAFT),'separate exact additional native DEFAULT label, no generic fallback')
    if not admitted:h.check(not r['eligible'] and r.get('ddl') is None,'gate closed, no executable additional native DEFAULT review')
    else:
        d=r.get('ddl') or {}
        h.check(r['eligible'] and not r['destructive'] and d.get('sql')==expected_sql(c,literal),'exact native executable ADD and named typed DEFAULT only')
        h.check(re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) and d.get(OP)==('AppendRequired' if c.required else 'AppendNullable') and d.get(LITERAL)==literal and d.get(TYPE)==expected_type(c),'independently bound additional native evidence, exact operation/type/literal')
        if c.required:
            h.check(d.get(ROWS)==3 and re.fullmatch('[0-9a-f]{64}',d.get(EFFECT,'')) and r.get('existingRowsEffect')==expected_effect(c,literal),'exact three historical rows, separate effect digest and visible typed value')
        else:h.check(d.get(EFFECT) is None and d.get(ROWS) is None and not r.get('existingRowsEffect'),'nullable historical values remain NULL, future omitted literal only')
    return r

def terminal(outcome,expected_state,expected_code,expected_changes):
    o=outcome if isinstance(outcome,dict) else {};state=o.get('state');code=o.get('code');n=o.get('changes')
    known={'committed','rejected','rolled_back','unknown'}
    general={'ok','execution_unconfirmed','execution_cancelled','endpoint_changed','stale_plan','separate_writer','approval_invalid','destination_identity','confirmation_required','apply_unconfirmed','plan_blocked'}
    safe=code if isinstance(code,str) and len(code)<=128 and (code in general or re.fullmatch(r'(?:additional_default|sql_additional_default)_[a-z0-9_]+(?::[a-z0-9_]+)?',code)) else None
    return {'expected':{'state':expected_state,'code':expected_code,'changes':expected_changes},
            'actual':{'state':state if isinstance(state,str) and state in known else 'unreported','code':safe,
                      'unrecognizedCodeSha256':sql_diagnostic_digest(code) if code is not None and safe is None else None,
                      'changes':n if type(n) is int and 0<=n<=1000000 else None}}
def failure_readback(lab,c,names,initial,source,restore,backup,old):
    finding={}
    for role,node,prior in (('target',lab.names[1],initial),('source',lab.names[0],source),('restore',backup,restore)):
        try:
            actual=lab.state_columns(node,names);finding[role]=sql_endpoint_diagnostic(prior,actual)
            if role=='target':
                left=next(x for x in prior[1] if x[0]==c.name);right=next(x for x in actual[1] if x[0]==c.name);wanted=next(x for x in source[1] if x[0]==c.name)
                finding[role].update({'selectedNativePhysicalEqual':left[1]==right[1],
                    'selectedOriginalCompleteRowsEqual':left[4]==right[4],'selectedDesiredNativeCatalogEqual':right[3]==wanted[3]})
                if not c.reject:
                    try:
                        value=lab.native_cert(node,c,c.literal) if c.required else 'N'
                        expected_rows='\n'.join(seed+'|'+value for seed in old.splitlines())
                        finding[role]['selectedHistoricalProjectionEqual']=right[4]==expected_rows
                    except Exception as e:finding[role]['historicalProjectionReadErrorType']=type(e).__name__
        except Exception as e:finding[role]={'observed':False,'errorType':type(e).__name__}
    return finding

def exercise(api,lab,cases,names,mode,writer,reader,source,restore,backup,results):
    h=lab.h;src,dst=lab.names;auth_done=set()
    for c in cases:
        start=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);outcome=None
        expected=('blocked',None,0) if c.reject or mode=='closed' else ('committed','ok',1)
        try:
            h.check(old.splitlines()==['-7','-7','9'],'exact duplicate historical native target seeds before additional DEFAULT')
            api.compare('ddl');rr=selected_rows(api,lab,c.name,('n',))['n'];assert rr['state']=='SourceOnly'
            identifier=rr['differenceId'] or rr['id']
            if c.reject or mode=='closed' and not rr['selectable']:
                refused(api,h,[identifier],writer,c.name);kind='blocked' if c.reject else 'closed'
                h.check(lab.state_columns(dst,names)==initial,'invalid/closed additional DEFAULT no native mutation')
            else:
                literal=native_literal(lab,c);r=review(api,lab,c,identifier,mode=='admitted',literal)
                if mode=='closed':api.apply(r,writer,'export-only');kind='closed';h.check(lab.state_columns(dst,names)==initial,'closed reviewed literal leaves target exact')
                else:
                    identity=lab.table_identity(dst,c.name);physical=lab.physical(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                    # Per historical required/nullable operation, not repeated
                    # 18 times. Every case still has its own exact review and
                    # effect binding/replay/native full oracle.
                    if c.required not in auth_done:
                        wrong=({'backupConfirmed':False},{'existingRowsConfirmed':not c.required})
                        wrong+=(({EFFECT:None},{EFFECT:'0'*64},{ROWS:2},{ROWS:4}) if c.required else ({EFFECT:'0'*64},{ROWS:3}))
                        for change in wrong:
                            code,e=api.req('apply',approved(r,writer,c,**change));h.check(code==409 and isinstance(e.get('code'),str),'missing or mismatched exact backup/effect/count/history consent refused')
                        code,e=api.req('apply',approved(r,reader,c));h.check(code==409 and e.get('code')=='separate_writer','same comparison reader refused')
                        h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'predispatch rejected consent preserves exact native state and review')
                        auth_done.add(c.required)
                    code,_=api.req('apply',approved(r,writer,c));h.check(code==202,'normal additional literal DEFAULT Apply accepted')
                    outcome=api.wait().get('applyOutcome')
                    h.check(isinstance(outcome,dict) and outcome.get('state')=='committed' and outcome.get('code')=='ok' and outcome.get('changes')==1,'actual additional native DEFAULT committed one selected column')
                    code,e=api.req('apply',approved(r,writer,c));h.check(code==409 and e.get('code')=='approval_invalid','exact consumed revision/effect cannot replay')
                    api.compare('ddl');h.check(selected_rows(api,lab,c.name,('n',))['n']['state']=='Equal','fresh normal selected declared native DEFAULT equality')
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.ordinal(dst,c.name)==lab.ordinal(src,c.name) and lab.table_identity(dst,c.name)==identity and lab.physical(dst,c.name)==physical,'actual native declaration/type/codepage/default/ordinal and original table IDs exact')
                    h.check(lab.historical(dst,c,old),'complete historical duplicate tuples: required exact native literal, nullable NULL; no source copy')
                    lab.future(dst,c)
                    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.counter(dst)=='12' and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'unselected native metadata/permissions/rows/live allocator unchanged')
                    kind='committed'
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restore and lab.counter(src)==lab.counter(backup)=='12','actual independently restored original target and source exact')
            results.append({'case':c.name,'state':kind,'checks':h.N-start})
        except Exception as failed:
            if outcome is None:
                try:outcome=api.req('status')[1].get('applyOutcome')
                except Exception:outcome=None
            diagnosis={'terminal':terminal(outcome,*expected),'nativeReadback':failure_readback(lab,c,names,initial,source,restore,backup,old),
                       'failureType':type(failed).__name__,'qualificationPassed':False}
            results.append({'case':c.name,'state':'failed','checks':h.N-start,'diagnostics':diagnosis})
            print('DIAGNOSTIC additional literal DEFAULT '+json.dumps(diagnosis,ensure_ascii=True),flush=True)
            raise

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated SQL additional literal DEFAULT normal Web selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='SqlServer';h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    lab=AdditionalDefaultLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);batcher=None
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-default-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;failure=None;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,is_source),'COMMIT');lab.insert_case(node,c,is_source)
            lab.source_exact(src,c)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if a.batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=lab.state_columns(src,names);restore=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored original native catalog, complete old tuples and live allocator')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(engine,n,h.NETS[0])) for n in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection(engine,tp,'dbcmp_reader',h.READ);api.connect(engine,h.connection(engine,sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,cases,names,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restore,backup,results)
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
        receipt={'engine':engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,
            'failureType':failure,'completedMatrix':failure is None and len(results)==len(cases),'checks':h.N,
            'snapshotBatching':batcher.receipt() if batcher is not None else {'enabled':False},'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
