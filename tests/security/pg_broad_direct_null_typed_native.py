#!/usr/bin/env python3
"""Closed broad PostgreSQL binary-send direct NULL native driver + disposable oracle."""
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

SELECTOR='BLUEGATE_PG_BROAD_DIRECT_NULL_NATIVE_ONLY'
VARIANTS={
 'uuid':('uuid','uuid_send', "('00000000-0000-0000-0000-000000000000',1,true),('ffffffff-ffff-ffff-ffff-ffffffffffff',NULL,false),('00000000-0000-0000-0000-000000000000',1,true)"),
 'bytea':('bytea','byteasend', "(decode('00ff','hex'),1,true),(decode(repeat('00ff',3000),'hex'),NULL,false),(decode('','hex'),7,NULL)"),
 'numeric':('numeric(8,-2)','numeric_send', "(-1234567800,1,true),('NaN'::numeric,NULL,false),(0,7,NULL)"),
 'numeric_unbounded':('numeric','numeric_send', "('Infinity'::numeric,1,true),('-Infinity'::numeric,NULL,false),('NaN'::numeric,7,NULL)"),
 'date':('date','date_send', "(DATE 'infinity',1,true),(DATE '4713-01-01 BC',NULL,false),(DATE '2027-01-01',7,NULL)"),
 'time':('time(6)','time_send', "(TIME '24:00:00',1,true),(TIME '00:00:00.000001',NULL,false),(TIME '23:59:59.999999',7,NULL)"),
 'stamp':('timestamp(6)','timestamp_send', "(TIMESTAMP 'infinity',1,true),(TIMESTAMP '0001-01-01 BC',NULL,false),(TIMESTAMP '2027-01-01 00:00:00.000001',7,NULL)"),
 'tz':('timestamptz(3)','timestamptz_send', "(TIMESTAMPTZ 'infinity',1,true),(TIMESTAMPTZ '2027-01-01 00:00:00.123+05:00',NULL,false),(TIMESTAMPTZ '2027-01-01 00:00:00.123-04:00',7,NULL)"),
 'varchar':('varchar(12)','varcharsend', "('é ',1,true),('abcdefghijkl',NULL,false),('',7,NULL)"),
}
EXTENSION_VARIANTS={
 'smallint':('smallint','int2send', "(-32768,1,true),(32767,NULL,false),(-32768,1,true)"),
 'char':('char(12)','bpcharsend', "('é ',1,true),('abcdefghijkl',NULL,false),('',7,NULL)"),
 'varchar_unbounded':('varchar','varcharsend', "('é ',1,true),(repeat('Ω',3000),NULL,false),('',7,NULL)"),
 'time_implicit':('time','time_send', VARIANTS['time'][2]),
 'stamp_implicit':('timestamp','timestamp_send', VARIANTS['stamp'][2]),
 'tz_implicit':('timestamptz','timestamptz_send', "(TIMESTAMPTZ 'infinity',1,true),(TIMESTAMPTZ '2027-01-01 00:00:00.123456+05:00',NULL,false),(TIMESTAMPTZ '2027-01-01 00:00:00.123456-04:00',7,NULL)"),
}
def cases(variants):
    return {f'bg_broad_null_{k}_{direction}':(typ,direction=='set',rows,send) for k,(typ,send,rows) in variants.items() for direction in ('set','drop')}
STANDARD_CASES=cases(VARIANTS)
EXTENSION_CASES=cases(EXTENSION_VARIANTS)
CASES={**STANDARD_CASES,**EXTENSION_CASES}
NEG=('bg_broad_direct_incompatible','bg_broad_direct_pk','bg_broad_direct_identity')
NAMES=tuple(CASES)+NEG

