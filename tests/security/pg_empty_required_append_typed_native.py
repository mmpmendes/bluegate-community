#!/usr/bin/env python3
"""Closed PG17 ADD NOT NULL/no DEFAULT, independent native and restore oracle."""
import argparse
from contextlib import ExitStack
import hashlib
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

from column_family_native_reference import ColumnLab, PG_EXTRA, PG_INTS, Case, Column
from table_compound_variable_writer_native import exact_candidate, sha
from schema_composition_variable_native import OWNER, inventory
from pg_broad_append_typed_native import toast, ordinary_toast, no_toast, stable_main

SELECTOR='BLUEGATE_PG_EMPTY_REQUIRED_APPEND_NATIVE_ONLY'
DRIVER='--empty-required-append-native-lab'
BROAD='bg_empty_req_broad'
INTS='bg_empty_req_ints'
NONEMPTY='bg_empty_req_nonempty'
LATE='bg_empty_req_late'
CASES=(BROAD,INTS,NONEMPTY,LATE)
SENTINEL='bg_empty_req_keep'
SEQ='bg_empty_req_counter'
BROAD_COLS=tuple(c if c.name!='tail_tz' else Column(c.name,'timestamp(6) with time zone',"'2026-01-01 00:00:00.123456+03'","'2026-01-02 00:00:00.999999-05'",'temporal') for c in PG_EXTRA)
INT_COLS=(PG_INTS[0],PG_INTS[2])
SEND={'id':'int4send','tail_small':'int2send','tail_big':'int8send','tail_numeric':'numeric_send','tail_char':'bpcharsend',
      'tail_varchar':'varcharsend','tail_bytes':'byteasend','tail_date':'date_send','tail_time':'time_send','tail_stamp':'timestamp_send',
      'tail_tz':'timestamptz_send','tail_uuid':'uuid_send','tail_bool':'boolsend'}
FIRST='PASS exact actual independently restored baseline and declarations'
REVIEW='PASS native typed required suffix exact owner zero rows and TOAST expectation'
POSITIVE=(FIRST,REVIEW,
 'PASS skipped/duplicate ordered suffix rejected','PASS missing consent rejects and consumes review','PASS metadata reader denied',
 'PASS native required suffix rollback verifies exact old empty state and raw catalogue',
 'PASS native required suffix commit verifies ordered columns, no DEFAULT and zero historical rows',
 'PASS committed review cannot replay','PASS future omitted native NOT NULL rejects; explicit typed row insert rolled back',
 'PASS fresh exact normal comparison, empty target and independently restored backup unchanged')
PROOFS={BROAD:POSITIVE,INTS:POSITIVE,
 NONEMPTY:(FIRST,'PASS actual owner nonempty target rejected before dispatch','PASS nonempty target original rows and catalogue intact'),
 LATE:(FIRST,REVIEW,'PASS deterministic late row committed while actual AccessExclusiveLock waits; writer rejects before ALTER',
       'PASS late inserted row retained, original target metadata and restore intact')}

def digest(value):
    return hashlib.sha256(json.dumps(value,sort_keys=True,separators=(',',':')).encode()).hexdigest()

def columns(name):
    assert name in CASES
    return BROAD_COLS if name==BROAD else INT_COLS

def fields(name):
    return ('id',)+tuple(c.name for c in columns(name))

