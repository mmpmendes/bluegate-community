#!/usr/bin/env python3
"""Normal Web group preview acceptance, independent native source/target/backup oracles.
Apply must use a separately admitted dedicated typed controller; this module does not
mock an application or use generic DDL Apply as a substitute.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import urllib.request

from schema_composition_variable_native import CASES, EXISTING_CASES, OWNER, TABLES, Lab, graph, inventory

SELECTOR='BLUEGATE_SCHEMA_VARIABLE_NORMAL_PREVIEW_ONLY'
ROUTE='ddl/ordinary-schema/'


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()


def admit_candidate(root,src):
    def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
    assert re.fullmatch('[0-9a-f]{40}',src) and git('rev-parse','HEAD:src')==src and not git('status','--porcelain','--','src')
    app=root/'src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll'
    binaries={f.name:sha(f) for f in (app,app.parent/'DbCompare.Core.dll',app.parent/'DbCompare.PostgreSql.dll',app.parent/'DbCompare.SqlServer.dll')}
    return git('rev-parse','HEAD'),app,binaries


class ProductLab(Lab):
    def initialize(self,node,source):
        super().initialize(node,source)
        if self.pg:
            self.admin(node,'REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;',False)
        else:
            self.admin(node,'GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;',False,'master')
            self.admin(node,'GRANT SELECT,VIEW DEFINITION TO dbcmp_writer;',False)

    def backup(self,dst):
        node,db,_=super().backup(dst) if self.pg else self.backup_sql_cluster(dst)
        if self.pg:
            # The restore is a fresh, synthetic physical lab. pg_dump alone
            # does not reproduce database-level CREATE or pg_catalog function ACLs.
            self.admin(node,'GRANT CREATE ON DATABASE dbcmp TO dbcmp_writer; REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;',False)
        return node,db,self.snapshot(node,db=db)

    def seed_existing_parent(self,node,case):
        assert case in EXISTING_CASES
        schema=case[0]
        if self.pg:
            self.tx(node,f'CREATE SCHEMA {schema} AUTHORIZATION {OWNER};\nCREATE TABLE {schema}.parent (id int NOT NULL, code int NOT NULL);\nALTER TABLE {schema}.parent ADD CONSTRAINT pk_parent PRIMARY KEY (id);\nALTER TABLE {schema}.parent ADD CONSTRAINT uq_parent UNIQUE (code);\nINSERT INTO {schema}.parent VALUES(3,30),(4,40);\n','COMMIT')
        else:
            self.tx(node,f'CREATE SCHEMA {schema} AUTHORIZATION {OWNER};\nGO\nCREATE TABLE {schema}.parent (id int NOT NULL, code int NOT NULL);\nALTER TABLE {schema}.parent ADD CONSTRAINT pk_parent PRIMARY KEY NONCLUSTERED (id);\nALTER TABLE {schema}.parent ADD CONSTRAINT uq_parent UNIQUE NONCLUSTERED (code);\nGO\nINSERT {schema}.parent VALUES(3,30),(4,40);\nGO\n','COMMIT')

    def seed_source(self,node,cases):
        for case in cases:
            s,n,chain=case
            commands=graph(self.engine,case)
            # Existing PostgreSQL four-table case uses the parent's actual
            # UNIQUE key; the two-table case independently uses its PK.
            unique_parent=self.pg and case==EXISTING_CASES[-1]
            if unique_parent:
                old=f'REFERENCES {s}.parent (id)'
                assert commands.count(old)==1
                commands=commands.replace(old,f'REFERENCES {s}.parent (code)')
            self.tx(node,commands,'COMMIT')
            for i,t in enumerate(TABLES[:n]):
                values='(1,10),(2,20)' if chain and i==0 else ('(1,10,10),(2,20,NULL)' if unique_parent and i==1 else '(1,10,1),(2,20,NULL)') if chain else '(1),(2)'
                self.login(node,f'INSERT INTO {s}.{t} VALUES {values};\n'+('' if self.pg else 'GO\n'))

    def selected_rows(self,api,case):
        schema,*_=case;status,body=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={schema}')
        assert status==200 and body['total']==len(body['rows'])
        rows=[x['row'] for x in body['rows'] if x['row']['key']['schema']==schema and x['row']['key']['kind']!='Permission']
        assert rows and all(r['state'] in ('SourceOnly','Equal') for r in rows)
        root=[r for r in rows if r['key']['kind']=='Schema' and r['key']['name']==schema];assert len(root)==1
        return root[0]['id'],rows


def validate_preview(envelope,engine,case,root_id,rows):
    p=envelope['preview'];s,n,chain=case
    assert p['mode']=='ordinary_schema_group' and p['engine']==engine and p['catalogId']==root_id
    assert p['canApply'] is False and p['canExport'] is False and p['schema']['name']==s and p['schema']['kind']=='Schema'
    assert p.get('requiresTargetOwnerRead') is (engine=='PostgreSql' and chain and any(x['id']==root_id and x['state']=='Equivalent' for x in p['ordered']))
    for k in ('sourceFingerprint','targetFingerprint','graphSha256','nativeEvidenceSha256','reviewSha256'):
        assert re.fullmatch('[0-9a-f]{64}',p[k]),k+' missing typed digest'
    ids={r['id'] for r in rows};ordered=p['ordered'];actual={x['id'] for x in ordered}
    assert len(actual)==len(ordered) and actual==ids and p['requested']==[root_id]
    assert len(p['addedDependencies'])==len(ids)-1 and set(p['addedDependencies'])==ids-{root_id}
    by_id={r['id']:r for r in rows}
    assert all(x['state']==('Equivalent' if by_id[x['id']]['state']=='Equal' else 'Absent') and re.fullmatch('[0-9a-f]{64}',x['definitionSha256']) for x in ordered)
    tables=[x['key']['name'] for x in ordered if x['kind']=='Table'];assert set(tables)==set(TABLES[:n])
    seen=set()
    for x in ordered:
        assert x['key']['schema']==s and set(x['dependencies'])<=seen and x['id'] not in x['dependencies'];seen.add(x['id'])
    completed={x['id'] for x in ordered if x['state']=='Equivalent'};commands=p['commands'];lookup={x['id']:x for x in ordered}
    assert commands and [c['order'] for c in commands]==list(range(1,len(commands)+1))
    for c in commands:
        group=set(c['nodeIds']);assert group and len(group)==len(c['nodeIds']) and group<=ids and not (completed&group)
        assert all(set(lookup[i]['dependencies'])<=completed|group for i in group)
        # The command is reviewed, not executed by this fixture. Exact SQL
        # identity is included in the review hash; independent native catalogue
        # oracle verifies the actual mutation when a dedicated Apply is added.
        sql=c['sql'];assert isinstance(sql,str) and sql.strip() and s in sql.lower()
        assert re.match(r'^\s*(CREATE\s+(?:SCHEMA|TABLE|(?:NONCLUSTERED\s+)?(?:UNIQUE\s+)?INDEX|UNIQUE\s+NONCLUSTERED\s+INDEX)|ALTER\s+TABLE)\b',sql,re.I), 'unexpected ordinary group command family'
        completed.update(group)
    assert completed==ids
    assert isinstance(envelope['expiresUtc'],str) and envelope['expiresUtc']
    return p


def review(api,lab,case):
    root_id,rows=lab.selected_rows(api,case)
    code,_=api.req(ROUTE+'preview',{'catalogId':root_id,'wholeSchema':False});lab.h.check(code==409,'group review requires explicit whole-schema selection')
    code,_=api.req(ROUTE+'preview',{'catalogId':root_id,'wholeSchema':True});lab.h.check(code==202,'dedicated ordinary schema group preview accepted')
    status=api.wait();lab.h.check(status['state']=='complete','native reviewed ordinary group completed')
    code,body=api.req(ROUTE+'preview');lab.h.check(code==200,'typed ordinary group review envelope returned')
    p=validate_preview(body,lab.engine,case,root_id,rows)
    lab.h.check(True,'exact group nodes, dependencies, typed hashes and command coverage; no read-preview Apply/export')
    code,_=api.req('review');lab.h.check(code in (404,409),'no generic DDL execution review from selected native group preview')
    return root_id,p


def run_preview(api,lab,cases,source_before,target_before,backup,backup_db,backup_before):
    h=lab.h;src,dst=lab.names
    for case in cases:
        api.compare('ddl');root_id,p=review(api,lab,case)
        h.check(lab.snapshot(src,cases)==source_before and lab.snapshot(dst)==target_before and lab.snapshot(backup,db=backup_db)==backup_before,'native source/target and restored backup unchanged by read-only group review')
        # Explicit invalidation must erase the held projection; never allow its
        # identifiers or SQL to substitute an execution review.
        code,_=api.req('invalidate',{});h.check(code==200,'explicit invalidation accepted')
        code,_=api.req(ROUTE+'preview');h.check(code in (404,409),'stale group preview erased')
    # Collision in a freshly provisioned own schema only. New comparison must
    # not present a possible replacement as an eligible native group creation.
    case=cases[-1];s=case[0]
    lab.tx(dst,f'CREATE SCHEMA {s} AUTHORIZATION {OWNER};\n'+('' if lab.pg else 'GO\n')+f'CREATE TABLE {s}.collision_guard(n int NOT NULL);\n'+('' if lab.pg else 'GO\n')+f'INSERT INTO {s}.collision_guard VALUES(991);\n'+('' if lab.pg else 'GO\n'),'COMMIT')
    collision=lab.snapshot(dst)
    api.compare('ddl');code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={s}');assert code==200
    root=next(x['row']['id'] for x in page['rows'] if x['row']['key']['kind']=='Schema' and x['row']['key']['schema']==s)
    code,_=api.req(ROUTE+'preview',{'catalogId':root,'wholeSchema':True})
    refused=code==409 or (code==202 and api.wait()['state']!='complete')
    h.check(refused,'fresh native collision with existing content refused before any write')
    h.check(lab.snapshot(dst)==collision and lab.admin(dst,f'SELECT n FROM {s}.collision_guard;')=='991','existing collision guard/data intact')
    h.check(lab.snapshot(src,cases)==source_before and lab.snapshot(backup,db=backup_db)==backup_before,'source and restored copy still unchanged after collision review')


def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Explicit isolated ordinary schema preview selector required')
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=['PostgreSql','SqlServer'],required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--schema',choices=[x[0] for x in CASES],action='append');a=p.parse_args();root=a.candidate.resolve()
    head,app,build=admit_candidate(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    default=tuple(x[0] for x in CASES if a.engine=='SqlServer' or (not x[2] and x[1]>=2));selected=a.schema or default;assert len(selected)==len(set(selected));cases=tuple(x for x in CASES if x[0] in selected);assert cases
    out=Path(tempfile.mkdtemp(prefix='schema-variable-preview-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    lab=ProductLab(h,a.engine);src,dst=lab.names;made=False;failure=None;log=out/'web.log';proc=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(a.engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed_source(src,cases);source_before=lab.snapshot(src,cases);target_before=lab.snapshot(dst);backup,backup_db,backup_before=lab.backup(dst)
        with h.relay_endpoint(a.engine,src,h.NETS[0]) as sp,h.relay_endpoint(a.engine,dst,h.NETS[0]) as tp,tempfile.TemporaryDirectory(prefix='web-',dir=out) as work:
            port=h.freeport();env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect(a.engine,h.connection(a.engine,sp,'dbcmp_reader',h.READ),h.connection(a.engine,tp,'dbcmp_reader',h.READ))
                        code,cap=api.req(ROUTE+'capability');assert code==200 and cap['mode']=='ordinary_schema_group' and cap['canPreview'] is True and cap['canExport'] is False,'dedicated native preview not separately admitted'
                        run_preview(api,lab,cases,source_before,target_before,backup,backup_db,backup_before)
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
    except Exception as e:
        failure=str(e)[:500] or type(e).__name__;print('Preview fixture failed:',failure.replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'),flush=True)
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
    immutable=admit_candidate(root,a.src)==(head,app,build);unchanged=inventory(h)==before
    receipt={'candidateCommit':head,'src':a.src,'build':build,'engine':a.engine,'cases':[x[0] for x in cases],'checks':h.N,'passed':failure is None and immutable and unchanged,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,'scope':'Normal Web native group read-only review; no product mutation or gate changes.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True);assert receipt['passed']

if __name__=='__main__':main()
