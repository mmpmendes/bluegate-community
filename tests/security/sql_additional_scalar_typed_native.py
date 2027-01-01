#!/usr/bin/env python3
"""Fixed disposable SQL Server 2022 additional scalar native binary reference; read-only driver."""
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
from schema_composition_variable_native import inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_SCALAR_NATIVE_ONLY'
NAME='bg_additional_scalar'
NAMES=('r','f','m','sm','dt','sdt','v','nv','b')
CREATE="""CREATE TABLE dbo.bg_additional_scalar(
 r real NULL, f float(53) NULL, m money NULL, sm smallmoney NULL,
 dt datetime NULL, sdt smalldatetime NULL,
 v varchar(max) COLLATE Latin1_General_100_CI_AS_SC NULL,
 nv nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC NULL, b varbinary(max) NULL);
 INSERT dbo.bg_additional_scalar VALUES
 (-1.25E-30,1.25E-300,-922337203685477.5808,-214748.3648,'17530101','19000101',
 REPLICATE(CONVERT(varchar(max),'A'),9000)+'Z',REPLICATE(CONVERT(nvarchar(max),N'漢'),4500)+N'𝄞 ',CONVERT(varbinary(max),REPLICATE(CONVERT(varchar(max),'X'),9000)+'Y')),
 (1.25E30,-1.25E300,922337203685477.5807,214748.3647,'9999-12-31T23:59:59.997','2079-06-06T23:59:00','','',0x),
 (0,0,-0.0001,0.0001,'1900-01-01T00:00:00.003','2024-02-29T12:34:20','A ',N'Å漢𝄞 ',0x00FF),
 (NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL);
 INSERT dbo.bg_additional_scalar SELECT * FROM dbo.bg_additional_scalar WHERE m=CONVERT(money,-922337203685477.5808);
 ALTER AUTHORIZATION ON OBJECT::dbo.bg_additional_scalar TO dbcmp_writer;
 GO"""
class ScalarLab(ColumnLab):
    def __init__(self,h):super().__init__(h,'SqlServer')
    def qname(self,name):assert name==NAME;return 'dbo.'+name
    def binary_rows(self,node):
        # Full SHA2-256 of native SQL bytes and independent DATALENGTH.
        expr=" + ".join(f"COALESCE(CONVERT(varchar(20),DATALENGTH([{n}]))+':'+CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),[{n}])),2),'NULL')+';'" for n in NAMES)
        return self.admin(node,"SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',"+expr+"),2) AS witness FROM dbo.bg_additional_scalar ORDER BY witness;")
    def native_shape(self,node):
        return self.admin(node,"""SELECT c.column_id,c.name,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.is_nullable,c.collation_name,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage')),USER_NAME(COALESCE(t.principal_id,s.principal_id)) FROM sys.columns c JOIN sys.tables t ON t.object_id=c.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE c.object_id=OBJECT_ID(N'dbo.bg_additional_scalar') ORDER BY c.column_id;""")
def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated isolated native witness selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=ScalarLab(h);src,dst=lab.names;made=False;done=False
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-scalar-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0);lab.admin(node,CREATE,False);h.check(lab.login(node,"SELECT CASE WHEN USER_NAME()='dbcmp_writer' AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME('dbo.bg_additional_scalar','OBJECT','CONTROL')=1 THEN 1 ELSE 0 END;")=='1','actual nonadmin explicit object owner')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        def state(node):return (lab.binary_rows(node),lab.native_shape(node),lab.marker(node))
        old=tuple(state(n) for n in (src,dst,backup))
        h.check(old[0][:2]==old[1][:2]==old[2][:2] and old[0][2]!=old[1][2]==old[2][2],'independent native SQL metadata and exact complete binary rows')
        (out/'native-oracle.json').write_text(json.dumps({'rows':old[0][0],'shape':old[0][1]},indent=2)+'\n')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                'restore':h.connection('SqlServer',rp,'dbcmp_reader',h.READ),'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1]}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),'--additional-scalar-native-lab'],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=180)
            safe=result.stdout+'\n'+result.stderr
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log=out/'driver.log';log.write_text(safe);print(safe,flush=True)
            h.check(result.returncode==0 and sum(x.startswith('PASS ') for x in safe.splitlines())==5,'exact native driver five PASS lines')
            h.check(sorted(x[7:] for x in safe.splitlines() if x.startswith('ORACLE '))==sorted(old[0][0].splitlines()),'driver complete binary projections match independently hashed SQL native tuples')
        h.check(tuple(state(n) for n in (src,dst,backup))==old,'source, target and restored native witness unchanged');done=True
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
                 'complete':done,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,
                 'scope':'Read-only additional scalar native witness, no Apply or public admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert done and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
