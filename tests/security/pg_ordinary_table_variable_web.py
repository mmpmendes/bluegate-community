#!/usr/bin/env python3
"""F1-02.4 variable PostgreSQL table: normal Web and independent native oracle.
No gate changes, generic DDL fallback or external database access. The admitted
mode intentionally fails if the real route is not independently admitted.
"""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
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

from pg_parameterized_compound_normal_web import body, raw_unselected, select_page, KEEPTABLE, KEEPSEQ
from table_compound_variable_writer_native import ProductTableLab, sha, exact_candidate
from table_compound_variable_normal_web import exact_build
from schema_composition_variable_native import OWNER, inventory

SELECTOR = 'BLUEGATE_PG_ORDINARY_TABLE_VARIABLE_WEB_ONLY'
NATIVE_SELECTOR = 'BLUEGATE_PG_VARIABLE_COMPOUND_TABLE_NATIVE_ONLY'

@dataclass(frozen=True)
class Case:
    name: str
    columns: tuple
    start: int
    step: int
    minimum: int
    maximum: int
    cache: int
    cycle: bool
    mode: str
    default: int
    check: int
    typ: str = 'integer'

CASES = (
    Case('bg_id_pgvar3', ('id','code','n'), 11,3,1,999,2,True,'ALWAYS',7,0),
    Case('bg_id_pgvar5', ('before_id','id','code','n','after_n'), 50,-7,-100,100,3,False,'BY DEFAULT',5,2),
)

def q(n):
    assert re.fullmatch('[a-z][a-z0-9_]{0,62}',n)
    return '"'+n+'"'

def table(c): return 'bg_id_scope.'+c.name
def sequence(c): return table(c)+'_allocator'
def index_col(c): return 'n'
def names(c): return 'pk_'+c.name, 'uq_'+c.name, 'ck_'+c.name+'_n', 'ix_'+c.name+'_n'
def qualified(n): return '.'.join(map(q,n.split('.')))

def statements(c):
    assert c in CASES
    pk,uq,ck,ix=names(c)
    col={
        'id': f'"id" {c.typ} GENERATED {c.mode} AS IDENTITY (SEQUENCE NAME {qualified(sequence(c))} START WITH {c.start} INCREMENT BY {c.step} MINVALUE {c.minimum} MAXVALUE {c.maximum} CACHE {c.cache} {"CYCLE" if c.cycle else "NO CYCLE"})',
        'code':'"code" integer NOT NULL','n':f'"n" integer NOT NULL DEFAULT {c.default}',
        'before_id':'"before_id" integer','after_n':'"after_n" integer'}
    constraints=[f'CONSTRAINT {q(ck)} CHECK ("n" >= {c.check})']
    # Common ordinary contract sorts by structural ObjectKey.Id; derive that
    # exact ordering rather than accepting arbitrary reordered SQL.
    def key_id(n):
        # ModelJson uses indented array with camel case serialization. ASCII
        # fixture identity is intentionally restricted by q().
        return hashlib.sha256(json.dumps(['bg_id_scope',c.name,n],indent=2).encode()).hexdigest()
    keys=sorted(((pk,f'CONSTRAINT {q(pk)} PRIMARY KEY ("id")'),(uq,f'CONSTRAINT {q(uq)} UNIQUE ("code")')),key=lambda x:key_id(x[0]))
    constraints += [x[1] for x in keys]
    return (f'CREATE TABLE {qualified(table(c))} ('+', '.join([col[k] for k in c.columns]+constraints)+');',
            f'CREATE INDEX {q(ix)} ON {qualified(table(c))} USING btree ({q(index_col(c))});')

