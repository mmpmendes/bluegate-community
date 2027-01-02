#!/usr/bin/env python3
"""Independent F1-03 widening reference, deliberately not a product driver.

Fixed disposable manifests. Observe exact native desired-type bytes, including
duplicates, NULL and tuple association. Never infer no rewrite merely because
physical IDs remain unchanged. No gate, Web, or generic SQL is involved.
"""
import argparse
from dataclasses import asdict, dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile

from column_family_native_reference import ColumnLab
from schema_composition_variable_native import OWNER, ROOT, inventory

SELECTORS = {'SqlServer':'BLUEGATE_SQL_COLUMN_WIDEN_NATIVE_ONLY','PostgreSql':'BLUEGATE_PG_COLUMN_WIDEN_NATIVE_ONLY'}
MAX_ROWS = 10000
MAX_BYTES = 8 * 1024 * 1024

@dataclass(frozen=True)
class WidenCase:
    name: str
    old_type: str
    new_type: str
    family: str
    old_values: tuple
    new_value: str
    nullable: bool = True
    with_id: bool = False
    old_send: str = ''
    new_send: str = ''
    physical_candidate: str = 'observe-only'

SQL_CASES = (
    WidenCase('bg_sql_widen_varchar','varchar(8)','varchar(32)','character',("'a '","'ABCDEFGH'","''"),"'longer than eight'"),
    WidenCase('bg_sql_widen_nvarchar','nvarchar(8)','nvarchar(32)','unicode',("N'Å漢𝄞 '","N'é'","N''"),"N'Å漢𝄞 more than eight'"),
    WidenCase('bg_sql_widen_varbinary','varbinary(8)','varbinary(32)','binary',('0x00','0xFF00010203040506','0x'),'0x00010203040506070809'),
    WidenCase('bg_sql_widen_smallint','smallint','int','integer',('-32768','32767','0'),'-2147483648'),
    WidenCase('bg_sql_widen_bigint','int','bigint','integer',('-2147483648','2147483647','0'),'-9223372036854775808',False),
    WidenCase('bg_sql_widen_decimal','decimal(10,2)','decimal(14,4)','numeric',('-99999999.99','99999999.99','-0.01','0.00'),'1234567890.1234'),
    WidenCase('bg_sql_widen_numeric38','numeric(30,4)','numeric(38,6)','numeric',('-99999999999999999999999999.9999','99999999999999999999999999.9999','0.0001'),'123456789012345678901234567890.123456'),
    WidenCase('bg_sql_widen_time','time(3)','time(7)','temporal',("'00:00:00.000'","'23:59:59.999'","'12:34:56.123'"),"'12:34:56.1234567'"),
    WidenCase('bg_sql_widen_datetime','datetime2(3)','datetime2(7)','temporal',("'0001-01-01T00:00:00.000'","'9999-12-31T23:59:59.999'","'2024-02-29T12:34:56.123'"),"'2024-02-29T12:34:56.1234567'"),
    WidenCase('bg_sql_widen_offset','datetimeoffset(3)','datetimeoffset(7)','temporal',("'0001-01-01T00:00:00.000+00:00'","'9999-12-31T23:59:59.999+00:00'","'2024-02-29T12:34:56.123+03:00'","'2024-02-29T09:34:56.123+00:00'"),"'2024-02-29T12:34:56.1234567+05:30'"),
)
# Separate F1-03 extension; historical default matrices remain unchanged.
SQL_EXTRA_INTEGER_CASES = (
    WidenCase('bg_sql_widen_tiny_small','tinyint','smallint','integer',('0','255','127'),'-32768'),
    WidenCase('bg_sql_widen_tiny_int','tinyint','int','integer',('0','255','127'),'-2147483648',False),
    WidenCase('bg_sql_widen_tiny_big','tinyint','bigint','integer',('0','255','127'),'-9223372036854775808'),
    WidenCase('bg_sql_widen_small_big','smallint','bigint','integer',('-32768','32767','0'),'9223372036854775807',False),
)
PG_CASES = (
    WidenCase('bg_col_widen_varchar','character varying(8)','character varying(32)','character',("'Å漢𝄞 '","'abcdefgh'","'é'","''"),"'Å漢𝄞 more than eight'",with_id=True,old_send='varcharsend',new_send='varcharsend',physical_candidate='same-representation-candidate'),
    WidenCase('bg_col_widen_int','smallint','integer','integer',('-32768','32767','0'),'-2147483648',with_id=True,old_send='int2send',new_send='int4send',physical_candidate='integer-rewrite-candidate'),
    WidenCase('bg_col_widen_bigint','integer','bigint','integer',('-2147483648','2147483647','0'),'-9223372036854775808',False,True,'int4send','int8send','integer-rewrite-candidate'),
    WidenCase('bg_col_widen_numeric','numeric(10,2)','numeric(14,4)','numeric',('-99999999.99','99999999.99','-0.01','0.00'),'1234567890.1234',with_id=True,old_send='numeric_send',new_send='numeric_send',physical_candidate='scale-rewrite-candidate'),
    WidenCase('bg_col_widen_numeric_neg','numeric(4,-2)','numeric(8,1)','numeric',('-999900','999900','100','0'),'123.4',with_id=True,old_send='numeric_send',new_send='numeric_send',physical_candidate='scale-rewrite-candidate'),
    WidenCase('bg_col_widen_numeric_pos','numeric(3,5)','numeric(5,6)','numeric',('-0.00999','0.00999','0.00001','0'),'0.012345',with_id=True,old_send='numeric_send',new_send='numeric_send',physical_candidate='scale-rewrite-candidate'),
    WidenCase('bg_col_widen_time','time(3) without time zone','time(6) without time zone','temporal',("'00:00:00.000'","'23:59:59.999'","'12:34:56.123'"),"'12:34:56.123456'",with_id=True,old_send='time_send',new_send='time_send',physical_candidate='same-representation-candidate'),
    WidenCase('bg_col_widen_timestamp','timestamp(3) without time zone','timestamp(6) without time zone','temporal',("'0001-01-01 00:00:00.000'","'9999-12-31 23:59:59.999'","'2024-02-29 12:34:56.123'"),"'2024-02-29 12:34:56.123456'",with_id=True,old_send='timestamp_send',new_send='timestamp_send',physical_candidate='same-representation-candidate'),
    WidenCase('bg_col_widen_timestamptz','timestamp(3) with time zone','timestamp(6) with time zone','temporal',("'2024-02-29 12:34:56.123+03'","'2024-02-29 09:34:56.123+00'","'2024-03-01 00:00:00.999-05'"),"'2024-02-29 12:34:56.123456+05:30'",with_id=True,old_send='timestamptz_send',new_send='timestamptz_send',physical_candidate='same-representation-candidate'),
)

