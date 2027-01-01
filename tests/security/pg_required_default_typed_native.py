#!/usr/bin/env python3
"""Closed required DEFAULT signed/zero int4 typed native driver + independent oracle.
No gate modification, no generic SQL path, no external endpoints.
"""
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
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_PG_REQUIRED_DEFAULT_NATIVE_ONLY'
DRIVER='--required-default-native-lab'
TABLE='bg_col_required_int4'
FUTURE='bg_col_future_default'
NAMES=(TABLE,FUTURE)

class RequiredLab(ColumnLab):
    def __init__(self,h):super().__init__(h,'PostgreSql')
    def qname(self,name):
        assert name in NAMES
        return self.schema+'.'+name
    def history(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT jsonb_build_object('ordinal',a.attnum,'name',a.attname,'notnull',a.attnotnull,
 'default',pg_get_expr(d.adbin,d.adrelid,true),'rawDefault',d.adbin::text,'hasMissing',a.atthasmissing,'missing',a.attmissingval::text)::text
 FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
 WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;""")
    def raw_history(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT to_jsonb(a)::text FROM pg_attribute a WHERE a.attrelid='{n}'::regclass AND a.attnum BETWEEN 1 AND 2 ORDER BY a.attnum;
SELECT to_jsonb(d)::text FROM pg_attrdef d WHERE d.adrelid='{n}'::regclass AND d.adnum<=2 ORDER BY d.adnum;""")
    def prior_rows(self,node):
        return self.admin(node,f"SELECT jsonb_build_array(a,b)::text FROM {self.qname(TABLE)} ORDER BY jsonb_build_array(a,b)::text;")
    def native_history(self,node,name):return [json.loads(x) for x in self.history(node,name).splitlines()]

def seed(lab):
    src,dst=lab.names;n=lab.qname(TABLE);future=lab.qname(FUTURE)
    lab.tx(src,f"CREATE TABLE {n}(a integer NULL,b integer NOT NULL DEFAULT 9,tail_zero integer NOT NULL DEFAULT 0,tail_neg integer NOT NULL DEFAULT '-7'::integer,tail_min integer NOT NULL DEFAULT '-2147483648'::integer); INSERT INTO {n}(a,b,tail_zero,tail_neg,tail_min) VALUES (77,9,5,6,7),(NULL,10,5,6,7);",'COMMIT')
    lab.tx(dst,f"CREATE TABLE {n}(a integer NULL); INSERT INTO {n}(a) VALUES (1),(1),(NULL),(-5); ALTER TABLE {n} ADD COLUMN b integer DEFAULT 8 NOT NULL; ALTER TABLE {n} ALTER COLUMN b SET DEFAULT 9; INSERT INTO {n}(a,b) VALUES (17,42);",'COMMIT')
    # Independent native SET DEFAULT future-only semantic reference, not a
    # product route. First observe historical missing value 8; then change
    # future default to 9 and verify old values have not been rewritten.
    for node in lab.names:
        lab.tx(node,f"CREATE TABLE {future}(a integer); INSERT INTO {future} VALUES (1),(1),(NULL); ALTER TABLE {future} ADD COLUMN b integer DEFAULT 8 NOT NULL;",'COMMIT')
        old=lab.all_rows(node,FUTURE);history=lab.native_history(node,FUTURE)
        lab.h.check(history[-1]['hasMissing'] and history[-1]['missing']=='{8}' and history[-1]['default']=='8','native original ADD DEFAULT historical value 8')
        lab.tx(node,f"ALTER TABLE {future} ALTER COLUMN b SET DEFAULT 9;",'COMMIT')
        now=lab.native_history(node,FUTURE)
        lab.h.check(now[-1]['hasMissing'] and now[-1]['missing']=='{8}' and now[-1]['default']=='9' and old==lab.all_rows(node,FUTURE),
            'native SET DEFAULT future-only preserves existing values and missing history')
        first=lab.tx(node,f"INSERT INTO {future}(a) VALUES (99) RETURNING b;",'ROLLBACK')
        lab.h.check(first.strip()=='9' and old==lab.all_rows(node,FUTURE),'native future omission uses 9; rolled-back witness does not alter prior rows')