class VariableLab(ProductTableLab):
    def __init__(self,h):
        super().__init__(h,'PostgreSql');self.cases=CASES
    def create(self,c): return '\n'.join(statements(c))
    def insert(self,c,code=17): return f'INSERT INTO {table(c)}(code) VALUES ({code}) RETURNING id,n;'
    def declaration(self,node,c):
        # Beyond base oracle, prove index definitions, flags, ownership and
        # ordered keys. Native OIDs differ across clusters and are not equated.
        base=super().declaration(node,c)
        query=f"""SELECT x.relname,pg_get_indexdef(i.indexrelid),i.indisvalid,i.indisready,i.indislive,i.indisunique,i.indisprimary,i.indnullsnotdistinct,i.indisclustered,i.indisreplident,i.indkey::text,COALESCE(k.conname,'')
FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid LEFT JOIN pg_constraint k ON k.conindid=i.indexrelid AND k.conrelid=i.indrelid
WHERE i.indrelid='{table(c)}'::regclass ORDER BY x.relname;
SELECT c.relname,c.relkind,pg_get_userbyid(c.relowner),c.relacl,c.relpersistence,COALESCE(t.relname,'')
FROM pg_class c LEFT JOIN pg_class t ON t.oid=c.reltoastrelid WHERE c.oid IN ('{table(c)}'::regclass,'{sequence(c)}'::regclass) ORDER BY c.relname;
SELECT r.typname,a.typname,pg_get_userbyid(r.typowner),pg_get_userbyid(a.typowner) FROM pg_type r JOIN pg_type a ON a.oid=r.typarray WHERE r.typrelid='{table(c)}'::regclass;"""
        return base+'\n'+self.admin(node,query)
    def native_raw(self,node,c):
        # Native source/target/restore stability snapshot includes raw AST and
        # exact physical ownership, not only generic inventory.
        name=table(c);seq=sequence(c)
        return self.admin(node,f"""SELECT jsonb_build_object(
'attrdefs',(SELECT jsonb_agg(to_jsonb(a) ORDER BY a.oid) FROM pg_attrdef a WHERE a.adrelid='{name}'::regclass),
'constraints',(SELECT jsonb_agg(to_jsonb(k) ORDER BY k.oid) FROM pg_constraint k WHERE k.conrelid='{name}'::regclass),
'sequence',(SELECT to_jsonb(p) FROM pg_sequence p WHERE p.seqrelid='{seq}'::regclass),
'ownership',(SELECT jsonb_agg(to_jsonb(d) ORDER BY d.refobjsubid,d.deptype) FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid='{seq}'::regclass AND d.refclassid='pg_class'::regclass AND d.refobjid='{name}'::regclass))::text;""")

def review(api,h,c,selected,admitted):
    status,result=api.req('preview',{'mode':'ddl','selected':selected,'includeDependencies':False,'allowDestructive':False})
    if status==202:result=api.wait()
    if status!=202 or result.get('state')!='complete':
        def safe(v):return v if isinstance(v,str) and re.fullmatch(r'[A-Za-z0-9_:]{1,128}',v) else 'redacted'
        message=result.get('message');prefix=message.split(':',1)[0] if isinstance(message,str) else None
        print('DIAGNOSTIC preview status='+str(status)+' state='+safe(result.get('state'))+' code='+safe(result.get('code') or prefix)+' errorCode='+safe(result.get('errorCode')),flush=True)
    h.check(status==202 and result.get('state')=='complete','exact variable ordinary table preview completes')
    pc,p=api.req('preview');rc,r=api.req('review');assert pc==rc==200
    h.check(p['requested']==p['included']==selected and not p['addedDependencies'] and len(p['changes'])==1 and
        p['dependenciesAllowed'] is False and p['destructiveAllowed'] is False and p['planSha256']==r['planHash'] and
        hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'one whole table selection and exact plan/script hashes')
    # Strip only comments and whitespace; every executable SQL token must
    # match the fixed typed fixture and be in dependency order.
    expected=statements(c)
    shown=' '.join(line.removeprefix('-- ').strip() for line in p['script'].splitlines() if 'CREATE TABLE ' in line or 'CREATE INDEX ' in line)
    def compact(x): return re.sub(r'\s+','',x)
    h.check(compact(shown)==compact(' '.join(expected)),'review shows exact typed CREATE TABLE and CREATE INDEX statements in order')
    if admitted:
        ddl=r.get('ddl') or {}
        h.check(r.get('eligible') is True and not r['destructive'] and compact(ddl.get('sql',''))==compact(' '.join(expected)) and
            ddl.get('requiredDatabasePrincipal')==OWNER,'normal review binds exact executable composed table statements and owner')
        h.check(r.get('source') and r.get('target') and r['source']!=r['target'],'review binds distinct endpoints')
    else:
        h.check(r.get('eligible') is False and r.get('ddl') is None,'closed normal review cannot enter writer')
    return r