class NullLab(ColumnLab):
    def binary_rows(self,node,name):
        send=CASES[name][3];n=self.qname(name)
        return self.admin(node,f"SELECT jsonb_build_array(encode(pg_catalog.{send}(n),'hex'),encode(pg_catalog.int4send(sentinel),'hex'),encode(pg_catalog.boolsend(flag),'hex'))::text FROM {n} ORDER BY 1;")
    def __init__(self,h):super().__init__(h,'PostgreSql')
    def qname(self,name):assert name in NAMES;return self.schema+'.'+name
    def permissions(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.oid,c.relowner,c.relacl,n.nspowner,n.nspacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.oid='{n}'::regclass;
SELECT a.attnum,a.attname,a.attacl FROM pg_attribute a WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;
SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.deptype FROM pg_shdepend d WHERE d.classid='pg_class'::regclass AND d.objid='{n}'::regclass ORDER BY d.objsubid,d.refobjid,d.deptype;""")
    def raw_affected(self,node,name,normalize):
        n=self.qname(name);projection="CASE WHEN a.attname='n' THEN to_jsonb(a)-'attnotnull' ELSE to_jsonb(a) END" if normalize else "to_jsonb(a)"
        return self.admin(node,f"""SELECT to_jsonb(c)::text FROM pg_class c WHERE c.oid='{n}'::regclass OR c.oid=(SELECT reltoastrelid FROM pg_class WHERE oid='{n}'::regclass) ORDER BY c.oid;
SELECT ({projection})::text FROM pg_attribute a WHERE a.attrelid='{n}'::regclass ORDER BY a.attnum;
SELECT to_jsonb(d)::text FROM pg_depend d WHERE (d.classid='pg_class'::regclass AND d.objid='{n}'::regclass) OR (d.refclassid='pg_class'::regclass AND d.refobjid='{n}'::regclass) ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype;""")
    def sibling_revisions(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"SELECT attname,xmin::text,ctid::text FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0 AND attname<>'n' ORDER BY attnum;")
    def selected_native(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"SELECT attnotnull,attoptions::text,xmin::text,ctid::text FROM pg_attribute WHERE attrelid='{n}'::regclass AND attname='n';")

def seed(lab,only):
    src,dst=lab.names
    # Each case uses a fresh isolated pair/restore. Negatives always present.
    typ,tighten,rows,send=CASES[only];n=lab.qname(only)
    for node,source in ((src,True),(dst,False)):
        required=tighten if source else not tighten
        lab.tx(node,f"CREATE TABLE {n}(n {typ} {'NOT NULL' if required else 'NULL'}, sentinel integer NULL, flag boolean NULL); INSERT INTO {n} VALUES {rows}; GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(sentinel) ON {n} TO dbcmp_reader;",'COMMIT')
        if source:lab.tx(node,f"UPDATE {n} SET sentinel=777 WHERE sentinel IS NOT NULL;",'COMMIT')
    for label in NEG:
        name=lab.qname(label)
        if label==NEG[0]:
            lab.tx(src,f"CREATE TABLE {name}(n integer NOT NULL, sentinel integer NULL, flag boolean NULL); INSERT INTO {name} VALUES (1,NULL,true);",'COMMIT')
            lab.tx(dst,f"CREATE TABLE {name}(n integer NULL, sentinel integer NULL, flag boolean NULL); INSERT INTO {name} VALUES (NULL,NULL,true);",'COMMIT')
        else:
            lab.tx(src,f"CREATE TABLE {name}(n integer NULL, sentinel integer NULL, flag boolean NULL);",'COMMIT')
            shape='integer PRIMARY KEY' if label==NEG[1] else 'integer GENERATED ALWAYS AS IDENTITY'
            lab.tx(dst,f"CREATE TABLE {name}(n {shape}, sentinel integer NULL, flag boolean NULL);",'COMMIT')

def one(h,name,root,driver,out):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=NullLab(h);src,dst=lab.names;before=inventory(h);made=False;n0=h.N;names=(name,*NEG)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,name)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        def state(node):return (lab.state_columns(node,names),tuple(lab.raw_affected(node,n,False) for n in names),tuple(lab.permissions(node,n) for n in names))
        source=state(src);restored=state(backup)
        h.check(lab.marker(src)!=lab.marker(dst) and lab.marker(dst)==lab.marker(backup) and
            all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
            'actual independent restored target logical schema and values, distinct physical cluster')
        old=lab.binary_rows(dst,name);raw=lab.raw_affected(dst,name,True);acl=lab.permissions(dst,name);physical=lab.physical(dst,name);native=lab.selected_native(dst,name);siblings=lab.sibling_revisions(dst,name)
        negatives=tuple((n,lab.raw_affected(dst,n,False),lab.all_rows(dst,n),lab.permissions(dst,n)) for n in NEG)
        unselected=lab.unrelated(dst,name,names);security=lab.security(dst);marker=lab.marker(dst)
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(driver),'--broad-direct-null-native-lab'],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=390)
            safe=result.stdout+'\n'+result.stderr
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log=out/(name+'-direct-null-native.log');log.write_text(safe);print(safe,flush=True)
            passed=sum(x.startswith('PASS ') for x in safe.splitlines())
            h.check(result.returncode==0 and passed==10,name+' exact closed direct-null native driver ten PASS lines')
        new=lab.selected_native(dst,name);tighten=CASES[name][1]
        old_native,new_native=native.split('|'),new.split('|')
        h.check(len(old_native)==len(new_native)==4 and old_native[0]==('f' if tighten else 't') and new_native[0]==('t' if tighten else 'f') and old_native[1]==new_native[1] and old_native[2]!=new_native[2] and old_native[3]!=new_native[3],
            'actual attnotnull changed only in requested direction; stable attoptions and revised native xmin/ctid')
        h.check(lab.sibling_revisions(dst,name)==siblings,'all sibling actual tuple revisions unchanged')
        h.check(lab.catalog(src,name)==lab.catalog(dst,name) and lab.binary_rows(dst,name)==old and lab.raw_affected(dst,name,True)==raw and
            lab.permissions(dst,name)==acl and lab.physical(dst,name)==physical,'exact complete old values, physical heap, other raw metadata and legitimate ACLs preserved')
        h.check(tuple((n,lab.raw_affected(dst,n,False),lab.all_rows(dst,n),lab.permissions(dst,n)) for n in NEG)==negatives and
            lab.unrelated(dst,name,names)==unselected and lab.security(dst)==security and lab.marker(dst)==marker,
            'incompatible/PK/identity negatives, unrelated native objects and ACL unchanged')
        # Separate native semantics oracle after product result. No new row persists.
        q=f"INSERT INTO {lab.qname(name)}(n,sentinel,flag) VALUES (NULL,88,true);"
        if tighten:lab.reject(dst,q,OWNER,'null value')
        else:lab.tx(dst,q,'ROLLBACK')
        h.check(lab.binary_rows(dst,name)==old,'native NULL insertion semantics and independent rollback verified')
        h.check(state(src)==source and state(backup)==restored,'source and independent restored target raw metadata/data unchanged')
        return {'case':name,'checks':h.N-n0,'driverPassLines':passed,'driverLogSha256':sha(log)}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',required=True,choices=tuple(CASES));a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed broad direct NULL selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    assert len(set(a.case))==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-direct-null-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for c in a.case:results.append(one(h,c,root,frozen[1],out))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
            'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
            'scope':'Closed native direct nullability driver with independent native oracle, not Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(a.case) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
