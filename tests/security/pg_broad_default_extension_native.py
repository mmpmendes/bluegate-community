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
INTEGER_CASES=('bg_col_default_ext_integer_required','bg_col_default_ext_integer_nullable')
VARCHAR_CASES=('bg_col_default_ext_varchar_required','bg_col_default_ext_varchar_nullable')
ALL_CASES=CASES+INTEGER_CASES+VARCHAR_CASES

def field_indices(name):
    if name in CASES:return tuple(range(5))
    if name in INTEGER_CASES:return (0,1)
    if name in VARCHAR_CASES:return (4,)
    raise ValueError('unknown extension cohort')

def pick(values,name):return tuple(values[i] for i in field_indices(name))
def required(name):assert name in ALL_CASES;return name.endswith('_required')
def expects_toast(name):return name not in INTEGER_CASES
def native_singleton(c):return isinstance(c.get('ast'),str) and c['ast'].startswith('{CONST ') and c['ast'].count('{')==1
BOUNDED_TREE_TYPES={1042:(668,'bpchar'),1043:(669,'varchar')}

def exact_bounded_character_tree(raw,oid,typmod,hexbytes):
    if oid not in BOUNDED_TREE_TYPES or typmod<5:return False
    data=bytes.fromhex(hexbytes)
    decoded=data.decode('utf-8')
    if '\x00' in decoded or len(decoded)>typmod-4 or (oid==1042 and len(decoded)!=typmod-4):return False
    func,_=BOUNDED_TREE_TYPES[oid];datum=((len(data)+4)*4).to_bytes(4,'little')+data
    def signed(b):return ' '.join(str(x if x<128 else x-256) for x in b)
    literal=f'{{CONST :consttype {oid} :consttypmod -1 :constcollid 100 :constlen -1 :constbyval false :constisnull false :location -1 :constvalue {len(datum)} [ {signed(datum)} ]}}'
    mod='{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ '+signed(typmod.to_bytes(4,'little')+bytes(4))+' ]}'
    explicit='{CONST :consttype 16 :consttypmod -1 :constcollid 0 :constlen 1 :constbyval true :constisnull false :location -1 :constvalue 1 [ 1 0 0 0 0 0 0 0 ]}'
    return raw==f'{{FUNCEXPR :funcid {func} :funcresulttype {oid} :funcretset false :funcvariadic false :funcformat 1 :funccollid 100 :inputcollid 100 :args ({literal} {mod} {explicit}) :location -1}}'

def exact_current_tree(c,wire,bounded=False):
    oid=int(c['raw']['atttypid']);typmod=int(c['raw']['atttypmod'])
    if bounded and oid in BOUNDED_TREE_TYPES and typmod>=5:return exact_bounded_character_tree(c['ast'],oid,typmod,wire[1:])
    return native_singleton(c)

def pinned_coercion_catalog(lab,node):
    return json.loads(lab.admin(node,"""SELECT jsonb_agg(jsonb_build_object('function',to_jsonb(p),'cast',to_jsonb(c),'schema',n.nspname,'language',l.lanname,'version',current_setting('server_version_num')) ORDER BY p.oid) FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace JOIN pg_language l ON l.oid=p.prolang JOIN pg_cast c ON c.castfunc=p.oid WHERE p.oid IN (668,669) AND c.castsource=c.casttarget;"""))

def exact_coercion_catalog(values):
    if not isinstance(values,list) or len(values)!=2:return False
    try:
        for v,(oid,(func,name)) in zip(values,BOUNDED_TREE_TYPES.items()):
            p=v['function'];c=v['cast'];cast_oid,support=(10204,'-') if oid==1042 else (10205,'varchar_support')
            # PostgreSQL 17.12 to_jsonb(pg_proc) encodes oidvector as an
            # array of OID strings, not the textual oidvector display.
            if not (v['version']=='170012' and v['schema']=='pg_catalog' and v['language']=='internal' and int(p['oid'])==func and
                p['proname']==p['prosrc']==name and int(p['proowner'])==10 and int(p['pronamespace'])==11 and int(p['prolang'])==12 and
                p['prokind']=='f' and p['provolatile']=='i' and p['proparallel']=='s' and p['proisstrict'] and not p['proretset'] and not p['prosecdef'] and
                not p['proleakproof'] and p['procost']==1 and p['prorows']==0 and p['prosupport']==support and
                int(p['provariadic'])==0 and p['pronargs']==3 and p['pronargdefaults']==0 and p['proargtypes']==[str(oid),'23','16'] and int(p['prorettype'])==oid and
                all(p[k] is None for k in ('probin','proconfig','proacl','proallargtypes','proargmodes','proargdefaults','proargnames','prosqlbody','protrftypes')) and
                int(c['oid'])==cast_oid and int(c['castsource'])==int(c['casttarget'])==oid and int(c['castfunc'])==func and c['castcontext']=='i' and c['castmethod']=='f'):return False
    except (KeyError,TypeError,ValueError):return False
    return True

