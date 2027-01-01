#!/usr/bin/env python3
"""Closed typed PG DEFAULT writer + independent binary native oracle."""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

from table_compound_variable_writer_native import ProductTableLab, exact_candidate, sha
from pg_broad_append_typed_native import toast, ordinary_toast, no_toast, stable_main
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY'
DRIVER='--broad-default-native-lab'
CASES=('bg_col_default_broad','bg_col_default_nullable','bg_col_default_future')
EXPECTED_PASSES=9
@dataclass(frozen=True)
class Field:
    name:str
    typ:str
    literal:str
    send:str
FIELDS=(
 Field('flag','boolean','true','boolsend'),
 Field('guid','uuid',"'12345678-0123-4567-89ab-0123456789ab'::uuid",'uuid_send'),
 Field('message','text',"'Å漢𝄞 O''Reilly '::text",'textsend'),
 Field('blob','bytea',"'\\xFF000100'::bytea",'byteasend'),
 Field('amount','numeric',"'1234567890123456789012345678901234.123456'::numeric",'numeric_send'),
 Field('day','date',"'2024-02-29'::date",'date_send'),
 Field('clock','time without time zone',"'12:34:56.123456'::time",'time_send'),
 Field('stamp','timestamp without time zone',"'2024-02-29 12:34:56.123456'::timestamp",'timestamp_send'),
 Field('stamp_tz','timestamp with time zone',"'2024-02-29 12:34:56.123456+05:30'::timestamptz",'timestamptz_send'),
)
FUTURE=Field('value','text',"'new future'::text",'textsend')

class BroadDefaultLab(ProductTableLab):
    def qname(self,name):
        assert name in CASES
        return self.schema+'.'+name
    def fields(self,name):
        return (FUTURE,) if name==CASES[2] else FIELDS
    def seed(self,name):
        n=self.qname(name);src,dst=self.names;future=name==CASES[2];nullable=name!=CASES[0]
        for node,source in ((src,True),(dst,False)):
            self.tx(node,f'CREATE TABLE {n}(id integer NOT NULL, old_value integer NULL);','COMMIT')
            self.tx(node,f'INSERT INTO {n}(id,old_value) VALUES '+('(501,77),(501,77),(502,NULL);' if source else '(1,7),(1,7),(2,NULL);'),'COMMIT')
            if future:
                self.tx(node,f"ALTER TABLE {n} ADD COLUMN value text NULL DEFAULT 'historical'::text;","COMMIT")
                self.tx(node,f"ALTER TABLE {n} ALTER COLUMN value SET DEFAULT '{'new future' if source else 'old future'}'::text;","COMMIT")
            elif source:
                for f in FIELDS:
                    literal='false' if f.name=='flag' else f.literal
                    self.tx(node,f'ALTER TABLE {n} ADD COLUMN {f.name} {f.typ} DEFAULT {literal} '+('NULL;' if nullable else 'NOT NULL;'),'COMMIT')
                self.tx(node,f"ALTER TABLE {n} ALTER COLUMN flag SET DEFAULT true;","COMMIT")
    def columns(self,node,name):
        n=self.qname(name)
        return json.loads(self.admin(node,f"""
SELECT jsonb_agg(jsonb_build_object('ordinal',a.attnum,'name',a.attname,'type',format_type(a.atttypid,a.atttypmod),'nullable',NOT a.attnotnull,
 'default',pg_get_expr(d.adbin,d.adrelid,true),'ast',d.adbin::text,'defaultOid',d.oid,'missing',a.atthasmissing,
 'missingBytes',CASE WHEN a.attmissingval IS NOT NULL THEN encode(pg_catalog.array_send(a.attmissingval),'hex') END,
 'raw',to_jsonb(a)) ORDER BY a.attnum)
FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum WHERE a.attrelid='{n}'::regclass AND a.attnum>0;
"""))
    def case_logical(self,node,name):
        return [{k:c[k] for k in ('ordinal','name','type','nullable','default')} for c in self.columns(node,name)]
    def case_rows(self,node,name,fields=None,probe=False):
        n=self.qname(name);typed=[('id','int4send'),('old_value','int4send')]
        if fields is None:fields=self.fields(name)
        typed += [(f.name,f.send) for f in fields]
        expr="||':'||".join(f"(CASE WHEN {c} IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.{s}({c}),'hex') END)" for c,s in typed)
        select=f'SELECT {expr} FROM {n}'+(' WHERE id=9191' if probe else '')+';'
        return tuple(sorted(self.admin(node,select).splitlines()))
    def literal(self,node,field):
        return 'V'+self.admin(node,f'SELECT encode(pg_catalog.{field.send}({field.literal}),\'hex\');')
    def metadata(self,node,name):
        return self.snapshot_exact(node),self.columns(node,name),toast(self,node,name),self.case_rows(node,name,
            tuple(f for f in self.fields(name) if any(c['name']==f.name for c in self.columns(node,name))))
    def omitted_rollback(self,node,name):
        n=self.qname(name);fields=self.fields(name);typed=[('id','int4send'),('old_value','int4send')]+[(f.name,f.send) for f in fields]
        expr="||':'||".join(f"(CASE WHEN {c} IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.{s}({c}),'hex') END)" for c,s in typed)
        output=self.tx(node,f'INSERT INTO {n}(id,old_value) VALUES(9191,NULL); SELECT {expr} FROM {n} WHERE id=9191;','ROLLBACK')
        return output.splitlines()[-1].split(':')[2:]

