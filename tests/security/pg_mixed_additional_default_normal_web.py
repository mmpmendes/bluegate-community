#!/usr/bin/env python3
"""Normal Web mixed ordered DEFAULT/no-default group; closed/trial fixture."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
import pg_mixed_additional_default_typed_native as N
from pg_additional_default_normal_web import missing_payload,reviewed_body
from column_append_normal_web import preview,refused,selected_rows
from column_signed_default_normal_web import pg_public_metadata_safe
from pg_broad_append_typed_native import ordinary_toast,no_toast,stable_main
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_MIXED_ADDITIONAL_DEFAULT_WEB_ONLY'
CASES=N.CASES
LABEL='Independent PostgreSQL mixed literal DEFAULT suffix (typed review)'
EVIDENCE='pgAdditionalDefaultEvidenceSha256'
OP='pgAdditionalDefaultOperation'
PENDING='pgMixedDefaultOwnerRowsPending'
EMPTY='pgMixedDefaultRequiresEmpty'
TERMINAL='pg_mixed_default_commit_verified'
REJECTED='pg_mixed_default_web_owner_scope'


def expected_commands(lab,name):
    n=f'"{lab.schema}"."{name}"';q=f'ALTER TABLE {n} ADD COLUMN '
    return (q+'"new_int" pg_catalog.int4 DEFAULT \'7\'::pg_catalog.int4 NULL;',
            q+'"new_real" pg_catalog.float4 DEFAULT \'2.5\'::pg_catalog.float4 NOT NULL;',
            q+'"new_bigint" pg_catalog.int8 DEFAULT \'8\'::pg_catalog.int8 NOT NULL;',
            q+'"new_flag" pg_catalog.bool '+('NOT NULL;' if lab.required_no_default(name) else 'NULL;'))


def expected_effect(lab,name):
    required=lab.required_no_default(name)
    return ('PostgreSQL: sufixo misto ordenado. '+('O destino tem de estar vazio por incluir NOT NULL sem DEFAULT. A contagem ainda não foi verificada; qualquer linha existente ou tardia impede a operação. ' if required else
            'Cada DEFAULT revisto será aplicado a todas as linhas existentes; colunas NULL sem DEFAULT terão NULL. ')+
            "new_int NULL DEFAULT 7::pg_catalog.int4; new_real NOT NULL DEFAULT '2.5'::pg_catalog.float4; new_bigint NOT NULL DEFAULT 8::pg_catalog.int8; new_flag "+('NOT NULL' if required else 'NULL')+' sem DEFAULT'+
            '. Mantêm-se os valores e histórico anteriores do destino; não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.')


def review(api,lab,name,ids):
    h=lab.h;status,res,p,r=preview(api,ids);commands=expected_commands(lab,name)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal complete mixed metadata-only review')
    h.check(set(ids)==set(p['requested'])==set(p['included']) and p['requested']==sorted(ids) and len(p['changes'])==len(ids)==4 and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'canonical complete four-column exact ordered review and script digest')
    h.check(p['script']=='-- PostgreSQL typed mixed ordered DEFAULT suffix review; use only eligible Apply.\n'+'\n'.join('-- '+q for q in commands)+'\n' and all(c['selectionGranularity']==LABEL for c in p['changes']),'exact typed mixed sequence and application-only SQL')
    d=r.get('ddl') or {};required=lab.required_no_default(name)
    h.check(r['eligible'] and not r['destructive'] and d.get('sql')=='\n'.join(commands) and d.get(OP)=='addMixedDefault' and d.get(PENDING) is True and d.get(EMPTY) is required and d.get('requiredDatabasePrincipal')==OWNER and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None,'distinct mixed operation, exact native evidence, pending owner rows and required empty context')
    h.check(r.get('existingRowsEffect')==expected_effect(lab,name) and 'pgAdditionalDefaultHistoricalRows' not in d and 'pgAdditionalDefaultAffected' not in d and any('does NOT attest row count' in str(w) for w in p.get('warnings',[])),'exact reviewed per-column effect and no fictitious row count or empty proof')
    pg_public_metadata_safe(api,lab,('preview','review','status','history'));return r


def exercise(api,lab,name,old,mode,writer,reader):
    h=lab.h;dst=lab.names[1];names=[f.name for f in lab.fields(name)];api.compare('ddl');rows=selected_rows(api,lab,name,names)
    h.check(all(x['state']=='SourceOnly' for x in rows.values()),'mixed required/nullable/default/no-default source suffix observed')
    ids=[rows[n]['differenceId'] or rows[n]['id'] for n in reversed(names)]
    refused(api,h,ids[:-1],writer,'partial mixed selected suffix refused');h.check(lab.complete(dst,name)==old,'partial selection no native mutation');api.compare('ddl')
    if mode=='closed':
        refused(api,h,ids,writer,'closed mixed native scope refuses normal review');h.check(lab.complete(dst,name)==old,'closed mixed target unchanged');return 'closed'
    r=review(api,lab,name,ids)
    for wrong in ({'backupConfirmed':False},{'existingRowsConfirmed':False},{'reviewHash':'0'*64}):
        code,e=api.req('apply',reviewed_body(r,writer,**wrong));h.check(code==409 and isinstance(e.get('code'),str),'backup, historical effect or exact review hash rejection')
    code,e=api.req('apply',reviewed_body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same comparison reader refused')
    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.complete(dst,name)==old,'predispatch rejects preserve sealed review and raw target')
    if name==CASES[3]:lab.tx(dst,f'INSERT INTO {lab.qname(name)}(id,old_real) VALUES(777,NULL);','COMMIT')
    rejected=name in (CASES[2],CASES[3]);expected='rejected' if rejected else 'committed'
    status,_=api.req('apply',reviewed_body(r,writer));h.check(status==202,'normal mixed Apply accepted for actual owner witness/native dispatch')
    outcome=api.wait().get('applyOutcome')
    h.check(isinstance(outcome,dict) and outcome.get('state')==expected and outcome.get('code')==(REJECTED if rejected else TERMINAL) and outcome.get('changes')==(0 if rejected else 4),'exact owner-scope refusal or native mixed commit terminal receipt')
    code,e=api.req('apply',reviewed_body(r,writer));h.check(code==409 and e.get('code')=='approval_invalid','consumed mixed review cannot replay')
    pg_public_metadata_safe(api,lab,('status','history'));api.compare('ddl')
    h.check(all(x['state']==('SourceOnly' if rejected else 'Equal') for x in selected_rows(api,lab,name,names).values()),'fresh normal mixed comparison reflects exact terminal outcome')
    return expected


def run_case(h,root,frozen,out,name,mode):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=N.Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N;log=out/(name+'-web.log');base=len(lab.base(name));extra=name==CASES[4]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restored=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restored[3],'actual independent restore of exact old logical declarations and complete native binary rows')
        clusters=[lab.admin(n,'SELECT system_identifier FROM pg_catalog.pg_control_system();') for n in (src,dst,backup)]
        h.check(len(set(clusters))==3 and all(clusters),'three physically distinct PostgreSQL clusters')
        expected=[lab.literal(src,f) for f in N.FIELDS[:3]]+['N'];source_tail=source[1][base:];asts=[c for c in source_tail if c['default'] is not None]
        h.check(expected==['V00000007','V40200000','V0000000000000008','N'] and len(asts)==3 and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 for c in asts) and all(missing_payload(c,v) for c,v in zip(asts[:2],('V00000003','V3fa00000'))) and source_tail[3]['default'] is None,'independent current native send, source old distinct history and no-default member')
        h.check(all(ordinary_toast(x[2]) if extra else no_toast(x[2]) for x in (source,initial,restored)),'existing native TOAST scope unchanged before execution')
        h.check(len(initial[3])==(0 if name in (CASES[1],CASES[3]) else 3) and (len(initial[3])==0 or len(set(initial[3]))==2 and any('V80000000' in r for r in initial[3])),'exact original count, duplicate signed zero values and NULL')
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
            h.check(lab.case_logical(dst,name)==lab.case_logical(src,name) and [c['ordinal'] for c in after[1]]==list(range(1,base+5)),'exact complete native defined mixed suffix and physical ordinal')
            h.check(after[1][:base]==initial[1] and after[4][:base]==initial[4] and after[5]==initial[5] and stable_main(initial[2],after[2]) and initial[2]==after[2],'old raw attribute/default revisions, permissions, main heap and existing TOAST unchanged')
            h.check(after[3]==tuple(sorted(r+':'+':'.join(expected) for r in initial[3])),'exact complete prior binary tuples project per-column default effect and no-default NULL')
            tail=after[1][base:]
            h.check(all(missing_payload(c,v) and c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 for c,v in zip(tail[:3],expected[:3])) and tail[3]['default'] is None and tail[3]['ast'] is None and not tail[3]['missing'] and tail[3]['missingBytes'] is None,'exact current native CONSTs, current literal missing arrays, no-default cell no history')
            h.check(lab.future_probe(dst,name)==expected[:3]+(['V01'] if lab.required_no_default(name) else ['N']) and lab.complete(dst,name)==after,'future omission and explicit required no-default values independently exact')
            n=lab.qname(name);flag=',new_flag' if lab.required_no_default(name) else '';value=',true' if flag else ''
            probe=lab.tx(dst,f"INSERT INTO {n}(id,new_int{flag}) VALUES(9192,NULL{value}); SELECT CASE WHEN new_int IS NULL THEN 'N' ELSE 'V' END FROM {n} WHERE id=9192;",'ROLLBACK')
            h.check('N' in probe.splitlines(),'nullable-with-default explicit future NULL stays NULL')
            lab.reject(dst,f'INSERT INTO {n}(id,new_real{flag}) VALUES(9192,NULL{value});',OWNER,'null value')
            h.check(lab.complete(dst,name)==after,'future explicit NULL probes preserve exact committed native state')
        elif outcome=='rejected' and name==CASES[3]:
            h.check(after[3]==('V00000309:N',) and after[:3]==initial[:3] and after[4:]==initial[4:],'only legitimate late row after review retained; no mixed DDL or changed metadata')
        else:h.check(after==initial,'closed or nonempty mixed rejection leaves entire original raw state')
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
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated mixed normal Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src);cases=tuple(a.case or CASES);assert len(set(cases))==len(cases)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-mixed-default-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for name in cases:results.append(run_case(h,root,frozen,out,name,a.mode))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'mode':a.mode,'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,'scope':'Mixed ordered DEFAULT/no-default normal Web closed/trial only; independent physical readback, actual late row after review'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
