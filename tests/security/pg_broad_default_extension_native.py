#!/usr/bin/env python3
"""Independent PG broad ADD DEFAULT extension: int2/int8/padded char/varchar."""
import argparse
from contextlib import ExitStack
import json,os,secrets,shutil,subprocess,tempfile
from pathlib import Path
import pg_broad_default_typed_native as P
from pg_broad_append_typed_native import ordinary_toast,no_toast,stable_main
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

# Same existing separately closed native driver; default legacy cohort unchanged.
SELECTOR=P.SELECTOR
CASES=('bg_col_default_ext_required','bg_col_default_ext_nullable')
FIELDS=(P.Field('small_value','smallint',"'32767'::smallint",'int2send'),
        P.Field('big_value','bigint',"'9223372036854775807'::bigint",'int8send'),
        P.Field('fixed_value','character(4)',"'é   '::character(4)",'bpcharsend'),
        P.Field('bounded_value','character varying(12)',"'Å''漢  '::character varying(12)",'varcharsend'),
        P.Field('unbounded_value','character varying',"'Ω尾 '::character varying",'varcharsend'))
HISTORICAL=("'-32768'::smallint","'-9223372036854775808'::bigint","'a   '::character(4)","'old '::character varying(12)","'old tail '::character varying")
CURRENT_WIRE=('V7fff','V7fffffffffffffff','Vc3a9202020','Vc38527e6bca22020','Vcea9e5b0be20')
OLD_WIRE=('V8000','V8000000000000000','V61202020','V6f6c6420','V6f6c64207461696c20')


def missing_payload(column,expected):
    raw=bytes.fromhex(column['missingBytes'] or '')
    return column['missing'] and len(raw)>=24 and [int.from_bytes(raw[i:i+4],'big',signed=True) for i in range(0,24,4)]==[1,0,int(column['raw']['atttypid']),1,1,len(raw)-24] and 'V'+raw[24:].hex()==expected

