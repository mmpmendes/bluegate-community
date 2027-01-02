#!/usr/bin/env python3
"""Closed SQL additional existing DEFAULT historical NULL fill qualification."""
import argparse
from contextlib import ExitStack
from dataclasses import replace
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile
from pathlib import Path
from sql_additional_literal_default_typed_native import (AdditionalDefaultLab,Case,CASES as ADD_CASES,GUARD,decode_chunks,chunks_for_seed,certificate)
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_FILL_NATIVE_ONLY'
DRIVER='--additional-existing-fill-lab'
CASES=tuple(replace(c,name=c.name.replace('bg_ad_','bg_af_').removesuffix('_req')) for c in ADD_CASES if c.required)+(
    Case('bg_af_no_null','money','7','1.0010','-2.0020',True,reject=True),)
NO_NULL='bg_af_no_null'
PASS_FIRST='PASS distinct actual native fixture identities and marker'
PASS_POS=(PASS_FIRST,
 'PASS exact source/target physical, existing literal association, ACL and full reviewed rows',
 'PASS exact review digest, affected NULL count and independent historical effect confirmation required',
 'PASS actual typed existing DEFAULT fill + NOT NULL then complete independently verified rollback including old row multiset',
 'PASS fresh independent native review after rollback',
 'PASS actual typed existing DEFAULT fill + NOT NULL committed; independent native projection and full expected filled tuple multiset preserved',
 'PASS fresh actual comparison reproduces exact target projection')
PASS_NEG=(PASS_FIRST,'PASS invalid or unneeded historical fill rejected before dispatch','PASS independent source and target catalogues unchanged')
def null_count(c):return 0 if c.name==NO_NULL else 2
def filled_rows(old,default):
    assert re.fullmatch(r'V[0-9]+:[0-9A-F]{64}',default)
    rows=[]
    for row in old.splitlines():
        seed,value=row.split('|',1)
        assert re.fullmatch('-?[0-9]+',seed) and re.fullmatch(r'N|V[0-9]+:[0-9A-F]{64}',value)
        rows.append(seed+'|'+(default if value=='N' else value))
    return tuple(sorted(rows))
def decode_duplicate_chunks(lines,length,multiplicity):
    # Each identical row contributes a complete ordered chunk sequence.
    # Require every offset's full multiplicity and equality before decoding
    # one representative; cannot hide different duplicate-row bytes.
    assert type(multiplicity) is int and multiplicity>=1 and len(lines)%multiplicity==0
    unique=[]
    for i in range(0,len(lines),multiplicity):
        group=lines[i:i+multiplicity]
        assert len(set(group))==1
        unique.append(group[0])
    return decode_chunks(unique,length)

class FillLab(AdditionalDefaultLab):
    def __init__(self,h):super().__init__(h);self.cases=CASES
    def qname(self,name):
        assert name in {c.name for c in CASES}|{GUARD};return 'dbo.'+name
    def initialize(self,node,source):
        super().initialize(node,source)
        # Complete legitimate security metadata provisioned in this new
        # database only, before any selected table exists or review.
        self.admin(node,'GRANT VIEW SECURITY DEFINITION TO dbcmp_reader,dbcmp_writer;',False)
        self.h.check(self.login(node,"SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','UPDATE')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW SECURITY DEFINITION')=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 THEN 1 ELSE 0 END;")=='1','ordinary synthetic writer has effective UPDATE and metadata visibility')
        self.h.check(self.login(node,"SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','UPDATE');",'dbcmp_reader')=='0','independent reader remains without UPDATE')
    def create_case(self,c,source):
        assert c in CASES
        typ=c.typ+(' COLLATE '+c.coll if c.coll else '')
        return self.batch(f'CREATE TABLE {self.qname(c.name)}(seed bigint NOT NULL, n {typ} '+('NOT NULL' if source else 'NULL')+f' CONSTRAINT DF_{c.name} DEFAULT ({c.literal}));')
    def insert_case(self,node,c,source):
        t=self.qname(c.name)
        if source:vals=f'(91,{c.explicit}),(92,{c.explicit2})'
        elif c.name==NO_NULL:vals=f'(-7,{c.explicit}),(-7,{c.explicit}),(9,{c.explicit}),(9,{c.explicit}),(10,{c.explicit2})'
        else:vals=f'(-7,NULL),(-7,NULL),(9,{c.explicit}),(9,{c.explicit}),(10,{c.explicit2})'
        self.tx(node,self.batch(f'INSERT {t}(seed,n) VALUES '+vals+';'),'COMMIT')
    def native_identity(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.column_id,c.default_object_id,d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,d.is_system_named,
 CONVERT(varchar(33),o.create_date,126),CONVERT(varchar(33),o.modify_date,126)
FROM sys.columns c JOIN sys.default_constraints d ON c.object_id=d.parent_object_id AND d.parent_column_id=c.column_id AND c.default_object_id=d.object_id
JOIN sys.objects o ON o.object_id=d.object_id WHERE c.object_id=OBJECT_ID(N'{n}') ORDER BY c.column_id;
SELECT p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression FROM sys.partitions p
WHERE p.object_id=OBJECT_ID(N'{n}') ORDER BY p.index_id,p.partition_number;
SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id FROM sys.allocation_units u WHERE EXISTS(
 SELECT 1 FROM sys.partitions p WHERE p.object_id=OBJECT_ID(N'{n}') AND
 ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR (u.type=2 AND u.container_id=p.partition_id)))
