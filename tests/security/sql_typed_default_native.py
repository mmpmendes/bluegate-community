#!/usr/bin/env python3
"""Closed broad SQL Server typed DEFAULT native driver and independent oracle."""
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

from column_family_native_reference import ColumnLab
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, inventory

SELECTOR = 'BLUEGATE_SQL_TYPED_DEFAULT_NATIVE_ONLY'
COLLATION = 'Latin1_General_100_CI_AS_SC'
GUARD = 'bg_td_counter_guard'


@dataclass(frozen=True)
class Case:
    name: str
    typ: str
    literal: str
    explicit: str
    required: bool
    coll: str | None = None
    reject: str | None = None


CASES = (
    Case('bg_td_bit_req', 'bit', '1', '0', True),
    Case('bg_td_guid_req', 'uniqueidentifier', "'ffffffff-ffff-ffff-ffff-ffffffffffff'", "'00000000-0000-0000-0000-000000000000'", True),
    Case('bg_td_nv_req', 'nvarchar(8)', "N'Å漢𝄞 '", "N'other'", True, COLLATION),
    Case('bg_td_bin_req', 'varbinary(8)', '0x00AF', '0xFF00', True),
    Case('bg_td_dec_req', 'decimal(38,4)', '-9999999999999999999999999999999999.9999', '1.2500', True),
    Case('bg_td_date_req', 'date', "'20240229'", "'20000101'", True),
    Case('bg_td_time_req', 'time(7)', "'23:59:59.9999999'", "'00:00:00.0000000'", True),
    Case('bg_td_dt_req', 'datetime2(3)', "'2024-02-29T12:30:41.123'", "'2000-01-02T00:00:00.000'", True),
    Case('bg_td_dto_req', 'datetimeoffset(6)', "'2024-02-29T12:30:41.123456+05:30'", "'2000-01-02T00:00:00.000000-04:00'", True),
    Case('bg_td_nv_null', 'nvarchar(8)', "N'Å漢𝄞 '", "N'other'", False, COLLATION),
    Case('bg_td_bin_null', 'varbinary(8)', '0x00AF', '0xFF00', False),
    Case('bg_td_dec_null', 'decimal(18,4)', '-0.0001', '1.2500', False),
    Case('bg_td_guid_null', 'uniqueidentifier', "'00000000-0000-0000-0000-000000000000'", "'ffffffff-ffff-ffff-ffff-ffffffffffff'", False),
    Case('bg_td_bit_null', 'bit', '0', '1', False),
    Case('bg_td_date_null', 'date', "'20240229'", "'20000101'", False),
    Case('bg_td_collision', 'bit', '1', '0', True, reject='collision'),
    Case('bg_td_expr', 'bit', 'ABS(-1)', '0', True, reject='expression'),
)