def exercise(api,lab,c,mode,writer,reader,low,dst):
    h=lab.h;api.compare('ddl');row,_=select_page(api,c)
    h.check(row['state']=='SourceOnly','variable new table is source-only')
    if mode=='closed' and not row['selectable']:
        h.check(api.req('preview')[0]==404,'unqualified variable table is not selectable');return None
    h.check(row['selectable'] and bool(row['differenceId']),'normal comparison selects exact full table')
    selected=[row['differenceId']]
    r=review(api,h,c,selected,mode!='closed')
    if mode=='closed':api.apply(r,writer,'export-only');return None
    original=lab.snapshot_exact(dst)
    for flag in ('reviewed','backupConfirmed','maintenanceConfirmed'):
        code,error=api.req('apply',body(r,writer,**{flag:False}))
        h.check(code==409 and error.get('code')=='confirmation_required','required confirmation rejected: '+flag)
    code,error=api.req('apply',body(r,reader))
    h.check(code==409 and error.get('code')=='separate_writer','reader cannot be writer')
    h.check(lab.snapshot_exact(dst)==original,'confirmation negatives do not modify target')
    # Distinct authenticated low-privilege profile, not only reusing reader.
    code,error=api.req('apply',body(r,low))
    if code==202:
        out=api.wait()['applyOutcome']
        h.check(out.get('state')=='rejected' and out.get('changes')==0,'low writer rejected before changes')
        api.assert_consumed(r,writer)
    else:
        h.check(code==409 and isinstance(error.get('code'),str) and error['code'] in ('wrong_principal','writer_principal_mismatch','writer_permission_denied','insufficient_permissions','required_principal'),
                'distinct low writer rejected by explicit principal/permission guard')
    h.check(lab.snapshot_exact(dst)==original,'distinct low-privilege writer leaves target exact')
    api.compare('ddl');row,_=select_page(api,c);r=review(api,h,c,[row['differenceId']],True)
    if mode=='collision':
        # Late named backing/standalone index namespace collision, after review.
        # Existing target table and index are preserved; no selected table.
        lab.tx(dst,f'CREATE INDEX {q(names(c)[3])} ON {KEEPTABLE}(n);','COMMIT')
        coll=(lab.snapshot_exact(dst),raw_unselected(lab,dst),lab.admin(dst,f"SELECT pg_get_indexdef('bg_id_scope.{names(c)[3]}'::regclass);"))
        out=api.apply(r,writer,'rejected')
        h.check(out.get('changes')==0,'late index collision rejects full composition without writes')
        api.assert_consumed(r,writer)
        h.check(lab.admin(dst,f"SELECT to_regclass('{table(c)}') IS NULL;")=='t' and
            (lab.snapshot_exact(dst),raw_unselected(lab,dst),lab.admin(dst,f"SELECT pg_get_indexdef('bg_id_scope.{names(c)[3]}'::regclass);"))==coll,
            'exact late-collision baseline preserved')
        return coll
    out=api.apply(r,writer,'committed')
    h.check(out.get('changes')==1,'one reviewed complete table operation committed')
    api.assert_consumed(r,writer);api.compare('ddl');row,rows=select_page(api,c)
    child=[x['row'] for x in rows if x['row']['key']['schema']=='bg_id_scope' and x['row']['key'].get('parent')==c.name and x['row']['key']['name'] in (*names(c),*(k for k in c.columns if k!='id'))]
    # Page search by table name returns all children through DisplayName.
    h.check(row['state']=='Equal' and len(child)==len(c.columns)-1+4 and all(x['state']=='Equal' and not x['selectable'] for x in child),
        'fresh comparison equal for whole table and all supported members')
    return None

def native_semantics(lab,node,c):
    h=lab.h
    h.check(lab.count(node,c)==0 and lab.allocator(node,c)==f'{c.start}|false','new target empty; declared allocator not yet called')
    # Sequence state is NOT transactional in PostgreSQL. Only the new,
    # disposable allocator is used here after product initial-state proof.
    first=lab.tx(node,lab.insert(c),'ROLLBACK').strip().split('|')
    h.check(first==[str(c.start),str(c.default)] and lab.count(node,c)==0 and lab.allocator(node,c).endswith('|true'),
        'independent rolled-back first generated value and DEFAULT')
    lab.reject(node,f'INSERT INTO {table(c)}(code,n) VALUES (99,{c.check-1});',OWNER,'check constraint')
    h.check(lab.count(node,c)==0,'CHECK rejects incompatible value')
    if c.mode=='ALWAYS':
        lab.reject(node,f'INSERT INTO {table(c)}(id,code) VALUES ({c.start},99);',OWNER,'cannot insert a non-default value')
    else:
        got=lab.tx(node,f'INSERT INTO {table(c)}(id,code) VALUES ({c.start},99) RETURNING id,n;','ROLLBACK').strip().split('|')
        h.check(got==[str(c.start),str(c.default)],'BY DEFAULT permits explicit identity')
    first_stmt=f'INSERT INTO {table(c)}(id,code) OVERRIDING SYSTEM VALUE VALUES ({c.start},99);'
    duplicate_id=f'INSERT INTO {table(c)}(id,code) OVERRIDING SYSTEM VALUE VALUES ({c.start},100);'
    duplicate_code=f'INSERT INTO {table(c)}(id,code) OVERRIDING SYSTEM VALUE VALUES ({c.start+c.step},99);'
    lab.reject(node,first_stmt+duplicate_id,OWNER,names(c)[0]);lab.reject(node,first_stmt+duplicate_code,OWNER,names(c)[1])
    h.check(lab.count(node,c)==0,'native PK/UNIQUE reject duplicates and transaction rollback leaves no rows')

