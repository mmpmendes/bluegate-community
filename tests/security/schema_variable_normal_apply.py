#!/usr/bin/env python3
"""Normal dedicated Web schema-group application acceptance. No gate manipulation.
Requires exact independently admitted product and clean matching Release build.
Only own pinned disposable graph labs and real restored target copies.
"""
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

from schema_composition_variable_native import CASES, EXISTING_CASES, OWNER, inventory
from schema_variable_normal_web import ProductLab, ROUTE, admit_candidate, review, validate_preview, sha
from sql_schema_variable_writer_native import existing_parent_raw, native_parent_fk_reference, parent_fk_commit_matches

SELECTOR='BLUEGATE_SCHEMA_VARIABLE_NORMAL_APPLY_ONLY'


def execution_review(api,lab,case,backup_conn,backup_db,target_owner=None):
    h=lab.h;api.compare('ddl');root_id,read=review(api,lab,case)
    wrong_hash='0'*64 if read['reviewSha256']!='0'*64 else '1'*64
    code,error=api.req(ROUTE+'review-execution',{'catalogId':root_id,'readReviewSha256':wrong_hash,'restoredBackup':backup_conn})
    h.check(code==409 and error.get('code')=='schema_group_execution_review','mismatching read-only review hash refused')
    code,still=api.req(ROUTE+'preview');h.check(code==200 and still['preview']['reviewSha256']==read['reviewSha256'],'pre-dispatch hash refusal preserves exact read-only review')
    needs=read.get('requiresTargetOwnerRead') is True
    assert needs==(lab.pg and case[2] and any(x['id']==root_id and x['state']=='Equivalent' for x in read['ordered']))
    payload={'catalogId':root_id,'readReviewSha256':read['reviewSha256'],'restoredBackup':backup_conn}
    if needs:
        code,error=api.req(ROUTE+'review-execution',payload);h.check(code==409 and error.get('code')=='schema_group_owner_read_scope','populated review refuses missing owner input')
        assert target_owner;payload['targetOwnerRead']=target_owner
    code,_=api.req(ROUTE+'review-execution',payload)
    h.check(code==202,'dedicated opaque execution review accepted with actual restored backup')
    h.check(api.wait()['state']=='complete','native execution review completed')
    code,envelope=api.req(ROUTE+'preview');h.check(code==200 and envelope['canApply'] is True,'separate one-use execution envelope returned')
    p=envelope['preview'];root2,rows=lab.selected_rows(api,case);assert root2==root_id
    validate_preview(envelope,lab.engine,case,root_id,rows)
    h.check(p['graphSha256']==read['graphSha256'] and p['commands']==read['commands'] and p['requested']==read['requested'] and p['addedDependencies']==read['addedDependencies'],'execution review binds exact reviewed group/commands and graph')
    h.check(bool(re.fullmatch('[0-9a-f]{64}',envelope['executionReviewSha256'])) and isinstance(envelope['revisionId'],str) and bool(envelope['revisionId']) and envelope['targetDatabase']=='dbcmp' and envelope['restoredDatabase']==backup_db and envelope['confirmation']==f'CreateOrdinarySchemaGroup {case[0]} -> dbcmp','execution digest, revision, exact confirmation and distinct restore target bound')
    return envelope


