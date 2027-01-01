#!/usr/bin/env python3
"""Normal Web broad nullable suffix, with independent native TOAST and row proof."""
import argparse
from contextlib import ExitStack
import json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import (WebColumnLab,body,preview,refused,selected_rows,script_contains,command_exact,command_diagnostic,exact_review,observe_post,LEGACY)
from column_family_native_reference import PG_CASES
from column_append_typed_native import seed
from pg_broad_append_typed_native import toast,ordinary_toast,no_toast,stable_main
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_PG_BROAD_APPEND_WEB_ONLY'
LABEL='Independent ordered PostgreSQL broad nullable append (typed review)'
EVIDENCE='pgBroadAppendEvidenceSha256'
TERMINAL='pg_broad_nullable_append_commit_verified'
CASE=PG_CASES[1]
TYPES={'numeric(18,4)':'pg_catalog.numeric(18,4)','character(4)':'pg_catalog.bpchar(4)','character varying(12)':'pg_catalog.varchar(12)','bytea':'pg_catalog.bytea','date':'pg_catalog.date','time(6) without time zone':'pg_catalog.time(6)','timestamp(6) without time zone':'pg_catalog.timestamp(6)','timestamp(3) with time zone':'pg_catalog.timestamptz(3)','uuid':'pg_catalog.uuid','boolean':'pg_catalog.bool'}

def expected_sql(table,case=CASE):
    return '\n'.join(f'ALTER TABLE {table} ADD COLUMN {c.name} {TYPES[c.typ]} NULL;' for c in case.columns)

def review(api,lab,selected,admitted):
    h=lab.h;status,result,p,r=preview(api,selected)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'broad suffix normal review completed')
    expected=expected_sql(lab.qname(CASE.name))
    h.check(set(selected)==set(p['requested'])==set(p['included']) and len(p['changes'])==len(selected)==10 and not p['addedDependencies'] and p['destructiveAllowed'] is False and p['planSha256']==r['planHash'],'exact full selected ten-column suffix, no generic dependencies/destruction')
    if not script_contains(p['script'],expected,lab.engine):command_diagnostic(CASE,expected,p['script'],'display')
    h.check(script_contains(p['script'],expected,lab.engine) and all(not x.strip() or x.startswith('--') for x in p['script'].splitlines()),'exact ordered typed SQL, commented application-only export')
    if not admitted:
        h.check(r['eligible'] is False and r.get('ddl') is None,'closed broad route no executable review')
    else:
        d=r.get('ddl') or {}
        h.check(r['eligible'] is True and not r['destructive'] and command_exact(d.get('sql',''),expected,lab.engine),'exact broad reviewed executable SQL')
        h.check(all(c['selectionGranularity']==LABEL for c in p['changes']) and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None,'typed label and bound broad evidence; no legacy fallback')
    return r

