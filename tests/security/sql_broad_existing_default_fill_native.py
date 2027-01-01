#!/usr/bin/env python3
"""Independent broad SQL existing typed DEFAULT fill + NOT NULL qualification."""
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
from sql_direct_nullability_typed_native import NullLab
from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import exact_candidate, sha

SELECTOR='BLUEGATE_SQL_TYPED_NULL_FILL_ONLY'
DRIVER='--typed-existing-default-fill-lab'

COLLATION='Latin1_General_100_CI_AS_SC'
GUARD='bg_tf_counter_guard'
@dataclass(frozen=True)
class Case:
    name:str
    typ:str
    literal:str
    explicit:str
    collation:str|None=None
    acl:bool=False
    reject:str|None=None

CASES=(
 Case('bg_tf_bit','bit','1','0'),
 Case('bg_tf_guid','uniqueidentifier',"'ffffffff-ffff-ffff-ffff-ffffffffffff'","'00000000-0000-0000-0000-000000000000'"),
 Case('bg_tf_nv','nvarchar(8)',"N'Å漢𝄞 '","N'other'",COLLATION,True),
 Case('bg_tf_bin','varbinary(8)','0x00AF','0xFF00'),
 Case('bg_tf_dec','decimal(38,4)','-9999999999999999999999999999999999.9999','1.2500'),
 Case('bg_tf_time','time(7)',"'23:59:59.9999999'","'00:00:00.0000000'"),
 Case('bg_tf_date','date',"'20240229'","'20000101'"),
 Case('bg_tf_dt','datetime2(3)',"'2024-02-29T12:30:41.123'","'2000-01-02T00:00:00.000'"),
 Case('bg_tf_dto','datetimeoffset(6)',"'2024-02-29T12:30:41.123456+05:30'","'2024-02-29T07:00:41.123456+00:00'"),
 Case('bg_tf_tiny','tinyint','255','0'),Case('bg_tf_small','smallint','-32768','13'),
 Case('bg_tf_missing','bit','1','0',reject='missing'),
 Case('bg_tf_expr','bit','ABS(-1)','0',reject='expression'),
 Case('bg_tf_no_null','bit','1','0',reject='no_null'),
 Case('bg_tf_changed','bit','1','0',reject='changed'),
)

