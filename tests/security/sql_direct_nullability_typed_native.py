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
@dataclass(frozen=True)
class Case:
    name:str
    kind:str
    tight:bool
    acl:bool=False
    incompatible:bool=False
    indexed:bool=True

CASES=(Case('bg_sql_null_tighten','int',True),Case('bg_sql_null_relax','varchar(12) COLLATE Latin1_General_100_CI_AS',False,indexed=False),
       Case('bg_sql_null_acl','int',True,acl=True),Case('bg_sql_null_incompatible','int',True,incompatible=True,indexed=False))

class NullLab(ColumnLab):
    def __init__(self,h,engine='SqlServer'):
        super().__init__(h,engine);self.cases=CASES
        self.owner_password=secrets.token_hex(16)+'Aa7!'
    def initialize(self,node,source):
        super().initialize(node,source)
        self.admin(node,f"CREATE LOGIN dbcmp_owner WITH PASSWORD='{self.owner_password}',CHECK_POLICY=OFF; GRANT VIEW ANY DEFINITION TO dbcmp_owner;",False,'master')
        # Initial disposable reference profile. Never modifies an existing
        # user's credentials or elevates the writer for a failed operation.
        self.admin(node,"ALTER AUTHORIZATION ON DATABASE::dbcmp TO dbcmp_owner;",False,'master')
        self.admin(node,"GRANT VIEW SECURITY DEFINITION TO dbcmp_reader,dbcmp_writer; GRANT UPDATE TO dbcmp_writer; CREATE USER dbcmp_acl_probe WITHOUT LOGIN;",False)
        self.h.check(self.login(node,"SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','UPDATE')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 THEN 1 ELSE 0 END;")=='1','ordinary writer has legitimate effective UPDATE/security visibility')
        self.h.check(self.login(node,"SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','UPDATE');",'dbcmp_reader')=='0','comparison reader has no UPDATE')
        q="SELECT CASE WHEN USER_NAME()='dbo' AND IS_SRVROLEMEMBER('sysadmin')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND EXISTS(SELECT 1 FROM sys.databases WHERE database_id=DB_ID() AND owner_sid=SUSER_SID(ORIGINAL_LOGIN())) THEN 1 ELSE 0 END;"
        h=self.h;h.assert_own(node)
        self.h.check(h.cmd(['docker','exec','-i','-e','SQLCMDPASSWORD',node,"/opt/mssql-tools18/bin/sqlcmd",'-S','localhost','-U','dbcmp_owner','-d','dbcmp','-C','-b','-h','-1','-W'],input="SET NOCOUNT ON;"+q+"\nGO\n",env={**os.environ,'SQLCMDPASSWORD':self.owner_password}).strip()=='1','independent true non-sysadmin database owner reference')
    def seed(self,node,c,source):
        name=self.qname(c.name);nullable=(not c.tight) if source else c.tight
        fields=['id int NOT NULL',f'payload {c.kind} '+('NULL' if nullable else 'NOT NULL'),'keep int NULL']
        if c.kind=='int':fields[1]+=f' CONSTRAINT df_{c.name} DEFAULT((-7))'
        fields[2]+=f' CONSTRAINT ck_{c.name} CHECK(keep >= (0))'
        if c.indexed:fields.append(f'CONSTRAINT pk_{c.name} PRIMARY KEY NONCLUSTERED(id)')
        self.tx(node,self.batch(f'CREATE TABLE {name}('+','.join(fields)+');'),'COMMIT')
        if c.indexed:self.tx(node,self.batch(f'CREATE NONCLUSTERED INDEX ix_{c.name} ON {name}(keep);'),'COMMIT')
        if source:vals="(99,17,1)" if c.kind=='int' else "(99,'source ',1)"
        elif c.kind=='int':vals="(1,-7,9),(2,0,NULL),(3,2147483647,4)" if not c.incompatible else "(1,NULL,9),(1,NULL,9),(2,-7,4)"
        else:vals="(1,'a ',9),(1,'a ',9),(2,'',NULL),(3,'ABCDEFGH',4)"
        self.tx(node,self.batch(f'INSERT INTO {name}(id,payload,keep) VALUES '+vals+';'),'COMMIT')
        if c.acl:
            self.admin(node,f"GRANT SELECT ON OBJECT::{name}(payload) TO dbcmp_acl_probe; DENY SELECT ON OBJECT::{name}(keep) TO dbcmp_acl_probe; GRANT UPDATE ON OBJECT::{name} TO dbcmp_writer;",False)
    def all_rows(self,node,name):
        n=self.qname(name)
        def token(col):return f"CASE WHEN {col} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),{col}),2) END"
        sql="SELECT "+("+':'+".join("("+token(col)+")" for col in ('id','payload','keep')))+f" FROM {n};"
        rows=self.admin(node,sql).splitlines()
        assert len(rows)<=10000 and all(re.fullmatch(r'(?:N|V(?:[0-9a-fA-F]{2})*)\:(?:N|V(?:[0-9a-fA-F]{2})*)\:(?:N|V(?:[0-9a-fA-F]{2})*)',x) for x in rows)
        return tuple(sorted(rows))
    def components(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT name,type,object_id,CONVERT(varchar(33),create_date,126),CONVERT(varchar(33),modify_date,126)
FROM sys.objects WHERE parent_object_id=OBJECT_ID(N'{n}') ORDER BY object_id;
SELECT d.name,d.parent_column_id,d.definition FROM sys.default_constraints d WHERE d.parent_object_id=OBJECT_ID(N'{n}') ORDER BY d.name;
SELECT k.name,k.parent_column_id,k.definition,k.is_disabled,k.is_not_trusted FROM sys.check_constraints k WHERE k.parent_object_id=OBJECT_ID(N'{n}') ORDER BY k.name;
SELECT p.index_id,p.partition_number,a.allocation_unit_id FROM sys.partitions p JOIN sys.allocation_units a ON a.container_id=p.hobt_id AND a.type=1
WHERE p.object_id=OBJECT_ID(N'{n}') ORDER BY p.index_id,p.partition_number,a.allocation_unit_id;""")

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable direct nullability selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-nullability-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=NullLab(h);src,dst=lab.names;names=tuple(c.name for c in cases);results=[];made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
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
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==old,c.name+' actual selected nullability exact and old full ordered tuple multiset retained')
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
                'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,
                'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed direct native NULL/NOT NULL; no fill, rebuild, grants, or Web admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