def exercise(api,lab,source,restored,backup,names,mode,writer,reader):
    h=lab.h;src,dst=lab.names;c=CASE;legacy=lab.legacy;results=[]
    ap=lambda: lab.state_columns(dst,names)
    source_state=lambda:(lab.state_columns(src,names),toast(lab,src,c.name))
    restore_state=lambda:(lab.state_columns(backup,names),toast(lab,backup,c.name))
    oldToast=toast(lab,dst,c.name);h.check(ordinary_toast(source[1]) and no_toast(oldToast) and no_toast(restored[1]),'exact native before: source owned TOAST, target and restore none')
    api.compare('ddl');rows=selected_rows(api,lab,c.name,[x.name for x in c.columns]);assert all(x['state']=='SourceOnly' for x in rows.values())
    selected=[rows[x.name]['differenceId'] or rows[x.name]['id'] for x in reversed(c.columns)]
    initial=ap();n0=h.N
    refused(api,h,selected[:-1],writer,'skipped first native broad ordinal')
    h.check(ap()==initial and toast(lab,dst,c.name)==oldToast,'skipped ordinal target unchanged')
    api.compare('ddl')
    if mode=='closed' and any(not r['selectable'] for r in rows.values()):refused(api,h,selected,writer,'gate-closed broad suffix')
    else:
        r=review(api,lab,selected,mode=='admitted')
        if mode=='closed':api.apply(r,writer,'export-only')
        else:
            old=lab.old_rows(dst,c);physical=lab.physical(dst,c.name);ordinal=lab.ordinal(dst,c.name);unrelated=lab.unrelated(dst,c.name,names)
            code,err=api.req('apply',body(r,writer,backupConfirmed=False));h.check(code==409 and err.get('code')=='confirmation_required','missing backup consent')
            code,err=api.req('apply',body(r,reader));h.check(code==409 and err.get('code')=='separate_writer','same reader refused')
            h.check(api.req('review')[1]['revisionId']==r['revisionId'] and ap()==initial,'predispatch checks retain revision and native state')
            result=api.apply(r,writer,'committed')
            h.check(result.get('changes')==10 and result.get('code')==TERMINAL,'exact broad terminal and ten selected columns')
            api.assert_consumed(r,writer);api.compare('ddl')
            h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,c.name,[col.name for col in c.columns]).values()),'fresh normal compare equal for all ten types')
            observe_post(lab,c,initial,old,physical,ordinal,unrelated,names,source[0],restored[0],backup)
            afterToast=toast(lab,dst,c.name)
            h.check(ordinary_toast(afterToast) and stable_main(oldToast,afterToast),'owned native TOAST/index and internal dependency created; original main heap identity retained')
            reference=lab.login(src,lab.witness_query(c));observed=lab.tx(dst,lab.witness_insert(c)+lab.witness_query(c),'ROLLBACK')
            h.check(observed==reference and lab.old_rows(dst,c)==old,'boundary values Unicode/bytes/temporal/numeric/uuid/bool roundtrip; independent rollback')
    if mode=='closed':h.check(ap()==initial and toast(lab,dst,c.name)==oldToast,'closed scope exact target unchanged')
    h.check(source_state()==source and restore_state()==restored,'source and independent native backup including TOAST unchanged')
    results.append({'case':c.name,'state':'committed' if mode=='admitted' else 'closed','checks':h.N-n0})
    api.compare('ddl');n0=h.N
    row=selected_rows(api,lab,legacy.name,[legacy.columns[0].name])[legacy.columns[0].name];assert row['state']=='SourceOnly'
    sel=[row['differenceId'] or row['id']]
    initial=ap();old=lab.old_rows(dst,legacy);physical=lab.physical(dst,legacy.name);ordinal=lab.ordinal(dst,legacy.name);unrelated=lab.unrelated(dst,legacy.name,names);broad_before=toast(lab,dst,c.name)
    r=exact_review(api,h,lab,legacy,sel,True,True)
    h.check(not r['ddl'].get(EVIDENCE),'legacy single integer append does not enter broad bridge')
    outcome=api.apply(r,writer,'committed');h.check(outcome.get('changes')==1 and outcome.get('code')=='ok','legacy native ordinary single append terminal preserved')
    api.assert_consumed(r,writer);api.compare('ddl');h.check(selected_rows(api,lab,legacy.name,[legacy.columns[0].name])[legacy.columns[0].name]['state']=='Equal','legacy fresh equality')
    observe_post(lab,legacy,initial,old,physical,ordinal,unrelated,names,source[0],restored[0],backup)
    h.check(toast(lab,dst,c.name)==broad_before and source_state()==source and restore_state()==restored,'legacy apply preserves broad TOAST/source/backup')
    results.append({'case':legacy.name,'state':'committed','checks':h.N-n0})
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated PG broad append Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='PostgreSql';h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    lab=WebColumnLab(h,engine);src,dst=lab.names;cases=(CASE,lab.legacy);lab.cases=cases;names=tuple(c.name for c in cases)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-append-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,cases,())
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=(lab.state_columns(src,names),toast(lab,src,CASE.name));restored=(lab.state_columns(backup,names),toast(lab,backup,CASE.name))
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored target shape and old data')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection(engine,tp,'dbcmp_reader',h.READ);api.connect(engine,h.connection(engine,sp,'dbcmp_reader',h.READ),reader)
                        results=exercise(api,lab,source,restored,backup,names,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact Docker inventory restored')
        receipt={'engine':engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==2 and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
