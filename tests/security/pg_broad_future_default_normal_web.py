#!/usr/bin/env python3
"""Normal typed future-only text SET DEFAULT; no ADD matrix repetition."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from column_signed_default_normal_web import pg_public_metadata_safe
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
from pg_broad_default_normal_web import LABEL,EVIDENCE,OP,TERMINAL,endpoint_diagnostic,missing_payload
import pg_broad_default_typed_native as P

SELECTOR='BLUEGATE_F1_PG_BROAD_FUTURE_DEFAULT_WEB_ONLY'
CASE=P.CASES[2]
NEG=('bg_future_no_prior','bg_future_unqualified_bool')
class Lab(P.BroadDefaultLab):
    def qname(self,name):
        assert name==CASE or name in NEG
        return self.schema+'.'+name
    def seed(self,name):
        super().seed(name)
        for node,source in zip(self.names,(True,False)):
            n=self.qname(NEG[0]);default="DEFAULT 'new future'" if source else "";self.tx(node,f"CREATE TABLE {n}(id integer NOT NULL,value text {default} NULL); INSERT INTO {n}(id,value) VALUES (1,NULL);",'COMMIT')
            n=self.qname(NEG[1]);self.tx(node,f"CREATE TABLE {n}(id integer NOT NULL,value boolean DEFAULT {'true' if source else 'false'} NULL); INSERT INTO {n}(id) VALUES (1);",'COMMIT')
    def negative_state(self,node):
        # Negative tables deliberately lack the positive case's old_value column.
        # Observe their exact declarations, complete native binary tuples (with
        # duplicates and explicit NULL framing), and raw attribute/default rows.
        observed=[]
        for n,send in zip(NEG,('textsend','boolsend'),strict=True):
            table=self.qname(n)
            rows=tuple(sorted(self.admin(node,f"SELECT (CASE WHEN id IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.int4send(id),'hex') END)||':'||(CASE WHEN value IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.{send}(value),'hex') END) FROM {table};").splitlines()))
            raw=self.admin(node,f"SELECT to_jsonb(a)::text FROM pg_attribute a WHERE a.attrelid='{table}'::regclass ORDER BY a.attnum; SELECT to_jsonb(d)::text FROM pg_attrdef d WHERE d.adrelid='{table}'::regclass ORDER BY d.adnum;")
            observed.append((self.case_logical(node,n),rows,raw))
        return tuple(observed)
    def revision(self,node):
        n=self.qname(CASE)
        return json.loads(self.admin(node,f"""SELECT jsonb_build_object('attrXmin',a.xmin::text,'attrCtid',a.ctid::text,'attver',a.attoptions,
    'defOid',d.oid::text,'defXmin',d.xmin::text,'defCtid',d.ctid::text,'ast',d.adbin::text)