class Lab(P.BroadDefaultLab):
    def qname(self,name):assert name in CASES;return self.schema+'.'+name
    def fields(self,name):return FIELDS
    def seed(self,name):
        n=self.qname(name);src,dst=self.names;required=name==CASES[0]
        for node,source in ((src,True),(dst,False)):
            self.tx(node,f'CREATE TABLE {n}(id integer NOT NULL,old_value integer NULL);','COMMIT')
            self.tx(node,f'INSERT INTO {n} VALUES '+('(501,77),(501,77),(502,NULL);' if source else '(1,7),(1,7),(2,NULL);'),'COMMIT')
            if source:
                for f,old in zip(FIELDS,HISTORICAL):
                    self.tx(node,f'ALTER TABLE {n} ADD COLUMN {f.name} {f.typ} DEFAULT {old} '+('NOT NULL;' if required else 'NULL;'),'COMMIT')
                    self.tx(node,f'ALTER TABLE {n} ALTER COLUMN {f.name} SET DEFAULT {f.literal};','COMMIT')
    def revisions(self,node,name):
        n=self.qname(name)
        return tuple(self.admin(node,f"""SELECT a.attnum,a.attname,a.xmin::text,a.ctid::text,d.oid,d.xmin::text,d.ctid::text FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;""").splitlines())
    def permissions(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.relowner,c.relacl,n.nspowner,n.nspacl FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.oid='{n}'::regclass;
SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.deptype FROM pg_shdepend d WHERE d.classid='pg_class'::regclass AND d.objid='{n}'::regclass ORDER BY d.objsubid,d.refobjid,d.deptype;""")
    def collation(self,node,name):
        n=self.qname(name)
        return tuple(self.admin(node,f"""SELECT a.attname,a.atttypmod,a.attcollation::bigint,COALESCE(c.collname,''),COALESCE(c.collprovider::text,'') FROM pg_attribute a LEFT JOIN pg_collation c ON c.oid=a.attcollation WHERE a.attrelid='{n}'::regclass AND a.attnum>2 ORDER BY a.attnum;""").splitlines())
    def complete(self,node,name):return self.metadata(node,name)+(self.revisions(node,name),self.permissions(node,name),self.collation(node,name))


def check_initial(h,lab,name,source,initial,restore):
    src,dst=lab.names;expected=tuple(lab.literal(src,f) for f in FIELDS)
    h.check(expected==CURRENT_WIRE,'exact independent typed integer limits, UTF-8 padded character and bounded/unbounded varchar native byte oracle')
    asts=source[1][2:]
    h.check(len(asts)==5 and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 for c in asts),'actual native singleton CONST for every selected declaration (no expression/cast bypass)')
    h.check(all(missing_payload(c,v) for c,v in zip(asts,OLD_WIRE)) and all(not missing_payload(c,v) for c,v in zip(asts,CURRENT_WIRE)),'source old native missing array differs from current singleton default for each member')
    h.check(len(source[3])==3 and all(tuple(r.split(':')[2:])==OLD_WIRE for r in source[3]) and len(initial[3])==3 and len(set(initial[3]))==2,'source historical old values and complete duplicate destination old rows independently observed')
    h.check(source[6]==('small_value|-1|0||','big_value|-1|0||','fixed_value|8|100|default|d','bounded_value|16|100|default|d','unbounded_value|-1|100|default|d') and not initial[6] and not restore[6],'exact native typmods and default collation for selected characters, no collation for integers')
    h.check(ordinary_toast(source[2]) and no_toast(initial[2]) and no_toast(restore[2]),'exact existing source TOAST, target and restored original no TOAST')
    return expected


def check_after(h,lab,name,source,initial,after,backup,restore,expected):
    src,dst=lab.names;h.check(lab.case_logical(dst,name)==lab.case_logical(src,name) and [c['ordinal'] for c in after[1]]==list(range(1,8)),'exact all five native declarations/physical ordinals and requiredness')
    h.check(after[1][:2]==initial[1] and after[4][:2]==initial[4] and after[5]==initial[5] and stable_main(initial[2],after[2]) and ordinary_toast(after[2]),'old raw attributes, actual revisions and ACLs unchanged; same main relation/heap and exact owned new TOAST')
    h.check(after[3]==tuple(sorted(r+':'+':'.join(expected) for r in initial[3])),'exact every original duplicate/NULL/other binary cell plus five reviewed current historical defaults')
    tail=after[1][2:]
    h.check(all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 and missing_payload(c,v) for c,v in zip(tail,expected)) and after[6]==source[6],'actual current singleton raw trees, each native missing array exact, fixed padding and collations preserved')
    h.check(tuple(lab.omitted_rollback(dst,name))==expected and lab.complete(dst,name)==after,'future omission exact typed current bytes and rollback preserves state')
    if name==CASES[0]:lab.reject(dst,f'INSERT INTO {lab.qname(name)}(id,fixed_value) VALUES(9192,NULL);',OWNER,'null value')
    else:
        got=lab.tx(dst,f"INSERT INTO {lab.qname(name)}(id,fixed_value) VALUES(9192,NULL); SELECT CASE WHEN fixed_value IS NULL THEN 'N' ELSE 'V' END FROM {lab.qname(name)} WHERE id=9192;",'ROLLBACK')
        h.check('N' in got.splitlines(),'nullable-with-default explicit NULL remains NULL and not padded default')
    h.check(lab.complete(dst,name)==after and lab.complete(src,name)==source and lab.complete(backup,name)==restore,'destination probe rollback, independent source and actual restored metadata/rows/revisions unchanged')
    h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],'unselected security and keep sentinel unchanged')


def run_case(h,root,frozen,out,name):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restore=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restore[3],'actual independent restore of exact old declaration and rows')
        expected=check_initial(h,lab,name,source,initial,restore)
        ast=out/(name+'-source-ast.json');ast.write_text(json.dumps(source[1][2:],indent=2)+'\n')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),P.DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=480)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        h.check(result.returncode==0 and count==P.EXPECTED_PASSES,'exact independent typed native extension driver count')
        check_after(h,lab,name,source,initial,lab.complete(dst,name),backup,restore,expected)
        return {'case':name,'checks':h.N-n0,'driverPassLines':count,'driverLogSha256':sha(log),'sourceAstSha256':sha(ast)}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')


def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=CASES);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed broad DEFAULT extension selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql');cases=tuple(a.case or CASES);assert len(set(cases))==len(cases)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-default-extension.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for n in cases:results.append(run_case(h,root,frozen,out,n))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,'scope':'Separate broad DEFAULT native extension; no gate change'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
