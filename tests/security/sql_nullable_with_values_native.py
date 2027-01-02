#!/usr/bin/env python3
"""Explicit closed nullable WITH VALUES native driver on owned disposable fixtures."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

from sql_typed_default_native import Case, TypedLab, COLLATION, GUARD
from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import exact_candidate, sha

SELECTOR='BLUEGATE_SQL_NULLABLE_WITH_VALUES_NATIVE_ONLY'
DRIVER='--nullable-with-values-native-lab'
CASES=(
    Case('bg_wv_int','int','-7','9',False),
    Case('bg_wv_bigint','bigint','-9223372036854775808.','9223372036854775807',False),
    Case('bg_wv_bit','bit','0','1',False),
    Case('bg_wv_nvarchar','nvarchar(8)',"N'Å漢𝄞 '","N'other'",False,COLLATION),
    Case('bg_wv_bin','varbinary(8)','0x00AF','0xFF00',False),
    Case('bg_wv_decimal','decimal(18,4)','-0.0001','1.2500',False),
    Case('bg_wv_date','date',"'20240229'","'20000101'",False),
    Case('bg_wv_null','int','NULL','9',False,reject='null'),
    Case('bg_wv_expr','int','ABS(-1)','9',False,reject='expression'),
    Case('bg_wv_empty','int','-7','9',False,reject='empty'),
    Case('bg_wv_late','int','-7','9',False),
)
LATE='bg_wv_late'
class WithValuesLab(TypedLab):
    def __init__(self,h):
        super().__init__(h);self.cases=CASES
    def qname(self,name):
        assert name in {c.name for c in CASES}|{GUARD}
        return 'dbo.'+name
    def create_case(self,c,source):
        assert c in CASES and not c.required
        cols='seed bigint NOT NULL'
        if source:
            cols+=f', n {c.typ}'+(f' COLLATE {c.coll}' if c.coll else '')+f' NULL CONSTRAINT DF_{c.name} DEFAULT ({c.literal})'
        # Source is deliberately ordinary nullable DEFAULT. No catalogue can
        # encode the desired historical WITH VALUES intent.
        return self.batch(f'CREATE TABLE {self.qname(c.name)} ({cols});')
    def insert_case(self,node,c,source):
        if not source and c.reject=='empty':return
        super().insert_case(node,c,source)
    def expected_hex(self,node,c,literal):
        assert c in CASES and literal in (c.literal,c.explicit)
        actual=self.admin(node,f'SELECT {self.hex_value(f"CONVERT({c.typ},{literal})")};')
        if c.coll:
            assert actual==literal[2:-1].replace("''","'").encode('utf-16-le').hex().upper()
        return actual
    def historical(self,node,c,old):
        assert c in CASES and c.literal!='NULL' and not c.reject
        expected=self.expected_hex(node,c,c.literal)
        assert expected and expected!='NULL'
        return sorted(self.all_rows(node,c.name).splitlines())==sorted(seed+'|'+expected for seed in old.splitlines())

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True)
    p.add_argument('--case',choices=tuple(c.name for c in CASES),action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated explicit closed WITH VALUES selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(a.case)==len(cases))
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    out=Path(tempfile.mkdtemp(prefix='sql-nullable-with-values-native.',dir=root.parent));print('Evidence:',out,flush=True)
    lab=WithValuesLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,)
    made=False;results=[];failures=[]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,source),'COMMIT');lab.insert_case(node,c,source)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual restored original target catalogue/rows and distinct source')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n=c.name;n0=h.N;initial=lab.state_columns(dst,names);unselected=lab.unrelated(dst,n,names)
                identity=lab.table_identity(dst,n);physical=lab.physical(dst,n);old=lab.all_rows(dst,n)
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                    'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':n,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectRejected':bool(c.reject)}
                r=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=260)
                safe=r.stdout+'\n'+r.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(n+'-native.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines());expected=3 if c.reject or n==LATE else 6
                if r.returncode or count!=expected:
                    failures.append({'case':n,'driverExitCode':r.returncode,'driverPassLines':count,'targetRawUnchanged':lab.state_columns(dst,names)==initial,
                        'physicalUnchanged':lab.physical(dst,n)==physical,'sourceUnchanged':lab.state_columns(src,names)==source,'restoreUnchanged':lab.state_columns(backup,names)==restored})
                    raise AssertionError(n+' explicit closed native driver failed; independent diagnostic recorded')
                h.check(count==expected,n+' exact driver check count')
                if c.reject:
                    h.check(lab.state_columns(dst,names)==initial,n+' invalid/empty historical effect refused without mutation')
                elif n==LATE:
                    h.check(lab.all_rows(dst,n).splitlines()==['-7','-7','9','17'] and lab.physical(dst,n)==physical and len(lab.ordinal(dst,n))==1,n+' late legitimate row retained, ALTER refused')
                else:
                    h.check(lab.catalog(src,n)==lab.catalog(dst,n) and lab.ordinal(src,n)==lab.ordinal(dst,n) and lab.table_identity(dst,n)==identity and lab.physical(dst,n)==physical and lab.association_exact(dst,c),n+' exact native nullable declaration/default/ordinal and original allocation identity')
                    h.check(lab.historical(dst,c,old),n+' new nullable column historical rows all exact reviewed literal, duplicate old seed tuples retained')
                    committed=lab.state_columns(dst,names);association=lab.association(dst,c)
                    lab.future(dst,c)
                    h.check(lab.state_columns(dst,names)==committed and lab.association(dst,c)==association,n+' omitted/default future exact, explicit NULL still permitted, probes rollback')
                h.check(lab.unrelated(dst,n,names)==unselected and lab.counter(dst)=='12' and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],n+' unselected catalogue/rows/ACL/allocator exact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(src)==lab.counter(backup)=='12',n+' source, actual restored target and counters independent and unchanged')
                results.append({'case':n,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log),'expectedRejected':bool(c.reject),'lateStale':n==LATE})
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                'fixtureSha256':sha(Path(__file__)),'baseFixtureSha256':sha(root/'tests/security/sql_typed_default_native.py'),
                'requestedCases':[c.name for c in cases],'results':results,'failures':failures,'checks':h.N,'inventoryUnchanged':inventory(h)==before,
                'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed explicit native nullable historical fill, no Web or product admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and not failures and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