FROM pg_attribute a JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
WHERE a.attrelid='{n}'::regclass AND a.attname='value';"""))
def expected_sql(lab):
    return f'ALTER TABLE "{lab.schema}"."{CASE}" ALTER COLUMN "value" SET DEFAULT E\'new future\'::pg_catalog.text;'
def exercise(api,lab,writer,reader,source,restore,backup,results):
    h=lab.h;src,dst=lab.names;before=lab.metadata(dst,CASE);oldrev=lab.revision(dst);start=h.N
    before_neg={node:lab.negative_state(node) for node in (src,dst,backup)}
    source_rev=lab.revision(src);restore_rev=lab.revision(backup)
    oldcol=before[1][-1];desired=source[1][-1]
    historical='V'+b'historical'.hex();new=lab.literal(src,P.FUTURE)
    h.check(missing_payload(oldcol,historical) and missing_payload(desired,historical) and historical!=new and oldcol['ast']!=desired['ast'],'actual old historical missing distinct from both current reviewed literals')
    h.check(len(before[3])==3 and len(set(before[3]))==2 and P.ordinary_toast(before[2]) and P.ordinary_toast(source[2]),'existing destination duplicate native tuples and owned TOAST')
    for table in NEG:
        api.compare('ddl');r=selected_rows(api,lab,table,['value'])['value'];assert r['state']=='Different'
        refused(api,h,[r['differenceId'] or r['id']],writer,'no prior literal or unqualified future family remains closed')
        h.check(lab.negative_state(dst)==before_neg[dst],'negative SET DEFAULT target exact unchanged')
    api.compare('ddl');row=selected_rows(api,lab,CASE,['value'])['value'];assert row['state']=='Different' and row['selectable']
    selected=row['differenceId'] or row['id'];status,res,p,r=preview(api,[selected])
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal future-only preview complete')
    sql=expected_sql(lab)
    h.check(p['requested']==p['included']==[selected] and len(p['changes'])==1 and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact single future revision and selection hashes')
    h.check(p['script']=='-- PostgreSQL typed broad literal DEFAULT review; use only eligible Apply.\n-- '+sql+'\n','commented exact one-statement future DEFAULT review')
    spec=r.get('ddl') or {}
    h.check(r['eligible'] and not r['destructive'] and spec.get('sql')==sql and p['changes'][0]['selectionGranularity']==LABEL and re.fullmatch('[0-9a-f]{64}',spec.get(EVIDENCE,'')) is not None and spec.get(OP)=='setFutureDefault','normal bound typed future native evidence and exact SQL')
    h.check(not r.get('existingRowsEffect') and 'pgBroadDefaultAffected' not in spec,'future-only change has no historical fill consent or fabricated row count')
    pg_public_metadata_safe(api,lab,('preview','review','status','history'))
    for wrong in ({'backupConfirmed':False},{'maintenanceConfirmed':False},{'existingRowsConfirmed':True},{'reviewHash':'0'*64}):
        code,e=api.req('apply',body(r,writer,**wrong));h.check(code==409 and isinstance(e.get('code'),str),'incorrect future consent or revision refused')
    code,e=api.req('apply',body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same reader refused')
    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.metadata(dst,CASE)==before,'predispatch refusal preserves complete state and review')
    outcome=None
    try:
        code,_=api.req('apply',body(r,writer));h.check(code==202,'actual future-only SET DEFAULT Apply accepted')
        outcome=api.wait().get('applyOutcome')
        h.check(isinstance(outcome,dict) and outcome.get('state')=='committed' and outcome.get('code')==TERMINAL and outcome.get('changes')==1,'actual future-only DEFAULT committed and independently verified')
        api.assert_consumed(r,writer);api.compare('ddl');h.check(selected_rows(api,lab,CASE,['value'])['value']['state']=='Equal','fresh normal comparison current DEFAULT exact')
        after=lab.metadata(dst,CASE);rev=lab.revision(dst)
        h.check(lab.case_logical(src,CASE)==lab.case_logical(dst,CASE) and after[1][:-1]==before[1][:-1] and after[1][-1]['raw']==oldcol['raw'],'exact declaration with unchanged selected attribute raw/attver and other columns')
        h.check(rev['attver']==oldrev['attver'] and rev['attrXmin']!=oldrev['attrXmin'] and rev['attrCtid']!=oldrev['attrCtid'] and rev['defOid']!=oldrev['defOid'] and rev['defXmin']!=oldrev['defXmin'] and rev['defCtid']!=oldrev['defCtid'] and rev['ast']!=oldrev['ast'],'actual catalog tuple revisions and stable attribute token')
        h.check(after[3]==before[3] and missing_payload(after[1][-1],historical) and after[1][-1]['missingBytes']==oldcol['missingBytes'] and after[2]==before[2],
                'complete native prior tuples, historical missing and original heap/TOAST exact')
        h.check(lab.omitted_rollback(dst,CASE)==[new] and lab.metadata(dst,CASE)==after and lab.revision(dst)==rev,'future omitted insertion returns new literal, rollback leaves exact committed state')
        h.check(lab.tx(dst,f"INSERT INTO {lab.qname(CASE)}(id,value) VALUES(9192,NULL); SELECT CASE WHEN value IS NULL THEN 'N' ELSE 'V' END FROM {lab.qname(CASE)} WHERE id=9192;",'ROLLBACK')=='N' and lab.metadata(dst,CASE)==after,'explicit future NULL remains NULL and probe rollback exact')
        h.check(lab.metadata(src,CASE)==source and lab.metadata(backup,CASE)==restore and lab.revision(src)==source_rev and lab.revision(backup)==restore_rev and all(lab.negative_state(n)==s for n,s in before_neg.items()),'source, actual restored target and unselected negative states exact')
        h.check(lab.snapshot_exact(dst)[0][1:]==before[0][0][1:] and lab.marker(dst)==before[0][1],'unselected native security/keep sentinel intact')
        results.append({'case':CASE,'state':'committed','checks':h.N-start})
    except Exception as failed:
        value=outcome if isinstance(outcome,dict) else {};code=value.get('code');state=value.get('state');count=value.get('changes')
        diag={'state':state if state in ('committed','rejected','rolled_back','unknown') else 'unreported',
              'code':code if isinstance(code,str) and re.fullmatch(r'pg_broad_default_[a-z_]+(?::[a-z_]+)?',code) else None,
              'changes':count if type(count) is int and 0<=count<=100000 else None,'failureType':type(failed).__name__}
        for role,node,prior in (('target',dst,before),('source',src,source),('restore',backup,restore)):
            try:diag[role]=endpoint_diagnostic(prior,lab.metadata(node,CASE))
            except Exception as e:diag[role]={'observed':False,'errorType':type(e).__name__}
        results.append({'case':CASE,'state':'failed','checks':h.N-start,'diagnostics':diag});print('DIAGNOSTIC future DEFAULT '+json.dumps(diag),flush=True);raise

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated future-only SET DEFAULT Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-future-default-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    made=False;results=[];failure=None;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(CASE);backup,db,_=lab.backup(dst);assert db=='dbcmp'
        source=lab.metadata(src,CASE);restore=lab.metadata(backup,CASE);old=lab.metadata(dst,CASE)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,CASE)==lab.case_logical(backup,CASE) and old[3]==restore[3],'actual independent restored original target declaration/current DEFAULT and old rows')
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
                        exercise(api,lab,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader,source,restore,backup,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    except Exception as e:failure=type(e).__name__;raise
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
        receipt={'engine':'PostgreSql','candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'failureType':failure,
                 'checks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==1 and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