class Lab(ColumnLab):
    def qname(self,name):
        assert name in (*CASES,SENTINEL,SEQ)
        return self.schema+'.'+name
    def witness(self,name):
        return self.witness_insert(Case(name,columns(name)))
    def seed(self,name):
        n=self.qname(name)
        for node,source in ((self.names[0],True),(self.names[1],False)):
            cols=', '+', '.join(f'{c.name} {c.typ} NOT NULL' for c in columns(name)) if source else ''
            self.tx(node,f'CREATE TABLE {n}(id integer NOT NULL{cols});','COMMIT')
            if source:self.tx(node,self.witness(name),'COMMIT')
            elif name==NONEMPTY:self.tx(node,f'INSERT INTO {n} VALUES (1),(1),(-5);','COMMIT')
            # Explicit independent unselected data and sequence/counter,
            # differing source versus target; no selected table dependencies.
            keep=self.qname(SENTINEL);seq=self.qname(SEQ)
            self.tx(node,f"CREATE TABLE {keep}(value integer NULL); INSERT INTO {keep} VALUES ({17 if source else 29}),(NULL),(17);"
                         f" CREATE SEQUENCE {seq} AS bigint START WITH 11; SELECT nextval('{seq}');"+
                         (f"SELECT nextval('{seq}');" if source else ''),'COMMIT')
    def binary_query(self,name,cols):
        assert cols and all(c in SEND for c in cols)
        expr=','.join(f"CASE WHEN {c} IS NULL THEN NULL ELSE encode(pg_catalog.{SEND[c]}({c}),'hex') END" for c in cols)
        return f'SELECT jsonb_build_array({expr})::text FROM ONLY {self.qname(name)} ORDER BY 1;'
    def rows(self,node,name,cols):
        return tuple(sorted(self.admin(node,self.binary_query(name,cols)).splitlines()))
    def raw_attributes(self,node,name):
        return tuple(json.loads(r) for r in self.admin(node,f"SELECT to_jsonb(a)::text FROM pg_attribute a WHERE a.attrelid='{self.qname(name)}'::regclass AND a.attnum>0 ORDER BY a.attnum;").splitlines())
    def security_unselected(self,node,name):
        seq=self.qname(SEQ)
        return (self.unrelated(node,name,(name,SENTINEL)),self.security(node),self.marker(node),
                self.admin(node,f'SELECT last_value,is_called FROM {seq};'),
                self.admin(node,f"SELECT to_jsonb(s)::text FROM pg_sequence s WHERE s.seqrelid='{seq}'::regclass;"))
    def raw_case(self,node,name,cols):
        return dict(snapshot=self.snapshot_exact(node),physical=self.physical(node,name),catalog=self.catalog(node,name),
                    attributes=self.raw_attributes(node,name),rows=self.rows(node,name,cols),
                    toast=toast(self,node,name),unselected=self.security_unselected(node,name))
    def diagnostic(self,node,name):
        # Read actual visible columns after a failed driver, not assumed old/new shape.
        ords=self.ordinal(node,name);cols=tuple(o.split(':',1)[1] for o in ords)
        state=self.raw_case(node,name,cols)
        return {'columns':cols,'stateSha256':digest(state),'rowsSha256':digest(state['rows']),
                'rowCount':len(state['rows']),'physicalSha256':digest(state['physical']),
                'attributesSha256':digest(state['attributes']),'toastSha256':digest(state['toast']),
                'unselectedSha256':digest(state['unselected'])}
    def verify_no_default(self,node,name):
        attrs=self.raw_attributes(node,name)
        return (all(a['attnotnull'] and not a['atthasdef'] and not a['atthasmissing'] and a['attmissingval'] is None
                    and not a['attisdropped'] and not a['attidentity'] and not a['attgenerated'] and a['attacl'] is None for a in attrs)
                and self.admin(node,f"SELECT count(*) FROM pg_attrdef WHERE adrelid='{self.qname(name)}'::regclass;")=='0')