ORDER BY u.allocation_unit_id;""")
    def state_columns(self,node,names):
        base=super().state_columns(node,names)
        return (*base,tuple((name,self.native_identity(node,name)) for name in names))
    def nulls(self,node,c):
        return sum(row.split('|',1)[1]=='N' for row in self.all_rows(node,c.name).splitlines())
    def target_original(self,node,c):
        a=self.native_cert(node,c,c.explicit);b=self.native_cert(node,c,c.explicit2)
        first=a if c.name==NO_NULL else 'N'
        expected=tuple(sorted(('-7|'+first,'-7|'+first,'9|'+a,'9|'+a,'10|'+b)))
        actual=tuple(sorted(self.all_rows(node,c.name).splitlines()))
        assert actual==expected
        return actual
    def max_history(self,node,c):
        if c.full1 is None:return
        for seed,value,mult in ((9,c.full1,2),(10,c.full2,1)):
            output=self.admin(node,self.chunk_query(c,seed,len(value))).splitlines()
            actual=decode_duplicate_chunks(chunks_for_seed(output,seed),len(value),mult)
            self.h.check(actual==value,'every existing >8000 MAX duplicate/native payload independently reconstructed in complete chunks')
    def expected_after(self,node,c,old):
        return filled_rows(old,self.native_cert(node,c,c.literal))

def native_fill_identity_effect(c,before,after):
    # Independent admin catalog rows: exact named DEFAULT and heap partition,
    # then all allocation IDs/type/container/filegroup. No normalization of
    # changed allocation identities. Only the exact native reference effect
    # on the MAX cohort can change the layout.
    if c.full1 is None:return before==after
    b=before.splitlines();a=after.splitlines()
    if len(b)<4 or len(a)!=len(b)+1 or b[:-2]!=a[:-3]:return False
    try:
        p=tuple(map(int,b[-3].split()));old=tuple(tuple(map(int,x.split())) for x in b[-2:]);new=tuple(tuple(map(int,x.split())) for x in a[-3:])
    except ValueError:return False
    if len(p)!=5 or p[:2]!=(0,1) or p[2]<=0 or p[3]<=0 or p[4]!=0:return False
    if any(len(x)!=4 or x[0]<=0 or x[3]<=0 for x in (*old,*new)) or len({x[0] for x in new})!=3:return False
    if {x[1] for x in old}!={1,2} or not set(old)<set(new):return False
    added=tuple(set(new)-set(old))
    return len(added)==1 and added[0][1]==3 and added[0][2]==p[3] and all(x[2]==p[3 if x[1]==1 else 2] and x[3]==added[0][3] for x in old)

def all_native_fill_identities(c,before,after):
    b=dict(before);a=dict(after)
    return b.keys()==a.keys() and c.name in b and all(native_fill_identity_effect(c,v,a[k]) if k==c.name else v==a[k] for k,v in b.items())

def safe_driver_log(stdout,stderr):
    known=set(PASS_POS+PASS_NEG);lines=[];unexpected=[]
    for line in (stdout+'\n'+stderr).splitlines():
        if not line:continue
        if line in known or re.fullmatch(r'additional_fill_(?:sql|blocked|failed):[A-Za-z0-9_:-]{1,128}',line):lines.append(line)
        else:unexpected.append(line)
    if unexpected:lines.append('UNRECOGNIZED_OUTPUT_SHA256 '+hashlib.sha256('\n'.join(unexpected).encode()).hexdigest())
    return '\n'.join(lines)+'\n'
def evidence_digest(value):
    return hashlib.sha256(json.dumps(value,ensure_ascii=True,sort_keys=True,separators=(',',':')).encode('utf-8')).hexdigest()
def endpoint_diagnostic(prior,cur):
    old={x[0]:x[1:] for x in prior[1]};new={x[0]:x[1:] for x in cur[1]}
    same=set(old)==set(new)
    def eq(i):return same and all(old[k][i]==new[k][i] for k in old)
    return {'observed':True,'fullStateEqual':prior==cur,'globalSecurityEqual':prior[0][0][1:3]==cur[0][0][1:3],
        'allNativePhysicalEqual':eq(0),'allOrdinalHighWaterEqual':eq(1),'allNativeCatalogEqual':eq(2),'allCompleteRowsEqual':eq(3),
        'originalStateSha256':evidence_digest(prior),'actualStateSha256':evidence_digest(cur)}
def failure_readback(lab,c,names,initial,source,restore,backup):
    findings={}
    for role,node,prior in (('target',lab.names[1],initial),('source',lab.names[0],source),('restore',backup,restore)):
        try:
            cur=lab.state_columns(node,names)
            findings[role]=endpoint_diagnostic(prior,cur)
            findings[role].update({'allDefaultAndAllocationIdentitiesEqual':prior[2]==cur[2],
                'originalNativeIdentitySha256':evidence_digest(prior[2]),'observedNativeIdentitySha256':evidence_digest(cur[2])})
        except Exception as e:findings[role]={'observed':False,'errorType':type(e).__name__}
    return findings

def run(h,cases,root,frozen,out,results,batch_snapshots):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FillLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);before=inventory(h);made=False;batcher=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,is_source),'COMMIT');lab.insert_case(node,c,is_source)
            lab.source_exact(src,c);lab.target_original(dst,c);lab.max_history(dst,c)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=lab.state_columns(src,names);restore=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored target native catalog, exact old tuples and live unrelated allocator')
        for c in cases:lab.max_history(backup,c)
        h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'initial source target restore complete selected fixture statistics-free inventory')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',n,h.NETS[0])) for n in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                start=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                original_physical=lab.physical(dst,c.name);original_table=lab.table_identity(dst,c.name)
                result=None;count=0;log=out/(c.name+'-driver.log')
                try:
                    h.check(tuple(sorted(old.splitlines()))==lab.target_original(dst,c) and len(old.splitlines())==5 and len(set(old.splitlines()))<5 and lab.nulls(dst,c)==null_count(c),'independent exact old duplicate whole tuples and affected NULL count')
                    expected=tuple(sorted(old.splitlines())) if c.reject else lab.expected_after(dst,c,old)
                    payload={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),
                             'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectedNulls':null_count(c),'expectRejected':c.reject}
                    result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=260)
                    safe=safe_driver_log(result.stdout,result.stderr);log.write_text(safe);print(safe,flush=True)
                    passes=tuple(x for x in safe.splitlines() if x.startswith('PASS '));count=len(passes)
                    h.check(result.returncode==0 and passes==(PASS_NEG if c.reject else PASS_POS),'exact actual closed driver sequence (consent, replay, rollback, commit, fresh comparison or native rejection)')
                    if c.reject:
                        h.check(lab.state_columns(dst,names)==initial,'native negative fill scope before dispatch leaves target data/catalogue/ACL/default/layout unchanged')
                    else:
                        after=lab.state_columns(dst,names)
                        h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.ordinal(dst,c.name)==lab.ordinal(src,c.name) and lab.table_identity(dst,c.name)==original_table and lab.physical(dst,c.name)==original_physical,'actual original native table and exact desired type/collation/default/ordinal/NOT NULL')
                        h.check(all_native_fill_identities(c,initial[2],after[2]),'all named DEFAULT associations and all unrelated allocation identities exact; MAX only exact one ROW_OVERFLOW unit addition in original heap/filegroup')
                        h.check(tuple(sorted(lab.all_rows(dst,c.name).splitlines()))==expected and lab.nulls(dst,c)==0,'only confirmed historical NULL values replaced by exact existing native DEFAULT; every non-NULL tuple/seed/duplicate unchanged')
                        lab.max_history(dst,c);lab.future(dst,c)
                        h.check(lab.state_columns(dst,names)==after,'independent future omission/DEFAULT/explicit/NULL probes retain exact committed native graph and data')
                    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1] and lab.counter(dst)=='12','unselected data, metadata, ACL/roles and actual allocator untouched')
                    h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restore and lab.counter(src)==lab.counter(backup)=='12','source and physically independent original restored backup exact')
                    h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'independent original and committed complete statistics inventories unchanged; selected automatic residue not retained after commit')
                    if c.full1 is not None:lab.max_history(backup,c)
                    results.append({'case':c.name,'driverPassLines':count,'harnessChecks':h.N-start,'expectedRejected':c.reject,'affectedNulls':null_count(c),'driverLogSha256':sha(log)})
                except Exception as failed:
                    readback=failure_readback(lab,c,names,initial,source,restore,backup)
                    diagnosis={'qualificationPassed':False,'failureType':type(failed).__name__,'driverExit':result.returncode if result is not None else None,
                        'driverPassLines':count,'driverLogSha256':sha(log) if log.exists() else None,'nativeReadback':readback}
                    results.append({'case':c.name,'state':'failed','diagnostics':diagnosis,'harnessChecks':h.N-start})
                    print('DIAGNOSTIC additional existing DEFAULT fill '+json.dumps(diagnosis,ensure_ascii=True),flush=True)
                    raise
    finally:
        if batcher is not None:(out/'snapshot-batching.json').write_text(json.dumps(batcher.receipt(),indent=2)+'\n')
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')
def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed additional existing DEFAULT fill selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-existing-fill-native-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failure=None
    try:run(h,cases,root,frozen,out,results,a.batch_snapshots)
    except Exception as e:failure=type(e).__name__;raise
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'failure':failure,'completedMatrix':failure is None and len(results)==len(cases),'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed native additional existing DEFAULT NULL fill proof only, no normal Web admission'}
        if (out/'snapshot-batching.json').exists():receipt['snapshotBatching']=json.loads((out/'snapshot-batching.json').read_text())
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
