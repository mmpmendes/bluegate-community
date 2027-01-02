#!/usr/bin/env python3
"""PG additional nullable suffix via normal Web Apply, native binary/TOAST oracle."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows,exact_review,observe_post
from column_family_native_reference import Case,PG_INTS
from column_append_typed_native import seed as seed_ordinary
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
import pg_additional_nullable_append_native as P

SELECTOR='BLUEGATE_F1_PG_ADDITIONAL_APPEND_WEB_ONLY'
LABEL='Independent ordered PostgreSQL additional nullable append (typed review)'
EVIDENCE='pgAdditionalAppendEvidenceSha256'
TERMINAL='pg_additional_nullable_append_commit_verified'
LEGACY=Case('bg_col_append_legacy',(PG_INTS[1],))
TYPES={'real':'pg_catalog.float4','double precision':'pg_catalog.float8','time(3) with time zone':'time(3) with time zone','interval day to second(3)':'interval day to second(3)','interval year to month':'interval year to month','text':'pg_catalog.text'}
# Opt-in only: the original default two-case/legacy matrix remains intact.
VARIABLE_CASES=('bg_col_append_extra_pair','bg_col_append_extra_mixed')
ALL_CASES=P.CASES+VARIABLE_CASES
VARIABLE={
 VARIABLE_CASES[0]:{
  'base':(('sentinel','integer','int4send'),('old_d','double precision','float8send'),('old_span','interval','interval_send')),
  'tail':(('next_span','interval year to month','interval_send'),('next_clock','time(3) with time zone','timetz_send')),
  'old':"(1,'-0','infinity'),(2,'Infinity','-infinity'),(3,'NaN','1 month -2 days'),(NULL,NULL,NULL),(1,'-0','infinity')",
  'source':"(501,'3.25','7 days')",'probe':("'2 years 3 months'","'23:59:59.321+05:30'"),'toast':False},
 VARIABLE_CASES[1]:{
  'base':(('old_r','real','float4send'),('old_clock','time with time zone','timetz_send'),('sentinel','integer','int4send'),('old_small','smallint','int2send')),
  'tail':(('new_interval','interval day to second(3)','interval_send'),('new_text','text','textsend'),('new_double','double precision','float8send')),
  'old':"('-0','24:00:00+05:45',1,-32768),('Infinity','03:00:00-04',NULL,32767),('NaN','12:00:00+00',2,NULL),(NULL,NULL,NULL,NULL),('-0','24:00:00+05:45',1,-32768)",
  'source':"('4.25','05:00:00+00',501,8)",'probe':("'2 days -1.234 seconds'","'native variable TOAST é'","'-0'"),'toast':True}
}


class WebLab(P.Lab):
    def __init__(self,h,engine):
        super().__init__(h,engine)
        # ColumnLab validates ordinary seed/create_case against this manifest.
        # The legacy control is intentionally independent of additional shapes.
        self.cases=(*self.cases,LEGACY)
    def qname(self,name):
        assert name in (*ALL_CASES,P.SENTINEL,LEGACY.name)
        return self.schema+'.'+name
    def base(self,name):return VARIABLE[name]['base'] if name in VARIABLE else P.BASE
    def tail(self,name):return VARIABLE[name]['tail'] if name in VARIABLE else super().tail(name)
    def creates_toast(self,name):return VARIABLE[name]['toast'] if name in VARIABLE else name==P.CASES[1]
    def seed(self,name):
        if name not in VARIABLE:return super().seed(name)
        v=VARIABLE[name];n=self.qname(name);prefix=self.base(name)
        for node,source in ((self.names[0],True),(self.names[1],False)):
            fields=prefix+(self.tail(name) if source else ())
            self.tx(node,f"CREATE TABLE {n}("+','.join(f'{c} {t} NULL' for c,t,_ in fields)+");",'COMMIT')
            self.tx(node,f"INSERT INTO {n}("+','.join(c for c,_,_ in prefix)+") VALUES "+(v['source'] if source else v['old'])+";",'COMMIT')
            self.tx(node,f"CREATE TABLE {self.qname(P.SENTINEL)}(value integer NULL); INSERT INTO {self.qname(P.SENTINEL)} VALUES (7),(7),(NULL);",'COMMIT')
            if source:self.tx(node,self.probe_insert(name),'COMMIT')
    def probe_insert(self,name):
        if name not in VARIABLE:return super().probe_insert(name)
        return f"INSERT INTO {self.qname(name)}(sentinel,"+','.join(c for c,_,_ in self.tail(name))+") VALUES(9191,"+','.join(VARIABLE[name]['probe'])+");"
    def prefix_raw(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT to_jsonb(a)::text FROM pg_attribute a WHERE a.attrelid='{n}'::regclass AND a.attnum>0 AND a.attnum<={len(self.base(name))} ORDER BY a.attnum;
SELECT c.oid,c.relowner,c.relacl,ns.nspowner,ns.nspacl FROM pg_class c JOIN pg_namespace ns ON ns.oid=c.relnamespace WHERE c.oid='{n}'::regclass;
SELECT to_jsonb(s)::text FROM pg_shdepend s WHERE s.classid='pg_class'::regclass AND s.objid='{n}'::regclass ORDER BY s.objsubid,s.refobjid,s.deptype;""")
    def exact_expected_sql(self,c,legacy):
        assert c==LEGACY and legacy
        return f'ALTER TABLE {self.qname(c.name)} ADD COLUMN {c.columns[0].name} integer NULL;'
    def web_state(self,node,name,fields,legacy):
        return self.case_state(node,name,fields)+(self.state_columns(node,(LEGACY.name,))[1] if legacy else (),)