def ast_diagnostic(columns):
    return [{'column':c['name'],'type':c['type'],'ordinal':c['ordinal'],'nullable':c['nullable'],
           'typeOid':c['raw']['atttypid'],'typmod':c['raw']['atttypmod'],'collationOid':c['raw']['attcollation'],
           'nativeTreeTop':(c['ast'] or '').partition(' ')[0].lstrip('{'),'singleton':native_singleton(c),
           'ast':c['ast'],'deparsed':c['default'],'defaultOid':c['defaultOid'],'missingBytes':c['missingBytes']} for c in columns]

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
    def qname(self,name):assert name in ALL_CASES;return self.schema+'.'+name
    def fields(self,name):return pick(FIELDS,name)
    def seed(self,name):
        n=self.qname(name);src,dst=self.names;is_required=required(name)
        for node,source in ((src,True),(dst,False)):
            self.tx(node,f'CREATE TABLE {n}(id integer NOT NULL,old_value integer NULL);','COMMIT')
            self.tx(node,f'INSERT INTO {n} VALUES '+('(501,77),(501,77),(502,NULL);' if source else '(1,7),(1,7),(2,NULL);'),'COMMIT')
            if source:
                for f,old in zip(self.fields(name),pick(HISTORICAL,name)):
                    self.tx(node,f'ALTER TABLE {n} ADD COLUMN {f.name} {f.typ} DEFAULT {old} '+('NOT NULL;' if is_required else 'NULL;'),'COMMIT')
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


def check_initial(h,lab,name,source,initial,restore,diagnose_only=False,bounded=False):
    src,dst=lab.names;expected=tuple(lab.literal(src,f) for f in lab.fields(name))
    h.check(expected==pick(CURRENT_WIRE,name),'exact independent typed integer limits, UTF-8 padded character and bounded/unbounded varchar native byte oracle')
    asts=source[1][2:]
    h.check(len(asts)==len(lab.fields(name)),'exact complete native source suffix observed')
    if not diagnose_only:h.check(all(exact_current_tree(c,v,bounded) for c,v in zip(asts,expected)),'actual native singleton or exact separately enabled bounded character envelope (no arbitrary expression/cast bypass)')
    h.check(all(missing_payload(c,v) for c,v in zip(asts,pick(OLD_WIRE,name))) and all(not missing_payload(c,v) for c,v in zip(asts,pick(CURRENT_WIRE,name))),'source old native missing array differs from independently typed current value for each member')
    h.check(len(source[3])==3 and all(tuple(r.split(':')[2:])==pick(OLD_WIRE,name) for r in source[3]) and len(initial[3])==3 and len(set(initial[3]))==2,'source historical old values and complete duplicate destination old rows independently observed')
    h.check(source[6]==pick(('small_value|-1|0||','big_value|-1|0||','fixed_value|8|100|default|d','bounded_value|16|100|default|d','unbounded_value|-1|100|default|d'),name) and not initial[6] and not restore[6],'exact native typmods and default collation for selected characters, no collation for integers')
    h.check((ordinary_toast(source[2]) if expects_toast(name) else no_toast(source[2])) and no_toast(initial[2]) and no_toast(restore[2]),'exact expected source TOAST presence, target and restored original no TOAST')
    return expected


