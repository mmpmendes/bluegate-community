#!/usr/bin/env python3
"""F1-02 actual typed driver acceptance, no public gate mutation."""
import argparse
from contextlib import ExitStack
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile

from table_compound_variable_native import TableLab, SQL_CASES, PG_CASES, OWNER, ROOT, inventory
from schema_composition_variable_native import Lab

SELECTORS={'SqlServer':'BLUEGATE_SQL_COMPOUND_IDENTITY_NATIVE_ONLY','PostgreSql':'BLUEGATE_PG_PARAMETERIZED_COMPOUND_IDENTITY_NATIVE_ONLY'}
DRIVERS={'SqlServer':'--compound-identity-native-lab','PostgreSql':'--parameterized-compound-identity-native-lab'}
SQL_DRIVER_CASES=tuple(c for c in SQL_CASES if not c.extra)
PG_DRIVER_CASES=PG_CASES[:4]

def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()

def exact_candidate(path,src,engine):
    def git(*args):return subprocess.check_output(['git','-C',str(path),*args],text=True).strip()
    assert re.fullmatch('[0-9a-f]{40}',src) and git('rev-parse','HEAD:src')==src and not git('status','--porcelain','--','src',f'tests/DbCompare.{engine}.Tests')
    provider=path/f'src/DbCompare.{engine}/bin/Release/net10.0/DbCompare.{engine}.dll'
    driver=path/f'tests/DbCompare.{engine}.Tests/bin/Release/net10.0/DbCompare.{engine}.Tests.dll'
    assert sha(provider)==sha(driver.parent/provider.name)
    return git('rev-parse','HEAD'),driver,sha(driver),sha(provider)

class ProductTableLab(TableLab):
    def __init__(self,h,engine):
        super().__init__(h,engine);self.nonce=secrets.token_hex(24);self.markers=[secrets.token_hex(24),secrets.token_hex(24)]
    def initialize(self,node,source):
        if self.pg:
            super().initialize(node,source)
            marker=self.nonce+(':source' if source else ':target')
            self.admin(node,f"CREATE TABLE public.bg_compound_marker(marker text NOT NULL); INSERT INTO public.bg_compound_marker VALUES ('{marker}'); GRANT SELECT ON public.bg_compound_marker TO dbcmp_reader,dbcmp_writer;",False)
        else:
            # Fresh ordinary synthetic principal: database-level ALTER ANY
            # SCHEMA rather than a scoped explicit ALTER grant on dbo.
            Lab.initialize(self,node,source)
            marker=self.markers[0 if source else 1]
            self.admin(node,f"GRANT ALTER ANY SCHEMA,SELECT,INSERT,VIEW DEFINITION TO dbcmp_writer; CREATE TABLE dbo.bg_identity_lab_marker(marker varchar(64) NOT NULL); INSERT dbo.bg_identity_lab_marker VALUES ('{marker}');",False)
            self.admin(node,'GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;',False,'master')
    def backup(self,node):
        if not self.pg:return self.backup_sql_cluster(node)
        restored,db,_=super().backup(node)
        self.admin(restored,'GRANT CREATE ON DATABASE dbcmp TO dbcmp_writer; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;',False)
        return restored,db,self.state(restored,db=db)
    def marker(self,node):
        return self.admin(node,'SELECT marker FROM '+('public.bg_compound_marker' if self.pg else 'dbo.bg_identity_lab_marker')+';')
    def snapshot_exact(self,node,created=()):
        return self.state(node,created),self.marker(node)