def digest(value):
    return hashlib.sha256(json.dumps(value, ensure_ascii=True, separators=(',',':'), sort_keys=True).encode('utf-8')).hexdigest()

def canonical_rows(output, with_id, expected=None):
    # Tokens contain exact native bytes in hex and a distinct explicit null
    # marker; sorting retains duplicates. No CSV/float/text conversion or
    # lossy sorting under the server's collation. Completely bounded, not sampled.
    pattern = re.compile(r'(?:-?\d+:)?(?:N|V(?:[0-9A-Fa-f]{2})*)\Z' if with_id else r'(?:N|V(?:[0-9A-Fa-f]{2})*)\Z')
    lines = output.splitlines()
    assert len(lines) <= MAX_ROWS and (expected is None or len(lines) == expected)
    normalized = []
    bytes_used = 0
    for line in lines:
        assert pattern.fullmatch(line) and (':' in line) == with_id, 'expected exact native row token only'
        prefix, _, token = line.rpartition(':') if with_id else ('','',line)
        if with_id: assert str(int(prefix)) == prefix
        bytes_used += (len(token)-1)//2 + 5 + (9 if with_id else 0)
        assert bytes_used <= MAX_BYTES
        normalized.append((prefix+':' if with_id else '')+token.upper())
    return tuple(sorted(normalized))

