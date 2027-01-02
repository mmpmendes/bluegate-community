#!/usr/bin/env python3
"""Closed native typed integer DEFAULT driver and independent disposable oracle."""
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

SELECTOR = 'BLUEGATE_SQL_INTEGER_DEFAULT_NATIVE_ONLY'


@dataclass(frozen=True)
class Case:
    name: str
    kind: str
    typ: str
    literal: int
    old: int | None = None
    reject: str | None = None

    @property
    def append(self):
        return self.kind in ('required', 'nullable')

    @property
    def nullable(self):
        return self.kind != 'required'


CASES = (
    Case('bg_df_req_int_zero', 'required', 'int', 0),
    Case('bg_df_req_int_min', 'required', 'int', -2147483648),
    Case('bg_df_req_big_min', 'required', 'bigint', -9223372036854775808),
    Case('bg_df_req_big_max', 'required', 'bigint', 9223372036854775807),
    Case('bg_df_null_int_neg', 'nullable', 'int', -7),
    Case('bg_df_null_big_zero', 'nullable', 'bigint', 0),
    Case('bg_df_existing_int_neg', 'existing', 'int', -7),
    Case('bg_df_existing_big_min', 'existing', 'bigint', -9223372036854775808),
    Case('bg_df_replace_int_zero', 'replace', 'int', 0, 7),
    Case('bg_df_replace_big_neg', 'replace', 'bigint', -2147483649, 7),
    Case('bg_df_req_collision', 'required', 'int', 0, reject='collision'),
    Case('bg_df_req_expr', 'required', 'int', 3, reject='expression'),
)
GUARD = 'bg_df_counter_guard'


