#!/usr/bin/env python3
"""Closed PG17 additional scalar append with actual source/restore and binary oracle."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile
from column_family_native_reference import ColumnLab
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, inventory
from pg_broad_append_typed_native import toast, ordinary_toast, no_toast, stable_main

SELECTOR='BLUEGATE_PG_ADDITIONAL_APPEND_NATIVE_ONLY'
CASES=('bg_col_append_additional','bg_col_append_additional_toast')
BASE=(('r','real','float4send'),('d','double precision','float8send'),('tz','time with time zone','timetz_send'),('i','interval','interval_send'),('sentinel','integer','int4send'))
TAIL=(('tail_real','real','float4send'),('tail_double','double precision','float8send'),('tail_timetz3','time(3) with time zone','timetz_send'),('tail_interval_ds','interval day to second(3)','interval_send'),('tail_interval_ym','interval year to month','interval_send'))
TEXT=('tail_text','text','textsend')
SENTINEL='bg_additional_unselected'
OLD="""('-0','0','24:00:00+05:45','1 year 2 months -3 days 1.234567 seconds',1),
 ('NaN','-Infinity','01:00:00-04','infinity',NULL),
 ('Infinity','NaN','12:00:00+00','-infinity',2),
 (NULL,NULL,NULL,NULL,NULL),
 ('-0','0','24:00:00+05:45','1 year 2 months -3 days 1.234567 seconds',1)"""
PROBE=("'NaN'","'-0'","'12:30:00.123-04'","'2 days 1.234 seconds'","'3 years 2 months'")

class Lab(ColumnLab):
    def qname(self,name):
        assert name in (*CASES,SENTINEL)
        return self.schema+'.'+name
    def tail(self,name):return TAIL+((TEXT,) if name==CASES[1] else ())
    def seed(self,name):
        n=self.qname(name)
        for node,source in ((self.names[0],True),(self.names[1],False)):
            fields=BASE+(self.tail(name) if source else ())
            self.tx(node,f"CREATE TABLE {n}("+','.join(f'{c} {t} NULL' for c,t,_ in fields)+");",'COMMIT')
            self.tx(node,f"INSERT INTO {n}(r,d,tz,i,sentinel) VALUES "+("('1','2','03:00:00+00','4 months',501)" if source else OLD)+";",'COMMIT')
            self.tx(node,f"CREATE TABLE {self.qname(SENTINEL)}(value integer NULL); INSERT INTO {self.qname(SENTINEL)} VALUES (7),(7),(NULL);",'COMMIT')
            if source:
                self.tx(node,self.probe_insert(name),'COMMIT')
    def binary_query(self,name,fields,probe=False):
        expressions=','.join(f"CASE WHEN {c} IS NULL THEN NULL ELSE encode(pg_catalog.{send}({c}),'hex') END" for c,_,send in fields)
        return f"SELECT jsonb_build_array({expressions})::text FROM ONLY {self.qname(name)}"+(" WHERE sentinel=9191" if probe else "")+" ORDER BY 1;"
    def rows(self,node,name,fields):return tuple(sorted(self.admin(node,self.binary_query(name,fields)).splitlines()))
    def probe_insert(self,name):
        values=PROBE+(("'native TOAST é'",) if name==CASES[1] else ())
        return f"INSERT INTO {self.qname(name)}(sentinel,"+','.join(c for c,_,_ in self.tail(name))+") VALUES(9191,"+','.join(values)+");"
    def case_state(self,node,name,fields):
        return self.snapshot_exact(node),self.physical(node,name),self.catalog(node,name),self.rows(node,name,fields),toast(self,node,name),self.unrelated(node,name,(name,SENTINEL))

def run_case(h,root,frozen,out,name,results):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        desired=BASE+lab.tail(name);source=lab.case_state(src,name,desired);old=lab.case_state(dst,name,BASE);restored=lab.case_state(backup,name,BASE)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and old[2:4]==restored[2:4],'actual restored target old declaration and exact native binary values')
        h.check(no_toast(old[4]) and no_toast(restored[4]) and (ordinary_toast(source[4]) if name==CASES[1] else no_toast(source[4])),'native exact TOAST scope before operation')
        h.check(len(old[3])==5 and len(set(old[3]))==4 and any('80000000' in row for row in old[3]) and any('7f800000' in row for row in old[3]),'actual signed zero/infinity native bytes and historical tuple witness')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                    'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),'--additional-append-native-lab'],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=420)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        h.check(result.returncode==0 and count==9,'exact closed additional scalar append driver count')
        after=lab.case_state(dst,name,desired)
        h.check(after[2]==source[2] and lab.ordinal(dst,name)==lab.ordinal(src,name),'exact native declaration and ordered tail')
        h.check(stable_main(old[4],after[4]) and old[1]==after[1] and (ordinary_toast(after[4]) if name==CASES[1] else after[4]==old[4]),'main identity and physical file unchanged with exact TOAST transition')
        expected=tuple(sorted(json.dumps(json.loads(row)+[None]*len(lab.tail(name)),separators=(',',':')) for row in old[3]))
        actual=tuple(sorted(json.dumps(json.loads(row),separators=(',',':')) for row in after[3]))
        h.check(expected==actual and lab.rows(dst,name,BASE)==old[3],'exact every old native bit/duplicate/NULL retained; all newly appended cells NULL')
        ref=lab.admin(src,lab.binary_query(name,lab.tail(name),True)).strip()
        observed=lab.tx(dst,lab.probe_insert(name)+lab.binary_query(name,lab.tail(name),True),'ROLLBACK')
        h.check(ref in observed.splitlines() and lab.rows(dst,name,desired)==after[3],'native insertion witness exact binary roundtrip; rollback leaves original rows')
        h.check(after[5]==old[5] and lab.case_state(src,name,desired)==source and lab.case_state(backup,name,BASE)==restored,'unselected/source/independent restored raw metadata and binary rows intact')
        results.append({'case':name,'driverPassLines':count,'driverLogSha256':sha(log)})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        assert inventory(h)==before

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=CASES,required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated additional scalar append selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-additional-append-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    results=[]
    try:
        for name in a.case:run_case(h,root,frozen,out,name,results)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
                 'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
                 'scope':'Closed additional PG native ordered nullable append, actual source and independently restored backup, no Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(a.case) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
