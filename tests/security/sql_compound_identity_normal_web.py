#!/usr/bin/env python3
"""F1-02 SQL Server normal Web review/apply for signed ordinary IDENTITY.

One labelled disposable triple, actual restored backup, fresh decisions for
each table, exact native before/after oracle. Public mode requires separately
admitted product; closed mode never dispatches executable SQL.
"""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import urllib.request

from schema_composition_variable_native import OWNER,inventory
from table_compound_variable_writer_native import ProductTableLab, SQL_DRIVER_CASES, sha
from table_compound_variable_normal_web import exact_build, reviewed_identity, sha_text

SELECTOR='BLUEGATE_SQL_COMPOUND_IDENTITY_WEB_ONLY'
BAD_NATIVE='bg_id_invalid_tiny'
BAD_REPLICATION='bg_id_unsupported_replication'
BAD_DECIMAL='bg_id_unsupported_decimal'

def entries(api,name):
    code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={name}')
    assert code==200 and page['total']==len(page['rows'])
    rows=[x['row'] for x in page['rows'] if x['row']['key']['schema']=='dbo' and
          (x['row']['key']['name']==name and x['row']['key']['kind']=='Table' or x['row']['key'].get('parent')==name)]
    table=[r for r in rows if r['key']['kind']=='Table'];assert len(table)==1
    return table[0],rows

def review(api,lab,case,mode):
    h=lab.h;api.compare('ddl');row,rows=entries(api,case.name)
    h.check(row['state']=='SourceOnly' and row['selectable'] and len(rows)==5 and not any(x['selectable'] for x in rows if x['key']['kind']!='Table'),
            'source-only compound table is atomic with exact five selected logical objects')
    ids=[row['differenceId']];r=api.review('ddl',ids);code,preview=api.req('preview')
    h.check(code==200 and preview['requested']==preview['included']==ids and not preview['addedDependencies'] and
            len(preview['changes'])==1 and r['planHash']==preview['planSha256'] and sha_text(preview['script'])==preview['scriptSha256'],
            'review binds exact selected table, plan and script hashes')
    def identity(sql):
        compact=re.sub(r'[\s\[\]"]+','',sql.lower())
        return (reviewed_identity(sql,'SqlServer',case,'dbo') and f'nintnotnullconstraintdf_{case.name}default' in compact and
                f'constraintck_{case.name}check' in compact and all(x not in compact for x in ('dbcccheckident','setidentity_insert','insertinto')))
    h.check(identity(preview['script']),'exact configured type, seed/increment, named DEFAULT/CHECK, no allocator reset or row copy')
    if mode=='closed':h.check(r['eligible'] is False,'new signed integral review remains export-only before native gate')
    else:
        h.check(r['eligible'] is True and not r['destructive'] and identity(r['ddl']['sql']),'admitted executed typed command matches the exact reviewed configuration')
    return r,{x['id'] for x in rows}