class TypedLab(ColumnLab):
    def __init__(self, h):
        super().__init__(h, 'SqlServer')
        self.cases = CASES

    def qname(self, name):
        assert name in {c.name for c in CASES} | {GUARD}
        return 'dbo.'+name

    def initialize(self, node, source):
        super().initialize(node, source)
        # Legitimate ordinary writer provisioned once before any review.
        self.admin(node, 'GRANT UPDATE TO dbcmp_writer;', False)
        self.tx(node, self.batch(f'CREATE TABLE dbo.{GUARD}(id bigint IDENTITY(10,2) NOT NULL); INSERT dbo.{GUARD} DEFAULT VALUES; INSERT dbo.{GUARD} DEFAULT VALUES;'), 'COMMIT')

    def create_case(self, case, source):
        assert case in CASES
        cols = 'seed bigint NOT NULL'
        if source:
            cols += f', n {case.typ}' + (f' COLLATE {case.coll}' if case.coll else '') + (' NOT NULL' if case.required else ' NULL')
            cols += f' CONSTRAINT DF_{case.name} DEFAULT ({case.literal})'
        return self.batch(f'CREATE TABLE {self.qname(case.name)} ({cols});')

    def insert_case(self, node, case, source):
        name = self.qname(case.name)
        if source:
            sql = f'INSERT {name}(seed,n) VALUES (91,{case.explicit}),(91,{case.explicit}),(92,{case.literal});'
        else:
            sql = f'INSERT {name}(seed) VALUES (-7),(-7),(9);'
        self.tx(node, self.batch(sql), 'COMMIT')

    @staticmethod
    def hex_value(expr):
        return f'CONVERT(varchar(max),CONVERT(varbinary(8000),{expr}),2)'

    def expected_hex(self, node, case, literal):
        assert case in CASES and literal in (case.literal,case.explicit)
        # Independent native same-type scalar reference, using the engine's
        # exact bytes. No arbitrary data supplied by a caller and no DDL.
        actual = self.admin(node, f'SELECT {self.hex_value(f"CONVERT({case.typ},{literal})")};')
        if case.coll and literal == case.literal:
            assert actual == 'Å漢𝄞 '.encode('utf-16-le').hex().upper()
        return actual

    def all_rows(self, node, name):
        t = self.qname(name)
        if name == GUARD:
            return self.admin(node,f'SELECT * FROM {t} ORDER BY id;')
        if len(self.ordinal(node,name)) == 1:
            return self.admin(node,f'SELECT seed FROM {t} ORDER BY seed;')
        h = self.hex_value('n')
        return self.admin(node,f'SELECT seed,{h} AS native_value FROM {t} ORDER BY seed,native_value;')

    def catalog(self, node, name):
        return super().catalog(node,name)+'\n'+self.admin(node,f"""SELECT d.name,d.parent_column_id,d.is_system_named,d.definition
FROM sys.default_constraints d WHERE d.parent_object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY d.name;
SELECT column_id,collation_name,CONVERT(int,COLLATIONPROPERTY(collation_name,'CodePage')) FROM sys.columns
WHERE object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY column_id;""")

    def counter(self, node):
        return self.admin(node,f"SELECT CONVERT(varchar(100),last_value) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.{GUARD}');")

    def table_identity(self,node,name):
        return self.admin(node,f"""SELECT t.object_id,CONVERT(varchar(33),t.create_date,126),t.schema_id,t.principal_id
FROM sys.tables t WHERE t.object_id=OBJECT_ID(N'{self.qname(name)}');""")

    def historical(self,node,case,old):
        t=self.qname(case.name)
        if self.admin(node,f'SELECT seed FROM {t} ORDER BY seed;')!=old:
            return False
        if not case.required:
            return self.admin(node,f'SELECT COUNT(*) FROM {t} WHERE n IS NOT NULL;')=='0'
        typed=self.expected_hex(node,case,case.literal)
        # Length and native binary equality avoid collation/trailing padding
        # equality or datetimeoffset comparison by UTC instant alone.
        return self.admin(node,f"SELECT COUNT(*) FROM {t} WHERE n IS NULL OR DATALENGTH(CONVERT(varbinary(8000),n))<>{len(typed)//2} OR {self.hex_value('n')}<>'{typed}';")=='0'

    def future(self,node,case):
        n=self.qname(case.name)
        before=self.all_rows(node,case.name)
        output=self.hex_value('inserted.n')
        for mode,expr in (('omitted',case.literal),('default',case.literal),('explicit',case.explicit)):
            sql=(f'INSERT {n}(seed) OUTPUT {output} VALUES (111);' if mode=='omitted' else
                 f'INSERT {n}(seed,n) OUTPUT {output} VALUES (111,{"DEFAULT" if mode=="default" else case.explicit});')
            actual=self.tx(node,self.batch(sql),'ROLLBACK').strip()
            self.h.check(actual==self.expected_hex(node,case,expr) and self.all_rows(node,case.name)==before,
                         case.name+' future '+mode+' exact native bytes; history unchanged')
        sql=f'INSERT {n}(seed,n) OUTPUT {output} VALUES (111,NULL);'
        if case.required:
            self.reject(node,self.batch(sql),OWNER,'515')
        else:
            self.h.check(self.tx(node,self.batch(sql),'ROLLBACK').strip().upper()=='NULL',case.name+' explicit future NULL preserved')
        self.h.check(self.all_rows(node,case.name)==before,case.name+' explicit NULL probe leaves old rows exact')