def batch(h,engine,cases,root,driver,out):
    assert cases and (engine=='SqlServer' or len(cases)==1)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=ProductTableLab(h,engine);src,dst=lab.names;before=inventory(h);made=False
    results=[]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            lab.tx(src,lab.create(c),'COMMIT')
            h.check(lab.omitted(src,c)==[str(c.start),str(c.default)],'source native allocator used before product review')
            if lab.pg:
                # Read-only direct native reference of the synthetic int4 DEFAULT
                # and CHECK. Keep separate from driver admission counts.
                raw=lab.admin(src,f"""SELECT json_build_object(
                  'table','{lab.name(c)}',
                  'defaultRaw',(SELECT d.adbin::text FROM pg_attrdef d JOIN pg_attribute a ON a.attrelid=d.adrelid AND a.attnum=d.adnum WHERE d.adrelid='{lab.name(c)}'::regclass AND a.attname='n'),
                  'checkRaw',(SELECT k.conbin::text FROM pg_constraint k WHERE k.conrelid='{lab.name(c)}'::regclass AND k.conname='ck_{c.name}_n'),
                  'operator',(SELECT json_build_object('oid',o.oid,'regoperator',o.oid::regoperator::text,'procedureOid',o.oprcode::oid,'regprocedure',o.oprcode::text) FROM pg_operator o JOIN pg_namespace n ON n.oid=o.oprnamespace WHERE n.nspname='pg_catalog' AND o.oprname='>=' AND o.oprleft='pg_catalog.int4'::regtype AND o.oprright='pg_catalog.int4'::regtype)
                );""")
                reference=json.loads(raw);assert reference['defaultRaw'] and reference['checkRaw'] and reference['operator']
                (out/(c.name+'-native-component-observation.json')).write_text(json.dumps(reference,indent=2)+'\n')

        source_before=lab.snapshot_exact(src,cases);created=[]
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        backup_before=lab.snapshot_exact(backup)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst),'distinct independent source and actual restored target marker')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n0=h.N;target_before=lab.snapshot_exact(dst,created)
                prior=tuple(lab.declaration(dst,x) for x in created);log=out/(c.name+'.log')
                payload={'source':h.connection(engine,sp,'dbcmp_reader',h.READ),'target':h.connection(engine,tp,'dbcmp_reader',h.READ),'writer':h.connection(engine,tp,OWNER,h.WRITE),'table':c.name}
                if lab.pg:payload.update(restore=h.connection(engine,rp,'dbcmp_reader',h.READ),owner=payload['writer'],nonce=lab.nonce)
                else:payload.update(identityType=c.typ,seed=c.start,increment=c.step,sourceMarker=lab.markers[0],targetMarker=lab.markers[1])
                result=subprocess.run([str(h.DOTNET),str(driver),DRIVERS[engine]],input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=(result.stdout+'\n'+result.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]').replace(lab.nonce,'[redacted]')
                log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                assert result.returncode==0 and count==(8 if lab.pg else 6),'typed native driver failed before complete exact proof count'
                h.check(lab.declaration(src,c)==lab.declaration(dst,c),c.name+' independent native ordered columns and exact declared identity/options match')
                h.check(lab.count(dst,c)==0 and lab.allocator(dst,c)==(str(c.start)+'|false' if lab.pg else 'NULL'),'new target empty, native initial allocator not copied')
                h.check(lab.snapshot_exact(src,cases)==source_before,'source raw catalog, rows and live allocator unchanged')
                h.check(lab.snapshot_exact(backup)==backup_before,'independent restored target and marker unchanged')
                state=lab.snapshot_exact(dst,created)
                h.check(state[0][1:]==target_before[0][1:] and state[1]==target_before[1] and tuple(lab.declaration(dst,x) for x in created)==prior,'target unselected ACL/roles, prior allocators/rows/declarations and witness marker unchanged')
                # Only after empty initial state proof; test target is disposable.
                h.check(lab.omitted(dst,c)==[str(c.start),str(c.default)],'first omitted target values match seed/default')
                created.append(c)
                results.append({'name':c.name,'independentChecks':h.N-n0,'driverLogSha256':sha(log),'driverPassLines':count})
        return results
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact isolated driver Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=tuple(SELECTORS),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--batch-sql',action='store_true',help='Reuse exactly one SQL triple for selected cases; PG always independent per case.');a=p.parse_args()
    if a.batch_sql and a.engine!='SqlServer':p.error('--batch-sql only for SQL Server')
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTORS[a.engine]} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated typed isolated writer selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,a.engine)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    cases=tuple(c for c in (PG_DRIVER_CASES if a.engine=='PostgreSql' else SQL_DRIVER_CASES) if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    out=Path(tempfile.mkdtemp(prefix='f1-variable-table-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:
        if a.batch_sql:results.extend(batch(h,a.engine,cases,root,frozen[1],out))
        else:
            for c in cases:results.extend(batch(h,a.engine,(c,),root,frozen[1],out))
    except Exception as e:
        failure=type(e).__name__;raise
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'engine':a.engine,'driverSha256':frozen[2],'providerSha256':frozen[3],'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,a.engine)==frozen,'failure':failure,'scope':'Native typed driver plus independent catalogue, not public Apply acceptance'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