class WidenLab(ColumnLab):
    def __init__(self,h,engine,include_sql_extra_integer=False):
        super().__init__(h,engine)
        assert not (self.pg and include_sql_extra_integer)
        self.cases=PG_CASES if self.pg else SQL_CASES+(SQL_EXTRA_INTEGER_CASES if include_sql_extra_integer else ())

    def initialize(self,node,source):
        super().initialize(node,source)
        if not self.pg:
            # The independent first native trial (cf4fa8c) observed error 229
            # UPDATE permission denied on smallint -> int. This is a newly
            # created disposable fixture, before any selected object exists,
            # not a grant on an existing user database or a writer workaround.
            self.admin(node,"GRANT UPDATE TO dbcmp_writer;",False)
            self.h.check(self.login(node,"SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','UPDATE');")=='1' and
                self.login(node,"SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','UPDATE');",'dbcmp_reader')=='0',
                'initial synthetic SQL writer has legitimate UPDATE; reader does not')

    def sql_integer_storage(self,node,c):
        assert not self.pg and c in SQL_EXTRA_INTEGER_CASES and c in self.cases
        n=self.qname(c.name)
        rows=self.admin(node,f"""SELECT p.index_id,p.partition_number,p.partition_id,p.hobt_id,a.allocation_unit_id,a.type,a.container_id,a.data_space_id
FROM sys.partitions p JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=OBJECT_ID(N'{n}') ORDER BY p.index_id,p.partition_number,a.allocation_unit_id;""")
        stats=self.admin(node,f"SELECT COUNT_BIG(*) FROM sys.stats WHERE object_id=OBJECT_ID(N'{n}');")
        assert rows.strip() and stats=='0', 'exact additional integer heap and no statistics'
        return rows,stats

    def case(self,name):
        items=[c for c in self.cases if c.name==name]
        assert len(items)==1, 'fixed disposable case only'
        return items[0]

    def qname(self,name):
        return self.schema+'.'+self.case(name).name

    def shape(self,c,desired):
        assert c in self.cases
        return (c.new_type if desired else c.old_type)+(' NULL' if c.nullable else ' NOT NULL')

    def create_widen(self,c,source):
        n=self.qname(c.name)
        return self.batch(f'CREATE TABLE {n} ('+('id int NOT NULL, ' if c.with_id else '')+'payload '+self.shape(c,source)+');')

    def seed_rows(self,c,source):
        n=self.qname(c.name)
        # Different source values; never claim source rows were copied. Old
        # destination includes a duplicate *whole tuple*, nullable cases NULL.
        values=((99,c.new_value),) if source else (
            ((1,c.old_values[0]),(1,c.old_values[0]))+tuple((i+2,v) for i,v in enumerate(c.old_values[1:]))+
            (((9,'NULL'),) if c.nullable else ()))
        fields='id,payload' if c.with_id else 'payload'
        vals=','.join('('+((str(i)+',') if c.with_id else '')+v+')' for i,v in values)
        return self.batch(f'INSERT INTO {n}({fields}) VALUES {vals};'),len(values)

    def widen(self,c):
        n=self.qname(c.name)
        if self.pg:return self.batch(f'ALTER TABLE {n} ALTER COLUMN payload TYPE {c.new_type};')
        return self.batch(f'ALTER TABLE {n} ALTER COLUMN payload {self.shape(c,True)};')

    def cast(self,expr,c,desired):
        assert c in self.cases
        typ=c.new_type if desired else c.old_type
        return f'CAST({expr} AS {typ})'

    def hex_expr(self,c,expr,desired):
        assert c in self.cases
        if self.pg:
            send=c.new_send if desired else c.old_send
            assert re.fullmatch('[a-z0-9_]+',send)
            return f"pg_catalog.encode(pg_catalog.{send}({expr}),'hex')"
        return f'CONVERT(varchar(max),CONVERT(varbinary(max),{expr}),2)'

    def token(self,c,expr,desired):
        hexed=self.hex_expr(c,expr,desired)
        concat='||' if self.pg else '+'
        return f"CASE WHEN {expr} IS NULL THEN 'N' ELSE 'V'{concat}{hexed} END"

    def query_rows(self,c,desired=True,roundtrip=False,where=None):
        n=self.qname(c.name)
        if roundtrip:
            expr=self.cast(self.cast('payload',c,True),c,False)
            desired=False
        else:expr=self.cast('payload',c,desired)
        token=self.token(c,expr,desired)
        if c.with_id:
            token=f"id::text||':'||({token})" if self.pg else f"CONVERT(varchar(12),id)+':'+({token})"
        # Where clause is fixed internal only (future single-row probe).
        assert where is None or where=='id=99'
        return f'SELECT {token} FROM {n}'+(' WHERE '+where if where else '')+';'

    def raw_projection(self,c,desired):
        # Native old-type exact snapshot for round-trip proof. The ordinary
        # desired-type witness above is not raw cross-type byte equality.
        n=self.qname(c.name);token=self.token(c,'payload',desired)
        if c.with_id:token=f"id::text||':'||({token})"
        return f'SELECT {token} FROM {n};'

    def all_rows(self,node,name):
        # Same endpoint state: preserve actual values in deterministic snapshot.
        # SQL table has one column; no ORDER BY nonexisting id or unstable ties.
        c=self.case(name);n=self.qname(name)
        if self.pg:
            output=self.admin(node,f"SET TIME ZONE 'UTC'; SELECT to_jsonb(t)::text FROM {n} t;")
        else:
            output=self.admin(node,f"SELECT CASE WHEN payload IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),payload),2) END FROM {n};")
        rows=output.splitlines()
        assert len(rows)<=MAX_ROWS and sum(len(v.encode('utf-8')) for v in rows)<=MAX_BYTES
        return tuple(sorted(rows))

    def witness(self,node,c,desired,expected=None,roundtrip=False):
        raw=self.admin(node,self.query_rows(c,desired,roundtrip))
        return canonical_rows(raw,c.with_id,expected)

    def physical_parts(self,node,c):
        n=self.qname(c.name)
        if self.pg:
            identity=self.admin(node,f"SELECT c.oid,c.reltype,t.typarray,c.relnamespace,c.relowner,c.relacl FROM pg_class c JOIN pg_type t ON t.oid=c.reltype WHERE c.oid='{n}'::regclass;")
            storage=self.admin(node,f"SELECT pg_relation_filenode(c.oid) FROM pg_class c WHERE c.oid='{n}'::regclass;")
        else:
            identity=self.admin(node,f"SELECT object_id,CONVERT(varchar(33),create_date,126),schema_id,principal_id FROM sys.tables WHERE object_id=OBJECT_ID(N'{n}');")
            storage=self.admin(node,f"SELECT index_id,partition_id,hobt_id FROM sys.partitions WHERE object_id=OBJECT_ID(N'{n}') ORDER BY index_id,partition_number;")
        assert identity and storage
        return identity,storage

    def native_widen(self,cases,out):
        h=self.h;src,dst=self.names
        for i,node in enumerate(self.names):
            actual,_=h.launch(self.engine,('src','dst')[i]);assert actual==node;self.initialize(node,i==0)
        counts={}
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                self.tx(node,self.create_widen(c,source),'COMMIT')
                statement,count=self.seed_rows(c,source);self.tx(node,statement,'COMMIT')
                if not source:counts[c.name]=count
        names=tuple(c.name for c in cases)
        backup,db,_=self.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=self.state_columns(backup,names);source_state=self.state_columns(src,names)
        h.check(self.marker(dst)==self.marker(backup) and self.marker(src)!=self.marker(dst) and
                all(self.catalog(dst,name)==self.catalog(backup,name) and self.all_rows(dst,name)==self.all_rows(backup,name) for name in names),
                'independent actual restored target matches logical native declarations and all old rows')
        for c in cases:
            first=h.N;n=self.qname(c.name);count=counts[c.name]
            before=self.state_columns(dst,names);unselected=self.unrelated(dst,c.name,names)
            old_raw=canonical_rows(self.admin(dst,self.raw_projection(c,False)),c.with_id,count)
            roundtrip=self.witness(dst,c,False,count,roundtrip=True)
            h.check(old_raw==roundtrip,c.name+' old-native bytes survive desired-type cast and back without rounding or truncation')
            expected=self.witness(dst,c,True,count)
            h.check(len(set(expected))<len(expected) and (not c.nullable or any(x.endswith('N') for x in expected)),
                    c.name+' complete bounded desired-type witness includes duplicate tuple and expected NULL')
            physical_before=self.physical_parts(dst,c)
            self.reject(dst,self.widen(c),'dbcmp_reader','permission' if self.pg else 'permission')
            h.check(self.state_columns(dst,names)==before,c.name+' insufficient reader refused without catalogue or row changes')
            in_trial=self.tx(dst,self.widen(c)+self.batch(self.query_rows(c,True)),'ROLLBACK')
            h.check(canonical_rows(in_trial,c.with_id,count)==expected and self.state_columns(dst,names)==before,
                    c.name+' exact desired representation inside native trial and entire rollback')
            # A later same-table duplicate-column statement must fail and roll
            # back the first ALTER; no product guards or test hooks involved.
            late=self.widen(c)+self.batch(f'ALTER TABLE {n} ADD '+('COLUMN ' if self.pg else '')+'payload int NULL;')
            self.reject(dst,late,OWNER,'already exists' if self.pg else 'specified')
            h.check(self.state_columns(dst,names)==before,c.name+' later native DDL failure rolled back widening and all old data')
            self.tx(dst,self.widen(c),'COMMIT')
            actual=self.witness(dst,c,True,count)
            h.check(actual==expected and self.catalog(dst,c.name)==self.catalog(src,c.name),
                    c.name+' committed native type/ordinal/nullability/collation and complete old value multiset exact')
            physical_after=self.physical_parts(dst,c)
            h.check(physical_after[0]==physical_before[0],c.name+' native relation identity, row type/owner/ACL or schema and creation identity retained')
            observation={'candidate':c.physical_candidate,'physicalIdentityRetained':True,
                          'storageIdentifierChanged':physical_after[1]!=physical_before[1],
                          'note':'Observation only. Unchanged storage identifiers do not prove no rewrite.'}
            # Probe the new declared capacity with a separate rolled-back insert,
            # comparing exact desired-type bytes to the independent source.
            fields='id,payload' if c.with_id else 'payload'
            values='99,'+c.new_value if c.with_id else c.new_value
            insert=self.batch(f'INSERT INTO {n}({fields}) VALUES ({values});')
            expected_probe=self.witness(src,c,True,1)
            combined=self.tx(dst,insert+self.batch(self.query_rows(c,True)),'ROLLBACK')
            h.check(canonical_rows(combined,c.with_id,count+1)==tuple(sorted(expected+expected_probe)) and
                    self.witness(dst,c,True,count)==expected,c.name+' native wider value probe equals source reference and rolls back independent of historical rows')
            h.check(self.unrelated(dst,c.name,names)==unselected and self.snapshot_exact(dst)[0][1:3]==before[0][0][1:3] and self.marker(dst)==before[0][1],
                    c.name+' all unrelated native objects and their values, ACL/roles and sentinel unchanged')
            h.check(self.state_columns(src,names)==source_state and self.state_columns(backup,names)==restored,
                    c.name+' source and physically distinct restored target exact and unchanged')
            yield {'case':c.name,'family':c.family,'rowCount':count,'valueWitnessSha256':digest(expected),
                   'physical':observation,'checks':h.N-first}

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--engine',choices=tuple(SELECTORS),required=True);p.add_argument('--case',action='append')
    p.add_argument('--manifest',action='store_true');p.add_argument('--candidate',type=Path,default=ROOT);p.add_argument('--src')
    a=p.parse_args()
    eligible=PG_CASES if a.engine=='PostgreSql' else SQL_CASES
    cases=tuple(c for c in eligible if not a.case or c.name in a.case)
    if not cases or a.case and len(cases)!=len(a.case):p.error('unknown or duplicate fixed case')
    if a.manifest:
        print(json.dumps({'engine':a.engine,'cases':[asdict(c) for c in cases],
                          'limits':{'rows':MAX_ROWS,'bytes':MAX_BYTES},'scope':'native reference only, not writer or Web qualification'},indent=2));return
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTORS[a.engine]} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated labelled disposable column widening reference selector required')
    root=a.candidate.resolve()
    def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
    assert root==ROOT and a.src and re.fullmatch('[0-9a-f]{40}',a.src) and git('rev-parse','HEAD:src')==a.src
    assert not git('status','--porcelain','--','src','tests/security/column_widen_native_reference.py')
    head=git('rev-parse','HEAD')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE])
    initial_inventory=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=WidenLab(h,a.engine);made=False;passed=False;results=[]
    out=Path(tempfile.mkdtemp(prefix='f1-column-widen-reference-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for result in lab.native_widen(cases,out):results.append(result)
        passed=len(results)==len(cases)
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==initial_inventory;h.check(clean,'exact owned Docker inventory restored')
        source_unchanged=git('rev-parse','HEAD')==head and git('rev-parse','HEAD:src')==a.src and not git('status','--porcelain','--','src','tests/security/column_widen_native_reference.py')
        receipt={'engine':a.engine,'candidateCommit':head,'src':a.src,'fixtureSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                 'cases':[c.name for c in cases],'checks':h.N,'results':results,'passed':passed and clean and source_unchanged,
                 'inventoryUnchanged':clean,'sourceUnchanged':source_unchanged,'scope':'native reference only; actual physical observations, not writer/Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert passed and clean and source_unchanged

if __name__=='__main__':main()
