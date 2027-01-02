#!/usr/bin/env python3
"""Closed native SQL required suffix on genuinely empty table, exact independent oracle."""
import argparse, json, os, re, secrets, shutil, subprocess, tempfile
from contextlib import ExitStack
from dataclasses import dataclass
from pathlib import Path
from column_family_native_reference import ColumnLab
from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import exact_candidate, sha

SELECTOR='BLUEGATE_SQL_REQUIRED_EMPTY_NATIVE_ONLY'
DRIVER='--required-empty-append-native-lab'
INT=(('tail_int','int','-7'),)
MANY=(('tail_unicode','nvarchar(17) COLLATE Latin1_General_100_CI_AS_SC',"N'Ω '"),
      ('tail_bytes','varbinary(12)','0x00FF'),('tail_decimal','decimal(18,4)','-123.4567'),
      ('tail_offset','datetimeoffset(3)',"'2024-02-29T01:02:03.123+05:30'"),
      ('tail_guid','uniqueidentifier',"'ffffffff-ffff-ffff-ffff-ffffffffffff'"),('tail_bit','bit','1'))
@dataclass(frozen=True)
class Case:
    name:str
    columns:tuple
    negative:str=''
    @property
    def passed(self):return 5 if self.negative=='late' else 4 if self.negative=='nonempty' else 8
CASES=(Case('bg_req_empty_one',INT),Case('bg_req_empty_many',MANY),Case('bg_req_empty_nonempty',INT,'nonempty'),Case('bg_req_empty_late',INT,'late'))

class RequiredLab(ColumnLab):
    def __init__(self,h):
        super().__init__(h,'SqlServer');self.cases=CASES
    def seed(self,node,c,source):
        n=self.qname(c.name)
        cols=['id int NOT NULL','keep int NULL']
        if source:cols.extend(f'{name} {typ} NOT NULL' for name,typ,_ in c.columns)
        self.tx(node,self.batch(f'CREATE TABLE {n}('+','.join(cols)+');'),'COMMIT')
        if source:
            values=['99','8',*(value for _,_,value in c.columns)]
            names=['id','keep',*(name for name,_,_ in c.columns)]
            self.tx(node,self.batch(f'INSERT INTO {n}('+','.join(names)+') VALUES('+','.join(values)+');'),'COMMIT')
        elif c.negative=='nonempty':
            self.tx(node,self.batch(f'INSERT INTO {n}(id,keep) VALUES(17,NULL);'),'COMMIT')
    def all_rows(self,node,name):
        n=self.qname(name);names=[x.split(':',1)[1] for x in self.ordinal(node,name)]
        allowed={'id','keep',*(c for case in CASES for c,_,_ in case.columns)}
        assert names and set(names)<=allowed and len(names)==len(set(names))
        cells=[f"(CASE WHEN {c} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),{c}),2) END)" for c in names]
        rows=self.admin(node,"SELECT "+("+':'+".join(cells))+f" FROM {n};").splitlines()
        assert all(re.fullmatch(r'(?:N|V(?:[0-9a-fA-F]{2})*)(?::(?:N|V(?:[0-9a-fA-F]{2})*))*',x) and len(x.split(':'))==len(names) for x in rows)
        return tuple(sorted(rows))
    def declarations(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.column_id,c.name,c.is_nullable,c.default_object_id,c.is_identity,c.is_computed,c.rule_object_id
FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'{n}') ORDER BY c.column_id;""")
    def no_defaults(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"SELECT COUNT_BIG(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') AND (default_object_id<>0 OR is_identity=1 OR is_computed=1 OR rule_object_id<>0);")=='0'

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable required-empty selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-required-empty-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=RequiredLab(h);src,dst=lab.names;names=tuple(c.name for c in cases);results=[];made=False;failures=[]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'independent restored original target exact columns and row bytes')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n=c.name;n0=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,n);unselected=lab.unrelated(dst,n,names)
                physical=lab.physical(dst,n);declarations=lab.declarations(dst,n);ordinal=lab.ordinal(dst,n)
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                        'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':n,'columns':[x[0] for x in c.columns],
                        'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectRejected':bool(c.negative)}
                try:
                    r=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                    code=r.returncode;safe=r.stdout+'\n'+r.stderr
                except subprocess.TimeoutExpired:
                    code=-1;safe='native required-empty driver timeout'
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(n+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                if code or count!=c.passed:
                    current=lab.state_columns(dst,names);after_rows=lab.all_rows(dst,n)
                    failures.append({'case':n,'exitCode':code,'driverPassLines':count,'targetRawUnchanged':current==initial,
                        'selectedPhysicalUnchanged':lab.physical(dst,n)==physical,'selectedDeclarationsUnchanged':lab.declarations(dst,n)==declarations,
                        'selectedRowCount':len(after_rows),'sourceUnchanged':lab.state_columns(src,names)==source,
                        'restoreUnchanged':lab.state_columns(backup,names)==restored,'unrelatedUnchanged':lab.unrelated(dst,n,names)==unselected})
                    raise AssertionError(n+' actual required-empty driver qualification failed; independent readback recorded')
                h.check(count==c.passed,n+' exact native driver proof count')
                if c.negative:
                    expected=old if c.negative=='nonempty' else ('V00000011:N',)
                    h.check(lab.all_rows(dst,n)==expected and lab.ordinal(dst,n)==ordinal and lab.declarations(dst,n)==declarations and lab.physical(dst,n)==physical,n+' no selected ALTER; original or committed late row retained exactly')
                else:
                    h.check(lab.ordinal(dst,n)[:len(ordinal)]==ordinal and lab.ordinal(dst,n)==lab.ordinal(src,n) and lab.catalog(dst,n)==lab.catalog(src,n),n+' exact native required suffix and original ordinal')
                    h.check(lab.physical(dst,n)==physical and lab.no_defaults(dst,n) and lab.all_rows(dst,n)==() and old==(),n+' native object IDs retained, no DEFAULT/identity/computation, zero target rows after both future probes')
                h.check(lab.unrelated(dst,n,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],n+' unrelated native objects, data, ACL and sentinel intact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,n+' source and physically independent restored target unchanged')
                results.append({'case':n,'expectedRejected':bool(c.negative),'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'engine':'SqlServer','candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                     'fixtureSha256':sha(Path(__file__)),'results':results,'failures':failures,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,
                     'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed required no-default empty append; no public admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
