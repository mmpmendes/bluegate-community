#!/usr/bin/env python3
"""Normal Web explicit preserve historical NULL ADD then SET; closed/trial fixture."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
import pg_preserve_history_default_native as N
from pg_additional_default_normal_web import missing_payload,reviewed_body
from column_append_normal_web import preview,selected_rows,body
from column_signed_default_normal_web import pg_public_metadata_safe
from pg_broad_append_typed_native import ordinary_toast,no_toast,stable_main
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_PRESERVE_NULL_DEFAULT_WEB_ONLY'
CASES=N.CASES
INTENT='preserve_new_nullable_rows_as_null'
DRAFT='Catalog-verified PostgreSQL preserve historical NULL (application-only review)'
LABEL='Independently reviewed PostgreSQL preserve historical NULL'
EFFECT='pgPreserveHistoryDefaultEffectSha256'
ROWS='pgPreserveHistoryDefaultRows'


def expected_commands(lab,name):
    n=f'"{lab.schema}"."{name}"';q=f'ALTER TABLE {n} '
    fields=list(lab.fields(name));types=('int4','float4','int8','bool');literals=("'7'::pg_catalog.int4","'2.5'::pg_catalog.float4","'8'::pg_catalog.int8",'true::pg_catalog.bool')
    return tuple(q+f'ADD COLUMN "{f.name}" pg_catalog.{typ} NULL;' for f,typ in zip(fields,types))+tuple(q+f'ALTER COLUMN "{f.name}" SET DEFAULT {lit};' for f,lit in zip(fields,literals))


def explicit_preview(api,ids,intent=INTENT,**overrides):
    status,error=api.req('preview',{'mode':'ddl','selected':ids,'historicalDefaultIntent':intent,**overrides})
    if status!=202:return status,error,None,None
    result=api.wait()
    if result.get('state')!='complete':return status,result,None,None
    ps,p=api.req('preview');rs,r=api.req('review');assert ps==rs==200
    return status,result,p,r


SCRIPT_HEADER='-- PostgreSQL explicit preserve historical NULL; application-only atomic two-phase review.'


def command_diagnostic(lab,name,plan,commands,admitted):
    # Only show the safe shape of synthetic numeric/boolean fixture commands.
    # Unexpected text is represented by length and digest, not raw content.
    expected=[SCRIPT_HEADER,*('-- '+c for c in commands)];actual=plan.get('script','').splitlines()
    prefix=re.escape(f'-- ALTER TABLE "{lab.schema}"."{name}" ')
    escaped_names='|'.join(re.escape(f.name) for f in lab.fields(name));key=f'"(?:{escaped_names})"'
    typ=r'(?:pg_catalog\.)?[a-zA-Z0-9_]+'
    value=r"(?:E?'[-+0-9.eE]+'|true|false)(?:::[a-zA-Z0-9_.]+)?"
    safe=re.compile(prefix+rf'(?:ADD COLUMN {key} {typ} NULL;|ALTER COLUMN {key} SET DEFAULT {value};)')
    def display(line):
        if line is None or line==SCRIPT_HEADER or safe.fullmatch(line):return line
        return {'sha256':hashlib.sha256(line.encode()).hexdigest(),'length':len(line)}
    count=max(len(actual),len(expected));diff=[]
    for i in range(count):
        a=actual[i] if i<len(actual) else None;e=expected[i] if i<len(expected) else None
        if a!=e:diff.append({'line':i+1,'expected':display(e),'actual':display(a)})
    labels=[c.get('selectionGranularity') for c in plan.get('changes',[])]
    wanted=LABEL if admitted else DRAFT
    def label(value):
        return value if value in (LABEL,DRAFT,None) else {'sha256':hashlib.sha256(str(value).encode()).hexdigest()}
    return {'expectedCommandCount':len(commands),'actualScriptLines':len(actual),'exactScript':plan.get('script')=='\n'.join(expected)+'\n',
            'differences':diff,'expectedLabel':wanted,'actualLabels':[label(x) for x in labels],'exactLabels':all(x==wanted for x in labels)}


def safe_preview_diagnostic(status,outcome,plan,review):
    if not isinstance(outcome,dict):outcome={}
    message=outcome.get('message')
    code=outcome.get('code') or (message.partition(':')[0] if isinstance(message,str) else None)
    if not isinstance(code,str) or not re.fullmatch('[a-z0-9_]+',code):code=None
    return {'http':status,'state':outcome.get('state'),'code':code,'hasPreview':outcome.get('hasPreview'),'planReturned':plan is not None,'reviewReturned':review is not None}


def prepare_readonly_target(lab,node,name):
    # Synthetic disposable fixture only. Product only observes pre-existing
    # rights, never grants them. Keep selected table and schema ACL NULL.
    acl=f"SELECT NOT has_schema_privilege(n.oid,'USAGE') AND NOT has_table_privilege(c.oid,'SELECT') AND c.relacl IS NULL AND n.nspacl IS NULL FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{lab.schema}' AND c.relname='{name}';"
    lab.h.check(lab.login(node,acl,'dbcmp_reader')=='t','ordinary fixture metadata reader has no row access without any selected ACL changes')
    lab.admin(node,'GRANT pg_read_all_data TO dbcmp_reader WITH INHERIT TRUE; GRANT pg_read_all_data TO dbcmp_reader WITH SET FALSE;',False)
    profile=f"""SELECT current_user=session_user AND m.inherit_option AND NOT m.set_option AND NOT m.admin_option AND g.rolname='pg_read_all_data' AND
    (SELECT count(*) FROM pg_auth_members x WHERE x.member=r.oid)=1 AND has_schema_privilege(n.oid,'USAGE') AND NOT has_schema_privilege(n.oid,'CREATE') AND
    has_table_privilege(c.oid,'SELECT') AND NOT has_table_privilege(c.oid,'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER') AND c.relacl IS NULL AND n.nspacl IS NULL
