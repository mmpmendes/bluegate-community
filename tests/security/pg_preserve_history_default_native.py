#!/usr/bin/env python3
"""Closed PostgreSQL explicit preserve historical NULL ADD then SET native oracle."""
import argparse
from contextlib import ExitStack
import json,os,secrets,shutil,subprocess,tempfile
from pathlib import Path
import pg_mixed_additional_default_typed_native as M
import pg_additional_default_typed_native as P
from pg_additional_default_normal_web import missing_payload
from pg_broad_append_typed_native import ordinary_toast,no_toast,stable_main
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_PG_PRESERVE_NULL_DEFAULT_NATIVE_ONLY'
DRIVER='--preserve-history-default-native-lab'
CASES=('bg_preserve_hist_int4','bg_preserve_hist_mixed','bg_preserve_hist_empty','bg_preserve_hist_toast','bg_preserve_hist_required','bg_preserve_hist_late')
FIELDS=(P.Field('p_int','integer','7::integer','int4send'),P.Field('p_real','real',"'2.5'::real",'float4send'),
        P.Field('p_bigint','bigint',"'8'::bigint",'int8send'),P.Field('p_bool','boolean','true','boolsend'))
HISTORICAL=('3::integer',"'1.25'::real","'1'::bigint",'false')
CURRENT=('V00000007','V40200000','V0000000000000008','V01')
OLD=('V00000003','V3fa00000','V0000000000000001','V00')

class Lab(M.Lab):
    def qname(self,name):assert name in CASES;return self.schema+'.'+name
    def fields(self,name):return FIELDS[:1] if name==CASES[0] else FIELDS
    def base(self,name):return [('id','int4send'),('old_real','float4send')]+([('old_text','textsend')] if name==CASES[3] else [])
    def seed(self,name):
        n=self.qname(name);src,dst=self.names;extra=name==CASES[3];empty=name in (CASES[2],CASES[5])
        for node,source in ((src,True),(dst,False)):
            # Independently existing prefix DEFAULT history is distinct across
            # endpoints in the populated mixed case; current declaration equal.
            retained=name==CASES[1]
            self.tx(node,f'CREATE TABLE {n}(id integer NOT NULL'+('' if retained else ',old_real real NULL')+(',old_text text NULL' if extra else '')+');','COMMIT')
            if retained:
                self.tx(node,f"INSERT INTO {n}(id) VALUES "+('(501),(501),(502);' if source else '(1),(1),(2);'),'COMMIT')
                self.tx(node,f"ALTER TABLE {n} ADD COLUMN old_real real DEFAULT '{'1.25' if source else '2.5'}'::real NULL; ALTER TABLE {n} ALTER COLUMN old_real SET DEFAULT '4.25'::real;",'COMMIT')
                self.tx(node,f"UPDATE {n} SET old_real=CASE WHEN id={'501' if source else '1'} THEN '{'NaN' if source else '-0'}'::real ELSE NULL END;",'COMMIT')
            elif source or not empty:
                rows="(501,'NaN'),(501,'NaN'),(502,NULL)" if source else "(1,'-0'),(1,'-0'),(2,NULL)"
                if extra:
                    rows="(501,'NaN',repeat('源',2000)),(501,'NaN',repeat('源',2000)),(502,NULL,'')" if source else "(1,'-0',repeat('Ω',3000)),(1,'-0',repeat('Ω',3000)),(2,NULL,NULL)"
                self.tx(node,f'INSERT INTO {n} VALUES {rows};','COMMIT')
            if source:
                for f,old in zip(self.fields(name),HISTORICAL):
                    required=name==CASES[4] and f.name=='p_bool'
                    self.tx(node,f'ALTER TABLE {n} ADD COLUMN {f.name} {f.typ} DEFAULT {old} '+('NOT NULL;' if required else 'NULL;'),'COMMIT')
                    self.tx(node,f'ALTER TABLE {n} ALTER COLUMN {f.name} SET DEFAULT {f.literal};','COMMIT')
    def future_probe(self,node,name,explicit_null=False):
        n=self.qname(name);fields=self.fields(name);base=len(self.base(name));typed=self.base(name)+[(f.name,f.send) for f in fields]
        expr="||':'||".join(f"(CASE WHEN {c} IS NULL THEN 'N' ELSE 'V'||encode(pg_catalog.{s}({c}),'hex') END)" for c,s in typed)
        cols='id'+(','+','.join(f.name for f in fields) if explicit_null else '')
        vals='9191'+(','+','.join('NULL' for f in fields) if explicit_null else '')
        output=self.tx(node,f'INSERT INTO {n}({cols}) VALUES({vals}); SELECT {expr} FROM ONLY {n} WHERE id=9191;','ROLLBACK')
        return output.splitlines()[-1].split(':')[base:]


