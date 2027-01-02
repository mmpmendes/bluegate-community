#!/usr/bin/env python3
"""Actual closed typed native ADD-column driver with independent fixture oracles."""
import argparse
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

from column_family_native_reference import ColumnLab, Column, Case
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_NULLABLE_APPEND_ONLY'
POSITIVES=(Case('bg_additional_append',(
    Column('tail_real','real','-1.25E-30','1.25E30','real'),
    Column('tail_float','float(53)','1.25E-300','-1.25E300','float'),
    Column('tail_money','money','-922337203685477.5808','922337203685477.5807','money'),
    Column('tail_smallmoney','smallmoney','-214748.3648','214748.3647','money'),
    Column('tail_datetime','datetime',"'17530101'","'9999-12-31T23:59:59.997'",'legacy'),
    Column('tail_smalldatetime','smalldatetime',"'19000101'","'2079-06-06T23:59:00'",'legacy'),
    Column('tail_vmax','varchar(max) COLLATE Latin1_General_100_CI_AS_SC',"REPLICATE(CONVERT(varchar(max),'A'),9000)+'Z'","''",'max'),
    Column('tail_nvmax','nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC',"REPLICATE(CONVERT(nvarchar(max),N'漢'),4500)+N'𝄞 '","N''",'max'),
    Column('tail_bmax','varbinary(max)',"CONVERT(varbinary(max),REPLICATE(CONVERT(varchar(max),'X'),9000)+'Y')","0x",'max')
),'identity'),)
POSITIVES=POSITIVES+(Case('bg_additional_append_plain',POSITIVES[0].columns),)
NEGATIVE=('bg_extra_append_middle','bg_extra_append_highwater')
class AdditionalLab(ColumnLab):
    def __init__(self,h):
        super().__init__(h,'SqlServer');self.cases=POSITIVES
    def qname(self,name):
        assert name in {c.name for c in POSITIVES}|set(NEGATIVE);return 'dbo.'+name
    @staticmethod
    def hash_expr(columns):
        assert columns and all(c.isascii() and c.replace('_','').isalnum() for c in columns)
        return " + ".join(f"COALESCE(CONVERT(varchar(20),DATALENGTH([{c}]))+':'+CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),[{c}])),2),'NULL')+';'" for c in columns)
    def all_rows(self,node,name):
        n=self.qname(name);columns=[x.split(':',1)[1] for x in self.ordinal(node,name)]
        expr=self.hash_expr(columns)
        return self.admin(node,"SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',"+expr+"),2) AS witness FROM "+n+" ORDER BY witness;")
    def probe_query(self,case):
        assert case.prefix=='plain'
        expr=self.hash_expr([c.name for c in case.columns])
        return self.batch("SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',"+expr+"),2) AS witness FROM "+self.qname(case.name)+" WHERE id=9191 ORDER BY witness;")

def seed(lab,positives,negative):
    src,dst=lab.names
    for c in positives:
        for node,source in ((src,True),(dst,False)):
            lab.tx(node,lab.create_case(c,source),'COMMIT');lab.insert_old(node,c,source)
        lab.tx(src,lab.witness_insert(c),'COMMIT')
    for name in negative:
        n=lab.qname(name)
        if name==NEGATIVE[0]:
            lab.tx(src,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_real real NULL, sentinel int NULL);'),'COMMIT')
            lab.tx(dst,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, sentinel int NULL);'),'COMMIT')
        else:
            lab.tx(src,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_real real NULL);'),'COMMIT')
            lab.tx(dst,lab.batch(f'CREATE TABLE {n}(id int NOT NULL, retired int NULL); ALTER TABLE {n} DROP COLUMN retired;'),'COMMIT')

def run_batch(h,positives,negative,root,driver,out,results):
    engine="SqlServer"
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=AdditionalLab(h);src,dst=lab.names;before=inventory(h);made=False
    names=tuple(c.name for c in positives)+tuple(negative)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,positives,negative)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.state_columns(backup,names);source=lab.state_columns(src,names)
        def logical_restored(name):
            return lab.catalog(dst,name)==lab.catalog(backup,name) and lab.all_rows(dst,name)==lab.all_rows(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(logical_restored(name) for name in names),'actual independent target restore logical visible order and data; distinct source marker')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            source_conn=h.connection(engine,sp,'dbcmp_reader',h.READ);target_conn=h.connection(engine,tp,'dbcmp_reader',h.READ);owner=h.connection(engine,tp,OWNER,h.WRITE)
            for name in (*negative,*(c.name for c in positives)):
                n0=h.N;case=next((c for c in positives if c.name==name),None);is_negative=case is None
                initial=lab.state_columns(dst,names);unselected=lab.unrelated(dst,name,names)
                params={'source':source_conn,'target':target_conn,'table':name}
                params.update(writer=owner,columns=[c.name for c in case.columns] if case else ['tail_real'],expectRejected=is_negative,sourceMarker=lab.markers[0],targetMarker=lab.markers[1])
                if case:
                    old=lab.old_rows(dst,case);physical=lab.physical(dst,name);ordinal=lab.ordinal(dst,name)
                result=subprocess.run([str(h.DOTNET),str(driver),"--additional-nullable-append-native-lab"],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(name+'-native-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                expected=3 if is_negative else 7
                h.check(result.returncode==0 and count==expected,name+' exact closed typed driver proof count')
                if is_negative:
                    h.check(lab.state_columns(dst,names)==initial,name+' product rejection preserves whole target raw state and data')
                else:
                    ords=lab.ordinal(dst,name);h.check(ords[:len(ordinal)]==ordinal and ords==lab.ordinal(src,name),name+' selected appended ordinals exact')
                    h.check(lab.catalog(dst,name)==lab.catalog(src,name),name+' independent native column attributes and old key/index declarations equal')
                    predicate=' OR '.join(f'{c.name} IS NOT NULL' for c in case.columns)
                    h.check(lab.admin(dst,f'SELECT COUNT(*) FROM {lab.qname(name)} WHERE {predicate};')=='0' and lab.old_rows(dst,case)==old and lab.physical(dst,name)==physical,name+' exact old values, live counter, table/index physical IDs, all new historical values NULL')
                    h.check(lab.unrelated(dst,name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],name+' unrelated native objects, ACL and sentinel unchanged')
                    if case.prefix=='plain':
                        committed=lab.state_columns(dst,names)
                        expected=lab.admin(src,lab.probe_query(case))
                        actual=lab.tx(dst,lab.witness_insert(case)+lab.probe_query(case),'ROLLBACK')
                        h.check(actual==expected and len(actual.splitlines())==2,name+' native finite and >8000 MAX values exact independent full-byte oracle after ADD')
                        h.check(lab.state_columns(dst,names)==committed,name+' independent typed insertion probe rollback preserved committed duplicate data and native graph')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,name+' source and physically independent restored backup exact')
                results.append({'case':name,'expectedRejected':is_negative,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed typed column driver selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    eligible=POSITIVES
    positives=tuple(c for c in eligible if not a.case or c.name in a.case)
    negative=tuple(x for x in NEGATIVE if not a.case or x in a.case)
    assert positives or negative
    assert not a.case or len(positives)+len(negative)==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-append-native-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        run_batch(h,positives,negative,root,frozen[1],out,results)
    finally:
        receipt={'engine':'SqlServer','candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed native typed driver and independent restore only, not Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(positives)+len(negative) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
