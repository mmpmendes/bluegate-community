#!/usr/bin/env python3
"""Closed empty-only additional PG scalar NOT NULL append, independent oracle."""
import argparse
from contextlib import ExitStack
import json,os,secrets,shutil,subprocess,tempfile
from pathlib import Path
import pg_additional_nullable_append_native as P
from pg_broad_append_typed_native import toast, ordinary_toast, no_toast, stable_main
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_ADDITIONAL_EMPTY_REQUIRED_APPEND_ONLY'
CASES=('bg_extra_req','bg_extra_req_toast','bg_extra_req_nonempty','bg_extra_req_late')

class Lab(P.Lab):
    def qname(self,name):
        assert name in (*CASES,P.SENTINEL)
        return self.schema+'.'+name
    def tail(self,name):return P.TAIL+((P.TEXT,) if name==CASES[1] else ())
    def probe_insert(self,name):
        vals=P.PROBE+(("'native TOAST é'",) if name==CASES[1] else ())
        return f"INSERT INTO {self.qname(name)}(sentinel,"+','.join(c for c,_,_ in self.tail(name))+") VALUES(9191,"+','.join(vals)+");"
    def seed(self,name):
        n=self.qname(name)
        for node,source in ((self.names[0],True),(self.names[1],False)):
            fields=','.join(f'{c} {t} NULL' for c,t,_ in P.BASE)
            if source:fields+=','+','.join(f'{c} {t} NOT NULL' for c,t,_ in self.tail(name))
            self.tx(node,f'CREATE TABLE {n}({fields});','COMMIT')
            if source:self.tx(node,self.probe_insert(name),'COMMIT')
            elif name==CASES[2]:self.tx(node,f'INSERT INTO {n}(sentinel) VALUES(888);','COMMIT')
            self.tx(node,f'CREATE TABLE {self.qname(P.SENTINEL)}(value integer NULL); INSERT INTO {self.qname(P.SENTINEL)} VALUES (7),(7),(NULL);','COMMIT')
    def old_raw(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT to_jsonb(a)::text,a.xmin::text,a.ctid::text FROM pg_attribute a WHERE a.attrelid='{n}'::regclass AND a.attnum BETWEEN 1 AND 5 ORDER BY a.attnum;
SELECT c.relowner,c.relacl,n.nspowner,n.nspacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.oid='{n}'::regclass;
SELECT to_jsonb(d)::text FROM pg_shdepend d WHERE d.classid='pg_class'::regclass AND d.objid='{n}'::regclass ORDER BY d.objsubid,d.refobjid,d.deptype;""")


def run_case(h,root,frozen,out,name):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N
    positive=name in CASES[:2]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        desired=P.BASE+lab.tail(name);source=lab.case_state(src,name,desired);old=lab.case_state(dst,name,P.BASE);restored=lab.case_state(backup,name,P.BASE);raw=lab.old_raw(dst,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and old[2:4]==restored[2:4],'actual independent restore of exact old declaration and rows')
        h.check(len(old[3])==(1 if name==CASES[2] else 0) and len(source[3])==1 and no_toast(old[4]) and no_toast(restored[4]) and (ordinary_toast(source[4]) if name==CASES[1] else no_toast(source[4])),'owner-target exact original row count, distinct source values and expected TOAST shape')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),'--additional-append-native-lab'],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=420)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        expected_count=9 if positive else 2 if name==CASES[2] else 4
        h.check(result.returncode==0 and count==expected_count,'exact independently qualified required append driver receipt')
        after=lab.case_state(dst,name,desired if positive else P.BASE)
        h.check(lab.old_raw(dst,name)==raw and stable_main(old[4],after[4]) and old[1]==after[1],'retained raw attribute revisions, ACLs and main physical identity unchanged')
        if positive:
            h.check(after[2]==source[2] and lab.ordinal(dst,name)==lab.ordinal(src,name) and not after[3] and (ordinary_toast(after[4]) if name==CASES[1] else after[4]==old[4]),'exact required ordered suffix, no copied rows/fill and exact TOAST transition')
            lab.reject(dst,f'INSERT INTO {lab.qname(name)}(sentinel) VALUES(1);',OWNER,'null value')
            ref=lab.admin(src,lab.binary_query(name,lab.tail(name),True)).strip()
            observed=lab.tx(dst,lab.probe_insert(name)+lab.binary_query(name,lab.tail(name),True),'ROLLBACK')
            h.check(ref in observed.splitlines() and not lab.rows(dst,name,desired),'all required future values exact native binary roundtrip; missing values refused')
        else:
            expected=old[3] if name==CASES[2] else (json.dumps([None,None,None,None,'00000309'],separators=(',',':')),)
            actual=tuple(json.dumps(json.loads(row),separators=(',',':')) for row in after[3]);expected=tuple(json.dumps(json.loads(row),separators=(',',':')) for row in expected)
            h.check(after[2]==old[2] and after[4]==old[4] and actual==expected,'nonempty/late row retained exactly without any new column')
        h.check(after[5]==old[5] and lab.case_state(src,name,desired)==source and lab.case_state(backup,name,P.BASE)==restored,'unselected, source, and independent restored metadata/rows unchanged')
        return {'case':name,'checks':h.N-n0,'driverPassLines':count,'driverLogSha256':sha(log)}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')


def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed additional empty-required append selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-extra-required-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for n in CASES:results.append(run_case(h,root,frozen,out,n))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,'scope':'Closed PG additional empty required native only, not Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(CASES) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