def run_case(h,root,frozen,out,name):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;n0=h.N;positive=name in CASES[:4];extra=name==CASES[3];base=len(lab.base(name));fields=lab.fields(name)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.complete(src,name);initial=lab.complete(dst,name);restored=lab.complete(backup,name)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.case_logical(dst,name)==lab.case_logical(backup,name) and initial[3]==restored[3],'actual independent restore of exact old logical declarations and complete binary rows')
        expected=tuple(lab.literal(src,f) for f in fields);source_tail=source[1][base:]
        h.check(expected==CURRENT[:len(fields)] and all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 and missing_payload(c,old) and not missing_payload(c,new) for c,old,new in zip(source_tail,OLD,expected)),'independently observed current native singleton CONST and distinct old source missing arrays')
        h.check(len(source[3])==3 and all(tuple(r.split(':')[base:])==OLD[:len(fields)] for r in source[3]),'source historical old values differ from current defaults and are never copied')
        if name==CASES[1]:
            h.check(missing_payload(source[1][1],'V3fa00000') and missing_payload(initial[1][1],'V40200000') and
                source[1][1]['default']==initial[1][1]['default'] and initial[1][1]['default'] is not None,
                'retained prefix independently distinct source/target historical missing bytes with identical current default must remain untouched')
        h.check(all(ordinary_toast(x[2]) if extra else no_toast(x[2]) for x in (source,initial,restored)),'actual native scope has no TOAST transition; existing retained TOAST separately observed')
        h.check(len(initial[3])==(0 if name in (CASES[2],CASES[5]) else 3) and (len(initial[3])==0 or len(set(initial[3]))==2 and any('V80000000' in r for r in initial[3])),'exact original complete target rows incl duplicates, negative zero and NULL or exact zero')
        ast=out/(name+'-source-ast.json');ast.write_text(json.dumps(source_tail,indent=2)+'\n')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=500)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe);print(safe,flush=True);count=sum(x.startswith('PASS ') for x in safe.splitlines())
        h.check(result.returncode==0 and count==(11 if positive else 2 if name==CASES[4] else 4),'exact closed preserve-history native driver count')
        after=lab.complete(dst,name)
        if positive:
            h.check(lab.case_logical(dst,name)==lab.case_logical(src,name) and [c['ordinal'] for c in after[1]]==list(range(1,base+len(fields)+1)),'exact complete nullable native suffix, current declared defaults and physical ordinals')
            h.check(after[1][:base]==initial[1] and after[4][:base]==initial[4] and after[5]==initial[5] and stable_main(initial[2],after[2]) and initial[2]==after[2],'old raw attribute/default tuple revisions, permissions, main heap and existing TOAST unchanged')
            h.check(after[3]==tuple(sorted(r+':'+':'.join(['N']*len(fields)) for r in initial[3])),'every original binary old tuple plus historical logical NULLs, no current defaults or source data copied')
            tail=after[1][base:]
            h.check(all(c['ast'].startswith('{CONST ') and c['ast'].count('{')==1 and c['defaultOid'] is not None and not c['missing'] and c['missingBytes'] is None and c['nullable'] for c in tail),'actual current DEFAULT CONST but native historical missing values strictly absent')
            h.check(tuple(lab.future_probe(dst,name))==expected and lab.future_probe(dst,name,True)==['N']*len(fields) and lab.complete(dst,name)==after,'future omission uses exact current native literals, explicit NULL remains NULL and probes rolled back')
        elif name==CASES[5]:h.check(after[3]==('V00000309:N',) and after[:3]==initial[:3] and after[4:]==initial[4:],'only legitimate late row 777 retained, no ADD/SET or collateral metadata changes')
        else:h.check(after==initial,'required-member negative leaves complete original catalog/rows untouched')
        h.check(lab.complete(src,name)==source and lab.complete(backup,name)==restored,'actual source and independent restored complete raw values, revisions and old history unchanged')
        h.check(lab.snapshot_exact(dst)[0][1:]==initial[0][0][1:] and lab.marker(dst)==initial[0][1],'unselected security and keep sentinel unchanged')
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
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated explicit preserve history native selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql');cases=tuple(a.case or CASES);assert len(set(cases))==len(cases)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-pg-preserve-history-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:
        for name in cases:results.append(run_case(h,root,frozen,out,name))
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'intent':'preserve_new_nullable_rows_as_null','results':results,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,'scope':'Closed explicit preserve historical NULL native atomic ADD then SET DEFAULT; no public/Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