def run_case(h,root,frozen,out,name,results,failures):
    before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=Lab(h,'PostgreSql');src,dst=lab.names;made=False;backup=None;initial=None;step='provision';n0=h.N
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('PostgreSql',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        lab.seed(name);backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        step='initial independent native oracle'
        desired=fields(name);source=lab.raw_case(src,name,desired);old=lab.raw_case(dst,name,('id',));restored=lab.raw_case(backup,name,('id',))
        initial=(source,old,restored)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and old['catalog']==restored['catalog'] and old['rows']==restored['rows']
                and lab.all_rows(dst,SENTINEL)==lab.all_rows(backup,SENTINEL) and old['unselected'][-2]==restored['unselected'][-2],
                'actual independent restore matches target logical catalog, rows and unselected live counter')
        cluster=[lab.admin(node,'SELECT system_identifier FROM pg_catalog.pg_control_system();') for node in (src,dst,backup)]
        h.check(all(cluster) and len(set(cluster))==3,'three actual physically distinct PostgreSQL clusters')
        h.check(len(source['rows'])==2 and len(set(source['rows']))==2 and len(old['rows'])==(3 if name==NONEMPTY else 0)
                and lab.verify_no_default(src,name) and lab.verify_no_default(dst,name),'actual distinct source native values, target row count, no missing values or DEFAULT')
        h.check(no_toast(old['toast']) and no_toast(restored['toast']) and (ordinary_toast(source['toast']) if name==BROAD else no_toast(source['toast'])),
                'exact native initial TOAST scope')
        step='closed frozen driver'
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('PostgreSql',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),
                    'restore':h.connection('PostgreSql',rp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,OWNER,h.WRITE),'nonce':lab.nonce,'table':name}
            result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=390)
        safe=result.stdout+'\n'+result.stderr
        for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
        log=out/(name+'-driver.log');log.write_text(safe[:24000]);print(safe[:24000],flush=True)
        lines=tuple(x for x in safe.splitlines() if x.startswith('PASS '))
        h.check(result.returncode==0 and lines==PROOFS[name],'exact ordered closed native proof sequence and terminal exit')
        step='independent terminal readback'
        if name in (NONEMPTY,LATE):
            after=lab.raw_case(dst,name,('id',))
            if name==NONEMPTY:
                h.check(after==old,'nonempty rejection leaves complete prior raw target and binary duplicate rows unchanged')
            else:
                expected=(json.dumps(['00000309']),)
                h.check(after['rows']==expected and {k:v for k,v in after.items() if k!='rows'}=={k:v for k,v in old.items() if k!='rows'},
                        'only legitimate concurrent row 777 inserted; no native DDL, old raw catalog/ACL/physical and unselected state unchanged')
        else:
            after=lab.raw_case(dst,name,desired)
            h.check(after['catalog']==source['catalog'] and lab.ordinal(dst,name)==[f'{i+1}:{c}' for i,c in enumerate(desired)]
                    and lab.verify_no_default(dst,name),'entire source ordered required suffix, native exact declared types and no DEFAULT/atthasmissing')
            h.check(after['attributes'][:1]==old['attributes'] and after['physical']==old['physical'] and stable_main(old['toast'],after['toast'])
                    and (ordinary_toast(after['toast']) if name==BROAD else after['toast']==old['toast']),
                    'old raw attribute identity and main heap retained; exact expected new TOAST ownership/index/dependencies')
            h.check(not after['rows'] and after['unselected']==old['unselected'],'target remains empty, no source row copied, all other raw objects/data/counters/ACL untouched')
            step='independent native future insertion probes'
            lab.reject(dst,"\\set VERBOSITY verbose\n"+f'INSERT INTO {lab.qname(name)}(id) VALUES (919);',OWNER,'23502')
            h.check(lab.raw_case(dst,name,desired)==after,'future omitted native 23502 rejection leaves all original postcommit state unchanged')
            observed=lab.tx(dst,lab.witness(name)+lab.binary_query(name,desired),'ROLLBACK')
            h.check(tuple(sorted(observed.splitlines()))==source['rows'] and lab.raw_case(dst,name,desired)==after,
                    'future explicit typed boundary/Unicode/bytes/temporal values match independent native source; rollback leaves target exact and empty')
        h.check(lab.raw_case(src,name,desired)==source and lab.raw_case(backup,name,('id',))==restored,
                'source and real restored backup complete native raw metadata, values, counters and TOAST unchanged')
        results.append({'case':name,'driverPassLines':len(lines),'checks':h.N-n0,'driverLogSha256':sha(log),
                        'sourceSha256':digest(source),'targetBeforeSha256':digest(old),'targetAfterSha256':digest(after),'restoreSha256':digest(restored)})
    except Exception as exc:
        # Never retry uncertain execution or print raw connection strings.
        info={'case':name,'stage':step,'errorType':type(exc).__name__,'checksBeforeFailure':h.N-n0,'readback':{}}
        if initial is not None:
            for key,node,prior in zip(('source','target','restore'),(src,dst,backup),initial):
                try:
                    actual=lab.diagnostic(node,name);actual['unchangedSinceBaseline']=actual['stateSha256']==digest(prior)
                    info['readback'][key]=actual
                except Exception as read_error:info['readback'][key]={'unavailable':type(read_error).__name__}
        failures.append(info);print('Failure:',info,flush=True);raise
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True)
    p.add_argument('--case',action='append',choices=CASES,required=True);a=p.parse_args()
    assert len(set(a.case))==len(a.case)
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed empty required append selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'PostgreSql')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-pg-empty-required-append-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    results=[];failures=[]
    try:
        for name in a.case:run_case(h,root,frozen,out,name,results,failures)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                 'fixtureSha256':sha(Path(__file__)),'requestedCases':a.case,'results':results,'failures':failures,'harnessChecks':h.N,
                 'completedMatrix':len(results)==len(a.case) and not failures,'inventoryUnchanged':inventory(h)==before,
                 'sourceAndBuildUnchanged':exact_candidate(root,a.src,'PostgreSql')==frozen,
                 'scope':'Closed native ADD NOT NULL/no DEFAULT on empty target, actual independently restored backup, no Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedMatrix'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
