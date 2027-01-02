#!/usr/bin/env python3
"""Fixed, isolated F1-03 native direct nullability family references.

No data fill, no table rebuild, no product mutation gate or Web admission.
Each case uses existing compatible data, then proves the reverse operation.
"""
import argparse
from dataclasses import asdict
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile

from column_widen_native_reference import WidenCase, WidenLab, MAX_ROWS, MAX_BYTES, canonical_rows, digest
from schema_composition_variable_native import OWNER, ROOT, inventory

SELECTORS = {'SqlServer':'BLUEGATE_SQL_COLUMN_NULLABILITY_NATIVE_ONLY',
             'PostgreSql':'BLUEGATE_PG_COLUMN_NULLABILITY_NATIVE_ONLY'}

def case(name, typ, family, values, send=''):
    # Shared same-type native byte projection; no widening/cast inference.
    return WidenCase(name,typ,typ,family,tuple(values),values[-1],True,True,send,send)

GUIDS=("'00000000-0000-0000-0000-000000000000'","'ffffffff-ffff-ffff-ffff-ffffffffffff'")
SQL_CASES=(
    case('bg_sql_null_guid','uniqueidentifier','uuid',GUIDS),
    case('bg_sql_null_bit','bit','boolean',('0','1')),
    case('bg_sql_null_unicode','nvarchar(12)','unicode',("N'Å漢𝄞 '","N'é'","N''")),
    case('bg_sql_null_binary','varbinary(8)','binary',('0x00','0xFF0001','0x')),
    case('bg_sql_null_decimal','numeric(38,6)','numeric',('-99999999999999999999999999999999.999999','99999999999999999999999999999999.999999','0.000001')),
    case('bg_sql_null_offset','datetimeoffset(7)','temporal',("'2024-02-29T12:34:56.1234567+03:00'","'2024-02-29T09:34:56.1234567+00:00'")),
    case('bg_sql_null_empty','int','empty-heap',('-2147483648','2147483647')),
)
PG_CASES=(
    case('bg_pg_null_uuid','uuid','uuid',GUIDS,'uuid_send'),
    case('bg_pg_null_text','text','unicode',("'Å漢𝄞 '","'é'","''"),'textsend'),
    case('bg_pg_null_bytea','bytea','binary',("decode('00','hex')","decode('ff0001','hex')","decode('','hex')"),'byteasend'),
    case('bg_pg_null_numeric','numeric(4,-2)','numeric',('-999900','999900','100'),'numeric_send'),
    case('bg_pg_null_tz','timestamp(6) with time zone','temporal',("'2024-02-29 12:34:56.123456+03'","'2024-02-29 09:34:56.123456+00'"),'timestamptz_send'),
    case('bg_pg_null_empty','integer','empty-heap',('-2147483648','2147483647'),'int4send'),
)