def one(h,c,mode,root,app,out):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=VariableLab(h);src,dst=lab.names;before=inventory(h);made=False;n0=h.N;log=out/(c.name+'-'+mode+'.log')
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            if mode!='native':lab.admin(node,f"CREATE ROLE dbcmp_low LOGIN PASSWORD '{h.READ}';",False)
            lab.tx(node,f"CREATE TABLE {KEEPTABLE}(n integer); INSERT INTO {KEEPTABLE} VALUES (17),(29),(NULL); CREATE SEQUENCE {KEEPSEQ} AS bigint START WITH 700 INCREMENT BY 3; SELECT nextval('{KEEPSEQ}');"+(f"SELECT nextval('{KEEPSEQ}');" if i else ''),'COMMIT')
        lab.tx(src,lab.create(c),'COMMIT')
        h.check(lab.omitted(src,c)==[str(c.start),str(c.default)],'source live allocator independently advanced')
        source=(lab.snapshot_exact(src,(c,)),lab.native_raw(src,c),raw_unselected(lab,src));target=lab.snapshot_exact(dst);unselected=raw_unselected(lab,dst)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=(lab.snapshot_exact(backup),raw_unselected(lab,backup))
        h.check(lab.marker(src)!=lab.marker(dst) and lab.marker(dst)==lab.marker(backup) and
            lab.admin(dst,f'SELECT last_value,is_called FROM {KEEPSEQ};')==lab.admin(backup,f'SELECT last_value,is_called FROM {KEEPSEQ};'),
            'independent restored target, preserved prior allocator and distinct source')
        if mode=='native':
            with ExitStack() as stack:
                sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
                data={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                      'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),
                      'nonce':lab.nonce,'table':c.name}
                result=subprocess.run([str(h.DOTNET),str(app),'--variable-compound-table-native-lab'],input=json.dumps(data)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=(result.stdout+'\n'+result.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]').replace(lab.nonce,'[redacted]')
                log.write_text(safe);print(safe,flush=True)
                h.check(result.returncode==0 and sum(line.startswith('PASS ') for line in safe.splitlines())==8,'actual typed native variable table driver completes all 8 expected checks')
        else:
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
                            collision=exercise(api,lab,c,mode,h.connection('PostgreSql',tp,OWNER,h.WRITE),reader,h.connection('PostgreSql',tp,'dbcmp_low',h.READ),dst)
                        finally:api.close()
                    finally:
                        if server.poll() is None:server.terminate()
                        try:server.wait(timeout=10)
                        except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
        if mode=='closed':h.check(lab.snapshot_exact(dst)==target and raw_unselected(lab,dst)==unselected,'closed normal route leaves target exact')
        elif mode=='collision':
            h.check(collision is not None and (lab.snapshot_exact(dst),raw_unselected(lab,dst),lab.admin(dst,f"SELECT pg_get_indexdef('bg_id_scope.{names(c)[3]}'::regclass);"))==collision,'late collision still exact after Web teardown')
        else:
            h.check(lab.declaration(src,c)==lab.declaration(dst,c),'independent native ordered columns, sequence ownership, DEFAULT/CHECK, PK/UQ/IX, owner and row types match')
            h.check(raw_unselected(lab,dst)==unselected,'unselected raw metadata, rows, ACL and prior allocator exact')
            h.check(lab.admin(dst,f"SELECT count(*) FROM pg_depend WHERE classid='pg_class'::regclass AND objid='{sequence(c)}'::regclass AND refclassid='pg_class'::regclass AND refobjid='{table(c)}'::regclass AND refobjsubid={c.columns.index('id')+1} AND deptype='i';")=='1','owned sequence links to exact actual identity ordinal')
            native_semantics(lab,dst,c)
            h.check(raw_unselected(lab,dst)==unselected,'native oracle left prior target objects untouched')
        h.check((lab.snapshot_exact(src,(c,)),lab.native_raw(src,c),raw_unselected(lab,src))==source and
            (lab.snapshot_exact(backup),raw_unselected(lab,backup))==restored,'source and independently restored baseline untouched')
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]').replace(lab.nonce,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')
    return {'case':c.name,'mode':mode,'checks':h.N-n0,'webLogSha256':sha(log)}

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('native','closed','admitted','collision'),required=True)
    p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={NATIVE_SELECTOR if a.mode=='native' else SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable PostgreSQL variable Web selector required')
    root=a.candidate.resolve();freeze=(lambda:exact_candidate(root,a.src,'PostgreSql')) if a.mode=='native' else (lambda:exact_build(root,a.src));frozen=freeze()
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    cases=tuple(c for c in CASES if c.name in a.case);assert cases and len(cases)==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f1-pg-variable-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for c in cases:results.append(one(h,c,a.mode,root,frozen[1],out))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2:],'fixtureSha256':sha(Path(__file__)),
            'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':freeze()==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
