#!/usr/bin/env python3
"""Closed native mixed ordered DEFAULT/no-default group, independent PG binary oracle."""
import argparse
from contextlib import ExitStack
import json,os,secrets,shutil,subprocess,tempfile
from pathlib import Path
import pg_additional_default_typed_native as P
from pg_broad_append_typed_native import toast,ordinary_toast,no_toast,stable_main
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_MIXED_ADDITIONAL_DEFAULT_NATIVE_ONLY'
DRIVER='--mixed-additional-default-native-lab'
CASES=('bg_mixed_default_populated','bg_mixed_default_empty','bg_mixed_default_nonempty','bg_mixed_default_late','bg_mixed_default_toast')
FIELDS=(P.Field('new_int','integer','7::integer','int4send'),P.Field('new_real','real',"'2.5'::real",'float4send'),
        P.Field('new_bigint','bigint',"'8'::bigint",'int8send'),P.Field('new_flag','boolean',None,'boolsend'))

class Lab(P.AdditionalDefaultLab):
    def qname(self,name):assert name in CASES;return self.schema+'.'+name
    def fields(self,name):return FIELDS
    def base(self,name):return [('id','int4send'),('old_real','float4send')]+([('old_text','textsend')] if name==CASES[4] else [])
    def required_no_default(self,name):return name in CASES[1:4]
    def seed(self,name):
        n=self.qname(name);src,dst=self.names;extra=name==CASES[4];empty=name in (CASES[1],CASES[3])
        for node,source in ((src,True),(dst,False)):
            self.tx(node,f'CREATE TABLE {n}(id integer NOT NULL,old_real real NULL'+(',old_text text NULL' if extra else '')+');','COMMIT')
            if source or not empty:
                rows="(501,'NaN'),(501,'NaN'),(502,NULL)" if source else "(1,'-0'),(1,'-0'),(2,NULL)"
                if extra:
                    rows="(501,'NaN',repeat('源',2000)),(501,'NaN',repeat('源',2000)),(502,NULL,'')" if source else "(1,'-0',repeat('Ω',3000)),(1,'-0',repeat('Ω',3000)),(2,NULL,NULL)"
                self.tx(node,f'INSERT INTO {n} VALUES {rows};','COMMIT')
            if source:
                self.tx(node,f"ALTER TABLE {n} ADD COLUMN new_int integer DEFAULT 3 NULL; ALTER TABLE {n} ADD COLUMN new_real real DEFAULT '1.25'::real NOT NULL; ALTER TABLE {n} ADD COLUMN new_bigint bigint DEFAULT '8'::bigint NOT NULL; ALTER TABLE {n} ADD COLUMN new_flag boolean NULL;",'COMMIT')
                self.tx(node,f"ALTER TABLE {n} ALTER COLUMN new_int SET DEFAULT 7; ALTER TABLE {n} ALTER COLUMN new_real SET DEFAULT '2.5'::real;",'COMMIT')
                if self.required_no_default(name):self.tx(node,f'UPDATE {n} SET new_flag=true; ALTER TABLE {n} ALTER COLUMN new_flag SET NOT NULL;','COMMIT')
    def case_rows(self,node,name,fields=None,probe=False):
        typed=self.base(name)+[(f.name,f.send) for f in (self.fields(name) if fields is None else fields)]
        expr="||':'||".join(f"(CASE WHEN {c} IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.{s}({c}),'hex') END)" for c,s in typed)
        q=f'SELECT {expr} FROM ONLY {self.qname(name)}'+(' WHERE id=9191' if probe else '')+';'
        return tuple(sorted(self.admin(node,q).splitlines()))
    def revisions(self,node,name):
        n=self.qname(name)
        return tuple(self.admin(node,f"""SELECT a.attnum,a.attname,a.xmin::text,a.ctid::text,d.oid,d.xmin::text,d.ctid::text FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;""").splitlines())
    def permissions(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.relowner,c.relacl,n.nspowner,n.nspacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.oid='{n}'::regclass;
SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.deptype FROM pg_shdepend d WHERE d.classid='pg_class'::regclass AND d.objid='{n}'::regclass ORDER BY d.objsubid,d.refobjid,d.deptype;""")
    def complete(self,node,name):return self.metadata(node,name)+(self.revisions(node,name),self.permissions(node,name))
    def future_probe(self,node,name):
        n=self.qname(name);base=len(self.base(name));required=self.required_no_default(name)
        if required:self.reject(node,f'INSERT INTO {n}(id) VALUES(9191);',OWNER,'null value')
        columns='id'+(',new_flag' if required else '')
        values='9191'+(',true' if required else '')
        typed=self.base(name)+[(f.name,f.send) for f in self.fields(name)]
        expr="||':'||".join(f"(CASE WHEN {c} IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.{s}({c}),'hex') END)" for c,s in typed)
        output=self.tx(node,f'INSERT INTO {n}({columns}) VALUES({values}); SELECT {expr} FROM ONLY {n} WHERE id=9191;','ROLLBACK')
        return output.splitlines()[-1].split(':')[base:]


def run_case(h,root,frozen,out,name):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N;positive=name in (CASES[0],CASES[1],CASES[4]);extra=name==CASES[4];base=len(lab.base(name))
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restored=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restored[3],'actual independent restore of exact old logical declarations and complete binary rows')
        expected=[lab.literal(src,f) for f in FIELDS[:3]]+['N']
        h.check(expected==['V00000007','V40200000','V0000000000000008','N'],'independent pinned binary-send literal oracle for mixed types')
        source_tail=source[1][base:];asts=[c for c in source_tail if c['default'] is not None]
        (out/(name+'-source-ast.json')).write_text(json.dumps(asts,indent=2)+'\n')
        h.check(len(asts)==3 and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 for c in asts) and all(c['missing'] and c['missingBytes'] for c in asts[:2]) and all(not c['missingBytes'].endswith(v[1:]) for c,v in zip(asts[:2],expected[:2])) and source_tail[3]['default'] is None and not source_tail[3]['missing'],'native source current singleton CONST distinct old historical missing bytes; no-default cell absent')
        h.check(all(ordinary_toast(x[2]) if extra else no_toast(x[2]) for x in (source,initial,restored)),'exact independently observed existing TOAST or no-TOAST native scope')
        h.check(len(initial[3])==(0 if name in (CASES[1],CASES[3]) else 3) and (len(initial[3])==0 or len(set(initial[3]))==2 and any('V80000000' in r for r in initial[3])),'complete old row count, duplicates and signed zero witnessed')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=500)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        expected_count=10 if positive else 2 if name==CASES[2] else 4
        h.check(result.returncode==0 and count==expected_count,'exact independently closed mixed native driver count')
        after=lab.complete(dst,name)
        if positive:
            h.check(lab.case_logical(dst,name)==lab.case_logical(src,name) and [c['ordinal'] for c in after[1]]==list(range(1,base+5)),'exact complete native defined mixed suffix and physical ordinal')
            h.check(after[1][:base]==initial[1] and after[4][:base]==initial[4] and after[5]==initial[5] and stable_main(initial[2],after[2]) and initial[2]==after[2],'old raw attribute/default revisions, ACLs and existing physical heap/TOAST unchanged')
            h.check(after[3]==tuple(sorted(r+':'+':'.join(expected) for r in initial[3])),'exact complete prior binary tuples project per-column default effect and no-default NULL')
            tail=after[1][base:]
            h.check(all(c['missing'] and c['missingBytes'].endswith(v[1:]) for c,v in zip(tail[:3],expected[:3])) and tail[3]['default'] is None and tail[3]['ast'] is None and not tail[3]['missing'] and tail[3]['missingBytes'] is None,'actual distinct historical missing from current literal, no default/missing added for no-default member')
            h.check(lab.future_probe(dst,name)==expected[:3]+(['V01'] if lab.required_no_default(name) else ['N']) and lab.complete(dst,name)==after,'future omitted literal values, explicit required no-default and rolled-back probe exact')
        elif name==CASES[3]:
            h.check(after[3]==('V00000309:N',) and after[:3]==initial[:3] and after[4:]==initial[4:],'only legitimate late row 777 retained, no mixed DDL or other native metadata changes')
        else:h.check(after==initial,'nonempty mixed required no-default rejection leaves complete original state unchanged')
        h.check(lab.complete(src,name)==source and lab.complete(backup,name)==restored,'actual source and independent restored native complete values, raw attributes and revisions unchanged')
        h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],'unselected security and keep sentinel unchanged')
        return {'case':name,'checks':h.N-n0,'driverPassLines':count,'driverLogSha256':sha(log),'sourceAstSha256':sha(out/(name+'-source-ast.json'))}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')


def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=CASES);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed mixed DEFAULT native selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql');cases=tuple(a.case or CASES);assert len(set(cases))==len(cases)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-mixed-default-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for name in cases:results.append(run_case(h,root,frozen,out,name))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,'scope':'Closed mixed DEFAULT native only; no Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