def payload(envelope,writer):
    return {'revisionId':envelope['revisionId'],'reviewSha256':envelope['preview']['reviewSha256'],'executionReviewSha256':envelope['executionReviewSha256'],'confirmation':envelope['confirmation'],
            'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'wholeGroupConfirmed':True,'writer':writer}


def apply(api,h,body,expected,expected_codes,expected_changes=0):
    code,_=api.req(ROUTE+'apply',body);h.check(code==202,'dedicated typed Apply dispatch accepted')
    result=api.wait().get('applyOutcome',{});state=result.get('state');reason=result.get('code','')
    safe_reason=reason if isinstance(reason,str) and re.fullmatch('[a-zA-Z0-9_:.-]{1,128}',reason) else 'redacted'
    print('Ordinary group terminal:',state if state in ('committed','rejected','rolled_back','unknown') else 'unrecognised',safe_reason,flush=True)
    h.check(state==expected and reason in expected_codes and type(result.get('changes')) is int and result['changes']==expected_changes and (expected_changes>0 if expected=='committed' else expected_changes==0),'typed ordinary group terminal '+expected)
    code,error=api.req(ROUTE+'apply',body);h.check(code==409 and error.get('code')=='schema_group_execution_confirmation','accepted execution revision consumed; replay refused')
    return result


def assert_capability(api):
    code,c=api.req(ROUTE+'capability');assert code==200 and c.get('mode')=='ordinary_schema_group' and c.get('canPreview') is True and c.get('canPreviewExecution') is True and c.get('canApply') is True and c.get('canExport') is False,'native ordinary group writer not explicitly admitted; no Apply sent'


def native_codes(engine,case):
    if engine=='SqlServer':return ('ordinary_schema_commit_verified',),('ordinary_schema_preflight',),('ordinary_schema_stale','ordinary_schema_preflight')
    prefix='pg_populated_related' if case in EXISTING_CASES else 'pg_related_schema' if case[2] else 'pg_composed_schema'
    # A newly occupied namespace can make the native absence observer throw
    # before it returns an observation. The executor rejects pre-dispatch with
    # its generic preflight classification; the independent exact collision,
    # row preservation and consumed-review assertions below remain mandatory.
    return (prefix+'_commit_verified',),(prefix+'_preflight',),(prefix+'_stale_review',prefix+'_preflight:setup',prefix+'_preflight')


def pg_parent_raw(lab,node,schema):
    return lab.admin(node,f"""SELECT jsonb_build_object('namespace',(SELECT to_jsonb(n) FROM pg_namespace n WHERE n.nspname='{schema}'),
'parent',(SELECT to_jsonb(c)-'relhastriggers' FROM pg_class c WHERE c.oid='{schema}.parent'::regclass),
'columns',(SELECT jsonb_agg(to_jsonb(a) ORDER BY a.attnum) FROM pg_attribute a WHERE a.attrelid='{schema}.parent'::regclass),
'keys',(SELECT jsonb_agg(to_jsonb(k) ORDER BY k.oid) FROM pg_constraint k WHERE k.conrelid='{schema}.parent'::regclass),
'indexes',(SELECT jsonb_agg(to_jsonb(i) ORDER BY i.indexrelid) FROM pg_index i WHERE i.indrelid='{schema}.parent'::regclass),
'rows',(SELECT jsonb_agg(to_jsonb(p) ORDER BY p.id) FROM {schema}.parent p))::text;""",True)

def run_case(api,lab,case,backup,backup_db,backup_before,backup_conn,tp,negative,first):
    h=lab.h;src,dst=lab.names;schema,n,_=case;existing=case in EXISTING_CASES
    committed,wrong,stale=native_codes(lab.engine,case)
    partial=[(schema,1,True)] if existing else []
    source=lab.snapshot(src,[case]);target=lab.snapshot(dst,partial)
    if existing:
        parent_before=pg_parent_raw(lab,dst,schema) if lab.pg else existing_parent_raw(lab,dst,schema)
        parent_rows=lab.rows(dst,partial[0]);assert parent_rows[0]
    writer=h.connection(lab.engine,tp,OWNER,h.WRITE);reader=h.connection(lab.engine,tp,'dbcmp_reader',h.READ)
    assert_capability(api)
    def unchanged():return lab.snapshot(src,[case])==source and lab.snapshot(dst,partial)==target and lab.snapshot(backup,partial,db=backup_db)==backup_before
    if lab.pg and existing and first and not negative:
        # Only the disposable restored copy is changed; no target mutation.
        lab.login(backup,f'UPDATE {schema}.parent SET code=31 WHERE id=3;')
        api.compare('ddl');root_id,read=review(api,lab,case)
        code,_=api.req(ROUTE+'review-execution',{'catalogId':root_id,'readReviewSha256':read['reviewSha256'],'restoredBackup':backup_conn,'targetOwnerRead':writer})
        h.check(code==202,'divergent restore review accepted for safe observation')
        denied=api.wait();h.check(denied['state']=='blocked' and 'pg_populated_related_restored_rows' in denied.get('message',''),'divergent restored parent rejected before Apply')
        lab.login(backup,f'UPDATE {schema}.parent SET code=30 WHERE id=3;')
        h.check(unchanged(),'negative restored-row control leaves target, source and restored values unchanged')
    r=execution_review(api,lab,case,backup_conn,backup_db,writer if lab.pg and existing else None)
    h.check(unchanged(),'source, target and actual restore unchanged by reviewed selection')
    if first and not negative:
        body=payload(r,writer);body['wholeGroupConfirmed']=False
        code,error=api.req(ROUTE+'apply',body);h.check(code==409 and error.get('code')=='schema_group_execution_confirmation','incomplete explicit group consent refused without dispatch')
        code,current=api.req(ROUTE+'preview');h.check(code==200 and current['revisionId']==r['revisionId'] and unchanged(),'non-dispatched consent rejection preserves exact current revision and native state')
        apply(api,h,payload(r,reader),'rejected',wrong);h.check(unchanged(),'authenticated insufficient reader cannot create graph; no native mutation')
        r=execution_review(api,lab,case,backup_conn,backup_db,writer if lab.pg and existing else None)
    if negative:
        # Legitimate independent actor changes only this freshly provisioned
        # target after exact approval; never alter an existing user endpoint.
        sql=(f'CREATE SCHEMA {schema} AUTHORIZATION {OWNER};\n'+('' if lab.pg else 'GO\n') if not existing else '')
        # Existing namespace gets an incompatible object with a name from the
        # missing selected graph, rather than a replacement or destructive DDL.
        table='collision_guard' if not existing else 'child'
        lab.tx(dst,sql+f'CREATE TABLE {schema}.{table}(n int NOT NULL);\n'+('' if lab.pg else 'GO\n')+f'INSERT INTO {schema}.{table} VALUES(991);\n'+('' if lab.pg else 'GO\n'),'COMMIT')
        collision=lab.snapshot(dst,partial);apply(api,h,payload(r,writer),'rejected',stale)
        h.check(lab.snapshot(dst,partial)==collision and lab.admin(dst,f'SELECT n FROM {schema}.{table};')=='991','late collision rejection preserves exact conflicting object and data')
        h.check(lab.snapshot(src,[case])==source and lab.snapshot(backup,partial,db=backup_db)==backup_before,'late rejection preserves source and independent restore')
        return
    apply(api,h,payload(r,writer),'committed',committed,sum(x['state']=='Absent' for x in r['preview']['ordered']))
    after=lab.snapshot(dst,[case]);idx=lab.scopes.index(schema)
    h.check(lab.logical(src,schema)==lab.logical(dst,schema),'fresh independent native catalogue equals selected source graph')
    expected_rows=parent_rows+('',)*(n-1) if existing else ('',)*n
    h.check(lab.rows(dst,case)==expected_rows,'new destination tables empty; prior destination data retained, no source rows copied')
    if existing:h.check(pg_parent_raw(lab,dst,schema)==parent_before if lab.pg else parent_fk_commit_matches(lab,dst,schema,parent_before),'existing parent physical identity, key/index/columns, ACL and values retained')
    h.check(after[0][:idx]+after[0][idx+1:]==target[0][:idx]+target[0][idx+1:] and after[1:3]==target[1:3],'all unrelated raw catalogue/ACL/roles/sentinel data unchanged')
    h.check(lab.snapshot(src,[case])==source and lab.snapshot(backup,partial,db=backup_db)==backup_before,'exact source and restored backup remain unchanged')
    api.compare('ddl');code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={schema}')
    rows=[x['row'] for x in page['rows'] if x['row']['key']['schema']==schema and x['row']['key']['kind']!='Permission']
    h.check(code==200 and page['total']==len(page['rows']) and rows and all(x['state']=='Equal' for x in rows) and {x['id'] for x in rows}=={x['id'] for x in r['preview']['ordered']},'fresh normal full graph recomparison equal')


def one(h,engine,case,root,app,out,negative,first):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=ProductLab(h,engine);src,dst=lab.names;before=inventory(h);made=False;log=out/(case[0]+('-collision' if negative else '')+'.log');n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed_source(src,[case]);partial=[(case[0],1,True)] if case in EXISTING_CASES else []
        if partial:
            lab.seed_existing_parent(dst,case)
            if not lab.pg:native_parent_fk_reference(lab,case,out)
            else:lab.admin(dst,f'REVOKE CREATE ON DATABASE dbcmp FROM {OWNER};',False)
        backup,backup_db,_=lab.backup(dst)
        if lab.pg and partial:
            lab.admin(backup,f'REVOKE CREATE ON DATABASE dbcmp FROM {OWNER};',False)
            h.check(lab.login(dst,f"SELECT NOT has_database_privilege(current_database(),'CREATE') AND has_schema_privilege('{case[0]}','CREATE');")=='t','ordinary owner with schema CREATE, without database CREATE')
        backup_before=lab.snapshot(backup,partial,db=backup_db)
        if partial:h.check(lab.logical(dst,case[0])==lab.logical(backup,case[0],backup_db) and lab.rows(dst,partial[0])==lab.rows(backup,partial[0],backup_db),'restored existing schema and distinct target rows match before approval')
        with ExitStack() as stack:
            sp=stack.enter_context(h.relay_endpoint(engine,src,h.NETS[0]));tp=stack.enter_context(h.relay_endpoint(engine,dst,h.NETS[0]))
            bp=stack.enter_context(h.relay_endpoint(engine,backup,h.NETS[0]))
            backup_conn=h.connection(engine,bp,OWNER if lab.pg and partial else 'dbcmp_reader',h.WRITE if lab.pg and partial else h.READ)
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
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated isolated normal schema Apply selector required')
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=['PostgreSql','SqlServer'],required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--schema',choices=[x[0] for x in (*CASES,*EXISTING_CASES)],action='append');collision=p.add_mutually_exclusive_group();collision.add_argument('--skip-collision',action='store_true');collision.add_argument('--collision-only',action='store_true');a=p.parse_args();root=a.candidate.resolve()
    head,app,build=admit_candidate(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    default=tuple(x[0] for x in CASES if a.engine=='SqlServer' or (not x[2] and x[1]>=2));selected=a.schema or default;assert len(selected)==len(set(selected));cases=tuple(x for x in (*CASES,*EXISTING_CASES) if x[0] in selected);assert cases
    out=Path(tempfile.mkdtemp(prefix='schema-variable-normal-apply-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:
        if not a.collision_only:
            for i,c in enumerate(cases):results.append(one(h,a.engine,c,root,app,out,False,i==0))
        if not a.skip_collision:results.append(one(h,a.engine,cases[-1],root,app,out,True,False))
    except Exception as e:
        failure=type(e).__name__+': '+str(e)[:500];print('Normal schema Apply fixture failed:',failure.replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'),flush=True)
    immutable=admit_candidate(root,a.src)==(head,app,build);unchanged=inventory(h)==before
    receipt={'candidateCommit':head,'src':a.src,'build':build,'engine':a.engine,'results':results,'checks':sum(r['checks'] for r in results),'passed':failure is None and immutable and unchanged,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,'scope':'Normal Web dedicated ordinary schema group; actual restored backup; no generic Apply or native SQL product substitute.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True);assert receipt['passed']

if __name__=='__main__':main()
