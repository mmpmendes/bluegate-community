#!/usr/bin/env python3
"""Exact standard Web review/Apply for F1-02.3; disposable PG only.

The provider's new gates must be independently admitted before positive tests.
This fixture never modifies gates or bypasses the normal reviewed API.
"""
import argparse
from contextlib import ExitStack
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import urllib.request
from table_compound_variable_writer_native import ProductTableLab, PG_DRIVER_CASES, sha
from table_compound_variable_normal_web import exact_build
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_PG_PARAMETERIZED_COMPOUND_WEB_ONLY'
KEEPTABLE='bg_id_scope.bg_parameter_keep'
KEEPSEQ='bg_id_scope.bg_parameter_keep_allocator'

def typed_sql(case):
    return (f'CREATE TABLE "bg_id_scope"."{case.name}" ("id" {case.typ} GENERATED {case.mode} AS IDENTITY '
            f'(SEQUENCE NAME "bg_id_scope"."{case.name}_allocator" START WITH {case.start} INCREMENT BY {case.step} '
            f'MINVALUE {case.minimum} MAXVALUE {case.maximum} CACHE {case.cache} '
            f'{"CYCLE" if case.cycle else "NO CYCLE"}), "n" integer NOT NULL DEFAULT {case.default}, '
            f'CONSTRAINT "ck_{case.name}_n" CHECK ("n">={case.check}));')