def check_after(h,lab,name,source,initial,after,backup,restore,expected,bounded=False):
    src,dst=lab.names;h.check(lab.case_logical(dst,name)==lab.case_logical(src,name) and [c['ordinal'] for c in after[1]]==list(range(1,3+len(expected))),'exact all cohort native declarations/physical ordinals and requiredness')
    h.check(after[1][:2]==initial[1] and after[4][:2]==initial[4] and after[5]==initial[5] and stable_main(initial[2],after[2]) and (ordinary_toast(after[2]) if expects_toast(name) else no_toast(after[2])),'old raw attributes, actual revisions and ACLs unchanged; same main relation/heap and exact expected TOAST presence')
    h.check(after[3]==tuple(sorted(r+':'+':'.join(expected) for r in initial[3])),'exact every original duplicate/NULL/other binary cell plus exact reviewed current historical defaults')
    tail=after[1][2:]
    h.check(all(exact_current_tree(c,v,bounded) and missing_payload(c,v) for c,v in zip(tail,expected)) and after[6]==source[6],'actual current exact raw trees, each native missing array exact, fixed padding and collations preserved')
    h.check(tuple(lab.omitted_rollback(dst,name))==expected and lab.complete(dst,name)==after,'future omission exact typed current bytes and rollback preserves state')
    probe=lab.fields(name)[0].name
    if required(name):lab.reject(dst,f'INSERT INTO {lab.qname(name)}(id,{probe}) VALUES(9192,NULL);',OWNER,'null value')
    else:
        got=lab.tx(dst,f"INSERT INTO {lab.qname(name)}(id,{probe}) VALUES(9192,NULL); SELECT CASE WHEN {probe} IS NULL THEN 'N' ELSE 'V' END FROM {lab.qname(name)} WHERE id=9192;",'ROLLBACK')
        h.check('N' in got.splitlines(),'nullable-with-default explicit NULL remains NULL and not padded default')
    h.check(lab.complete(dst,name)==after and lab.complete(src,name)==source and lab.complete(backup,name)==restore,'destination probe rollback, independent source and actual restored metadata/rows/revisions unchanged')
    h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],'unselected security and keep sentinel unchanged')


def run_case(h,root,frozen,out,name,diagnose_only=False,bounded=False):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restore=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restore[3],'actual independent restore of exact old declaration and rows')
        # Persist the actual complete AST and typed metadata BEFORE a parser or
        # oracle rejection; a failed assertion must not destroy the diagnosis.
        ast=out/(name+'-source-ast.json');ast.write_text(json.dumps(source[1][2:],indent=2)+'\n')
        diagnostic=ast_diagnostic(source[1][2:]);diag=out/(name+'-ast-diagnostic.json');diag.write_text(json.dumps(diagnostic,indent=2)+'\n')
        print('Native AST diagnostic:',[(c['column'],c['nativeTreeTop'],c['singleton'],c['typeOid'],c['typmod'],c['collationOid']) for c in diagnostic],flush=True)
        expected=check_initial(h,lab,name,source,initial,restore,diagnose_only,bounded)
        if bounded:
            catalog=[pinned_coercion_catalog(lab,node) for node in (src,dst,backup)]
            (out/(name+'-coercion-identities.json')).write_text(json.dumps(catalog,indent=2)+'\n')
            h.check(all(exact_coercion_catalog(c) for c in catalog) and catalog[0]==catalog[1]==catalog[2],'independently observed exact pinned self-cast function identity on all three endpoints')
        if diagnose_only:
            h.check(lab.complete(src,name)==source and lab.complete(dst,name)==initial and lab.complete(backup,name)==restore,'diagnostic only: all three complete catalogs, raw revisions and row witnesses unchanged')
            return {'case':name,'mode':'diagnostic-only','checks':h.N-n0,'sourceAstSha256':sha(ast),'diagnosticSha256':sha(diag),'singletonByColumn':{c['column']:c['singleton'] for c in diagnostic}}
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),P.DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=480,env={**os.environ,'BLUEGATE_PG_BOUNDED_CHAR_DEFAULT_NATIVE_PROOF':'1' if bounded else '0'})
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        h.check(result.returncode==0 and count==P.EXPECTED_PASSES,'exact independent typed native extension driver count')
        check_after(h,lab,name,source,initial,lab.complete(dst,name),backup,restore,expected,bounded)
        return {'case':name,'checks':h.N-n0,'driverPassLines':count,'driverLogSha256':sha(log),'sourceAstSha256':sha(ast),'diagnosticSha256':sha(diag)}
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')


def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=ALL_CASES);p.add_argument('--diagnose-only',action='store_true');p.add_argument('--bounded-coercion-proof',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed broad DEFAULT extension selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql');cases=tuple(a.case or (CASES if a.diagnose_only or a.bounded_coercion_proof else INTEGER_CASES+VARCHAR_CASES));assert len(set(cases))==len(cases)
    if a.bounded_coercion_proof and (a.diagnose_only or not set(cases).issubset(CASES)):raise SystemExit("Bounded coercion proof requires exact original five-column fixture cohort only")
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-broad-default-extension.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for n in cases:results.append(run_case(h,root,frozen,out,n,a.diagnose_only,a.bounded_coercion_proof))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,'mode':'diagnostic-only' if a.diagnose_only else 'bounded-coercion-native-proof' if a.bounded_coercion_proof else 'singleton-only-proof','scope':'Separate broad DEFAULT native extension; no gate change'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