class DefaultLab(ColumnLab):
    def __init__(self, h):
        super().__init__(h, 'SqlServer')
        self.cases = CASES

    def qname(self, name):
        assert name in {c.name for c in CASES} | {GUARD}
        return 'dbo.' + name

    def initialize(self, node, source):
        super().initialize(node, source)
        # Legitimate fixture account provisioned from inception, before any
        # review. No permission adjustment by the product or during execution.
        self.admin(node, 'GRANT UPDATE TO dbcmp_writer;', False)
        self.tx(node, self.batch('CREATE TABLE dbo.bg_df_counter_guard(id bigint IDENTITY(10,2) NOT NULL); INSERT dbo.bg_df_counter_guard DEFAULT VALUES; INSERT dbo.bg_df_counter_guard DEFAULT VALUES;'), 'COMMIT')

    def create_case(self, c, source):
        assert c in CASES
        name = self.qname(c.name)
        cols = ['seed bigint NOT NULL'] if c.append else []
        if source or not c.append:
            definition = f'n {c.typ} ' + ('NULL' if c.nullable else 'NOT NULL')
            if source or c.kind == 'replace':
                literal = '1+2' if source and c.reject == 'expression' else str(c.literal if source else c.old)
                definition += f' CONSTRAINT DF_{c.name} DEFAULT ({literal})'
            cols.append(definition)
        return self.batch(f'CREATE TABLE {name} ({", ".join(cols)});')

    def insert_case(self, node, c, source):
        name = self.qname(c.name)
        if c.append:
            statement = (f'INSERT {name}(seed,n) VALUES (91,7),(91,8),(92,9);' if source else
                         f'INSERT {name}(seed) VALUES (-7),(-7),(9);')
        else:
            statement = f'INSERT {name}(n) VALUES ' + ('(NULL),(41),(41);' if source else '(NULL),(-7),(-7),(9);')
        self.tx(node, self.batch(statement), 'COMMIT')

    def all_rows(self, node, name):
        table = self.qname(name)
        if name == GUARD:
            return self.admin(node, f'SELECT * FROM {table} ORDER BY id;')
        c = next(c for c in CASES if c.name == name)
        cols = self.ordinal(node, name)
        keys = 'seed,n' if c.append and len(cols) == 2 else 'seed' if c.append else 'n'
        return self.admin(node, f'SELECT {keys} FROM {table} ORDER BY {keys};')

    def catalog(self, node, name):
        return super().catalog(node, name) + '\n' + self.admin(node, f"""SELECT d.name,d.parent_column_id,d.is_system_named,d.definition
FROM sys.default_constraints d WHERE d.parent_object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY d.name;""")

    def counter(self, node):
        return self.admin(node, """SELECT CONVERT(varchar(100),last_value) FROM sys.identity_columns
WHERE object_id=OBJECT_ID(N'dbo.bg_df_counter_guard');""")

    def table_identity(self, node, name):
        return self.admin(node, f"""SELECT t.object_id,CONVERT(varchar(33),t.create_date,126),t.schema_id,t.principal_id
FROM sys.tables t WHERE t.object_id=OBJECT_ID(N'{self.qname(name)}');""")

    def expected_history(self, node, c, old):
        table = self.qname(c.name)
        if not c.append:
            return self.all_rows(node, c.name) == old
        seeds = self.admin(node, f'SELECT seed FROM {table} ORDER BY seed;')
        wanted = 'n IS NOT NULL' if c.nullable else f'n IS NULL OR n <> CONVERT({c.typ}, {c.literal})'
        return seeds == old and self.admin(node, f'SELECT COUNT(*) FROM {table} WHERE {wanted};') == '0'

    def future_probes(self, node, c):
        # Only after independent historical readback. Each selected future-row
        # probe is separately rolled back. No allocator belongs to these tables.
        n = self.qname(c.name)
        baseline = self.all_rows(node, c.name)
        for form, value in (('omitted', str(c.literal)), ('default', str(c.literal)), ('explicit', '13')):
            if c.append:
                statement = (f'INSERT {n}(seed) OUTPUT inserted.n VALUES (111);' if form == 'omitted' else
                             f'INSERT {n}(seed,n) OUTPUT inserted.n VALUES (111,{"DEFAULT" if form=="default" else "13"});')
            else:
                statement = (f'INSERT {n} OUTPUT inserted.n DEFAULT VALUES;' if form == 'omitted' else
                             f'INSERT {n}(n) OUTPUT inserted.n VALUES ({"DEFAULT" if form=="default" else "13"});')
            actual = self.tx(node, self.batch(statement), 'ROLLBACK').strip()
            self.h.check(actual == value and self.all_rows(node, c.name) == baseline, c.name+' future '+form+' exact, historical rows unchanged')
        statement = f'INSERT {n}(seed,n) OUTPUT inserted.n VALUES (111,NULL);' if c.append else f'INSERT {n}(n) OUTPUT inserted.n VALUES (NULL);'
        if c.nullable:
            self.h.check(self.tx(node, self.batch(statement), 'ROLLBACK').strip().upper() == 'NULL', c.name+' future explicit NULL remains NULL')
        else:
            self.reject(node, self.batch(statement), OWNER, '515')
        self.h.check(self.all_rows(node, c.name) == baseline, c.name+' explicit NULL probe leaves exact historical rows')