def expected_sql(lab,name):
    return '\n'.join(f'ALTER TABLE "{lab.schema}"."{name}" ADD COLUMN "{col}" {TYPES[typ]} NULL;' for col,typ,_ in lab.tail(name))
def review(api,lab,name,selected,mode):
    h=lab.h;status,result,p,r=preview(api,selected)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal additional suffix preview complete')
    expected=expected_sql(lab,name)
    h.check(set(selected)==set(p['requested'])==set(p['included']) and len(p['changes'])==len(selected)==len(lab.tail(name)) and not p['addedDependencies'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact complete selected tail and reviewed hashes')
    displayed=[x[3:] for x in p['script'].splitlines() if x.startswith('-- ALTER TABLE ')]
    h.check(displayed==expected.splitlines() and all(not x.strip() or x.startswith('--') for x in p['script'].splitlines()),'exact ordered typed SQL and commented application-only artifact')
    if mode=='closed':h.check(not r['eligible'] and r.get('ddl') is None,'closed scope no generic fallback')
    else:
        d=r.get('ddl') or {}
        h.check(r['eligible'] and not r['destructive'] and d.get('sql')==expected and all(x['selectionGranularity']==LABEL for x in p['changes']) and re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None,'exact additional native evidence, SQL and label')
        h.check(not r.get('existingRowsEffect'),'nullable append does not require historical fill')
    return r

def exercise(api,lab,name,mode,legacy,writer,reader,source,restored,backup,results):
    h=lab.h;src,dst=lab.names;base=lab.base(name);desired=base+lab.tail(name);old=lab.web_state(dst,name,base,legacy);start=h.N
    raw_prefix={node:lab.prefix_raw(node,name) for node in (src,dst,backup)} if name in VARIABLE else None
    h.check(P.no_toast(old[4]) and P.no_toast(restored[4]) and (P.ordinary_toast(source[4]) if lab.creates_toast(name) else P.no_toast(source[4])),'native exact TOAST before state')
    h.check(len(old[3])==5 and len(set(old[3]))==4 and any('80000000' in row for row in old[3]) and any(('7f800000' in row or '7ff0000000000000' in row) for row in old[3]),'actual signed zero/infinity native bytes and duplicate historical tuple witness')
    cols=[c for c,_,_ in lab.tail(name)]
    api.compare('ddl');rp=selected_rows(api,lab,name,cols);assert all(x['state']=='SourceOnly' for x in rp.values())
    ids=[rp[c]['differenceId'] or rp[c]['id'] for c in reversed(cols)]
    refused(api,h,ids[:-1],writer,'skipped first additional native ordinal')
    h.check(lab.web_state(dst,name,base,legacy)==old,'skipped ordinal no mutation')
    api.compare('ddl')
    if mode=='closed' and any(not x['selectable'] for x in rp.values()):
        refused(api,h,ids,writer,'gate closed additional append');kind='closed'
    else:
        r=review(api,lab,name,ids,mode)
        if mode=='closed':api.apply(r,writer,'export-only');kind='closed'
        else:
            code,e=api.req('apply',body(r,writer,backupConfirmed=False));h.check(code==409 and e.get('code')=='confirmation_required','backup consent refused')
            code,e=api.req('apply',body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same reader refused')
            h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.web_state(dst,name,base,legacy)==old,'predispatch rejection retains review and old raw data')
            outcome=None
            try:
                status,_=api.req('apply',body(r,writer));h.check(status==202,'additional Apply accepted')
                outcome=api.wait().get('applyOutcome')
                h.check(isinstance(outcome,dict) and outcome.get('state')=='committed','apply terminal committed')
                h.check(outcome.get('code')==TERMINAL and outcome.get('changes')==len(ids),'actual additional commit and selected count')
            except Exception as failed:
                state=(outcome or {}).get('state');code=(outcome or {}).get('code');changes=(outcome or {}).get('changes')
                diagnostic={'state':state if state in ('committed','rejected','rolled_back','unknown') else 'unreported',
                            'code':code if isinstance(code,str) and re.fullmatch(r'pg_additional_[a-z_]+(?::[a-z_]+)?',code) else None,
                            'changes':changes if type(changes) is int and 0<=changes<=100000 else None,'failureType':type(failed).__name__}
                for role,node,prior,fields in (('target',dst,old,base),('source',src,source,desired),('restore',backup,restored,base)):
                    try:
                        actual=lab.web_state(node,name,fields,legacy)
                        diagnostic[role]={'observed':True,'rawEqual':actual==prior,'rowsEqual':actual[3]==prior[3],
                                          'declarationEqual':actual[2]==prior[2],'physicalEqual':actual[4]==prior[4]}
                    except Exception as e:diagnostic[role]={'observed':False,'errorType':type(e).__name__}
                results.append({'case':name,'state':'failed','checks':h.N-start,'diagnostics':diagnostic})
                print('DIAGNOSTIC additional Apply '+json.dumps(diagnostic),flush=True);raise
            api.assert_consumed(r,writer);api.compare('ddl');h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,name,cols).values()),'fresh normal exact additional suffix compare equal')
            after=lab.web_state(dst,name,desired,legacy)
            h.check(after[2]==source[2] and lab.ordinal(dst,name)==lab.ordinal(src,name),'exact native declaration and appended order')
            h.check(P.stable_main(old[4],after[4]) and old[1]==after[1] and (P.ordinary_toast(after[4]) if lab.creates_toast(name) else after[4]==old[4]),'original main heap physical IDs and exact native TOAST transition')
            canonical=lambda rows:tuple(sorted(json.dumps(json.loads(row),separators=(',',':')) for row in rows))
            expected=tuple(sorted(json.dumps(json.loads(row)+[None]*len(cols),separators=(',',':')) for row in old[3]))
            h.check(expected==canonical(after[3]) and lab.rows(dst,name,base)==old[3],'every old native bit/duplicate/NULL exact; new historical cells NULL')
            ref=lab.admin(src,lab.binary_query(name,lab.tail(name),True)).strip()
            observed=lab.tx(dst,lab.probe_insert(name)+lab.binary_query(name,lab.tail(name),True),'ROLLBACK')
            h.check(observed.splitlines()==[ref] and lab.web_state(dst,name,desired,legacy)==after,'independent future native binary probe exact and rolled back')
            h.check(after[5:]==old[5:] and after[0][0][1:3]==old[0][0][1:3] and after[0][1]==old[0][1],'unselected native table, ACL/data/marker unchanged')
            kind='committed'
    if kind=='closed':h.check(lab.web_state(dst,name,base,legacy)==old,'closed native target unchanged')
    h.check(lab.web_state(src,name,desired,legacy)==source and lab.web_state(backup,name,base,legacy)==restored,'source and actual independent restore exact')
    if raw_prefix is not None:h.check(all(lab.prefix_raw(node,name)==value for node,value in raw_prefix.items()),'exact retained raw native prefix attributes, selected table/schema ACLs, grants/dependency ownership and source/restore unchanged')
    results.append({'case':name,'state':kind,'checks':h.N-start})
    if legacy:
        start=h.N;api.compare('ddl');c=LEGACY;row=selected_rows(api,lab,c.name,[c.columns[0].name])[c.columns[0].name];assert row['state']=='SourceOnly'
        names=(c.name,P.SENTINEL,name);initial=lab.state_columns(dst,names);old_rows=lab.old_rows(dst,c);old_physical=lab.physical(dst,c.name);ordinal=lab.ordinal(dst,c.name);unrelated=lab.unrelated(dst,c.name,names)
        main_fields=desired if kind=='committed' else base;main_before=lab.rows(dst,name,main_fields);toast_before=P.toast(lab,dst,name)
        r=exact_review(api,h,lab,c,[row['differenceId'] or row['id']],True,True)
        h.check(not r['ddl'].get(EVIDENCE),'legacy int4 not relabelled as additional')
        outcome=api.apply(r,writer,'committed');h.check(outcome['code']=='ok' and outcome['changes']==1,'legacy normal terminal preserved')
        api.assert_consumed(r,writer);api.compare('ddl');h.check(selected_rows(api,lab,c.name,[c.columns[0].name])[c.columns[0].name]['state']=='Equal','legacy fresh comparison equal')
        h.check(lab.ordinal(dst,c.name)[:len(ordinal)]==ordinal and lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.old_rows(dst,c)==old_rows and lab.physical(dst,c.name)==old_physical and lab.admin(dst,f'SELECT count(*) FROM {lab.qname(c.name)} WHERE {c.columns[0].name} IS NOT NULL;')=='0','legacy native old rows and new NULL exact')
        h.check(lab.unrelated(dst,c.name,names)==unrelated and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.rows(dst,name,main_fields)==main_before and P.toast(lab,dst,name)==toast_before,'legacy leaves additional native bytes/TOAST/ACL untouched')
        h.check(lab.web_state(src,name,desired,legacy)==source and lab.web_state(backup,name,base,legacy)==restored,'legacy source and restore exact')
        results.append({'case':c.name,'state':'committed','checks':h.N-start})


