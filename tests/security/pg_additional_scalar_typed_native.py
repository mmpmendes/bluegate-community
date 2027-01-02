#!/usr/bin/env python3
"""Fixed disposable PG17 additional scalar native binary reference; read-only driver."""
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

SELECTOR='BLUEGATE_PG_ADDITIONAL_SCALAR_NATIVE_ONLY'
NAME='bg_additional_scalar'
CREATE="""CREATE TABLE bg_id_scope.bg_additional_scalar(
 r real, d double precision, tz time with time zone, tz3 time(3) with time zone,
 i interval, ids interval day to second(3), iym interval year to month, sentinel integer);
 INSERT INTO bg_id_scope.bg_additional_scalar VALUES
 ('-0','0','24:00:00+05:45','12:30:00.123-04', '1 year 2 months -3 days 1.234567 seconds','2 days 1.234 seconds','3 years 2 months',1),
 ('NaN','-Infinity','01:00:00-04','01:00:00.001+01','infinity','-2 days -1.234 seconds','-3 years -2 months',NULL),
 ('Infinity','NaN','12:00:00+00','00:00:00+00','-infinity','0 seconds','0 months',2),
 (NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL),
 ('-0','0','24:00:00+05:45','12:30:00.123-04', '1 year 2 months -3 days 1.234567 seconds','2 days 1.234 seconds','3 years 2 months',1);
 GRANT SELECT ON bg_id_scope.bg_additional_scalar TO dbcmp_reader;"""
class ScalarLab(ColumnLab):
    def __init__(self,h):super().__init__(h,'PostgreSql')
    def qname(self,name):assert name==NAME;return self.schema+'.'+name
    def binary_rows(self,node):
        return self.admin(node,"""SELECT jsonb_build_array(encode(float4send(r),'hex'),encode(float8send(d),'hex'),encode(timetz_send(tz),'hex'),encode(timetz_send(tz3),'hex'),encode(interval_send(i),'hex'),encode(interval_send(ids),'hex'),encode(interval_send(iym),'hex'),encode(int4send(sentinel),'hex'))::text FROM ONLY bg_id_scope.bg_additional_scalar ORDER BY 1;""")
    def native_shape(self,node):
        return self.admin(node,"""SELECT a.attnum,a.attname,a.atttypid,a.atttypmod,format_type(a.atttypid,a.atttypmod),t.typsend::regprocedure::text FROM pg_attribute a JOIN pg_type t ON t.oid=a.atttypid WHERE a.attrelid='bg_id_scope.bg_additional_scalar'::regclass AND a.attnum>0 ORDER BY a.attnum;""")
def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated isolated native witness selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=ScalarLab(h);src,dst=lab.names;made=False;done=False
    out=Path(tempfile.mkdtemp(prefix='f103-pg-additional-scalar-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0);lab.tx(node,CREATE,'COMMIT')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        def state(node):return (lab.binary_rows(node),lab.native_shape(node),lab.marker(node))
        old=tuple(state(n) for n in (src,dst,backup))
        h.check(old[0][:2]==old[1][:2]==old[2][:2] and old[0][2]!=old[1][2]==old[2][2],'independent native SQL metadata and exact complete binary rows')
        (out/'native-oracle.json').write_text(json.dumps({'rows':old[0][0],'shape':old[0][1]},indent=2)+'\n')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'nonce':lab.nonce}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),'--additional-scalar-native-lab'],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=180)
            safe=result.stdout+'\n'+result.stderr
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log=out/'driver.log';log.write_text(safe);print(safe,flush=True)
            h.check(result.returncode==0 and sum(x.startswith('PASS ') for x in safe.splitlines())==5,'exact native driver five PASS lines')
        h.check(tuple(state(n) for n in (src,dst,backup))==old,'source, target and restored native witness unchanged');done=True
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
                 'complete':done,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
                 'scope':'Read-only additional scalar native witness, no Apply or public admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert done and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