class NullabilityLab(WidenLab):
    def __init__(self,h,engine):
        super().__init__(h,engine);self.cases=PG_CASES if self.pg else SQL_CASES

    def initialize(self,node,source):
        super().initialize(node,source)
        # All grants concern this freshly provisioned disposable lab.
        # Reader can inspect data/metadata but cannot ALTER.
        if self.pg:
            self.admin(node,"GRANT USAGE ON SCHEMA bg_id_scope TO dbcmp_reader; CREATE INDEX bg_keep_unrelated_ix ON public.bg_keep(n);",False)
        else:
            self.admin(node,"CREATE INDEX bg_keep_unrelated_ix ON dbo.bg_keep(n);",False)

    def create_case(self,c,source):
        n=self.qname(c.name)
        return self.batch(f"CREATE TABLE {n}(id int NOT NULL, payload {c.old_type} "+('NOT NULL' if source else 'NULL')+');')

    def seed(self,c,source):
        if not source and c.family=='empty-heap':return '',0
        vals=((99,c.new_value),) if source else ((1,c.old_values[0]),(1,c.old_values[0]))+tuple((i+2,v) for i,v in enumerate(c.old_values[1:]))
        sql=f"INSERT INTO {self.qname(c.name)}(id,payload) VALUES "+','.join(f"({i},{v})" for i,v in vals)+';'
        return self.batch(sql),len(vals)

    def grant_explicit(self,node,c):
        n=self.qname(c.name)
        if self.pg:
            # Native owner remains owner; ordinary reader gets an explicit
            # table and column grant, both must survive direct ALTER.
            self.admin(node,f"GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(payload) ON {n} TO dbcmp_reader;",False)
        else:
            self.admin(node,f"GRANT ALTER,UPDATE,SELECT ON OBJECT::{n} TO {OWNER}; GRANT SELECT ON OBJECT::{n} TO dbcmp_reader; GRANT SELECT ON OBJECT::{n}(payload) TO dbcmp_reader;",False)

    def acl(self,node,c):
        n=self.qname(c.name)
        if self.pg:
            sql=f"""SELECT relacl::text FROM pg_class WHERE oid='{n}'::regclass;
SELECT attnum,attacl::text FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0 ORDER BY attnum;"""
        else:
            sql=f"""SELECT class,major_id,minor_id,permission_name,state,grantee_principal_id,grantor_principal_id
FROM sys.database_permissions WHERE class=1 AND major_id=OBJECT_ID(N'{n}') ORDER BY minor_id,permission_name,state,grantee_principal_id,grantor_principal_id;"""
        acl=self.admin(node,sql);assert acl
        return acl

    def alter(self,c,tighten):
        n=self.qname(c.name)
        if self.pg:
            return self.batch(f"ALTER TABLE {n} ALTER COLUMN payload "+('SET' if tighten else 'DROP')+' NOT NULL;')
        return self.batch(f"ALTER TABLE {n} ALTER COLUMN payload {c.old_type} "+('NOT NULL' if tighten else 'NULL')+';')

    def insert_null(self,c):
        return self.batch(f"INSERT INTO {self.qname(c.name)}(id,payload) VALUES (9091,NULL);")

    def all_rows(self,node,name):
        c=self.case(name);return canonical_rows(self.admin(node,self.raw_projection(c,False)),True)

    def physical_parts(self,node,c):
        ident,storage=super().physical_parts(node,c)
        # Do not equate missing allocation rows on an empty heap with
        # corruption. Capture exact actual native allocation metadata.
        n=self.qname(c.name)
        if self.pg:
            extra=self.admin(node,f"""SELECT c.reltoastrelid,z.relfilenode,i.indexrelid,x.relfilenode
FROM pg_class c LEFT JOIN pg_class z ON z.oid=c.reltoastrelid
LEFT JOIN pg_index i ON i.indrelid=z.oid LEFT JOIN pg_class x ON x.oid=i.indexrelid WHERE c.oid='{n}'::regclass;""")
        else:
            extra=self.admin(node,f"""SELECT p.index_id,p.partition_number,a.allocation_unit_id,a.type
FROM sys.partitions p JOIN sys.allocation_units a ON a.container_id=p.hobt_id AND a.type=1
WHERE p.object_id=OBJECT_ID(N'{n}') ORDER BY p.index_id,p.partition_number,a.allocation_unit_id;""")
        return ident,(storage,extra)

    def native_nullability(self,cases):
        h=self.h;src,dst=self.names
        counts={}
        for i,node in enumerate(self.names):
            actual,_=h.launch(self.engine,('src','dst')[i]);assert actual==node;self.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                self.tx(node,self.create_case(c,source),'COMMIT')
                statement,count=self.seed(c,source)
                if statement:self.tx(node,statement,'COMMIT')
                self.grant_explicit(node,c)
                if not source:counts[c.name]=count
        names=tuple(c.name for c in cases)
        backup,db,_=self.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=self.state_columns(backup,names);source_state=self.state_columns(src,names)
        h.check(self.marker(dst)==self.marker(backup) and self.marker(src)!=self.marker(dst) and
                all(self.catalog(dst,name)==self.catalog(backup,name) and self.all_rows(dst,name)==self.all_rows(backup,name) for name in names),
                'independent restored target matches declarations and complete old rows')
        source_acl=tuple(self.acl(src,c) for c in cases);restore_acl=tuple(self.acl(backup,c) for c in cases)
        for c in cases:
            first=h.N;count=counts[c.name];name=c.name
            before=self.state_columns(dst,names);unselected=self.unrelated(dst,name,names)
            old=self.all_rows(dst,name);old_catalog=self.catalog(dst,name);physical=self.physical_parts(dst,c);acl=self.acl(dst,c)
            h.check(len(old)==count and all(not x.endswith(':N') for x in old) and
                    (count==0 or len(set(old))<len(old)),name+' complete compatible tuple witness, empty or populated duplicate values')
            self.reject(dst,self.alter(c,True),'dbcmp_reader','must be owner' if self.pg else 'permission')
            h.check(self.state_columns(dst,names)==before and self.acl(dst,c)==acl,name+' legitimate SELECT reader cannot ALTER, no writes')
            # Native rejection: introduce one late NULL while still nullable,
            # then attempt ALTER in the same transaction. Failure must roll
            # back the NULL insert, not silently replace it with a default.
            self.reject(dst,self.insert_null(c)+self.alter(c,True),OWNER,'contains null values' if self.pg else 'cannot insert the value null')
            h.check(self.state_columns(dst,names)==before and self.acl(dst,c)==acl,name+' late NULL rejected and transaction rolls back without fill')
            trial=self.tx(dst,self.alter(c,True)+self.batch(self.raw_projection(c,False)),'ROLLBACK')
            h.check(canonical_rows(trial,True,count)==old and self.state_columns(dst,names)==before,name+' direct ALTER trial and complete rollback')
            self.tx(dst,self.alter(c,True),'COMMIT')
            required=self.state_columns(dst,names);required_physical=self.physical_parts(dst,c)
            h.check(self.catalog(dst,name)==self.catalog(src,name) and self.all_rows(dst,name)==old and self.acl(dst,c)==acl,
                    name+' native NOT NULL exact type, ordinal, full old data and ACL; independent source declaration')
            h.check(required_physical[0]==physical[0],name+' selected native identity unchanged after tightening')
            self.reject(dst,self.insert_null(c),OWNER,'not-null constraint' if self.pg else 'cannot insert the value null')
            h.check(self.state_columns(dst,names)==required and self.acl(dst,c)==acl,name+' committed NOT NULL independently enforced')
            trial=self.tx(dst,self.alter(c,False)+self.insert_null(c)+self.batch(self.raw_projection(c,False)),'ROLLBACK')
            expected=tuple(sorted(old+('9091:N',)))
            h.check(canonical_rows(trial,True,count+1)==expected and self.state_columns(dst,names)==required,name+' reverse trial admits NULL and rolls back')
            self.tx(dst,self.alter(c,False),'COMMIT')
            final_physical=self.physical_parts(dst,c)
            h.check(self.catalog(dst,name)==old_catalog and self.all_rows(dst,name)==old and self.acl(dst,c)==acl and final_physical[0]==physical[0],
                    name+' reverse nullable commit retains original declaration, identity, rows, and explicit ACL')
            reverse=self.state_columns(dst,names)
            probe=self.tx(dst,self.insert_null(c)+self.batch(self.raw_projection(c,False)),'ROLLBACK')
            h.check(canonical_rows(probe,True,count+1)==expected and self.state_columns(dst,names)==reverse,name+' native nullable accepts NULL and standalone probe rolls back')
            h.check(self.unrelated(dst,name,names)==unselected and self.snapshot_exact(dst)[0][1:3]==before[0][0][1:3] and self.marker(dst)==before[0][1],
                    name+' unrelated native objects, old values, ACL/roles, marker unchanged')
            h.check(self.state_columns(src,names)==source_state and self.state_columns(backup,names)==restored and
                    tuple(self.acl(src,x) for x in cases)==source_acl and tuple(self.acl(backup,x) for x in cases)==restore_acl,
                    name+' source and independent restored target unchanged')
            yield {'name':name,'family':c.family,'rowCount':count,'nativeValueSha256':digest(old),'checks':h.N-first,
                   'physicalIdentityRetained':True,'tightenStorageChanged':required_physical[1]!=physical[1],
                   'reverseStorageChanged':final_physical[1]!=required_physical[1],
                   'note':'Observed identifiers only; not proof of no heap rewrite.'}

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--engine',choices=tuple(SELECTORS),required=True);p.add_argument('--case',action='append')
    p.add_argument('--manifest',action='store_true');p.add_argument('--candidate',type=Path,default=ROOT);p.add_argument('--src')
    a=p.parse_args();eligible=PG_CASES if a.engine=='PostgreSql' else SQL_CASES
    cases=tuple(c for c in eligible if not a.case or c.name in a.case)
    if not cases or a.case and len(cases)!=len(a.case):p.error('unknown or duplicate fixed case')
    if a.manifest:
        print(json.dumps({'engine':a.engine,'cases':[asdict(c) for c in cases],
                          'limits':{'rows':MAX_ROWS,'bytes':MAX_BYTES},
                          'scope':'native direct alter both directions; no fill, rebuild or product admission'},indent=2));return
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTORS[a.engine]} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated labelled disposable native nullability selector required')
    root=a.candidate.resolve()
    def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
    assert root==ROOT and a.src and re.fullmatch('[0-9a-f]{40}',a.src) and git('rev-parse','HEAD:src')==a.src
    fixture='tests/security/column_nullability_native_reference.py'
    assert not git('status','--porcelain','--','src',fixture)
    head=git('rev-parse','HEAD')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE])
    initial_inventory=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=NullabilityLab(h,a.engine);made=False;passed=False;results=[]
    out=Path(tempfile.mkdtemp(prefix='f1-column-nullability-reference-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for result in lab.native_nullability(cases):results.append(result)
        passed=len(results)==len(cases)
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==initial_inventory;h.check(clean,'exact isolated Docker inventory restored')
        source_unchanged=git('rev-parse','HEAD')==head and git('rev-parse','HEAD:src')==a.src and not git('status','--porcelain','--','src',fixture)
        receipt={'engine':a.engine,'candidateCommit':head,'src':a.src,'fixtureSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                 'cases':[c.name for c in cases],'checks':h.N,'results':results,'passed':passed and clean and source_unchanged,
                 'inventoryUnchanged':clean,'sourceUnchanged':source_unchanged,'scope':'native reference only, neither typed writer nor Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert passed and clean and source_unchanged

if __name__=='__main__':main()
