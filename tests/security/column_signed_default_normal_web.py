#!/usr/bin/env python3
"""Signed/zero DEFAULT Web qualification skeleton; exact native helpers only.

No gate change or manual SQL fallback. The bridge must explicitly supply its
review label/evidence and terminal contract before an admitted run.
"""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,normalize
from sql_integer_default_typed_native import DefaultLab, CASES as SQL_CASES, GUARD
from pg_required_default_typed_native import RequiredLab,seed as seed_pg,TABLE,FUTURE,NAMES
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
from native_snapshot_batch import SnapshotBatcher

SELECTOR='BLUEGATE_F1_COLUMN_SIGNED_DEFAULT_WEB_ONLY'
PG_COLUMNS=('tail_zero','tail_neg','tail_min')
SQL_LABEL='Independently reviewed SQL Server signed integer DEFAULT'
SQL_EVIDENCE='sqlIntegerDefaultEvidenceSha256'
SQL_EFFECT='sqlIntegerDefaultEffectSha256'
SQL_ROWS='sqlIntegerDefaultHistoricalRows'
PG_LABEL='Independent ordered PostgreSQL signed required DEFAULT (typed review)'
PG_EVIDENCE='pgRequiredDefaultProductEvidenceSha256'
PG_TERMINAL='pg_required_default_commit_verified'
SQL_LEGACY_EXISTING_LABEL='Independent reviewed named constraint creation'

@dataclass(frozen=True)
class Bridge:
    label:str
    evidence:str
    terminal:str
    confirmation:str='existingRowsConfirmed'
    effect:str='existingRowsEffect'
    include_constraint:bool=False
    def __post_init__(self):
        assert self.label
        assert re.fullmatch('[A-Za-z][A-Za-z0-9_]*',self.evidence)
        assert re.fullmatch('[A-Za-z0-9_:]+',self.terminal)

def sql_commands(c):
    n='dbo.'+c.name;d='DF_'+c.name;literal=f'({c.literal})'
    if c.append:return (f'ALTER TABLE {n} ADD n {c.typ} '+('NULL' if c.nullable else 'NOT NULL')+f' CONSTRAINT {d} DEFAULT {literal};',)
    add=f'ALTER TABLE {n} ADD CONSTRAINT {d} DEFAULT {literal} FOR n;'
    return (f'ALTER TABLE {n} DROP CONSTRAINT {d};',add) if c.kind=='replace' else (add,)

def pg_commands():
    return tuple(f'ALTER TABLE bg_id_scope.{TABLE} ADD COLUMN {n} pg_catalog.int4 DEFAULT {v} NOT NULL;'
      for n,v in zip(PG_COLUMNS,('0',"'-7'::pg_catalog.int4","'-2147483648'::pg_catalog.int4")))

def exact_commands(sql,expected,display=False):
    s='\n'.join(x.removeprefix('-- ') for x in sql.splitlines()) if display else sql
    actual=re.findall(r'(?im)^[ \t]*ALTER\s+TABLE\s+[^;]+;',s)
    if [normalize(x) for x in actual]!=[normalize(x) for x in expected]:return False
    for x in actual:s=s.replace(x,'',1)
    return not re.search(r'(?im)^\s*(?:INSERT|UPDATE|DELETE|MERGE|DROP|CREATE|TRUNCATE|ALTER)\s+',s)

def exact_legacy_existing(sql,expected,display=False):
    # The old named DEFAULT route has an exact typed ALTER wrapped by
    # SqlServerModuleExport.Script / SqlServerSimpleConstraintApply.Prepare.
    # Compare the entire known wrapper, never extract arbitrary dynamic SQL.
    if len(expected)!=1:return False
    statement=expected[0]
    if not re.fullmatch(r"ALTER TABLE \[dbo\]\.\[bg_df_existing_[a-z_]+\] ADD CONSTRAINT \[DF_bg_df_existing_[a-z_]+\] DEFAULT [() +.0-9-]+ FOR \[n\];",statement):return False
    settings=("SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\n"
              "SET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n")
    command="EXEC sys.sp_executesql N'"+statement.replace("'","''")+"';"
    if not display:return sql==settings+command
    return sql==("-- SQL Server reviewed independent constraint creation\nSET XACT_ABORT ON;\n"+settings+
        "IF DB_NAME() <> N'dbcmp' THROW 50000, 'Review target database', 1;\nBEGIN TRY\nBEGIN TRANSACTION;\n"+
        command+"\nCOMMIT;\nEND TRY\nBEGIN CATCH\nIF @@TRANCOUNT > 0 ROLLBACK;\nTHROW;\nEND CATCH;\n")

