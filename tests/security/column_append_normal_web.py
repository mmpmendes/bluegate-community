#!/usr/bin/env python3
"""F1-03 exact native nullable suffix normal Web compatibility and Apply.

Separate gate-admitted and closed modes. No manual SQL substitute for Apply;
native SQL below only seeds disposable witnesses or creates a competing change.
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

from column_family_native_reference import Column, Case, ColumnLab, SQL_CASES, PG_CASES, SQL_INTS, PG_INTS, NEGATIVE
from column_append_typed_native import seed
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_F1_COLUMN_APPEND_WEB_ONLY'
SQL_LABEL='Independently reviewed SQL Server ordered nullable append'
LOW='dbcmp_append_low'
LEGACY='bg_col_append_legacy'
COLLISION='bg_col_append_collision'

class WebColumnLab(ColumnLab):
    def __init__(self,h,engine):
        super().__init__(h,engine)
        # SQL float is a historical safe simple nullable type outside the
        # new finite-scalar contract; PG simple integer remains old path.
        simple=PG_INTS[1] if self.pg else Column('tail_float','float(53)','-1.5','1.5','legacy')
        self.legacy=Case(LEGACY,(simple,))
        self.collision=Case(COLLISION,PG_INTS if self.pg else SQL_INTS)
        self.cases=(PG_CASES[:1] if self.pg else SQL_CASES)+(self.legacy,self.collision)
    def initialize(self,node,source):
        super().initialize(node,source);h=self.h
        # A new synthetic login with no write or selected metadata privilege.
        # No selected table/schema grants, no changes after observations.
        if self.pg:self.admin(node,f"CREATE ROLE {LOW} LOGIN PASSWORD '{h.WRITE}';",False)
        else:
            self.admin(node,f"CREATE LOGIN {LOW} WITH PASSWORD='{h.WRITE}', CHECK_POLICY=OFF;",False,'master')
            self.admin(node,f"CREATE USER {LOW} FOR LOGIN {LOW};",False)
    def exact_expected_sql(self,case,legacy):
        n=self.qname(case.name);cols=[]
        for c in case.columns:
            typ=c.typ
            if self.pg and not legacy:typ={'smallint':'pg_catalog.int2','integer':'pg_catalog.int4','bigint':'pg_catalog.int8'}[typ]
            if not self.pg and c.family in ('unicode','character'):
                collation=self.admin(self.names[0],f"SELECT collation_name FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') AND name=N'{c.name}';")
                assert re.fullmatch('[A-Za-z0-9_]+',collation)
                typ+=' COLLATE '+collation
            cols.append(f'{c.name} {typ} NULL')
        return ('\n'.join(f'ALTER TABLE {n} ADD COLUMN {col};' for col in cols) if self.pg else f'ALTER TABLE {n} ADD '+', '.join(cols)+';')

def normalize(sql):return re.sub(r'[\s\[\]"]+','',sql.lower())

def legacy_pg_nullable(sql):
    # The historical ColumnSql renderer omits NULL for nullable columns.
    # Accept only that exact semantic synonym for one ordinary int4 ADD.
    # Never remove NOT NULL, DEFAULT, arbitrary suffixes or other commands.
    sql=sql.replace('pg_catalog.int4','integer')
    return re.sub(r'(altertable[a-z0-9_]+\.[a-z0-9_]+addcolumn[a-z0-9_]+integer)null;',r'\1;',sql)

def command_exact(sql,expected,engine,legacy=False):
    a,b=normalize(sql),normalize(expected)
    if engine=='PostgreSql' and legacy:a,b=legacy_pg_nullable(a),legacy_pg_nullable(b)
    return a==b

def script_contains(sql,expected,engine,legacy=False):
    commands='\n'.join(line.removeprefix('-- ') for line in sql.splitlines())
    a,b=normalize(commands),normalize(expected)
    if engine=='PostgreSql' and legacy:a,b=legacy_pg_nullable(a),legacy_pg_nullable(b)
    return b in a

def command_diagnostic(case,expected,actual,stage):
    # Only fixture-owned ALTER TABLE lines. Never emit an entire plan, data,
    # connection details or arbitrary exception content. Redact SQL literals.
    lines=[]
    for line in actual.splitlines():
        line=line.removeprefix('-- ').strip()
        if line.upper().startswith('ALTER TABLE ') and case.name in line.lower():
            lines.append(re.sub(r"'(?:''|[^'])*'", "'[redacted]'",line)[:600])
    print('DIAGNOSTIC append SQL '+json.dumps({'case':case.name,'stage':stage,'expected':expected[:1600],'observedAlterLines':lines[:12]}),flush=True)

def selected_rows(api,lab,table,names):
    code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={table}')
    assert code==200 and page['total']==len(page['rows'])
    rows=[x['row'] for x in page['rows'] if x['row']['key']['kind']=='Column' and x['row']['key']['schema']==lab.schema and x['row']['key']['parent']==table and x['row']['key']['name'] in names]
    assert len(rows)==len(names) and {r['key']['name'] for r in rows}==set(names)
    return {r['key']['name']:r for r in rows}

def body(review,writer,**changes):
    return {'revisionId':review['revisionId'],'reviewHash':review['reviewHash'],'planHash':review['planHash'],'confirmation':review['confirmation'],'destructiveConfirmation':review.get('destructiveConfirmation'),'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'writer':writer,**changes}

def preview(api,selected):
    status,error=api.req('preview',{'mode':'ddl','selected':selected,'includeDependencies':False,'allowDestructive':False})
    if status!=202:return status,error,None,None
    result=api.wait()
    if result['state']!='complete':return status,result,None,None
    ps,plan=api.req('preview');rs,review=api.req('review')
    assert ps==rs==200
    return status,result,plan,review

def refused(api,h,selected,writer,label):
    status,error,plan,r=preview(api,selected)
    if status==202 and plan is None:
        h.check(error['state']=='blocked' and not error['hasPreview'],label+' blocked preview rather than failed worker')
    elif status!=202:
        h.check(status in (400,409,422) and isinstance(error.get('code'),str),label+' refused selection before execution')
    else:
        h.check(r.get('eligible') is False and r.get('ddl') is None,label+' ineligible review cannot dispatch through generic path')
        code,err=api.req('apply',body(r,writer))
        h.check(code==409 and err.get('code')=='approval_invalid',label+' blocked normal Apply')
    h.check(api.req('status')[1].get('applyOutcome') is None,label+' no terminal write dispatch')

def exact_review(api,h,lab,case,selected,eligible,legacy=False):
    status,result,p,r=preview(api,selected)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal exact selected-column preview completed')
    expected=lab.exact_expected_sql(case,legacy)
    ids=set(selected)
    h.check(len(ids)==len(selected)==len(p['requested'])==len(p['included'])==len(p['changes']) and set(p['requested'])==ids==set(p['included']) and not p['addedDependencies'] and p['dependenciesAllowed'] is False and p['destructiveAllowed'] is False and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected IDs/dependencies/destruction flags and selected review hash')
    matches=script_contains(p['script'],expected,lab.engine,legacy)
    if not matches:command_diagnostic(case,expected,p['script'],'display')
    h.check(matches,'displayed complete nullable suffix command in native ordinal order')
    if not legacy:
        if lab.pg:h.check(all(line.startswith('--') or not line.strip() for line in p['script'].splitlines()),'PG new typed artifact is commented, no standalone SQL fallback')
        else:h.check("THROW 50000, 'Application-only review" in p['script'],'SQL new typed artifact explicitly blocks standalone execution')
    if not eligible:
        h.check(r['eligible'] is False and r.get('ddl') is None,'gate-closed new ordered suffix cannot dispatch')
    else:
        ddl=r.get('ddl') or {}
        matches=command_exact(ddl.get('sql',''),expected,lab.engine,legacy)
        if not matches:command_diagnostic(case,expected,ddl.get('sql',''),'execution')
        h.check(r['eligible'] is True and not r['destructive'] and matches,'normal reviewed executable typed SQL matches exact suffix only')
        if not legacy:
            if not lab.pg:h.check(all(c['selectionGranularity']==SQL_LABEL for c in p['changes']),'SQL typed append label, no generic fallback')
            key='pgNullableAppendEvidenceSha256' if lab.pg else 'sqlAppendNullableEvidenceSha256'
            evidence=ddl.get(key)
            h.check(isinstance(evidence,str) and re.fullmatch('[0-9a-f]{64}',evidence) is not None and r['source'] and r['target'] and r['source']!=r['target'],'independently bound native evidence and exact distinct endpoint identities')
    return r

def observe_post(lab,c,initial,old,physical,ordinal,unrelated,names,source,restored,backup):
    h=lab.h;src,dst=lab.names;n=lab.qname(c.name);ords=lab.ordinal(dst,c.name)
    h.check(ords[:len(ordinal)]==ordinal and ords==lab.ordinal(src,c.name) and lab.catalog(dst,c.name)==lab.catalog(src,c.name),'actual native exact ordered columns and declared shape, old keys/indexes equal')
    pred=' OR '.join(f'{x.name} IS NOT NULL' for x in c.columns)
    h.check(lab.admin(dst,f'SELECT COUNT(*) FROM {n} WHERE {pred};')=='0' and lab.old_rows(dst,c)==old and lab.physical(dst,c.name)==physical,'native old rows, physical identity, indexes and live counter unchanged; all new historical values NULL')
    h.check(lab.unrelated(dst,c.name,names)==unrelated and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'all unselected native catalogue, rows, permissions and marker intact')
    h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'exact source and actual independent restored baseline untouched')
    if c.prefix!='identity':
        # Future omission semantics in a separate native transaction, never a
        # write substitute for application. Do not consume existing identity.
        query=("SELECT COUNT(*) FROM "+n+" WHERE id=8181 AND "+' AND '.join(f'{col.name} IS NULL' for col in c.columns)+';')
        h.check(lab.tx(dst,lab.batch(f'INSERT INTO {n}(id) VALUES (8181);')+lab.batch(query),'ROLLBACK')=='1' and lab.old_rows(dst,c)==old,'future omitted values NULL and independent native insertion rollback')

def exercise(api,lab,source,restored,backup,names,cases,mode,writer,reader,low):
    h=lab.h;src,dst=lab.names;results=[]
    # Exact source-only negative columns must fail product review; don't infer
    # rejection from an unavailable generic selector or invoke native ALTER.
    for name in NEGATIVE:
        api.compare('ddl');row=selected_rows(api,lab,name,('tail_int',))['tail_int'];assert row['state']=='SourceOnly'
        initial=lab.state_columns(dst,names);n0=h.N
        refused(api,h,[row['differenceId'] or row['id']],writer,name)
        h.check(lab.state_columns(dst,names)==initial and lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,name+' no writes; native source/target/restore exact')
        results.append({'case':name,'state':'blocked','checks':h.N-n0})
    for c in cases:
        api.compare('ddl');rows=selected_rows(api,lab,c.name,[col.name for col in c.columns])
        assert all(r['state']=='SourceOnly' for r in rows.values())
        # Send reverse ordering deliberately. Native source ordinals are the
        # only authority, not UI order.
        selected=[rows[col.name]['differenceId'] or rows[col.name]['id'] for col in reversed(c.columns)]
        legacy=c.name==LEGACY;admitted=mode=='admitted' or legacy
        initial=lab.state_columns(dst,names);n0=h.N
        if not admitted and any(not r['selectable'] for r in rows.values()):
            refused(api,h,selected,writer,c.name)
            h.check(lab.state_columns(dst,names)==initial,'closed source-only selection preserves all raw target state')
            results.append({'case':c.name,'state':'closed','checks':h.N-n0});continue
        r=exact_review(api,h,lab,c,selected,admitted,legacy)
        if not admitted:
            api.apply(r,writer,'export-only')
            h.check(lab.state_columns(dst,names)==initial,'closed reviewed suffix leaves target exact')
            results.append({'case':c.name,'state':'closed','checks':h.N-n0});continue
        old=lab.old_rows(dst,c);physical=lab.physical(dst,c.name);ordinal=lab.ordinal(dst,c.name);unrelated=lab.unrelated(dst,c.name,names)
        if c==cases[0]:
            code,err=api.req('apply',body(r,writer,backupConfirmed=False))
            h.check(code==409 and err.get('code')=='confirmation_required','explicit missing backup consent refused without dispatch')
            code,err=api.req('apply',body(r,reader))
            h.check(code==409 and err.get('code')=='separate_writer','same read principal refused without dispatch')
            code,current=api.req('review')
            h.check(code==200 and current['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'pre-dispatch rejects preserve exact revision and target')
            code,error=api.req('apply',body(r,low))
            h.check(code==202,'distinct insufficient writer dispatched to actual guarded writer')
            outcome=api.wait()['applyOutcome']
            h.check(outcome['state'] in ('rejected','rolled_back') and outcome['changes']==0 and lab.state_columns(dst,names)==initial,'insufficient writer denies without mutation; no unknown or commit')
            api.assert_consumed(r,low)
            api.compare('ddl');r=exact_review(api,h,lab,c,selected,True,legacy)
        if c.name==COLLISION:
            # Own legitimate synthetic actor creates conflicting first column
            # after review. No other selected column may be applied.
            lab.tx(dst,lab.append_sql(c.name,c.columns[:1]),'COMMIT')
            after_collision=lab.state_columns(dst,names)
            assert len(lab.ordinal(dst,c.name))==len(ordinal)+1
            outcome=api.apply(r,writer,'rejected')
            h.check(outcome['changes']==0 and lab.state_columns(dst,names)==after_collision,'stale late collision rejected and competing column untouched')
            api.assert_consumed(r,writer)
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'late collision source and restore unchanged')
            results.append({'case':c.name,'state':'collision-rejected','checks':h.N-n0});continue
        outcome=api.apply(r,writer,'committed')
        terminal='ok' if not lab.pg or legacy else 'pg_nullable_append_commit_verified'
        h.check(outcome.get('changes')==len(selected) and outcome.get('code')==terminal,'exact expected committed terminal and selected column count')
        api.assert_consumed(r,writer);api.compare('ddl')
        after=selected_rows(api,lab,c.name,[col.name for col in c.columns])
        h.check(all(x['state']=='Equal' for x in after.values()),'fresh normal comparison equal for every appended ordinal')
        observe_post(lab,c,initial,old,physical,ordinal,unrelated,names,source,restored,backup)
        results.append({'case':c.name,'state':'committed','checks':h.N-n0})
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=('SqlServer','PostgreSql'),required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated ordinary nullable append Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    lab=WebColumnLab(h,a.engine);src,dst=lab.names;cases=tuple(c for c in lab.cases if a.mode=='admitted' or c.name!=COLLISION)
    names=tuple(c.name for c in cases)+NEGATIVE;out=Path(tempfile.mkdtemp(prefix='f1-column-append-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);made=False;results=[];log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(a.engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,cases,NEGATIVE)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.state_columns(backup,names);source=lab.state_columns(src,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.ordinal(dst,name)==lab.ordinal(backup,name) and lab.all_rows(dst,name)==lab.all_rows(backup,name) for name in names),'actual independent restored target logical ordinal/rows and distinct source')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(a.engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30)
                    api=h.Api(url)
                    try:
                        reader=h.connection(a.engine,tp,'dbcmp_reader',h.READ);api.connect(a.engine,h.connection(a.engine,sp,'dbcmp_reader',h.READ),reader)
                        results=exercise(api,lab,source,restored,backup,names,cases,a.mode,h.connection(a.engine,tp,OWNER,h.WRITE),reader,h.connection(a.engine,tp,LOW,h.WRITE))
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
        clean=inventory(h)==before;h.check(clean,'exact owned Docker inventory restored')
        receipt={'engine':a.engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases)+len(NEGATIVE) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