def run_batch(h, cases, root, driver, out, results):
    h.LAB = 'bluegate-sec-' + secrets.token_hex(5)
    h.LABEL = 'bluegate.security=' + h.LAB
    h.NETS = [h.LAB + '-net', h.LAB + '-alias']
    lab = DefaultLab(h)
    src, dst = lab.names
    before = inventory(h)
    made = False
    names = tuple(c.name for c in cases) + (GUARD,)
    try:
        h.cmd(['docker', 'network', 'create', '--label', h.LABEL, h.NETS[0]])
        made = True
        for i, node in enumerate(lab.names):
            actual, _ = h.launch('SqlServer', ('src', 'dst')[i])
            assert actual == node
            lab.initialize(node, i == 0)
        for c in cases:
            for node, source in ((src, True), (dst, False)):
                lab.tx(node, lab.create_case(c, source), 'COMMIT')
                lab.insert_case(node, c, source)
            if c.reject == 'collision':
                lab.tx(dst, lab.batch(f'ALTER TABLE dbo.{GUARD} ADD x int NULL CONSTRAINT DF_{c.name} DEFAULT(17);'), 'COMMIT')
        # The counter witness deliberately has live nonzero identity state.
        h.check(lab.counter(src) == lab.counter(dst) == '12', 'independent nonzero unrelated identity counter')
        backup, db, _ = lab.backup(dst)
        assert db == 'dbcmp' and backup not in (src, dst)
        source, restored = lab.state_columns(src, names), lab.state_columns(backup, names)
        h.check(lab.marker(dst) == lab.marker(backup) and lab.marker(src) != lab.marker(dst) and lab.counter(backup) == '12' and
                all(lab.catalog(dst,name)==lab.catalog(backup,name) and lab.all_rows(dst,name)==lab.all_rows(backup,name) for name in names),
                'actual independent restored target native catalog/data/counter, distinct source marker')
        with ExitStack() as stack:
            sp, tp, rp = (stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup))
            assert len({sp,tp,rp})==3
            for c in cases:
                n0 = h.N
                initial = lab.state_columns(dst,names)
                unselected = lab.unrelated(dst,c.name,names)
                identity = lab.table_identity(dst,c.name)
                old = lab.all_rows(dst,c.name)
                params = {'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                          'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':c.name,'sourceMarker':lab.markers[0],
                          'targetMarker':lab.markers[1],'expectRejected':c.reject is not None}
                run = subprocess.run([str(h.DOTNET),str(driver),'--integer-default-native-lab'],input=json.dumps(params)+'\n',
                                     cwd=root,text=True,capture_output=True,timeout=260)
                safe = run.stdout+'\n'+run.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,*lab.markers):
                    safe = safe.replace(secret,'[redacted]')
                log = out/(c.name+'-native.log')
                log.write_text(safe)
                print(safe,flush=True)
                count = sum(x.startswith('PASS ') for x in safe.splitlines())
                h.check(run.returncode==0 and count==(3 if c.reject else 6),c.name+' actual closed native driver proof count')
                if c.reject:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' exact rejection; native state unchanged')
                else:
                    h.check(lab.catalog(src,c.name)==lab.catalog(dst,c.name) and lab.ordinal(src,c.name)==lab.ordinal(dst,c.name) and
                            lab.table_identity(dst,c.name)==identity,c.name+' selected declaration, named default and original table identity exact')
                    h.check(lab.expected_history(dst,c,old),c.name+' existing row effect and duplicate values exact')
                    lab.future_probes(dst,c)
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.counter(dst)=='12' and
                        lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],
                        c.name+' unselected physical, row, security and allocator/marker exact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and
                        lab.counter(src)==lab.counter(backup)=='12',c.name+' source and independently restored target exact')
                results.append({'case':c.name,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log),'expectedRejected':bool(c.reject)})
    finally:
        for node in (*lab.names,lab.restore_name):
            h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned disposable lab inventory restored')


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--candidate',type=Path,required=True)
    parser.add_argument('--src',required=True)
    parser.add_argument('--case',choices=tuple(c.name for c in CASES),action='append')
    args=parser.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated closed integer DEFAULT driver selector required')
    root=args.candidate.resolve()
    frozen=exact_candidate(root,args.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE])
    before=inventory(h)
    cases=tuple(c for c in CASES if not args.case or c.name in args.case)
    assert cases and (not args.case or len(cases)==len(args.case))
    out=Path(tempfile.mkdtemp(prefix='sql-integer-default-typed-native.',dir=root.parent))
    print('Evidence:',out,flush=True)
    results=[]
    failure=None
    try:
        run_batch(h,cases,root,frozen[1],out,results)
    except Exception as e:
        failure=type(e).__name__
        raise
    finally:
        receipt={'candidateCommit':frozen[0],'src':args.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                 'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'failure':failure,
                 'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,args.src,'SqlServer')==frozen,
                 'scope':'Closed native typed integer DEFAULT proof only; no normal Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n')
        print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']


if __name__=='__main__':
    main()
