#!/usr/bin/env python3
"""Normal Web tests for existing PostgreSQL schema; never modifies product gates."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import urllib.request

from schema_composition_variable_native import OWNER, TABLES, inventory
from schema_variable_normal_web import ProductLab, ROUTE, admit_candidate, sha
from schema_variable_normal_apply import execution_review, payload, apply, assert_capability

SELECTOR='BLUEGATE_PG_EXISTING_SCHEMA_NORMAL_APPLY_ONLY'
CASES=(('bg_pg_exist_n2',2,False),('bg_pg_exist_n3',3,False),
       ('bg_pg_exist_pk',2,True),('bg_pg_exist_uq',2,True))


def fixture_sql(case,source):
    schema,n,related=case
    assert case in CASES
    cmds=[f'CREATE SCHEMA {schema} AUTHORIZATION {OWNER};']
    if related:
        cmds += [f'CREATE TABLE {schema}.parent(id integer NOT NULL,code integer NOT NULL);',
                 f'ALTER TABLE {schema}.parent ADD CONSTRAINT pk_parent PRIMARY KEY(id);',
                 f'ALTER TABLE {schema}.parent ADD CONSTRAINT uq_parent UNIQUE(code);',
                 f'INSERT INTO {schema}.parent VALUES '+('(1,10),(2,20);' if source else '(37,101),(99,202);')]
        if source:
            ref='code' if schema.endswith('_uq') else 'id'
            cmds += [f'CREATE TABLE {schema}.child(id integer NOT NULL,code integer NOT NULL,prev_id integer);',
                f'ALTER TABLE {schema}.child ADD CONSTRAINT pk_child PRIMARY KEY(id);',
                f'ALTER TABLE {schema}.child ADD CONSTRAINT uq_child UNIQUE(code);',
                f'CREATE INDEX ix_child_prev ON {schema}.child(prev_id);',
                f'ALTER TABLE {schema}.child ADD CONSTRAINT fk_child_prev FOREIGN KEY(prev_id) REFERENCES {schema}.parent({ref}) ON UPDATE NO ACTION ON DELETE NO ACTION;',
                f'INSERT INTO {schema}.child VALUES(1,10,'+('10' if ref=='code' else '1')+'),(2,20,NULL);']
    elif source:
        for i,name in enumerate(TABLES[:n]):
            cmds += [f'CREATE TABLE {schema}.{name}(id integer'+(' NOT NULL' if i%2==0 else '')+');',
                     f'INSERT INTO {schema}.{name} VALUES(1),(2);']
    return '\n'.join(cmds)+'\n'


class PgExistingLab(ProductLab):
    def __init__(self,h):
        super().__init__(h,'PostgreSql');self.scopes=('public',)+tuple(x[0] for x in CASES)
    def seed_source(self,node,cases):
        for case in cases:self.tx(node,fixture_sql(case,True),'COMMIT')
    def seed_destination(self,node,case):self.tx(node,fixture_sql(case,False),'COMMIT')
    def parent_raw(self,node,schema,db='dbcmp'):
        return self.admin(node,f"""SELECT jsonb_build_object(
 'namespace',(SELECT to_jsonb(n) FROM pg_namespace n WHERE n.nspname='{schema}'),
 'parent',(SELECT to_jsonb(c)-'relhastriggers' FROM pg_class c WHERE c.oid='{schema}.parent'::regclass),
 'columns',(SELECT jsonb_agg(to_jsonb(a) ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid='{schema}.parent'::regclass),
 'constraints',(SELECT jsonb_agg(to_jsonb(k) ORDER BY k.oid) FROM pg_constraint k WHERE k.conrelid='{schema}.parent'::regclass),
 'indexes',(SELECT jsonb_agg(jsonb_build_array(to_jsonb(c),to_jsonb(i)) ORDER BY c.oid) FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid WHERE i.indrelid='{schema}.parent'::regclass),
 'rows',(SELECT jsonb_agg(to_jsonb(p) ORDER BY id) FROM {schema}.parent p))::text;""",db=db)


def codes(case):
    prefix='pg_populated_related' if case[2] else 'pg_existing_composed_schema'
    return (prefix+'_commit_verified',),(prefix+'_preflight',),(prefix+'_stale_review',prefix+'_preflight:setup',prefix+'_preflight')


def run_case(api,lab,case,backup,backup_db,backup_before,backup_conn,tp,negative,first):
    h=lab.h;src,dst=lab.names;schema,n,related=case;partial=[(schema,1,True)] if related else []
    source=lab.snapshot(src,[case]);target=lab.snapshot(dst,partial)
    parent_before=lab.parent_raw(dst,schema) if related else None
    parent_rows=lab.rows(dst,partial[0]) if related else ()
    writer=h.connection('PostgreSql',tp,OWNER,h.WRITE);reader=h.connection('PostgreSql',tp,'dbcmp_reader',h.READ)
    # Must run before execution_review or apply; no capability means no Apply request.
    assert_capability(api)
    def unchanged():return lab.snapshot(src,[case])==source and lab.snapshot(dst,partial)==target and lab.snapshot(backup,partial,db=backup_db)==backup_before
    r=execution_review(api,lab,case,backup_conn,backup_db,writer if related else None)
    h.check(unchanged(),'source, target and restored backup unchanged during review')
    committed,wrong,stale=codes(case)
    if not negative:
        body=payload(r,writer);body['wholeGroupConfirmed']=False
        code,error=api.req(ROUTE+'apply',body);h.check(code==409 and error.get('code')=='schema_group_execution_confirmation','missing group consent rejected before dispatch')
        code,current=api.req(ROUTE+'preview');h.check(code==200 and current['revisionId']==r['revisionId'] and unchanged(),'review and all data retained after consent refusal')
        apply(api,h,payload(r,reader),'rejected',wrong);h.check(unchanged(),'insufficient reader cannot mutate fixture')
        r=execution_review(api,lab,case,backup_conn,backup_db,writer if related else None)
    if negative:
        table='child' if related else 'parent'
        lab.tx(dst,f'CREATE TABLE {schema}.{table}(n integer NOT NULL); INSERT INTO {schema}.{table} VALUES(991);','COMMIT')
        collision=lab.snapshot(dst,partial)
        apply(api,h,payload(r,writer),'rejected',stale)
        h.check(lab.snapshot(dst,partial)==collision and lab.admin(dst,f'SELECT n FROM {schema}.{table};')=='991','late collision and contents preserved')
        h.check(lab.snapshot(src,[case])==source and lab.snapshot(backup,partial,db=backup_db)==backup_before,'source and independent restore preserved')
        return
    apply(api,h,payload(r,writer),'committed',committed,sum(x['state']=='Absent' for x in r['preview']['ordered']))
    after=lab.snapshot(dst,[case]);idx=lab.scopes.index(schema)
    h.check(lab.logical(src,schema)==lab.logical(dst,schema),'native selected logical graph matches')
    h.check(lab.rows(dst,case)==(parent_rows+('',)*(n-1) if related else ('',)*n),'existing parent rows retained and new tables empty')
    if related:h.check(lab.parent_raw(dst,schema)==parent_before,'existing namespace, parent OID, columns, PK/UNIQUE indexes, ACL and rows retained')
    h.check(after[0][:idx]+after[0][idx+1:]==target[0][:idx]+target[0][idx+1:] and after[1:3]==target[1:3],'unselected catalog, ACL and data retained')
    h.check(lab.snapshot(src,[case])==source and lab.snapshot(backup,partial,db=backup_db)==backup_before,'source and restore unchanged')
    api.compare('ddl');code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={schema}')
    rows=[x['row'] for x in page['rows'] if x['row']['key']['schema']==schema and x['row']['key']['kind']!='Permission']
    h.check(code==200 and page['total']==len(page['rows']) and rows and all(x['state']=='Equal' for x in rows) and {x['id'] for x in rows}=={x['id'] for x in r['preview']['ordered']},'normal recompare finds full graph equal')


def one(h,engine,case,root,app,out,negative,first):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=PgExistingLab(h);src,dst=lab.names;before=inventory(h);made=False;log=out/(case[0]+('-collision' if negative else '')+'.log');n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed_source(src,[case]);partial=[(case[0],1,True)] if case[2] else []
        lab.seed_destination(dst,case)
        # Existing schema scope requires only legitimate ownership of this
        # synthetic namespace. Remove the bootstrap CREATE privilege only
        # from our own fresh role, before review or any test mutation.
        lab.admin(dst,f'REVOKE CREATE ON DATABASE dbcmp FROM {OWNER};',False)
        backup,backup_db,_=lab.backup(dst)
        lab.admin(backup,f'REVOKE CREATE ON DATABASE dbcmp FROM {OWNER};',False)
        h.check(lab.login(dst,f"SELECT NOT has_database_privilege(current_database(),'CREATE') AND has_schema_privilege('{case[0]}','CREATE');")=='t','ordinary owner with schema CREATE, without database CREATE')
        backup_before=lab.snapshot(backup,partial,db=backup_db)
        if partial:h.check(lab.logical(dst,case[0])==lab.logical(backup,case[0],backup_db) and lab.rows(dst,partial[0])==lab.rows(backup,partial[0],backup_db),'restored existing schema and distinct target rows match before approval')
        with ExitStack() as stack:
            sp=stack.enter_context(h.relay_endpoint(engine,src,h.NETS[0]));tp=stack.enter_context(h.relay_endpoint(engine,dst,h.NETS[0]))
            bp=stack.enter_context(h.relay_endpoint(engine,backup,h.NETS[0]))
            backup_conn=h.connection(engine,bp,OWNER if case[2] else 'dbcmp_reader',h.WRITE if case[2] else h.READ)
            assert len({sp,tp,bp})==3 and backup_db=='dbcmp'
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect(engine,h.connection(engine,sp,'dbcmp_reader',h.READ),h.connection(engine,tp,'dbcmp_reader',h.READ));run_case(api,lab,case,backup,backup_db,backup_before,backup_conn,tp,negative,first)
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact Docker inventory unchanged after independent case cleanup')
    return {'schema':case[0],'collision':negative,'checks':h.N-n0,'webLogSha256':sha(log)}



def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated PostgreSQL existing schema selector and terms required')
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--schema',choices=[x[0] for x in CASES],action='append');a=p.parse_args();root=a.candidate.resolve()
    head,app,build=admit_candidate(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    selected=a.schema or [x[0] for x in CASES];assert len(selected)==len(set(selected));cases=[x for x in CASES if x[0] in selected];assert cases
    out=Path(tempfile.mkdtemp(prefix='pg-existing-schema-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:
        for i,c in enumerate(cases):results.append(one(h,'PostgreSql',c,root,app,out,False,i==0))
        # Separate fresh lab for each late collision, with the correct already-existing schema.
        for c in cases:results.append(one(h,'PostgreSql',c,root,app,out,True,False))
    except Exception as e:
        failure=type(e).__name__+': '+str(e)[:500];print('Fixture inconclusive:',failure.replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'),flush=True)
    immutable=admit_candidate(root,a.src)==(head,app,build);unchanged=inventory(h)==before
    receipt={'candidateCommit':head,'src':a.src,'build':build,'engine':'PostgreSql','results':results,'checks':sum(x['checks'] for x in results),'passed':failure is None and immutable and unchanged,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,'scope':'Dedicated normal Web only; existing schema, independent restored backup; no generic Apply or gate changes.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True);assert receipt['passed']


if __name__=='__main__':main()