def rows(api,lab,table):
    code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={table}')
    assert code==200 and page['total']==len(page['rows'])
    return {(x['row']['key']['kind'],x['row']['key']['name']):x['row'] for x in page['rows']
      if x['row']['key']['schema']==lab.schema and x['row']['key']['parent']==table}

def oid(row):return row['differenceId'] or row['id']

def review(api,lab,bridge,requested,included,expected,required,admitted,legacy=False):
    h=lab.h
    code,_=api.req('preview',{'mode':'ddl','selected':requested,'includeDependencies':len(included)>len(requested),'allowDestructive':False})
    assert code==202 and api.wait()['state']=='complete'
    ps,p=api.req('preview');rs,r=api.req('review');assert ps==rs==200
    h.check(set(p['requested'])==set(requested) and len(p['requested'])==len(requested) and set(p['included'])==set(included) and len(p['included'])==len(included) and set(p['addedDependencies'])==set(included)-set(requested) and not p['destructiveAllowed'] and r['planHash']==p['planSha256'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected/default dependency IDs and reviewed hash')
    command_check=exact_legacy_existing if legacy else exact_commands
    h.check(command_check(p['script'],expected,True),'displayed exact signed/zero DEFAULT command(s)')
    if not admitted:
        h.check(r['eligible'] is False and r.get('ddl') is None,'closed typed DEFAULT cannot dispatch')
    else:
        ddl=r.get('ddl') or {}
        h.check(r['eligible'] and not r['destructive'] and command_check(ddl.get('sql',''),expected),'exact reviewed executable command(s), no generic fallback')
        if legacy:
            h.check(all(c['selectionGranularity']==SQL_LEGACY_EXISTING_LABEL for c in p['changes']) and SQL_EVIDENCE not in ddl,'old independently reviewed existing literal DEFAULT path retains its original contract')
        else:
            h.check(all(c['selectionGranularity']==bridge.label for c in p['changes']) and re.fullmatch('[0-9a-f]{64}',ddl.get(bridge.evidence,'')) and r['source'] and r['target'] and r['source']!=r['target'],'exact native typed evidence and approved distinct endpoints')
        if required:
            h.check(isinstance(r.get(bridge.effect),str) and bool(r[bridge.effect].strip()),'separately displayed historical row effect')
            if bridge.evidence==PG_EVIDENCE:h.check('tail_zero = 0; tail_neg = -7; tail_min = -2147483648' in r[bridge.effect],'exact ordered per-column signed/zero historical effect text')
    return r,len(p['included'])

def check_sql_effect(r,c,row_count):
    d=r.get('ddl') or {}
    operation={'required':'AppendRequired','nullable':'AppendNullable','existing':'ExistingAdd','replace':'ExistingReplace'}[c.kind]
    assert d.get('sqlIntegerDefaultOperation')==operation and d.get('sqlIntegerDefaultLiteral')==str(c.literal)
    if c.kind=='required':
        assert re.fullmatch('[0-9a-f]{64}',d.get(SQL_EFFECT,'')) and type(d.get(SQL_ROWS)) is int and d[SQL_ROWS]==row_count
    else:
        assert SQL_EFFECT not in d and SQL_ROWS not in d
    return True

def approved(r,writer,b,required,confirm=True,**extra):
    payload={b.confirmation:bool(required and confirm)}
    if required and b.evidence==SQL_EVIDENCE:
        d=r['ddl'];payload.update({SQL_EFFECT:d[SQL_EFFECT],SQL_ROWS:d[SQL_ROWS]})
    return body(r,writer,**{**payload,**extra})

def consume(api,h,r,writer,b,required):
    code,e=api.req('apply',approved(r,writer,b,required))
    h.check(code==409 and e.get('code')=='approval_invalid','consumed DEFAULT review cannot replay')

def auth(api,lab,names,r,writer,reader,b,required):
    h=lab.h;dst=lab.names[1];before=lab.state_columns(dst,names)
    code,e=api.req('apply',approved(r,writer,b,required,backupConfirmed=False))
    h.check(code==409 and e.get('code')=='confirmation_required','backup consent required before dispatch')
    code,e=api.req('apply',approved(r,reader,b,required))
    h.check(code==409 and e.get('code')=='separate_writer','separate writer required before dispatch')
    if required:
        code,e=api.req('apply',approved(r,writer,b,required,False))
        h.check(code==409 and isinstance(e.get('code'),str),'separate historical row-effect confirmation required')
        if b.evidence==SQL_EVIDENCE:
            for key in (SQL_EFFECT,SQL_ROWS):
                omitted=approved(r,writer,b,True);del omitted[key]
                code,e=api.req('apply',omitted)
                h.check(code==409 and isinstance(e.get('code'),str),'missing exact historical '+key+' refused before dispatch')
            code,e=api.req('apply',approved(r,writer,b,True,**{SQL_EFFECT:'0'*64,SQL_ROWS:r['ddl'][SQL_ROWS]+1}))
            h.check(code==409 and isinstance(e.get('code'),str),'mismatched historical effect digest/count refused before dispatch')
    status,current=api.req('review')
    h.check(status==200 and current['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==before,'pre-dispatch rejection preserves revision/native state')

def commit(api,h,r,writer,b,required,count):
    code,_=api.req('apply',approved(r,writer,b,required))
    h.check(code==202,'normal typed DEFAULT Apply accepted')
    result=api.wait()['applyOutcome']
    h.check(result['state']=='committed' and result['code']==b.terminal and result['changes']==count,'exact committed terminal and change count')
    consume(api,h,r,writer,b,required)

def legacy_existing_command(lab,c):
    assert c.kind=='existing'
    definition=lab.admin(lab.names[0],f"SELECT definition FROM sys.default_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.{c.name}') AND name=N'DF_{c.name}';")
    normalized=definition.strip()
    while normalized.startswith('(') and normalized.endswith(')'):
        normalized=normalized[1:-1].strip()
    assert re.fullmatch(r'[+-]?\d+\.?',normalized) and int(normalized.rstrip('.'))==c.literal
    return (f'ALTER TABLE [dbo].[{c.name}] ADD CONSTRAINT [DF_{c.name}] DEFAULT {definition} FOR [n];',)

def sql_exercise(api,lab,cases,names,mode,b,writer,reader,source,restored,backup,results=None):
    h=lab.h;src,dst=lab.names;auth_done=False
    if results is None:results=[]
    for c in cases:
        api.compare('ddl');page=rows(api,lab,c.name)
        key=('Column','n') if c.append else ('Constraint','DF_'+c.name)
        item=page[key];assert item['state'] in ('SourceOnly','Different')
        requested=[oid(item)];included=requested+([oid(page['Constraint','DF_'+c.name])] if b and b.include_constraint and c.append and not c.reject else [])
        initial=lab.state_columns(dst,names);start=h.N
        legacy=c.kind=='existing'
        admitted=mode=='admitted' or legacy
        if c.reject or not admitted and not item['selectable']:
            refused(api,h,requested,writer,c.name)
            h.check(lab.state_columns(dst,names)==initial,'blocked invalid/default collision or closed selection preserves native state')
            results.append({'case':c.name,'state':'blocked','checks':h.N-start});continue
        required=c.kind=='required';expected=legacy_existing_command(lab,c) if legacy else sql_commands(c)
        r,count=review(api,lab,b,requested,included,expected,required,admitted,legacy)
        if not admitted:
            api.apply(r,writer,'export-only')
            h.check(lab.state_columns(dst,names)==initial,'closed native target exact')
            results.append({'case':c.name,'state':'closed','checks':h.N-start});continue
        if b.evidence==SQL_EVIDENCE and not legacy:
            n=int(lab.admin(dst,f'SELECT COUNT(*) FROM {lab.qname(c.name)};'))
            h.check(check_sql_effect(r,c,n),'exact signed DEFAULT operation/literal and required-only historical count/digest')
        if required and not auth_done:
            auth(api,lab,names,r,writer,reader,b,required);auth_done=True
        old=lab.all_rows(dst,c.name);identity=lab.table_identity(dst,c.name)
        old_counter=lab.counter(dst);unselected=lab.unrelated(dst,c.name,names)
        commit(api,h,r,writer,b,required,count)
        api.compare('ddl');h.check(rows(api,lab,c.name)[key]['state']=='Equal','fresh normal signed DEFAULT comparison equal')
        h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.expected_history(dst,c,old) and lab.table_identity(dst,c.name)==identity,'native exact logical definition, historical values and original table identity')
        lab.future_probes(dst,c)
        h.check(lab.counter(dst)==old_counter and lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'unselected identity, rows, ACL and marker exact')
        h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'source and actual independent restored baseline exact')
        results.append({'case':c.name,'state':'committed','checks':h.N-start})
    return results

def no_fixture_credentials(payload,secrets):
    # Only inspect fixture-generated credentials and raw connection-string
    # markers. Never print a response body or its matching secret.
    text=json.dumps(payload,ensure_ascii=False)
    return all(secret and secret not in text for secret in secrets) and not re.search(
        r'(?i)\b(?:Password|Pwd)\s*=|"(?:connectionString|targetJournal|sourceJournal)"\s*:',text)

def pg_public_metadata_safe(api,lab,paths):
    h=lab.h
    for path in paths:
        status,payload=api.req(path)
        h.check(status==200 and no_fixture_credentials(payload,(h.READ,h.WRITE,h.PASSWORD)),
                'PG required DEFAULT public '+path+' contains neither fixture credentials nor private journal')

def pg_exercise(api,lab,mode,b,writer,reader,source,restored,backup):
    h=lab.h;src,dst=lab.names;n=lab.qname(TABLE);start=h.N
    api.compare('ddl');page=rows(api,lab,TABLE)
    requested=[oid(page['Column',x]) for x in reversed(PG_COLUMNS)]
    assert all(page['Column',x]['state']=='SourceOnly' for x in PG_COLUMNS)
    initial=lab.state_columns(dst,NAMES);old=lab.prior_rows(dst)
    history=lab.native_history(dst,TABLE);raw=lab.raw_history(dst,TABLE);physical=lab.physical(dst,TABLE)
    unselected=(lab.unrelated(dst,TABLE,NAMES),lab.history(dst,FUTURE),lab.security(dst),lab.marker(dst))
    if mode=='closed' and any(not page['Column',x]['selectable'] for x in PG_COLUMNS):
        refused(api,h,requested,writer,TABLE);h.check(lab.state_columns(dst,NAMES)==initial,'closed actual target exact')
        return [{'case':TABLE,'state':'closed','checks':h.N-start}]
    r,count=review(api,lab,b,requested,requested,pg_commands(),True,mode=='admitted')
    pg_public_metadata_safe(api,lab,('preview','review','status','history'))
    if mode=='closed':
        api.apply(r,writer,'export-only');h.check(lab.state_columns(dst,NAMES)==initial,'closed target untouched')
        return [{'case':TABLE,'state':'closed','checks':h.N-start}]
    auth(api,lab,NAMES,r,writer,reader,b,True);commit(api,h,r,writer,b,True,count)
    pg_public_metadata_safe(api,lab,('status','history'))
    api.compare('ddl');page=rows(api,lab,TABLE);h.check(all(page['Column',x]['state']=='Equal' for x in PG_COLUMNS),'normal recompare complete signed/zero suffix equal')
    new=lab.native_history(dst,TABLE)
    h.check(new[:2]==history and lab.raw_history(dst,TABLE)==raw and lab.physical(dst,TABLE)==physical,'native prefix missing-value history and heap identity exact')
    h.check(lab.catalog(dst,TABLE)==lab.catalog(src,TABLE) and lab.ordinal(dst,TABLE)==['1:a','2:b','3:tail_zero','4:tail_neg','5:tail_min'],'exact native logical type/order/default')
    wanted=[('tail_zero','{0}','0'),('tail_neg','{-7}',"'-7'::integer"),('tail_min','{-2147483648}',"'-2147483648'::integer")]
    h.check([(c['name'],c['missing'],c['default']) for c in new[2:] if c['hasMissing'] and c['notnull']]==wanted,'all new native fast-default histories exact')
    h.check(lab.prior_rows(dst)==old and lab.admin(dst,f"SELECT count(*) FROM {n} WHERE tail_zero IS DISTINCT FROM 0 OR tail_neg IS DISTINCT FROM -7 OR tail_min IS DISTINCT FROM '-2147483648'::integer;")=='0','complete old tuple multiplicity and appended historical values exact')
    h.check(lab.tx(dst,f'INSERT INTO {n}(a) VALUES (99) RETURNING b,tail_zero,tail_neg,tail_min;','ROLLBACK').strip()=='9|0|-7|-2147483648' and lab.prior_rows(dst)==old,'future omitted values distinct from old prefix; native probe rolled back')
    h.check((lab.unrelated(dst,TABLE,NAMES),lab.history(dst,FUTURE),lab.security(dst),lab.marker(dst))==unselected,'unselected native objects, prior future-only history, ACL and marker exact')
    h.check((lab.state_columns(src,NAMES),lab.history(src,TABLE),lab.history(src,FUTURE))==source and (lab.state_columns(backup,NAMES),lab.history(backup,TABLE),lab.history(backup,FUTURE))==restored,'source and independent restored baseline preserve own missing history')
    return [{'case':TABLE,'state':'committed','checks':h.N-start}]

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=('SqlServer','PostgreSql'),required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--batch-snapshots',action='store_true',help='Proof-gated test-only native state_columns batching')
    p.add_argument('--label');p.add_argument('--evidence-key');p.add_argument('--terminal-code');p.add_argument('--confirmation-key',default='existingRowsConfirmed');p.add_argument('--effect-key',default='existingRowsEffect');p.add_argument('--sql-include-constraint',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated synthetic signed DEFAULT Web selector required')
    b=None
    if not any((a.label,a.evidence_key,a.terminal_code)):
        if a.engine=='SqlServer':a.label=SQL_LABEL;a.evidence_key=SQL_EVIDENCE;a.terminal_code='ok'
        else:a.label=PG_LABEL;a.evidence_key=PG_EVIDENCE;a.terminal_code=PG_TERMINAL
    if a.mode=='admitted' or all((a.label,a.evidence_key,a.terminal_code)):
        if not all((a.label,a.evidence_key,a.terminal_code)):p.error('admitted requires the separately confirmed exact bridge API contract')
        b=Bridge(a.label,a.evidence_key,a.terminal_code,a.confirmation_key,a.effect_key,a.sql_include_constraint)
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    pg=a.engine=='PostgreSql';h.cmd(['docker','image','inspect',h.PG_IMAGE if pg else h.SQL_IMAGE]);before=inventory(h)
    lab=RequiredLab(h) if pg else DefaultLab(h);src,dst=lab.names
    batcher=SnapshotBatcher(lab) if a.batch_snapshots else None
    if pg:assert not a.case or a.case==[TABLE];cases=();names=NAMES
    else:
        cases=tuple(c for c in SQL_CASES if c.name in a.case) if a.case else tuple(c for c in SQL_CASES if c.append or c.reject)
        assert cases and (not a.case or len(cases)==len(a.case));names=tuple(c.name for c in cases)+(GUARD,)
    out=Path(tempfile.mkdtemp(prefix='f1-signed-default-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);made=False;results=[];log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(a.engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        if pg:seed_pg(lab)
        else:
            for c in cases:
                for node,source in ((src,True),(dst,False)):
                    lab.tx(node,lab.create_case(c,source),'COMMIT');lab.insert_case(node,c,source)
                if c.reject=='collision':lab.tx(dst,lab.batch(f'ALTER TABLE dbo.{GUARD} ADD x int NULL CONSTRAINT DF_{c.name} DEFAULT(17);'),'COMMIT')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if batcher is not None:lab.state_columns=batcher
        if pg:
            source=(lab.state_columns(src,names),lab.history(src,TABLE),lab.history(src,FUTURE))
            restored=(lab.state_columns(backup,names),lab.history(backup,TABLE),lab.history(backup,FUTURE))
        else:source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored logical target rows/shape and own history')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(a.engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            # No extra owner or restore credentials are passed to the product
            # unless its actual API contract explicitly requires them; this
            # initial skeleton uses the ordinary reviewed Apply route only.
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection(a.engine,tp,'dbcmp_reader',h.READ);writer=h.connection(a.engine,tp,OWNER,h.WRITE)
                        api.connect(a.engine,h.connection(a.engine,sp,'dbcmp_reader',h.READ),reader)
                        results=pg_exercise(api,lab,a.mode,b,writer,reader,source,restored,backup) if pg else sql_exercise(api,lab,cases,names,a.mode,b,writer,reader,source,restored,backup,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact owned Docker inventory restored')
        receipt={'engine':a.engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'snapshotBatching':batcher.receipt() if batcher else {'enabled':False},'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==(1 if pg else len(cases)) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