FROM pg_roles r JOIN pg_auth_members m ON m.member=r.oid JOIN pg_roles g ON g.oid=m.roleid
JOIN pg_namespace n ON n.nspname='{lab.schema}' JOIN pg_class c ON c.relnamespace=n.oid AND c.relname='{name}' WHERE r.rolname=current_user;"""
    lab.h.check(lab.login(node,profile,'dbcmp_reader')=='t','actual independent target reader has exact inherited read-only built-in data membership; no write/SET/admin or selected ACL change')
    expect='0' if name in (CASES[2],CASES[5]) else '3'
    lab.h.check(lab.login(node,f'SELECT count(*) FROM ONLY {lab.qname(name)};', 'dbcmp_reader')==expect,'actual independent reader can read every target row including exact zero')


def exercise(api,lab,name,old,mode,writer,reader):
    h=lab.h;dst=lab.names[1];names=[f.name for f in lab.fields(name)];api.compare('ddl')
    status,page=api.req('ddl/page?filter=All&offset=0&limit=100&search='+name);assert status==200
    rows={x['row']['key']['name']:x for x in page['rows'] if x['row']['key'].get('parent')==name and x['row']['key']['kind']=='Column' and x['row']['key']['name'] in names}
    h.check(set(rows)==set(names) and all(x['row']['state']=='SourceOnly' for x in rows.values()),'full new nullable DEFAULT suffix observed')
    ids=[rows[n]['row']['differenceId'] or rows[n]['row']['id'] for n in reversed(names)];positive=name!=CASES[4]
    h.check(all(x['canChooseHistoricalDefaultPreserve']==positive for x in rows.values()),'candidate choice independent of ordinary selectable path')
    h.check(all(x['historicalDefaultPreserveWebQualified']==(mode=='admitted') for x in rows.values()),'server qualification flag matches exact fixture mode, independent of actionable row evidence')
    if not positive:
        status,error,_,_=explicit_preview(api,ids);h.check(status==409 and error.get('code')=='historical_default_intent' and lab.complete(dst,name)==old,'required mixed member exact fail closed');return 'invalid'
    for separate,overrides in [(ids,{'intent':'fill_new_nullable_rows_with_default'}),(ids,{'includeDependencies':True})]+([(ids[:-1],{})] if len(ids)>1 else []):
        status,e,_,_=explicit_preview(api,separate,**overrides);h.check(status==409 and e.get('code')=='historical_default_intent','partial/opposite intent/dependency rejected')
    if name==CASES[0] and rows[names[0]]['row'].get('selectable'):
        status,result,p,r=preview(api,ids)
        # The strict ordinary paths can refuse this specialized row-reader
        # profile; either outcome must never silently select preserve mode.
        if p is not None:h.check(status==202 and result['state']=='complete' and not p.get('historicalDefaultIntent') and 'preserve historical NULL' not in p['script'],'ordinary PostgreSQL default remains its own historical behavior')
        else:h.check(status in (400,409,422) or status==202 and result.get('state')=='blocked' and not result.get('hasPreview'),'ordinary path may reject specialized reader but cannot silently select preserve mode')
    status,res,p,r=explicit_preview(api,ids);commands=expected_commands(lab,name);admitted=mode=='admitted';count=len(old[3]);digest=p.get('historicalDefaultEffectSha256') if p else None
    print('Explicit preserve preview diagnostic: '+json.dumps(safe_preview_diagnostic(status,res,p,r)),flush=True)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None and p.get('historicalDefaultIntent')==INTENT,'explicit normal read-only review complete')
    h.check(p['requested']==p['included']==sorted(ids) and len(p['changes'])==len(ids) and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact immutable full suffix selection and hashes')
    command_check=command_diagnostic(lab,name,p,commands,admitted)
    print('Explicit preserve command diagnostic: '+json.dumps(command_check),flush=True)
    h.check(command_check['exactScript'] and command_check['exactLabels'],'exact ordered ADD all then SET all native commands')
    h.check(p.get('historicalDefaultRows')==count and isinstance(digest,str) and re.fullmatch('[0-9a-f]{64}',digest) and f'{count} linhas históricas' in r.get('existingRowsEffect',''),'actual independent read-only binary count/digest and typed reviewed historical effect')
    pg_public_metadata_safe(api,lab,('preview','review','status','history'))
    args={'historicalDefaultIntent':INTENT,EFFECT:digest,ROWS:count,'existingRowsConfirmed':True}
    if not admitted:
        h.check(not r['eligible'] and r.get('ddl') is None,'read-only review remains non-executable despite positive actual evidence')
        code,e=api.req('apply',body(r,writer,**args));h.check(code==409 and e.get('code')=='approval_invalid' and lab.complete(dst,name)==old,'closed effect refuses Apply without target mutation');return 'closed'
    d=r.get('ddl') or {};h.check(r['eligible'] and d.get('sql')=='\n'.join(commands) and d.get('pgAdditionalDefaultOperation')=='preserveHistoricalNull' and d.get('pgPreserveHistoryDefaultIntent')==INTENT and d.get(EFFECT)==digest and d.get(ROWS)==count and d.get('requiredDatabasePrincipal')==OWNER,'exact qualified owner-bound spec and consent values')
    for wrong in ({'historicalDefaultIntent':None},{'historicalDefaultIntent':'fill_new_nullable_rows_with_default'},{EFFECT:'0'*64},{ROWS:count+1},{'existingRowsConfirmed':False},{'backupConfirmed':False}):
        code,e=api.req('apply',body(r,writer,**{**args,**wrong}));h.check(code==409 and isinstance(e.get('code'),str),'changed/missing intent, count, digest or consent denied')
    code,e=api.req('apply',body(r,reader,**args));h.check(code==409 and e.get('code')=='separate_writer','same comparison reader refused')
    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.complete(dst,name)==old,'invalid confirmations preserve sealed review and raw target')
    late=name==CASES[5]
    if late:lab.tx(dst,f'INSERT INTO {lab.qname(name)}(id,old_real) VALUES(777,NULL);','COMMIT')
    code,_=api.req('apply',body(r,writer,**args));h.check(code==202,'normal exact effect Apply accepted')
    out=api.wait().get('applyOutcome');h.check(out and out.get('state')==('rejected' if late else 'committed') and out.get('code')==('pg_additional_default_web_stale_plan' if late else 'pg_preserve_history_default_commit_verified') and out.get('changes')==(0 if late else len(ids)),'exact terminal stale refusal or committed preservation')
    code,e=api.req('apply',body(r,writer,**args));h.check(code==409 and e.get('code')=='approval_invalid','sealed review consumed, replay blocked')
    api.compare('ddl');h.check(all(x['state']==('SourceOnly' if late else 'Equal') for x in selected_rows(api,lab,name,names).values()),'fresh normal comparison matches terminal result')
    return 'late-stale' if late else 'committed'


def run_case(h,root,frozen,out,name,mode):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=N.Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N;log=out/(name+'-web.log');base=len(lab.base(name));extra=name==CASES[3]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);prepare_readonly_target(lab,dst,name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restored=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restored[3],'actual independent restore of exact old logical declarations and complete native binary rows')
        clusters=[lab.admin(n,'SELECT system_identifier FROM pg_catalog.pg_control_system();') for n in (src,dst,backup)]
        h.check(len(set(clusters))==3 and all(clusters),'three physically distinct PostgreSQL clusters')
        expected=tuple(lab.literal(src,f) for f in lab.fields(name));source_tail=source[1][base:]
        h.check(expected==N.CURRENT[:len(expected)] and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 and missing_payload(c,old) and not missing_payload(c,new) for c,old,new in zip(source_tail,N.OLD,expected)),'independent current native send and distinct source old history')
        h.check(all(ordinary_toast(x[2]) if extra else no_toast(x[2]) for x in (source,initial,restored)),'existing native TOAST scope unchanged before execution')
        h.check(len(initial[3])==(0 if name in (CASES[2],CASES[5]) else 3) and (len(initial[3])==0 or len(set(initial[3]))==2 and any('V80000000' in r for r in initial[3])),'exact original count, duplicate signed zero values and NULL')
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
                        outcome=exercise(api,lab,name,initial,mode,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
        after=lab.complete(dst,name)
        if outcome=='committed':
            h.check(lab.case_logical(dst,name)==lab.case_logical(src,name) and [c['ordinal'] for c in after[1]]==list(range(1,base+len(expected)+1)),'exact native nullable suffix, defaults and ordinal')
            h.check(after[1][:base]==initial[1] and after[4][:base]==initial[4] and after[5]==initial[5] and stable_main(initial[2],after[2]) and initial[2]==after[2],'old raw revisions, ACL, heap and existing TOAST unchanged')
            h.check(after[3]==tuple(sorted(r+':'+':'.join(['N']*len(expected)) for r in initial[3])),'complete old binary rows with new historical NULLs only')
            h.check(all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 and c['defaultOid'] is not None and not c['missing'] and c['missingBytes'] is None and c['nullable'] for c in after[1][base:]),'native current attrdef but no historical missing values')
            h.check(tuple(lab.future_probe(dst,name))==expected and lab.future_probe(dst,name,True)==['N']*len(expected) and lab.complete(dst,name)==after,'future defaults/explicit NULL independent probes rolled back')
        elif outcome=='late-stale':
            h.check(after[3]==('V00000309:N',) and after[:3]==initial[:3] and after[4:]==initial[4:],'only legitimate late row retained, no ADD/SET or collateral metadata changes')
        else:h.check(after==initial,'closed or invalid selection entire raw state unchanged')
        h.check(lab.complete(src,name)==source and lab.complete(backup,name)==restored,'actual source and independent restored complete raw catalog/revisions and values unchanged')
        h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],'unselected security and keep sentinel unchanged')
        return {'case':name,'mode':mode,'state':outcome,'checks':h.N-n0,'webLogSha256':sha(log)}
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
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--case',action='append',choices=CASES);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated preserve historical NULL normal Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src);cases=tuple(a.case or CASES);assert len(set(cases))==len(cases)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-preserve-history-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for name in cases:results.append(run_case(h,root,frozen,out,name,a.mode))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'mode':a.mode,'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,'scope':'Explicit preserve historical NULL normal Web closed/trial only; independent physical readback, actual late row after review'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