def run_batch(h,cases,root,driver,out,results):
    h.LAB='bluegate-sec-'+secrets.token_hex(5)
    h.LABEL='bluegate.security='+h.LAB
    h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=TypedLab(h)
    src,dst=lab.names
    before=inventory(h)
    made=False
    names=tuple(c.name for c in cases)+(GUARD,)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]])
        made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node
            lab.initialize(node,i==0)
        for case in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(case,source),'COMMIT')
                lab.insert_case(node,case,source)
            if case.reject=='collision':
                lab.tx(dst,lab.batch(f'ALTER TABLE dbo.{GUARD} ADD x int NULL CONSTRAINT DF_{case.name} DEFAULT(17);'),'COMMIT')
        h.check(lab.counter(src)==lab.counter(dst)=='12','live independent unrelated allocator counter')
        backup,db,_=lab.backup(dst)
        assert db=='dbcmp' and backup not in (src,dst)
        source,restored=lab.state_columns(src,names),lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(backup)=='12' and
                all(lab.catalog(dst,k)==lab.catalog(backup,k) and lab.all_rows(dst,k)==lab.all_rows(backup,k) for k in names),
                'actual independent native restored target catalogue/rows/counter; different source marker')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup))
            assert len({sp,tp,rp})==3
            for case in cases:
                n0=h.N
                initial=lab.state_columns(dst,names);unselected=lab.unrelated(dst,case.name,names)
                identity=lab.table_identity(dst,case.name);old=lab.all_rows(dst,case.name)
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                        'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':case.name,'sourceMarker':lab.markers[0],
                        'targetMarker':lab.markers[1],'expectRejected':case.reject is not None}
                run=subprocess.run([str(h.DOTNET),str(driver),'--typed-default-native-lab'],input=json.dumps(params)+'\n',
                                   cwd=root,text=True,capture_output=True,timeout=260)
                safe=run.stdout+'\n'+run.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,*lab.markers):
                    safe=safe.replace(secret,'[redacted]')
                log=out/(case.name+'-native.log');log.write_text(safe);print(safe,flush=True)
                count=sum(line.startswith('PASS ') for line in safe.splitlines())
                h.check(run.returncode==0 and count==(3 if case.reject else 6),case.name+' actual closed typed native driver proof count')
                if case.reject:
                    h.check(lab.state_columns(dst,names)==initial,case.name+' native rejected state exact')
                else:
                    h.check(lab.catalog(src,case.name)==lab.catalog(dst,case.name) and lab.ordinal(src,case.name)==lab.ordinal(dst,case.name) and
                            lab.table_identity(dst,case.name)==identity,case.name+' exact native declaration/ordinal/codepage/default and original table identity')
                    h.check(lab.historical(dst,case,old),case.name+' historical duplicate seed rows and exact nullable/required value effect')
                    lab.future(dst,case)
                h.check(lab.unrelated(dst,case.name,names)==unselected and lab.counter(dst)=='12' and
                        lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],
                        case.name+' unrelated objects/rows/security/counter exact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and
                        lab.counter(src)==lab.counter(backup)=='12',case.name+' source and actual independent restored target exact')
                results.append({'case':case.name,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log),'expectedRejected':bool(case.reject)})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--candidate',type=Path,required=True)
    parser.add_argument('--src',required=True)
    parser.add_argument('--case',choices=tuple(c.name for c in CASES),action='append')
    args=parser.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated closed typed DEFAULT native selector required')
    root=args.candidate.resolve();frozen=exact_candidate(root,args.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    cases=tuple(c for c in CASES if not args.case or c.name in args.case)
    assert cases and (not args.case or len(cases)==len(args.case))
    out=Path(tempfile.mkdtemp(prefix='sql-typed-default-native.',dir=root.parent));print('Evidence:',out,flush=True)
    results=[];failure=None
    try:
        run_batch(h,cases,root,frozen[1],out,results)
    except Exception as e:
        failure=type(e).__name__;raise
    finally:
        receipt={'candidateCommit':frozen[0],'src':args.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                 'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'failure':failure,'inventoryUnchanged':inventory(h)==before,
                 'sourceAndBuildUnchanged':exact_candidate(root,args.src,'SqlServer')==frozen,
                 'scope':'Closed native typed DEFAULT proof only, not normal Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']


if __name__=='__main__':main()
