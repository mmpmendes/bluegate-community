#!/usr/bin/env python3
"""Independent normal Web broad ADD DEFAULT extension, old cohorts untouched."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
import pg_broad_default_extension_native as N
from pg_broad_default_normal_web import reviewed_body,pg_public_metadata_safe
from column_append_normal_web import preview,refused,selected_rows
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_PG_BROAD_DEFAULT_ADD_WEB_ONLY'
CASES=N.ALL_CASES
LABEL='Independent PostgreSQL broad literal DEFAULT (typed review)'
EVIDENCE='pgBroadDefaultEvidenceSha256'
OP='pgBroadDefaultOperation'
TERMINAL='pg_broad_default_commit_verified'
CANONICAL=(
 ('pg_catalog.int2',"32767::pg_catalog.int2","'32767'::pg_catalog.int2"),
 ('pg_catalog.int8',"9223372036854775807::pg_catalog.int8","'9223372036854775807'::pg_catalog.int8"),
 ('pg_catalog.bpchar(4)',"E'é   '::pg_catalog.bpchar(4)","E'é   '::pg_catalog.bpchar(4)"),
 ('pg_catalog.varchar(12)',"E'Å''漢  '::pg_catalog.varchar(12)","E'Å''漢  '::pg_catalog.varchar(12)"),
 ('pg_catalog.varchar',"E'Ω尾 '::pg_catalog.varchar", "E'Ω尾 '::pg_catalog.varchar"))

def required(name):return N.required(name)
def expected_commands(lab,name):
    return tuple(f'ALTER TABLE "{lab.schema}"."{name}" ADD COLUMN "{f.name}" {typ} DEFAULT {actual} '+('NOT NULL;' if required(name) else 'NULL;') for f,(typ,_,actual) in zip(N.pick(N.FIELDS,name),N.pick(CANONICAL,name)))
def expected_effect(name):
    return 'PostgreSQL: serão adicionadas as colunas '+('NOT NULL' if required(name) else 'NULL')+' com os DEFAULT revistos em todas as linhas existentes e futuras inserções omissas: '+ '; '.join(f.name+' = '+literal for f,(_,literal,_) in zip(N.pick(N.FIELDS,name),N.pick(CANONICAL,name)))+'. Os valores e o histórico anteriores do destino permanecem intactos. Não são copiados dados da origem. Confirma explicitamente este efeito e um backup restaurável.'


def exercise(api,lab,name,old,mode,writer,reader):
    h=lab.h;dst=lab.names[1];names=[f.name for f in lab.fields(name)];api.compare('ddl');rows=selected_rows(api,lab,name,names)
    h.check(all(x['state']=='SourceOnly' for x in rows.values()),'actual complete source-only extension columns observed')
    ids=[rows[n]['differenceId'] or rows[n]['id'] for n in reversed(names)]
    if len(ids)>1:
        refused(api,h,ids[:-1],writer,'partial extension native ordinal suffix rejected');h.check(lab.complete(dst,name)==old,'no partial native mutation');api.compare('ddl')
    if mode=='closed':
        refused(api,h,ids,writer,'closed broad DEFAULT route');h.check(lab.complete(dst,name)==old,'closed complete native target unchanged');return 'closed'
    status,res,p,r=preview(api,ids);commands=expected_commands(lab,name)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal complete extension metadata review')
    h.check(set(ids)==set(p['requested'])==set(p['included']) and len(p['changes'])==len(ids)==len(names) and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact complete cohort reviewed SQL and plan hashes')
    h.check(p['script']=='-- PostgreSQL typed broad literal DEFAULT review; use only eligible Apply.\n'+'\n'.join('-- '+q for q in commands)+'\n' and all(c['selectionGranularity']==LABEL for c in p['changes']),'exact ordered typed SQL including padding and no generic execution')
    d=r.get('ddl') or {};h.check(r['eligible'] and not r['destructive'] and d.get('sql')=='\n'.join(commands) and d.get(OP)==('addRequiredDefault' if required(name) else 'addNullableDefault') and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None,'exact broad extension native evidence and unchanged operation label')
    h.check(d.get('requiredDatabasePrincipal')==OWNER and r.get('existingRowsEffect')==expected_effect(name) and 'pgBroadDefaultHistoricalRows' not in d and 'pgBroadDefaultAffected' not in d,'actual owner required, exact per-column current history effect and no fictitious preview row count')
    pg_public_metadata_safe(api,lab,('preview','review','status','history'))
    for wrong in ({'backupConfirmed':False},{'existingRowsConfirmed':False},{'reviewHash':'0'*64}):
        code,e=api.req('apply',reviewed_body(r,writer,**wrong));h.check(code==409 and isinstance(e.get('code'),str),'backup, historical effect or exact review hash rejection')
    code,e=api.req('apply',reviewed_body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same comparison reader refused')
    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.complete(dst,name)==old,'predispatch rejects preserve sealed review and raw target')
    code,_=api.req('apply',reviewed_body(r,writer));h.check(code==202,'normal broad extension Apply accepted')
    outcome=api.wait().get('applyOutcome');h.check(isinstance(outcome,dict) and outcome.get('state')=='committed' and outcome.get('code')==TERMINAL and outcome.get('changes')==len(names),'actual independently verified native cohort extension commit')
    code,e=api.req('apply',reviewed_body(r,writer));h.check(code==409 and e.get('code')=='approval_invalid','consumed exact historical review cannot replay')
    pg_public_metadata_safe(api,lab,('status','history'));api.compare('ddl');h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,name,names).values()),'fresh comparison verifies all exact native declarations');return 'committed'


def run_case(h,root,frozen,out,name,mode,bounded=False):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=N.Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N;log=out/(name+'-web.log')
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restore=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restore[3],'actual independent restore of exact old declaration and rows')
        expected=N.check_initial(h,lab,name,source,initial,restore,bounded=bounded)
        if bounded:
            catalog=[N.pinned_coercion_catalog(lab,node) for node in (src,dst,backup)]
            (out/(name+'-coercion-identities.json')).write_text(json.dumps(catalog,indent=2)+'\n')
            (out/(name+'-source-ast.json')).write_text(json.dumps(source[1][2:],indent=2)+'\n')
            h.check(all(N.exact_coercion_catalog(c) for c in catalog) and catalog[0]==catalog[1]==catalog[2],'independently observed exact pinned self-cast function identity on three endpoints')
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
                        kind=exercise(api,lab,name,initial,mode,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
        if kind=='committed':N.check_after(h,lab,name,source,initial,lab.complete(dst,name),backup,restore,expected,bounded)
        else:h.check(lab.complete(src,name)==source and lab.complete(dst,name)==initial and lab.complete(backup,name)==restore,'source, destination and actual restored exact closed state')
        return {'case':name,'mode':mode,'state':kind,'checks':h.N-n0,'webLogSha256':sha(log)}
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
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--case',action='append',choices=CASES);p.add_argument('--bounded-coercion-proof',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated broad DEFAULT extension normal Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src);cases=tuple(a.case or (N.CASES if a.bounded_coercion_proof else N.INTEGER_CASES+N.VARCHAR_CASES));assert len(set(cases))==len(cases)
    if a.bounded_coercion_proof and not set(cases).issubset(N.CASES):raise SystemExit("Bounded coercion normal Web proof requires exact original five-column fixture cohort only")
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-default-extension-web.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for n in cases:results.append(run_case(h,root,frozen,out,n,a.mode,a.bounded_coercion_proof))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'mode':a.mode,'boundedCoercionProof':a.bounded_coercion_proof,'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,'scope':'Separate broad DEFAULT extension normal Web; existing gate unchanged'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
