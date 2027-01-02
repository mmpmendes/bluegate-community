#!/usr/bin/env python3
"""Closed broad native PostgreSQL NULL fill typed binary qualification."""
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

SELECTOR='BLUEGATE_PG_BROAD_NULL_FILL_ONLY'
CASES={
 'bg_broad_fill_bool':('boolean','boolsend','false','true'),
 'bg_broad_fill_uuid':('uuid','uuid_send',"'00000000-0000-0000-0000-000000000000'::uuid","'00112233-4455-6677-8899-aabbccddeeff'::uuid"),
 'bg_broad_fill_text':('text','textsend',"'historical'::text","'é '' value '::text"),
 'bg_broad_fill_bytes':('bytea','byteasend',r"'\x0001'::bytea",r"'\xff00ff'::bytea"),
 'bg_broad_fill_numeric':('numeric','numeric_send','8::numeric','12.3400::numeric'),
 'bg_broad_fill_date':('date','date_send',"DATE '2000-01-01'","DATE '2000-02-29'"),
 'bg_broad_fill_time':('time','time_send',"TIME '00:00:00'","TIME '00:00:01.234567'"),
 'bg_broad_fill_stamp':('timestamp','timestamp_send',"TIMESTAMP '2000-01-01 00:00:00'","TIMESTAMP '1999-12-31 23:59:59.999999'"),
 'bg_broad_fill_tz':('timestamptz','timestamptz_send',"TIMESTAMPTZ '2000-01-01 00:00:00+00'","TIMESTAMPTZ '2000-01-01 00:00:00.001000+00'")}
STANDARD_CASES=CASES.copy()
EXTENSION_CASES={
 'bg_broad_fill_smallint':('smallint','int2send',"'-32768'::smallint","'32767'::smallint"),
 'bg_broad_fill_bigint':('bigint','int8send',"'-9223372036854775808'::bigint","'9223372036854775807'::bigint"),
 'bg_broad_fill_char':('character(4)','bpcharsend',"'a   '::character(4)","'é   '::character(4)"),
 'bg_broad_fill_varchar_bounded':('character varying(12)','varcharsend',"'old '::character varying(12)","'Å''漢  '::character varying(12)"),
 'bg_broad_fill_varchar_unbounded':('character varying','varcharsend',"'old tail '::character varying","'Ω尾 '::character varying")}
EXTENSION_WIRE={name:pair for name,pair in zip(EXTENSION_CASES,(
 ('8000','7fff'),('8000000000000000','7fffffffffffffff'),('61202020','c3a9202020'),('6f6c6420','c38527e6bca22020'),('6f6c64207461696c20','cea9e5b0be20')))}
CASES={**STANDARD_CASES,**EXTENSION_CASES}
NEG=('bg_broad_fill_no_default','bg_broad_fill_zero_nulls','bg_broad_fill_mismatch')
NAMES=tuple(CASES)+NEG