def run_case(h,root,frozen,out,name,results):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=BroadDefaultLab(h,'PostgreSql');src,dst=lab.names;made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.metadata(src,name);restore=lab.metadata(backup,name);initial=lab.metadata(dst,name);future=name==CASES[2]
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restore[3],
                name+' actual independent restored target logical declaration and old rows')
        expected=[lab.literal(src,f) for f in lab.fields(name)]
        asts=[c for c in source[1] if c['default'] is not None]
        (out/(name+'-source-ast.json')).write_text(json.dumps(asts,indent=2)+'\n')
        h.check(len(asts)==len(lab.fields(name)) and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 for c in asts),
                name+' independently observed singleton native CONST ASTs (no coercion/function replay)')
        h.check((ordinary_toast(source[2]) and ordinary_toast(initial[2]) and ordinary_toast(restore[2])) if future else
                (ordinary_toast(source[2]) and no_toast(initial[2]) and no_toast(restore[2])),
                name+' independent source/target/restore native TOAST scope')
        h.check(any(c['missing'] and c['missingBytes'] for c in asts),'source actual fast-default historical array captured')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                    'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=480)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        h.check(result.returncode==0 and count==EXPECTED_PASSES,name+' exact closed typed driver count')
        after=lab.metadata(dst,name);h.check(lab.case_logical(src,name)==lab.case_logical(dst,name),name+' native declared default/current type/ordinal exact')
        h.check(stable_main(initial[2],after[2]) and (after[2]==initial[2] if future else ordinary_toast(after[2])),name+' main relation/file/owner stable, exact TOAST retained or created')
        if future:
            h.check(after[3]==initial[3] and [c['missingBytes'] for c in after[1]]==[c['missingBytes'] for c in initial[1]],name+' existing values and historical missing unchanged')
        else:
            want=tuple(sorted(row+':'+':'.join(expected) for row in initial[3]))
            h.check(after[3]==want and all(c['missing'] and c['missingBytes'] for c in after[1][2:]),name+' exact original tuples plus current typed literal for historical rows (no source data copied)')
        h.check(lab.omitted_rollback(dst,name)==expected,name+' future omission returns exact current literals; probe rolled back')
        h.check(lab.metadata(dst,name)==after,name+' future omission rollback leaves exact committed state')
        h.check(lab.metadata(src,name)==source and lab.metadata(backup,name)==restore,name+' source and actual restored backup unchanged')
        h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],name+' unselected security/keep sentinel unchanged')
        results.append({'case':name,'driverPassLines':count,'driverLogSha256':sha(log),'sourceAstSha256':sha(out/(name+'-source-ast.json'))})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,name+' exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=CASES);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed broad DEFAULT selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f1-pg-broad-default-native-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    cases=tuple(a.case or CASES)
    try:
        for case in cases:run_case(h,root,frozen,out,case,results)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,
                'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
                'scope':'Closed native broad DEFAULT only; no Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