def payload(r,writer):
    return {'revisionId':r['revisionId'],'reviewHash':r['reviewHash'],'planHash':r['planHash'],'confirmation':r['confirmation'],
            'destructiveConfirmation':r.get('destructiveConfirmation'),'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'writer':writer}

def first_value_rollback(lab,dst,c):
    # The product's independent readback already proved a virgin allocator.
    # SQL Server IDs consumed by a rolled-back INSERT are intentionally not
    # restored: prove initial ID/default result, no persisted rows, then keep
    # that exact new live counter in the independent following baselines.
    output=lab.tx(dst,lab.insert(c),'ROLLBACK').replace('|',' ').split()
    return output==[str(c.start),str(c.default)] and lab.count(dst,c)==0 and lab.allocator(dst,c)==str(c.start)

def physical(lab,node,table):
    assert re.fullmatch(r'bg_[a-z0-9_]+',table)
    return lab.admin(node,f"""SELECT o.object_id,o.name,o.type,CONVERT(varchar(33),o.create_date,126),CONVERT(varchar(33),o.modify_date,126)
FROM sys.objects o WHERE o.object_id=OBJECT_ID(N'dbo.{table}') OR o.parent_object_id=OBJECT_ID(N'dbo.{table}') ORDER BY o.object_id;
SELECT c.column_id,c.name,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.is_nullable,c.is_identity
FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.{table}') ORDER BY c.column_id;
SELECT i.index_id,p.partition_id,p.hobt_id FROM sys.indexes i JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id
WHERE i.object_id=OBJECT_ID(N'dbo.{table}') ORDER BY i.index_id,p.partition_number;
SELECT major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions WHERE class=1 AND major_id=OBJECT_ID(N'dbo.{table}') ORDER BY minor_id,grantee_principal_id,type;""")

def unsupported_native_and_catalog(lab,src):
    h=lab.h;before=lab.snapshot_exact(src)
    try:lab.tx(src,f'CREATE TABLE dbo.{BAD_NATIVE}(id tinyint IDENTITY(255,-1) NOT NULL);\nGO\n','COMMIT')
    except RuntimeError as e:
        if not re.search(r'\b2753\b',str(e)):raise
    else:raise AssertionError('native descending tinyint unexpectedly allowed')
    h.check(lab.snapshot_exact(src)==before and lab.admin(src,f"SELECT COUNT(*) FROM sys.tables WHERE name=N'{BAD_NATIVE}';")=='0',
            'native SQL 2753 rejects invalid tinyint increment; full transaction/absence exact')
    # These source declarations are legitimate native objects but deliberately
    # outside the new integral configuration contract. No product test hook.
    for name,definition in ((BAD_REPLICATION,'bigint IDENTITY(-3,2) NOT FOR REPLICATION'),(BAD_DECIMAL,'decimal(19,0) IDENTITY(1,1)')):
        lab.tx(src,f'CREATE TABLE dbo.{name}(id {definition} NOT NULL,n int NOT NULL CONSTRAINT df_{name} DEFAULT(7) CONSTRAINT ck_{name} CHECK(n>=0));\nGO\n','COMMIT')

def unsupported_review(api,lab,src,dst,backup,source_before,target_before,restored,cases,writer):
    h=lab.h
    for name in (BAD_REPLICATION,BAD_DECIMAL):
        api.compare('ddl');row,_=entries(api,name);assert row['state']=='SourceOnly'
        if row['selectable']:
            r=api.review('ddl',[row['differenceId']]);h.check(r['eligible'] is False,'native but outside typed identity scope remains export-only');api.apply(r,writer,'export-only')
        else:
            code,_=api.req('preview',{'mode':'ddl','selected':[row['differenceId']],'includeDependencies':False,'allowDestructive':False})
            h.check(code==409 or (code==202 and api.wait()['state']!='complete'),'outside-scope source object cannot produce executable preview')
        h.check(lab.snapshot_exact(src,cases)==source_before and lab.snapshot_exact(dst)==target_before and lab.snapshot_exact(backup)==restored,
                'excluded source configuration preserves exact all three native states')

def first_negative(api,lab,c,writer,reader,source_before,restored,backup,cases):
    h=lab.h;src,dst=lab.names;target=lab.snapshot_exact(dst)
    r,_=review(api,lab,c,'admitted');body=payload(r,writer)
    for flag in ('backupConfirmed','maintenanceConfirmed'):
        bad=dict(body);bad[flag]=False;code,error=api.req('apply',bad)
        h.check(code==409 and error.get('code')=='confirmation_required',flag+' required before any dispatch')
    h.check(lab.snapshot_exact(dst)==target,'missing confirmation leaves native target exact')
    # The normal Web route refuses reuse of a comparison reader before
    # dispatch. The separate native typed lab proves writer refusal inside
    # the executor; a pre-dispatch denial must not consume this approval.
    code,error=api.req('apply',payload(r,reader))
    h.check(code==409 and error.get('code')=='separate_writer','comparison reader cannot be reused as write credentials')
    code,still=api.req('review')
    h.check(code==200 and still['revisionId']==r['revisionId'] and still['reviewHash']==r['reviewHash'] and lab.snapshot_exact(dst)==target,
            'pre-dispatch reader refusal preserves exact review and native target')
    r,_=review(api,lab,c,'admitted')
    collision='bg_identity_collision_guard';assert re.fullmatch(r'bg_id_[a-z0-9_]+',c.name)
    lab.tx(dst,f'CREATE TABLE dbo.{collision}(n int NOT NULL CONSTRAINT df_{c.name} DEFAULT(991)); INSERT dbo.{collision} DEFAULT VALUES;\nGO\n','COMMIT')
    drift=lab.snapshot_exact(dst);raw=physical(lab,dst,collision)
    outcome=api.apply(r,writer,'rejected');h.check(outcome.get('changes')==0,'late named constraint collision rejected before mutation');api.assert_consumed(r,writer)
    h.check(lab.snapshot_exact(dst)==drift and physical(lab,dst,collision)==raw and lab.admin(dst,f'SELECT n FROM dbo.{collision};')=='991',
            'late collision object, constraint, data and whole native state preserved')
    lab.tx(dst,f'DROP TABLE dbo.{collision};\nGO\n','COMMIT')
    h.check(lab.snapshot_exact(dst)==target and lab.snapshot_exact(src,cases)==source_before and lab.snapshot_exact(backup)==restored,
            'test fixture collision removed; original target/source/backup exact')

def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated normal SQL identity Web fixture selector required')
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');a=p.parse_args()
    root=a.candidate.resolve();frozen=exact_build(root,a.src);cases=tuple(c for c in SQL_DRIVER_CASES if not a.case or c.name in a.case)
    assert cases and (not a.case or len(cases)==len(a.case))
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);inventory_before=inventory(h)
    lab=ProductTableLab(h,'SqlServer');src,dst=lab.names;made=False;failure=None;results=[]
    out=Path(tempfile.mkdtemp(prefix='sql-compound-identity-normal-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        unsupported_native_and_catalog(lab,src)
        for c in cases:
            lab.tx(src,lab.create(c),'COMMIT');h.check(lab.omitted(src,c)==[str(c.start),str(c.default)],'source live allocator previously used: '+c.name)
        source_before=lab.snapshot_exact(src,cases);target_before=lab.snapshot_exact(dst);backup,db,_=lab.backup(dst);restored=lab.snapshot_exact(backup)
        h.check(db=='dbcmp' and backup not in (src,dst) and lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst),
                'actual independent restored backup and distinct source marker')
        sentinels={n:physical(lab,dst,n) for n in ('bg_keep','bg_identity_lab_marker')}
        with ExitStack() as stack:
            sp,tp,bp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,bp})==3
            writer=h.connection('SqlServer',tp,OWNER,h.WRITE);reader=h.connection('SqlServer',tp,'dbcmp_reader',h.READ)
            port=h.freeport();work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                proc=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect('SqlServer',h.connection('SqlServer',sp,'dbcmp_reader',h.READ),reader)
                        unsupported_review(api,lab,src,dst,backup,source_before,target_before,restored,cases,writer)
                        if a.mode=='admitted':first_negative(api,lab,cases[0],writer,reader,source_before,restored,backup,cases)
                        created=[]
                        for c in cases:
                            n0=h.N;before=lab.snapshot_exact(dst,created);old={x.name:physical(lab,dst,x.name) for x in created}
                            r,ids=review(api,lab,c,a.mode)
                            if a.mode=='closed':
                                api.apply(r,writer,'export-only');h.check(lab.snapshot_exact(dst,created)==before,'closed Apply leaves target exact')
                            else:
                                outcome=api.apply(r,writer,'committed');h.check(outcome.get('changes')==1,'one exact compound table committed via actual normal Web')
                                api.assert_consumed(r,writer);api.compare('ddl');row,rows=entries(api,c.name)
                                h.check(all(x['state']=='Equal' for x in rows) and {x['id'] for x in rows}==ids,'fresh normal table and all exact child definitions equal')
                                h.check(lab.declaration(src,c)==lab.declaration(dst,c) and lab.count(dst,c)==0 and lab.allocator(dst,c)=='NULL',
                                        'independent native declaration exact, target empty, allocator unused rather than source last_value')
                                h.check(first_value_rollback(lab,dst,c),'first generated ID and DEFAULT exact in separate rolled-back test transaction; rows absent')
                                h.check(lab.snapshot_exact(dst,created)[0][3]==before[0][3] and all(physical(lab,dst,x.name)==old[x.name] for x in created),
                                        'earlier target table identity, physical objects, row values and live allocator untouched')
                                created.append(c)
                            h.check(lab.snapshot_exact(src,cases)==source_before and lab.snapshot_exact(backup)==restored and
                                    lab.snapshot_exact(dst,created)[0][1:3]==target_before[0][1:3] and lab.marker(dst)==target_before[1] and
                                    all(physical(lab,dst,n)==v for n,v in sentinels.items()),
                                    'source/backup entire native state, target unselected permissions/roles/sentinel/marker exact')
                            results.append({'case':c.name,'checks':h.N-n0})
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
    except Exception as e:
        failure=type(e).__name__+': '+str(e)[:350];print('Normal SQL identity Web fixture failed:',failure.replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'),flush=True)
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
    unchanged=inventory(h)==inventory_before;immutable=exact_build(root,a.src)==frozen
    receipt={'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'mode':a.mode,'results':results,'checks':h.N,
             'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,'passed':failure is None and unchanged and immutable and len(results)==len(cases),
             'scope':'Normal Web SQL compound identity; real separate restored target oracle, exact native config/readback, first value rollback test, no typed/public gate manipulation.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True);assert receipt['passed']

if __name__=='__main__':main()