class FillLab(NullLab):
    def __init__(self,h):
        super().__init__(h);self.cases=CASES
    def case(self,name):
        return next(c for c in self.cases if c.name==name)
    def qname(self,name):
        assert name in {c.name for c in CASES}|{GUARD}
        return 'dbo.'+name
    def initialize(self,node,source):
        super().initialize(node,source)
        self.tx(node,self.batch(f'CREATE TABLE dbo.{GUARD}(id bigint IDENTITY(10,2) NOT NULL); INSERT dbo.{GUARD} DEFAULT VALUES; INSERT dbo.{GUARD} DEFAULT VALUES;'),'COMMIT')
    def counter(self,node):
        return self.admin(node,f"SELECT CONVERT(varchar(100),last_value) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.{GUARD}');")
    def seed(self,node,c,source):
        assert c in CASES
        name=self.qname(c.name)
        payload=f'payload {c.typ}'+(f' COLLATE {c.collation}' if c.collation else '')+(' NOT NULL' if source else ' NULL')
        if c.reject!='missing':
            expr='0' if c.reject=='changed' and not source else c.literal
            payload+=f' CONSTRAINT df_{c.name} DEFAULT({expr})'
        fields=['id bigint NOT NULL',payload,f'keep int NULL CONSTRAINT ck_{c.name} CHECK(keep >= (0))']
        self.tx(node,self.batch(f'CREATE TABLE {name}('+','.join(fields)+');'),'COMMIT')
        # No selected key/index; unaffected CHECK remains exact.
        if source: vals=f'(99,{c.explicit},1)'
        elif c.reject=='no_null':vals=f'(1,{c.explicit},9),(1,{c.explicit},9),(2,{c.literal},NULL)'
        else:vals=f'(1,NULL,9),(1,NULL,9),(2,{c.explicit},NULL),(3,{c.explicit},4),(4,{c.explicit},4)'
        self.tx(node,self.batch(f'INSERT INTO {name}(id,payload,keep) VALUES '+vals+';'),'COMMIT')
        if c.acl:self.admin(node,f"GRANT SELECT ON OBJECT::{name}(payload) TO dbcmp_acl_probe; DENY SELECT ON OBJECT::{name}(keep) TO dbcmp_acl_probe; GRANT UPDATE ON OBJECT::{name} TO dbcmp_writer;",False)
    def rows(self,node,name,filled=False):
        if name==GUARD:return tuple(self.admin(node,f'SELECT id FROM dbo.{GUARD} ORDER BY id;').splitlines())
        c=self.case(name);n=self.qname(name);cols=['id','payload','keep']
        expr=f'ISNULL(payload,CONVERT({c.typ},{c.literal}))' if filled else 'payload'
        def token(col):
            col=expr if col=='payload' else col
            return f"CASE WHEN {col} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),{col}),2) END"
        sql="SELECT "+("+':'+".join("("+token(col)+")" for col in cols))+f" FROM {n};"
        rows=self.admin(node,sql).splitlines();pat=r'(?:N|V(?:[0-9a-fA-F]{2})*)'
        assert len(rows)<=10000 and all(re.fullmatch(':'.join([pat]*len(cols)),row) for row in rows)
        return tuple(sorted(rows))
    def all_rows(self,node,name):return self.rows(node,name)
    def catalog(self,node,name):
        return super().catalog(node,name)+'\n'+self.admin(node,f"""SELECT d.name,d.parent_column_id,d.is_system_named,d.definition FROM sys.default_constraints d
WHERE d.parent_object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY d.name;
SELECT column_id,collation_name,CONVERT(int,COLLATIONPROPERTY(collation_name,'CodePage')) FROM sys.columns
WHERE object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY column_id;""")
    def num_null(self,node,c):
        return sum(row.split(':')[1]=='N' for row in self.rows(node,c.name))  # exact tuple count, no optimizer stats predicate
    def future(self,node,c):
        n=self.qname(c.name);before=self.all_rows(node,c.name)
        output='CONVERT(varchar(max),CONVERT(varbinary(max),inserted.payload),2)'
        expected=self.admin(node,f'SELECT CONVERT(varchar(max),CONVERT(varbinary(max),CONVERT({c.typ},{c.literal})),2);')
        if c.collation:assert expected=='Å漢𝄞 '.encode('utf-16-le').hex().upper()
        actual=self.tx(node,self.batch(f'INSERT {n}(id,keep) OUTPUT {output} VALUES (111,3);'),'ROLLBACK')
        self.h.check(actual==expected and self.all_rows(node,c.name)==before,c.name+' future omitted still exact named DEFAULT in separate rollback')
        self.reject(node,self.batch(f'INSERT {n}(id,payload,keep) VALUES (111,NULL,3);'),OWNER,'515')
        self.h.check(self.all_rows(node,c.name)==before,c.name+' native NOT NULL enforcement, historical rows exact')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable existing DEFAULT fill selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-broad-null-fill-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FillLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);results=[];made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        h.check(lab.counter(src)==lab.counter(dst)=='12','unrelated live identity counter')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
            'actual independent restored target exact declarations and complete historical tuple values')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n0=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);desired=lab.rows(dst,c.name,True) if not c.reject else old;missing=lab.num_null(dst,c)
                unselected=lab.unrelated(dst,c.name,names);physical=lab.physical(dst,c.name);components=lab.components(dst,c.name)
                h.check(missing==(0 if c.reject=='no_null' else 2) and len(old)==len(desired) and len(set(old))<len(old),c.name+' historical exact duplicate NULL tuple count and independently computed expected native typed values')
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                    'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'owner':h.connection('SqlServer',tp,'dbcmp_owner',lab.owner_password),
                    'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectedNulls':missing,'expectRejected':bool(c.reject)}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.owner_password,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                expected=3 if c.reject else 7
                if result.returncode or count!=expected:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' failed closed trial preserves complete target state and rows')
                    raise AssertionError(c.name+' actual closed broad typed fill failed')
                h.check(count==expected,c.name+' exact driver effect confirmation/rollback/commit or rejection')
                if c.reject:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' negative fill scope refused without native mutation')
                else:
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==desired and lab.num_null(dst,c)==0,
                        c.name+' exactly historical NULLs filled, complete nonnull tuples and native declared type/DEFAULT unchanged')
                    h.check(lab.physical(dst,c.name)==physical and lab.components(dst,c.name)==components,c.name+' original table/default/check/allocation identities preserved')
                    lab.future(dst,c)
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1] and lab.counter(dst)=='12',
                    c.name+' unrelated metadata/data/ACL/role/marker/allocator unchanged')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(src)==lab.counter(backup)=='12',c.name+' source and actual independent restored target unchanged')
                results.append({'case':c.name,'affectedNulls':missing,'expectedRejected':bool(c.reject),'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'engine':'SqlServer','candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,
                'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed broad confirmed historical NULL fill from existing native named typed DEFAULT, not direct change or Web admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