def run(h,root,driver,out):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=RequiredLab(h);src,dst=lab.names;before=inventory(h);made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab)
        target_history=lab.native_history(dst,TABLE);h.check(target_history[1]['missing']=='{8}' and target_history[1]['default']=='9','actual target prefix historical value distinct from future default')
        source=(lab.state_columns(src,NAMES),lab.history(src,TABLE),lab.history(src,FUTURE))
        restored_node,db,_=lab.backup(dst);assert db=='dbcmp' and restored_node not in (src,dst)
        restored=(lab.state_columns(restored_node,NAMES),lab.history(restored_node,TABLE),lab.history(restored_node,FUTURE))
        # pg_dump may materialise fast-default values, so physical missing
        # history is not cross-cluster equated. Each own before-image preserved.
        h.check(lab.marker(src)!=lab.marker(dst) and lab.marker(dst)==lab.marker(restored_node) and
            all(lab.catalog(dst,n)==lab.catalog(restored_node,n) and lab.all_rows(dst,n)==lab.all_rows(restored_node,n) for n in NAMES),
            'actual independent restored target logical catalog and rows; own native history recorded separately')
        old_rows=lab.prior_rows(dst);raw_prefix=lab.raw_history(dst,TABLE);physical=lab.physical(dst,TABLE)
        prior=(lab.unrelated(dst,TABLE,NAMES),lab.history(dst,FUTURE),lab.security(dst),lab.marker(dst))
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,restored_node));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':TABLE}
            result=subprocess.run([str(h.DOTNET),str(driver),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=390)
            safe=result.stdout+'\n'+result.stderr
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log=out/'required-default-native-driver.log';log.write_text(safe);print(safe,flush=True)
            passed=sum(x.startswith('PASS ') for x in safe.splitlines())
            h.check(result.returncode==0 and passed==11,'closed actual typed required default driver eleven expected PASS lines')
        new_history=lab.native_history(dst,TABLE)
        h.check(new_history[:2]==target_history and lab.raw_history(dst,TABLE)==raw_prefix and lab.physical(dst,TABLE)==physical,
            'native prefix missing history, physical raw identities and heap file exactly preserved')
        h.check(lab.catalog(src,TABLE)==lab.catalog(dst,TABLE) and lab.ordinal(dst,TABLE)==['1:a','2:b','3:tail_zero','4:tail_neg','5:tail_min'],
            'actual native logical attributes/defaults and ordinal suffix exact')
        expected=[('tail_zero','{0}','0'),('tail_neg','{-7}',"'-7'::integer"),('tail_min','{-2147483648}',"'-2147483648'::integer")]
        h.check([(c['name'],c['missing'],c['default']) for c in new_history[2:] if c['hasMissing'] and c['notnull']]==expected,
            'native fast-default historical missing values independently observed')
        n=lab.qname(TABLE)
        h.check(lab.prior_rows(dst)==old_rows and lab.admin(dst,f"SELECT count(*) FROM {n} WHERE tail_zero IS DISTINCT FROM 0 OR tail_neg IS DISTINCT FROM -7 OR tail_min IS DISTINCT FROM '-2147483648'::integer;")=='0',
            'complete old tuple multiplicity and every historical appended signed/zero value exact')
        future=lab.tx(dst,f"INSERT INTO {n}(a) VALUES (99) RETURNING b,tail_zero,tail_neg,tail_min;",'ROLLBACK')
        h.check(future.strip()=='9|0|-7|-2147483648' and lab.prior_rows(dst)==old_rows,
            'future omitted defaults independently witnessed in rolled-back transaction')
        h.check((lab.unrelated(dst,TABLE,NAMES),lab.history(dst,FUTURE),lab.security(dst),lab.marker(dst))==prior,
            'unrelated raw objects, future-only reference, ACL and marker unchanged')
        h.check((lab.state_columns(src,NAMES),lab.history(src,TABLE),lab.history(src,FUTURE))==source and
            (lab.state_columns(restored_node,NAMES),lab.history(restored_node,TABLE),lab.history(restored_node,FUTURE))==restored,
            'source and independent restored baseline unchanged including own missing-history metadata')
        return {'case':TABLE,'driverPassLines':passed,'checks':h.N,'driverLogSha256':sha(log)}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed required DEFAULT native selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-required-default-evidence.',dir=root.parent));print('Evidence:',out,flush=True);result=None
    try:result=run(h,root,frozen[1],out)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
            'result':result,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
            'scope':'Actual closed typed qualification with independent native reference; no normal Web gate'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert result is not None and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
