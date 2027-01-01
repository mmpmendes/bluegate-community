#!/usr/bin/env python3
"""Normal Web broad literal DEFAULT ADD required/nullable, exact native oracle.

The future-only SET DEFAULT scope remains outside this fixture and gate.
"""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from column_signed_default_normal_web import pg_public_metadata_safe
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
import pg_broad_default_typed_native as P

SELECTOR='BLUEGATE_F1_PG_BROAD_DEFAULT_ADD_WEB_ONLY'
CASES=P.CASES[:2]
LABEL='Independent PostgreSQL broad literal DEFAULT (typed review)'
EVIDENCE='pgBroadDefaultEvidenceSha256'
OP='pgBroadDefaultOperation'
TERMINAL='pg_broad_default_commit_verified'
CANONICAL=(
 ('pg_catalog.bool','true::pg_catalog.bool'),
 ('pg_catalog.uuid',"E'12345678-0123-4567-89ab-0123456789ab'::pg_catalog.uuid"),
 ('pg_catalog.text',"E'Å漢𝄞 O''Reilly '::pg_catalog.text"),
 ('pg_catalog.bytea',r"E'\\xff000100'::pg_catalog.bytea"),
 ('pg_catalog.numeric',"E'1234567890123456789012345678901234.123456'::pg_catalog.numeric"),
 ('pg_catalog.date',"E'2024-02-29'::pg_catalog.date"),
 ('pg_catalog.time',"E'12:34:56.123456'::pg_catalog.time"),
 ('pg_catalog.timestamp',"E'2024-02-29T12:34:56.123456'::pg_catalog.timestamp"),
 ('pg_catalog.timestamptz',"E'2024-02-29T07:04:56.123456+00'::pg_catalog.timestamptz"),
)
def required(name):
    assert name in CASES
    return name==CASES[0]
def expected_commands(lab,name):
    assert name in CASES and len(P.FIELDS)==len(CANONICAL)==9
    return tuple(f'ALTER TABLE "{lab.schema}"."{name}" ADD COLUMN "{f.name}" {typ} DEFAULT {literal} '+('NOT NULL;' if required(name) else 'NULL;') for f,(typ,literal) in zip(P.FIELDS,CANONICAL))
def expected_effect(name):
    return 'PostgreSQL: serão adicionadas as colunas '+('NOT NULL' if required(name) else 'NULL')+        ' com os DEFAULT revistos em todas as linhas existentes e futuras inserções omissas: '+        '; '.join(f.name+' = '+literal for f,(_,literal) in zip(P.FIELDS,CANONICAL))+        '. Os valores e o histórico anteriores do destino permanecem intactos. Não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.'
def missing_payload(column,expected):
    # PostgreSQL array_send: one dimension, no NULL, declared element type,
    # dimension length one and lower bound one, then exact native binary send.
    raw=bytes.fromhex(column['missingBytes'] or '')
    if not column['missing'] or len(raw)<24:return False
    header=[int.from_bytes(raw[i:i+4],'big',signed=True) for i in range(0,24,4)]
    return header==[1,0,int(column['raw']['atttypid']),1,1,len(raw)-24] and 'V'+raw[24:].hex()==expected