class FillLab(ColumnLab):
    def __init__(self,h):super().__init__(h,'PostgreSql')
    def qname(self,name):assert name in NAMES;return self.schema+'.'+name
    def permissions(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.oid,c.relowner,c.relacl,n.nspowner,n.nspacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.oid='{n}'::regclass;
SELECT a.attnum,a.attname,a.attacl FROM pg_attribute a WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;
SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.deptype FROM pg_shdepend d WHERE d.classid='pg_class'::regclass AND d.objid='{n}'::regclass ORDER BY d.objsubid,d.refobjid,d.deptype;""")
    def raw_metadata(self,node,name,normalized=False):
        n=self.qname(name);att="CASE WHEN a.attname='n' THEN to_jsonb(a)-ARRAY['attnotnull'] ELSE to_jsonb(a) END" if normalized else "to_jsonb(a)"
        return self.admin(node,f"""SELECT ({att})::text FROM pg_attribute a WHERE a.attrelid='{n}'::regclass ORDER BY a.attnum;
SELECT to_jsonb(d)::text FROM pg_attrdef d WHERE d.adrelid='{n}'::regclass ORDER BY d.adnum;
SELECT to_jsonb(d)::text FROM pg_depend d WHERE (d.classid='pg_class'::regclass AND d.objid='{n}'::regclass) OR (d.refclassid='pg_class'::regclass AND d.refobjid='{n}'::regclass) ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype;""")
    def sibling_revisions(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"SELECT attname,xmin::text,ctid::text FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0 AND attname<>'n' ORDER BY attnum;")
    def selected_collation(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"SELECT a.atttypmod,a.attcollation::bigint,COALESCE(c.collname,''),COALESCE(c.collprovider::text,'') FROM pg_attribute a LEFT JOIN pg_collation c ON c.oid=a.attcollation WHERE a.attrelid='{n}'::regclass AND a.attname='n';")
    def history(self,node,name):
        n=self.qname(name)
        return json.loads(self.admin(node,f"""SELECT jsonb_build_object('notnull',a.attnotnull,'version',a.attoptions,'attrXmin',a.xmin::text,'attrCtid',a.ctid::text,'defXmin',d.xmin::text,'defCtid',d.ctid::text,'missing',a.attmissingval::text,'missingWire',CASE WHEN a.attmissingval IS NOT NULL THEN encode(pg_catalog.array_send(a.attmissingval),'hex') END,'hasMissing',a.atthasmissing,
 'defaultOid',d.oid,'default',pg_get_expr(d.adbin,d.adrelid,true),'rawDefault',d.adbin::text)::text
 FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum WHERE a.attrelid='{n}'::regclass AND a.attname='n';"""))
    def rows(self,node,name):
        send=CASES[name][1];n=self.qname(name)
        return [json.loads(line) for line in self.admin(node,f"SELECT jsonb_build_array(encode(pg_catalog.int4send(a),'hex'),encode(pg_catalog.int4send(b),'hex'),encode(pg_catalog.{send}(n),'hex'))::text FROM {n} ORDER BY 1;").splitlines()]
    def wire(self,node,name,expression):
        send=CASES[name][1]
        return self.admin(node,f"SELECT encode(pg_catalog.{send}({expression}),'hex');")

from pg_fill_native_attribute_revision import exact_fill_attribute_revision

def extension_oracle(lab,node,name,history,old,current,bounded=False):
    if name not in EXTENSION_CASES:return True
    expected_mod={'bg_broad_fill_char':'8|100|default|d','bg_broad_fill_varchar_bounded':'16|100|default|d','bg_broad_fill_varchar_unbounded':'-1|100|default|d'}.get(name,'-1|0||')
    exact=history['rawDefault'].startswith('{CONST ') and history['rawDefault'].count('{')==1
    if bounded and name in ('bg_broad_fill_char','bg_broad_fill_varchar_bounded'):
        from pg_broad_default_extension_native import exact_bounded_character_tree
        oid,mod=(1042,8) if name=='bg_broad_fill_char' else (1043,16)
        exact=exact_bounded_character_tree(history['rawDefault'],oid,mod,current)
    return ((old,current)==EXTENSION_WIRE[name] and lab.selected_collation(node,name)==expected_mod and exact)

def canonical(rows):return sorted(json.dumps(r,sort_keys=True,separators=(',',':')) for r in rows)

def seed(lab,case):
    src,dst=lab.names;n=lab.qname(case);typ,send,historical,current=CASES[case]
    lab.tx(src,f"CREATE TABLE {n}(a integer NULL,b integer NULL,n {typ} DEFAULT {current} NOT NULL); INSERT INTO {n}(a,b) VALUES (99,NULL),(NULL,21); GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(b) ON {n} TO dbcmp_reader;",'COMMIT')
    lab.tx(dst,f"CREATE TABLE {n}(a integer NULL,b integer NULL); INSERT INTO {n} VALUES (1,2),(1,2),(NULL,-3); ALTER TABLE {n} ADD COLUMN n {typ} DEFAULT {historical}; ALTER TABLE {n} ALTER COLUMN n SET DEFAULT {current}; INSERT INTO {n}(a,b,n) VALUES (7,NULL,NULL),(NULL,4,NULL); GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(b) ON {n} TO dbcmp_reader;",'COMMIT')
    for case in NEG:
        t=lab.qname(case)
        for node,source in ((src,True),(dst,False)):
            default='' if case==NEG[0] else (' DEFAULT true' if case!=NEG[2] or source else ' DEFAULT false')
            nullability=' NOT NULL' if source else ''
            datum='true' if source or case==NEG[1] else 'NULL'
            lab.tx(node,f"CREATE TABLE {t}(a integer NULL,b integer NULL,n boolean{default}{nullability}); INSERT INTO {t} VALUES (1,2,{datum});",'COMMIT')

def one(h,case,root,driver,out,bounded=False):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FillLab(h);src,dst=lab.names;before=inventory(h);made=False;n0=h.N;names=(case,*NEG)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        seed(lab,case)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        def state(node):return lab.state_columns(node,names),tuple(lab.raw_metadata(node,t) for t in names),tuple(lab.permissions(node,t) for t in names)
        source=state(src);restored=state(backup)
        h.check(lab.marker(src)!=lab.marker(dst) and lab.marker(dst)==lab.marker(backup) and
            all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
            'actual independent restored logical shape and rows; own physical missing history may differ')
        old=lab.rows(dst,case);history=lab.history(dst,case);raw=lab.raw_metadata(dst,case,True);acl=lab.permissions(dst,case);physical=lab.physical(dst,case)
        current=lab.wire(dst,case,CASES[case][3]);historical=lab.wire(dst,case,CASES[case][2])
        assert current!=historical and history['missingWire'] is not None
        missing=bytes.fromhex(history['missingWire']);assert len(missing)>=24 and missing[24:].hex()==historical
        if case in EXTENSION_CASES:
            ast=out/(case+'-default-ast.json');ast.write_text(json.dumps(history,indent=2,default=str)+'\n')
            if bounded:
                from pg_broad_default_extension_native import pinned_coercion_catalog,exact_coercion_catalog
                catalogs=[pinned_coercion_catalog(lab,node) for node in (src,dst,backup)]
                (out/(case+'-coercion-identities.json')).write_text(json.dumps(catalogs,indent=2)+'\n')
                h.check(all(exact_coercion_catalog(c) for c in catalogs) and catalogs[0]==catalogs[1]==catalogs[2],'exact native self-cast function identity on three independent endpoints')
            h.check(extension_oracle(lab,dst,case,history,historical,current,bounded),'exact native default tree, fixed-width padding, typmod/collation and signed integer/current history bytes')
            oid={'int2send':21,'int8send':20,'bpcharsend':1042,'varcharsend':1043}[CASES[case][1]]
            h.check([int.from_bytes(missing[i:i+4],'big',signed=True) for i in range(0,24,4)]==[1,0,oid,1,1,len(missing)-24] and
                all(r[2]==historical for r in old if r[2] is not None),'exact native missing array shape and all old non-NULL binary cells')
            siblings=lab.sibling_revisions(dst,case);source_binary=lab.rows(src,case);restore_binary=lab.rows(backup,case)
            h.check(all(r[2]==current for r in source_binary) and canonical(restore_binary)==canonical(old),'independent source/actual restore complete binary vectors')
        expected=[r[:2]+[current] if r[2] is None else r for r in old]
        h.check(sum(r[2] is None for r in old)==2 and len(old)==5 and history['hasMissing'],
            'independent binary NULL count and distinct historical missing/current DEFAULT')
        negatives=tuple((n,lab.raw_metadata(dst,n),lab.all_rows(dst,n),lab.permissions(dst,n)) for n in NEG)
        unrelated=lab.unrelated(dst,case,names);security=lab.security(dst);marker=lab.marker(dst)
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':case}
            result=subprocess.run([str(h.DOTNET),str(driver),'--broad-null-fill-native-lab'],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=390,env={**os.environ,'BLUEGATE_PG_BOUNDED_CHAR_DEFAULT_NATIVE_PROOF':'1' if bounded else '0'})
            safe=result.stdout+'\n'+result.stderr
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log=out/(case+'-fill-native.log');log.write_text(safe);print(safe,flush=True)
            passed=sum(x.startswith('PASS ') for x in safe.splitlines())
            h.check(result.returncode==0 and passed==12,case+' exact closed native NULL fill driver twelve PASS lines')
        actual=lab.rows(dst,case);now=lab.history(dst,case)
        h.check(canonical(actual)==canonical(expected) and all(r[2] is not None for r in actual),'exact complete historical row effect, old non-NULLs/other cells/duplicates preserved')
        h.check(exact_fill_attribute_revision(history,now),
            'exact native default OID/tree/generation, stable attoptions and old missing history retained; attnotnull and actual xmin/ctid revised')
        if case in EXTENSION_CASES:
            h.check(lab.sibling_revisions(dst,case)==siblings and extension_oracle(lab,dst,case,now,historical,current,bounded) and
                lab.rows(src,case)==source_binary and lab.rows(backup,case)==restore_binary,'exact sibling revisions, declared collation and independent source/restore binary evidence unchanged')
        h.check(lab.catalog(src,case)==lab.catalog(dst,case) and lab.raw_metadata(dst,case,True)==raw and
            lab.permissions(dst,case)==acl and lab.physical(dst,case)==physical,'logical compare and raw affected metadata/ACL/heap exactly preserved')
        h.check(tuple((n,lab.raw_metadata(dst,n),lab.all_rows(dst,n),lab.permissions(dst,n)) for n in NEG)==negatives and
            lab.unrelated(dst,case,names)==unrelated and lab.security(dst)==security and lab.marker(dst)==marker,'unselected negative cases, security and marker unchanged')
        n=lab.qname(case)
        lab.reject(dst,f'INSERT INTO {n}(a,b,n) VALUES (99,98,NULL);',OWNER,'null value')
        got=lab.tx(dst,f"INSERT INTO {n}(a,b) VALUES (99,98) RETURNING encode(pg_catalog.{CASES[case][1]}(n),'hex');",'ROLLBACK')
        h.check(got.strip()==current and canonical(lab.rows(dst,case))==canonical(expected),'future omission uses existing default and explicit NULL rejected; rolled-back witness leaves rows exact')
        h.check(state(src)==source and state(backup)==restored,'source and physically independent restored original raw history/data unchanged')
        return {'case':case,'checks':h.N-n0,'driverPassLines':passed,'driverLogSha256':sha(log)}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',required=True,choices=tuple(CASES));p.add_argument('--bounded-coercion-proof',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed native NULL fill selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    assert len(set(a.case))==len(a.case)
    if a.bounded_coercion_proof and not set(a.case).issubset({"bg_broad_fill_char","bg_broad_fill_varchar_bounded"}):raise SystemExit("Bounded coercion proof requires the exact two bounded character fill cases only")
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-fill-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for c in a.case:results.append(one(h,c,root,frozen[1],out,a.bounded_coercion_proof))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
            'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
            'mode':'bounded-coercion-native-proof' if a.bounded_coercion_proof else 'singleton-only-proof','scope':'Closed native NULL fill and independent logical/physical reference only, not Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(a.case) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
