#!/usr/bin/env python3
"""Frozen native direct SQL NULL/NOT NULL writer, independent synthetic oracle."""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
from column_family_native_reference import ColumnLab
from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import exact_candidate, sha

SELECTOR='BLUEGATE_SQL_NATIVE_NULLABILITY_ONLY'
DRIVER='--native-direct-nullability-lab'
from sql_direct_nullability_typed_native import NullLab
from native_snapshot_batch import SnapshotBatcher

@dataclass(frozen=True)
class Case:
    name:str
    kind:str
    values:tuple
    tight:bool
    acl:bool=False
    indexed:bool=True
    incompatible:bool=False
    empty:bool=False

# Independent actual native declarations and extreme/edge values. No values
# flow into the product SQL; the product only accepts a fixed typed shape.
FAMILIES=(
    ("nvarchar","nvarchar(12) COLLATE Latin1_General_100_CI_AS_SC",("N'Å漢𝄞 '","N'é'","N''"),False,False),
    ("varbinary","varbinary(8)",("0x00","0xFF00010203040506","0x"),False,False),
    ("decimal","decimal(38,6)",("-99999999999999999999999999999999.999999","99999999999999999999999999999999.999999","0.000001"),True,False),
    ("numeric","numeric(38,6)",("-99999999999999999999999999999999.999999","99999999999999999999999999999999.999999","-0.000001"),True,True),
    ("time","time(7)",("'00:00:00.0000000'","'23:59:59.9999999'","'12:34:56.1234567'"),True,False),
    ("datetime2","datetime2(7)",("'0001-01-01T00:00:00.0000000'","'9999-12-31T23:59:59.9999999'","'2024-02-29T12:34:56.1234567'"),True,False),
    ("offset","datetimeoffset(7)",("'0001-01-01T00:00:00.0000000+00:00'","'2024-02-29T12:34:56.1234567+03:00'","'2024-02-29T09:34:56.1234567+00:00'"),False,True),
    ("date","date",("'0001-01-01'","'9999-12-31'","'2024-02-29'"),True,False),
    ("bit","bit",("0","1","0"),False,False),
    ("guid","uniqueidentifier",("'00000000-0000-0000-0000-000000000000'","'ffffffff-ffff-ffff-ffff-ffffffffffff'","'01234567-89ab-cdef-0123-456789abcdef'"),False,True),
    ("char","char(4) COLLATE Latin1_General_100_CI_AS",("'a '","'ABCD'","''"),False,False),
    ("nchar","nchar(4) COLLATE Latin1_General_100_CI_AS_SC",("N'Å '","N'漢𝄞'","N''"),False,False),
    ("binary","binary(4)",("0x00","0xFFFFFFFF","0x01"),False,False),
    ("tinyint","tinyint",("0","255","17"),True,False),
    ("smallint","smallint",("-32768","32767","0"),True,False),
    ("bigint","bigint",("-9223372036854775808","9223372036854775807","0"),True,False),
    ("empty","int",(),False,False),
)
CASES=tuple(Case("bg_sql_null_"+family+("" if tight else "_relax"),kind,values,tight,acl,indexed,False,family=="empty")
    for family,kind,values,indexed,acl in FAMILIES for tight in (True,False))

class FamilyLab(NullLab):
    def __init__(self,h):
        super().__init__(h);self.cases=CASES
    def seed(self,node,c,source):
        n=self.qname(c.name);nullable=(not c.tight) if source else c.tight
        keep="keep int NULL" if c.empty else f"keep int NULL CONSTRAINT df_{c.name} DEFAULT((7)) CONSTRAINT ck_{c.name} CHECK(keep >= (0))"
        fields=["id int NOT NULL",f"payload {c.kind} "+("NULL" if nullable else "NOT NULL"),keep]
        if c.indexed:fields.append(f"CONSTRAINT pk_{c.name} PRIMARY KEY NONCLUSTERED(id)")
        self.tx(node,self.batch(f"CREATE TABLE {n}("+",".join(fields)+");"),"COMMIT")
        if c.indexed:self.tx(node,self.batch(f"CREATE NONCLUSTERED INDEX ix_{c.name} ON {n}(keep);"),"COMMIT")
        if not c.empty:
            a,b,d=c.values
            if source:vals=f"(99,{d},1)"+(f",(98,NULL,2)" if nullable else "")
            elif c.indexed:vals=f"(1,{a},9),(2,{a},9),(3,{b},NULL),(4,{d},4)"
            else:vals=f"(1,{a},9),(1,{a},9),(2,{b},NULL),(3,{d},4)"
            self.tx(node,self.batch(f"INSERT INTO {n}(id,payload,keep) VALUES "+vals+";"),"COMMIT")
        if c.acl:self.admin(node,f"GRANT SELECT ON OBJECT::{n}(payload) TO dbcmp_acl_probe; DENY SELECT ON OBJECT::{n}(keep) TO dbcmp_acl_probe;",False)
    def allocation(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT p.index_id,p.partition_number,p.partition_id,p.hobt_id,a.allocation_unit_id,a.type
FROM sys.partitions p LEFT JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=OBJECT_ID(N'{n}') ORDER BY p.index_id,p.partition_number,a.allocation_unit_id;""")
    def components(self,node,name):
        return super().components(node,name),self.allocation(node,name)

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--family',action='append');p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable direct nullability selector required')
    assert not (a.case and a.family)
    cases=tuple(c for c in CASES if not (a.case or a.family) or a.case and c.name in a.case or a.family and any(
        c.name in ('bg_sql_null_'+f,'bg_sql_null_'+f+'_relax') for f in a.family))
    assert cases and (not a.case or len(cases)==len(a.case)) and (not a.family or len(cases)==2*len(a.family))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-nullability-family-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FamilyLab(h);src,dst=lab.names;names=tuple(c.name for c in cases);results=[];made=False
    batcher=SnapshotBatcher(lab) if a.batch_snapshots else None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if batcher is not None:lab.state_columns=batcher
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
            'independent actual restored backup matches native logical declarations and full historical tuples')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n0=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                physical=lab.physical(dst,c.name);components=lab.components(dst,c.name)
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                    'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'owner':h.connection('SqlServer',tp,'dbcmp_owner',lab.owner_password),
                    'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectRejected':c.incompatible}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.owner_password,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines());expected=3 if c.incompatible else 6
                if result.returncode or count!=expected:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' failed native trial preserves complete target state')
                    raise AssertionError(c.name+' actual typed driver qualification failed')
                h.check(count==expected,c.name+' exact native driver proof count')
                if c.incompatible:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' incompatible NULL rejected and no writes')
                else:
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==old and (len(old)==0)==c.empty,c.name+' actual selected nullability exact and old full ordered tuple multiset retained (empty scope explicit)')
                    h.check(lab.physical(dst,c.name)==physical and lab.components(dst,c.name)==components,c.name+' original table/index/constraint/heap allocation identities and native DEFAULT/CHECK definitions retained')
                    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],c.name+' unrelated objects, data, ACL/roles and markers exact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,c.name+' source and actual restored target unchanged')
                results.append({'case':c.name,'expectedRejected':c.incompatible,'explicitAcl':c.acl,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'engine':'SqlServer','candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'snapshotBatching':batcher.receipt() if batcher is not None else None,'inventoryUnchanged':inventory(h)==before,
                'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed direct native NULL/NOT NULL, finite native scalar families both directions; independent actual empty heap, no no-rewrite claim, no Web admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