def reviewed_body(r,writer,**overrides):return body(r,writer,**{'existingRowsConfirmed':True,**overrides})
def review(api,lab,name,selected):
    h=lab.h;status,res,p,r=preview(api,selected)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal broad DEFAULT selected preview complete')
    commands=expected_commands(lab,name);wanted_script='-- PostgreSQL typed broad literal DEFAULT review; use only eligible Apply.\n'+'\n'.join('-- '+q for q in commands)+'\n'
    h.check(set(p['requested'])==set(p['included'])==set(selected) and len(p['changes'])==len(selected)==9 and not p['addedDependencies'] and not p['destructiveAllowed'] and not p['dependenciesAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'nine exact selected ordinal IDs and bound review hashes')
    h.check(p['script']==wanted_script,'exact ordered commented SQL type/literal/nullability, no standalone or generic fallback')
    d=r.get('ddl') or {}
    h.check(r['eligible'] is True and not r['destructive'] and d.get('sql')=='\n'.join(commands) and all(c['selectionGranularity']==LABEL for c in p['changes']),'normal exact typed executable SQL and admitted label')
    h.check(re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None and d.get(OP)==('addRequiredDefault' if required(name) else 'addNullableDefault'),'exact independent native evidence and required/nullable operation')
    h.check(r.get('existingRowsEffect')==expected_effect(name),'visible exact ordered typed literals and history effect for both required and nullable append; no claim of preview row count')
    h.check('pgBroadDefaultAffected' not in d and 'pgBroadDefaultHistoricalRows' not in d,'no invented historical row count from metadata-only review')
    pg_public_metadata_safe(api,lab,('preview','review','status','history'))
    return r

def digest(value):
    return hashlib.sha256(json.dumps(value,ensure_ascii=True,sort_keys=True,separators=(',',':')).encode('utf-8')).hexdigest()
def terminal_diagnostic(outcome):
    value=outcome if isinstance(outcome,dict) else {}
    state=value.get('state');code=value.get('code');changes=value.get('changes')
    known={'committed','rejected','rolled_back','unknown'}
    known_codes={'execution_unconfirmed','execution_cancelled','endpoint_changed','stale_plan','separate_writer','approval_invalid','destination_identity','confirmation_required','apply_unconfirmed','plan_blocked'}
    safe_code=code if isinstance(code,str) and (code in known_codes or re.fullmatch(r'pg_broad_default_[a-z_]+(?::[a-z_]+)?',code)) and len(code)<=128 else None
    return {'expected':{'state':'committed','code':TERMINAL,'changes':9},
            'actual':{'state':state if isinstance(state,str) and state in known else 'unreported','code':safe_code,
                      'unrecognizedCodeSha256':digest(code) if code is not None and safe_code is None else None,
                      'changes':changes if type(changes) is int and 0<=changes<=1000000 else None}}
def logical_columns(columns):
    return [{k:c[k] for k in ('ordinal','name','type','nullable','default')} for c in columns]
def endpoint_diagnostic(prior,actual):
    # Complete native snapshots are compared byte/structure exactly. Export
    # only digests and booleans/counts; never raw tuples, AST, endpoints or
    # marker/credential values. This is observation, not terminal admission.
    return {'observed':True,'fullStateEqual':actual==prior,
            'rawStateEqual':actual[0]==prior[0],'rawColumnsEqual':actual[1]==prior[1],
            'toastEqual':actual[2]==prior[2],'completeRowsEqual':actual[3]==prior[3],
            'beforeStateSha256':digest(prior),'observedStateSha256':digest(actual),
            'beforeRowsSha256':digest(prior[3]),'observedRowsSha256':digest(actual[3]),
            'beforeColumnsSha256':digest(prior[1]),'observedColumnsSha256':digest(actual[1]),
            'observedColumnCount':len(actual[1]),'observedRowCount':len(actual[3])}
def target_projection(prior,actual,source,expected):
    wanted=tuple(sorted(row+':'+':'.join(expected) for row in prior[3]))
    return {'logicalDeclarationMatchesDesiredSource':logical_columns(actual[1])==logical_columns(source[1]),
            'completeRowsMatchExpectedHistoricalProjection':actual[3]==wanted,
            'nativePrefixRawEqual':actual[1][:len(prior[1])]==prior[1],
            'stableMainHeapIdentity':P.stable_main(prior[2],actual[2]),
            'nativeToastOwned':P.ordinary_toast(actual[2]),
            'nativeToastAbsent':P.no_toast(actual[2]),
            'globalSecurityKeepMarkerEqual':actual[0][0][1:]==prior[0][0][1:] and actual[0][1]==prior[0][1]}
def failure_readback(lab,name,initial,source,restore,backup,expected):
    result={}
    for role,node,prior in (('target',lab.names[1],initial),('source',lab.names[0],source),('restore',backup,restore)):
        try:
            actual=lab.metadata(node,name)
            result[role]=endpoint_diagnostic(prior,actual)
            if role=='target':result[role].update(target_projection(prior,actual,source,expected))
        except Exception as e:
            # Preserve the original failed assertion; attempt the remaining
            # independent endpoints even if one read itself fails. No retry
            # of DDL and no claim of unchanged state from missing evidence.
            result[role]={'observed':False,'errorType':type(e).__name__}
    return result

def exercise(api,lab,name,mode,writer,reader,source,restore,backup,results):
    h=lab.h;src,dst=lab.names;initial=lab.metadata(dst,name);start=h.N
    expected=[lab.literal(src,f) for f in P.FIELDS]
    asts=source[1][2:]
    h.check(len(asts)==9 and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 for c in asts),'actual independent singleton native CONST trees')
    h.check(P.ordinary_toast(source[2]) and P.no_toast(initial[2]) and P.no_toast(restore[2]),'native source owned TOAST, target and actual restore none')
    h.check(len(initial[3])==3 and len(set(initial[3]))==2 and expected[0]=='V01' and all(row.split(':')[2]=='V00' for row in source[3]),'actual duplicate old target rows; source old flag false differs from current true default')
    h.check(asts[0]['missing'] and missing_payload(asts[0],'V00') and not missing_payload(asts[0],expected[0]),'source historical missing flag differs from desired current value; no source historical data copied')
    api.compare('ddl');cols=[f.name for f in P.FIELDS];rp=selected_rows(api,lab,name,cols);assert all(x['state']=='SourceOnly' for x in rp.values())
    ids=[rp[c]['differenceId'] or rp[c]['id'] for c in reversed(cols)]
    refused(api,h,ids[:-1],writer,'omits first native ordinal from complete broad DEFAULT suffix')
    h.check(lab.metadata(dst,name)==initial,'skipped ordinal no mutation')
    api.compare('ddl')
    if mode=='closed':
        refused(api,h,ids,writer,'closed broad DEFAULT gate')
        h.check(lab.metadata(dst,name)==initial,'closed target raw metadata and complete old rows unchanged');kind='closed'
    else:
        r=review(api,lab,name,ids)
        for wrong in ({'backupConfirmed':False},{'existingRowsConfirmed':False},{'reviewHash':'0'*64}):
            code,e=api.req('apply',reviewed_body(r,writer,**wrong));h.check(code==409 and isinstance(e.get('code'),str),'backup, explicit historical effect or review digest mismatch rejected predispatch')
        code,e=api.req('apply',reviewed_body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same comparison reader refused')
        h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.metadata(dst,name)==initial,'predispatch refusal preserves exact review and native target')
        code,_=api.req('apply',reviewed_body(r,writer));h.check(code==202,'normal broad ADD DEFAULT Apply accepted')
        outcome=None
        try:
            outcome=api.wait().get('applyOutcome');h.check(isinstance(outcome,dict) and outcome.get('state')=='committed' and outcome.get('code')==TERMINAL and outcome.get('changes')==9,'actual native committed nine-column broad typed append')
            code,e=api.req('apply',reviewed_body(r,writer));h.check(code==409 and e.get('code')=='approval_invalid','consumed exact historical review cannot replay')
            pg_public_metadata_safe(api,lab,('status','history'))
            api.compare('ddl');h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,name,cols).values()),'fresh normal compare exact nine declared types/defaults')
            after=lab.metadata(dst,name)
            h.check(lab.case_logical(src,name)==lab.case_logical(dst,name) and after[1][:2]==initial[1],'native exact declared ordered type/default/nullability and raw prefix unchanged')
            h.check(P.stable_main(initial[2],after[2]) and P.ordinary_toast(after[2]),'original main relation/file/owner stable and correct newly owned TOAST/index')
            wanted=tuple(sorted(row+':'+':'.join(expected) for row in initial[3]))
            h.check(after[3]==wanted and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 and c['defaultOid'] is not None for c in after[1][2:]),'every original tuple preserved plus all nine current native literals; exact raw current CONSTs, no source copy')
            h.check(all(missing_payload(column,value) for column,value in zip(after[1][2:],expected)),'every new native missing array contains exactly the current typed default binary bytes, required AND nullable')
            h.check(all(c['nullable']==(not required(name)) for c in after[1][2:]),'exact native appended NOT NULL or nullable declaration')
            h.check(lab.omitted_rollback(dst,name)==expected and lab.metadata(dst,name)==after,'future omitted insertion exact native binary literals with complete rollback')
            n=lab.qname(name)
            # Nullable ADD DEFAULT differs from SQL Server: historical logical
            # values are the default, but a future explicit NULL is still NULL.
            if required(name):
                lab.reject(dst,f'INSERT INTO {n}(id,old_value,flag) VALUES(9192,NULL,NULL);',OWNER,'null value')
            else:
                got=lab.tx(dst,f"INSERT INTO {n}(id,old_value,flag) VALUES(9192,NULL,NULL); SELECT CASE WHEN flag IS NULL THEN 'N' ELSE 'V' END FROM {n} WHERE id=9192;",'ROLLBACK')
                h.check(got=='N','nullable explicit future NULL remains NULL rather than current DEFAULT')
            h.check(lab.metadata(dst,name)==after,'future explicit NULL probe leaves native committed state unchanged')
            h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],'unselected native security/keep-sentinel and marker exact')
            h.check(lab.metadata(src,name)==source and lab.metadata(backup,name)==restore,'source and actual independent restored backup metadata/history/rows/TOAST unchanged')
            kind='committed'
        except Exception as failed:
            diagnosis={'terminal':terminal_diagnostic(outcome),'nativeReadback':failure_readback(lab,name,initial,source,restore,backup,expected),
                       'failureType':type(failed).__name__,'qualificationPassed':False}
            results.append({'case':name,'state':'failed','checks':h.N-start,'diagnostics':diagnosis})
            print('DIAGNOSTIC broad DEFAULT Apply '+json.dumps(diagnosis,ensure_ascii=True),flush=True)
            raise
    if kind=='closed':h.check(lab.metadata(src,name)==source and lab.metadata(backup,name)==restore,'source and actual independent restored backup metadata/history/rows/TOAST unchanged')
    results.append({'case':name,'state':kind,'checks':h.N-start,'nativeOldRows':len(initial[3])})

def one(h,root,frozen,out,name,mode,results):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    engine='PostgreSql';lab=P.BroadDefaultLab(h,engine);src,dst=lab.names;made=False;log=out/(name+'-web.log')
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.metadata(src,name);restore=lab.metadata(backup,name);initial=lab.metadata(dst,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restore[3],'actual independent restored original logical schema and complete old typed rows')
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
                        exercise(api,lab,name,mode,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restore,backup,results)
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
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')
def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=CASES);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated PG broad DEFAULT ADD normal Web selector required')
    cases=tuple(c for c in CASES if not a.case or c in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-default-add-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:
        for name in cases:one(h,root,frozen,out,name,a.mode,results)
    except Exception as e:failure=type(e).__name__;raise
    finally:
        receipt={'engine':'PostgreSql','candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'failureType':failure,'completedMatrix':failure is None and len(results)==len(cases),'checks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