def body(rev,writer,**changes):
    return {'revisionId':rev['revisionId'],'reviewHash':rev['reviewHash'],'planHash':rev['planHash'],
            'confirmation':rev['confirmation'],'destructiveConfirmation':rev.get('destructiveConfirmation'),
            'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'writer':writer,**changes}

def raw_unselected(lab,node):
    # Exact native namespace, unselected public relations and a pre-existing
    # table/sequence in the same selected schema, including physical IDs, ACL,
    # declared sequence options and the live allocator. No selected new object.
    return (
        lab.raw(node,'public'),lab.security(node),
        lab.admin(node,f"""SELECT jsonb_build_object(
 'namespace',(SELECT to_jsonb(n) FROM pg_namespace n WHERE n.nspname='bg_id_scope'),
 'relations',(SELECT jsonb_agg(to_jsonb(c) ORDER BY c.oid) FROM pg_class c WHERE c.oid IN ('{KEEPTABLE}'::regclass,'{KEEPSEQ}'::regclass)),
 'attrs',(SELECT jsonb_agg(to_jsonb(a) ORDER BY a.attrelid,a.attnum) FROM pg_attribute a WHERE a.attrelid IN ('{KEEPTABLE}'::regclass,'{KEEPSEQ}'::regclass)),
 'types',(SELECT jsonb_agg(to_jsonb(t) ORDER BY t.oid) FROM pg_type t WHERE t.typrelid='{KEEPTABLE}'::regclass OR t.typelem=(SELECT reltype FROM pg_class WHERE oid='{KEEPTABLE}'::regclass)),
 'sequence',(SELECT to_jsonb(p) FROM pg_sequence p WHERE p.seqrelid='{KEEPSEQ}'::regclass),
 'deps',(SELECT jsonb_agg(to_jsonb(d) ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype) FROM pg_depend d WHERE (d.classid='pg_class'::regclass AND d.objid IN ('{KEEPTABLE}'::regclass,'{KEEPSEQ}'::regclass)) OR (d.refclassid='pg_class'::regclass AND d.refobjid IN ('{KEEPTABLE}'::regclass,'{KEEPSEQ}'::regclass))),
 'rows',(SELECT json_agg(n ORDER BY n) FROM {KEEPTABLE}),
 'live',(SELECT json_build_array(last_value,is_called) FROM {KEEPSEQ}))::text;"""),
        lab.marker(node),lab.admin(node,'SELECT n FROM public.bg_keep ORDER BY n;'))

def select_page(api,case):
    code,p=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={case.name}')
    assert code==200 and p['total']==len(p['rows'])
    rows=[x['row'] for x in p['rows'] if x['row']['key']['kind']=='Table' and x['row']['key']['schema']=='bg_id_scope' and x['row']['key']['name']==case.name]
    assert len(rows)==1
    return rows[0],p['rows']

def review(api,h,case,selected,admitted):
    # Existing compound typed contract explicitly disallows generic dependency
    # closure and any destructive operation. This is NOT Api.review's generic
    # includeDependencies=True fixture default.
    code,_=api.req('preview',{'mode':'ddl','selected':selected,'includeDependencies':False,'allowDestructive':False})
    h.check(code==202,'exact ordinary single-table preview accepted')
    h.check(api.wait()['state']=='complete','exact ordinary single-table preview completed')
    code,p=api.req('preview');rc,r=api.req('review');assert code==rc==200
    sql=typed_sql(case);artifact='-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- '+sql+'\n'
    h.check(p['requested']==p['included']==selected and not p['addedDependencies'] and len(p['changes'])==1 and
        p['dependenciesAllowed'] is False and p['destructiveAllowed'] is False and p['planSha256']==r['planHash'] and
        p['scriptSha256']==hashlib.sha256(p['script'].encode()).hexdigest() and p['script']==artifact,
        'exact commented typed command, selected object, dependency/destruction flags, and hashes')
    if admitted:
        ddl=r.get('ddl') or {}
        h.check(r.get('eligible') is True and not r['destructive'] and ddl.get('sql')==sql and ddl.get('tables')==[] and
            ddl.get('requiredDatabasePrincipal')==OWNER,'normal review executable exact parameterized command only')
        evidence=ddl.get('pgCompoundEvidenceSha256')
        h.check(isinstance(evidence,str) and re.fullmatch('[0-9a-f]{64}',evidence) is not None and r['source']!=r['target'] and r['source'] and r['target'],
            'exact native evidence digest and distinct physical endpoint identities')
    else:
        h.check(r['eligible'] is False and r.get('ddl') is None,'unqualified normal review cannot enter writer')
    return r

def exercise(api,lab,case,mode,writer,reader,dst):
    h=lab.h;api.compare('ddl');row,_=select_page(api,case);h.check(row['state']=='SourceOnly','selected new table detected source-only')
    if mode=='closed' and not row['selectable']:
        h.check(api.req('preview')[0]==404,'closed parameterized reader exposes no selectable or executable review')
        return None
    h.check(row['selectable'] and bool(row['differenceId']),'normal comparison selects one complete typed table')
    selected=[row['differenceId']]
    if mode=='closed':
        r=review(api,h,case,selected,False);api.apply(r,writer,'export-only');return None
    first=review(api,h,case,selected,True);approved=review(api,h,case,selected,True)
    h.check(first['planHash']==approved['planHash'] and first['ddl']['pgCompoundEvidenceSha256']==approved['ddl']['pgCompoundEvidenceSha256'] and
        first['source']==approved['source'] and first['target']==approved['target'],'fresh normal review retains exact native evidence and physical endpoints')
    original=lab.snapshot_exact(dst)
    code,err=api.req('apply',body(approved,writer,backupConfirmed=False))
    h.check(code==409 and err.get('code')=='confirmation_required','missing backup confirmation rejected before dispatch')
    code,err=api.req('apply',body(approved,reader))
    h.check(code==409 and err.get('code')=='separate_writer','metadata reader rejected as writer before dispatch')
    h.check(lab.snapshot_exact(dst)==original,'negative authorization controls do not change target')
    if mode=='collision':
        # A legitimate ordinary owner adds only the conflicting name *after*
        # the exact reviewed SQL has been created. Its new allocator and OID
        # become part of the post-collision expected untouched target.
        lab.tx(dst,f'CREATE SEQUENCE {lab.sequence(case)} AS bigint START WITH 1000 INCREMENT BY 2;', 'COMMIT')
        collision=(lab.snapshot_exact(dst),lab.admin(dst,f'SELECT last_value,is_called FROM {lab.sequence(case)};'))
        outcome=api.apply(approved,writer,'rejected')
        h.check(outcome.get('changes')==0,'late owned-sequence name collision rejected without dispatch or writes')
        api.assert_consumed(approved,writer)
        h.check((lab.snapshot_exact(dst),lab.admin(dst,f'SELECT last_value,is_called FROM {lab.sequence(case)};'))==collision and
            lab.admin(dst,f"SELECT to_regclass('{lab.name(case)}') IS NULL;")=='t','exact late-collision baseline preserved and table absent')
        return collision
    outcome=api.apply(approved,writer,'committed')
    h.check(outcome.get('changes')==1,'one typed parameterized compound table committed')
    api.assert_consumed(approved,writer)
    api.compare('ddl');row,rows=select_page(api,case)
    children=[x['row'] for x in rows if x['row']['key']['schema']=='bg_id_scope' and x['row']['key'].get('parent')==case.name and x['row']['key']['name'] in ('n','ck_'+case.name+'_n')]
    h.check(row['state']=='Equal' and len(children)==2 and all(c['state']=='Equal' and not c['selectable'] for c in children),'normal fresh comparison equal for table and supported atomic members')
    return None

def one(h,case,mode,root,app,out):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias'];lab=ProductTableLab(h,'PostgreSql');src,dst=lab.names
    before=inventory(h);made=False;log=out/(case.name+'-'+mode+'.log');n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            lab.tx(node,f'CREATE TABLE {KEEPTABLE}(n integer); INSERT INTO {KEEPTABLE} VALUES (17),(29),(NULL); CREATE SEQUENCE {KEEPSEQ} AS bigint START WITH 700 INCREMENT BY 3; SELECT nextval(\'{KEEPSEQ}\');'+(f"SELECT nextval('{KEEPSEQ}');" if i else ''),'COMMIT')
        lab.tx(src,lab.create(case),'COMMIT');h.check(lab.omitted(src,case)==[str(case.start),str(case.default)],'source live custom allocator advanced')
        source=lab.snapshot_exact(src,(case,));source_unselected=raw_unselected(lab,src);target=lab.snapshot_exact(dst);target_unselected=raw_unselected(lab,dst)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.snapshot_exact(backup);restored_unselected=raw_unselected(lab,backup)
        h.check(lab.marker(src)!=lab.marker(dst) and lab.marker(dst)==lab.marker(backup) and
            lab.admin(dst,f'SELECT last_value,is_called FROM {KEEPSEQ};')==lab.admin(backup,f'SELECT last_value,is_called FROM {KEEPSEQ};'),
            'actual independent restored target marker, existing allocator, and distinct source')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection('PostgreSql',tp,'dbcmp_reader',h.READ)
                        api.connect('PostgreSql',h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),reader)
                        collision=exercise(api,lab,case,mode,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader,dst)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
        if mode=='closed':
            h.check(lab.snapshot_exact(dst)==target,'closed route leaves exact original target unchanged')
        elif mode=='collision':
            h.check(collision is not None and (lab.snapshot_exact(dst),lab.admin(dst,f'SELECT last_value,is_called FROM {lab.sequence(case)};'))==collision,
                'collision after normal Web teardown still exact')
        else:
            # Record product proof before any test uses the new allocator.
            h.check(lab.declaration(src,case)==lab.declaration(dst,case) and lab.count(dst,case)==0 and lab.allocator(dst,case)==f'{case.start}|false',
                'actual Web Apply exact identity/configuration/ownership, new table empty and allocator uncalled')
            h.check(raw_unselected(lab,dst)==target_unselected,'all unselected physical metadata, owner/ACL, data and live allocator unchanged')
            # Independent native semantic check in a deliberately separate
            # rolled-back test transaction. PostgreSQL sequence advancement
            # is NOT transactional; only newly created disposable allocator
            # is exercised, after initial-state product evidence was recorded.
            first=lab.tx(dst,lab.insert(case),'ROLLBACK').strip().replace('|',' ').split()
            h.check(first==[str(case.start),str(case.default)] and lab.count(dst,case)==0 and lab.allocator(dst,case).endswith('|true'),
                'separate rolled-back first omission returns native START and DEFAULT; product initial proof remains distinct')
            lab.reject(dst,f'INSERT INTO {lab.name(case)}(n) VALUES ({case.check-1});',OWNER,'check constraint')
            h.check(lab.count(dst,case)==0,'native CHECK rejects incompatible value after Apply')
            requested=case.start
            if case.mode=='ALWAYS':
                lab.reject(dst,f'INSERT INTO {lab.name(case)}(id,n) VALUES ({requested},{case.default});',OWNER,'cannot insert a non-default value')
                h.check(lab.count(dst,case)==0,'native ALWAYS rejects explicit ID without overriding')
            else:
                got=lab.tx(dst,f'INSERT INTO {lab.name(case)}(id,n) VALUES ({requested},{case.default}) RETURNING id,n;','ROLLBACK').strip().replace('|',' ').split()
                h.check(got==[str(requested),str(case.default)] and lab.count(dst,case)==0,'native BY DEFAULT accepts explicit ID and independent rollback leaves table empty')
        h.check(raw_unselected(lab,dst)==target_unselected and lab.snapshot_exact(src,(case,))==source and raw_unselected(lab,src)==source_unselected and
            lab.snapshot_exact(backup)==restored and raw_unselected(lab,backup)==restored_unselected,
            'source, existing destination objects and real restored copy unchanged')
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]').replace(lab.nonce,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact exclusive Docker inventory restored')
    return {'case':case.name,'mode':mode,'checks':h.N-n0,'webLogSha256':sha(log)}

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted','collision'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Explicit isolated PostgreSQL parameterized normal Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    cases=tuple(c for c in PG_DRIVER_CASES if c.name in a.case);assert cases and len(cases)==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f1-pg-parameterized-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for c in cases:results.append(one(h,c,a.mode,root,frozen[1],out))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),
            'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