def one(h,root,frozen,out,name,legacy,mode,results):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    engine='PostgreSql';lab=WebLab(h,engine);src,dst=lab.names;made=False;log=out/(name+'-web.log')
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name)
        if legacy:seed_ordinary(lab,(LEGACY,),())
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        base=lab.base(name);source=lab.web_state(src,name,base+lab.tail(name),legacy);restored=lab.web_state(backup,name,base,legacy);old=lab.web_state(dst,name,base,legacy)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and old[2:4]==restored[2:4],'actual restored target old declaration and exact binary tuple bytes')
        if legacy:h.check(lab.catalog(dst,LEGACY.name)==lab.catalog(backup,LEGACY.name) and lab.all_rows(dst,LEGACY.name)==lab.all_rows(backup,LEGACY.name),'legacy original restored shape/data')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection(engine,tp,'dbcmp_reader',h.READ);api.connect(engine,h.connection(engine,sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,name,mode,legacy,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restored,backup,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')
def chosen_cases(requested):
    cases=tuple(c for c in ALL_CASES if c in requested) if requested else P.CASES
    assert cases and (not requested or len(cases)==len(requested))
    return cases,any(name in P.CASES for name in cases)

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=ALL_CASES);a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated PG additional append normal Web selector required')
    cases,legacy=chosen_cases(a.case)
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-additional-append-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:
        for i,name in enumerate(cases):one(h,root,frozen,out,name,legacy and i==0,a.mode,results)
    except Exception as e:failure=type(e).__name__;raise
    finally:
        receipt={'engine':'PostgreSql','candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'failureType':failure,'checks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases)+int(legacy) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
