#!/usr/bin/env python3
"""Closed additional SQL native direct NULL/NOT NULL; exact independent native data oracle."""
import argparse
from contextlib import ExitStack
from dataclasses import replace
import json,os,re,secrets,shutil,subprocess,tempfile
from pathlib import Path
from sql_additional_literal_default_typed_native import (AdditionalDefaultLab,CASES as ADD_CASES,GUARD,chunks_for_seed,decode_chunks)
from sql_additional_existing_default_fill_typed_native import FillLab,decode_duplicate_chunks
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_DIRECT_NATIVE_ONLY'
DRIVER='--additional-direct-null-lab'
CASES=tuple(replace(c,name=c.name.replace('bg_ad_','bg_adn_').removesuffix('_req')+('_tight' if tight else '_relax'),required=tight)
            for c in ADD_CASES if c.required and not c.reject for tight in (True,False))+(replace(next(c for c in ADD_CASES if c.name=='bg_ad_money_req'),name='bg_adn_null',reject=True),)
PASS_POS=( 'PASS distinct actual fixture identities and marker',
 'PASS exact native additional scalar metadata and original complete historical tuples',
 'PASS review consent and replay refused; actual direct ALTER rolled back with exact old native tuples and identity',
 'PASS fresh independent native review after rollback',
 'PASS actual direct ALTER committed; exact reviewed physical effect and all old tuple bytes/security preserved',
 'PASS fresh actual comparison reproduces exact target projection')
PASS_NEG=(PASS_POS[0],'PASS incompatible existing NULL rejected before dispatch','PASS independent catalogue identities unchanged')

def safe_driver_log(stdout,stderr):
    known=set(PASS_POS+PASS_NEG);lines=[]
    for line in (stdout+'\n'+stderr).splitlines():
        if line in known or re.fullmatch(r'additional_direct_(?:sql|blocked|failed):[A-Za-z0-9_:-]{1,128}',line):lines.append(line)
        elif line:lines.append('UNRECOGNIZED_OUTPUT_OMITTED')
    return '\n'.join(lines)+'\n'

def requires_overflow(c):return c.full1 is not None and c.required and not c.reject

def direct_identity_effect(c,before,after):
    # Independent admin native identity rows: no DEFAULT. Exact original
    # heap partition and both original units remain; MAX tighten only adds
    # one new ROW_OVERFLOW in the same HOBT and filegroup.
    if not requires_overflow(c):return before==after
    b=before.splitlines();a=after.splitlines()
    if len(b)!=3 or len(a)!=4 or b[0]!=a[0]:return False
    try:
        p=tuple(map(int,b[0].split()));old=tuple(tuple(map(int,x.split())) for x in b[1:]);new=tuple(tuple(map(int,x.split())) for x in a[1:])
    except ValueError:return False
    if len(p)!=5 or p[:2]!=(0,1) or p[2]<=0 or p[3]<=0 or p[4]!=0:return False
    if any(len(x)!=4 or x[0]<=0 or x[3]<=0 for x in (*old,*new)) or len({x[0] for x in new})!=3:return False
    if {x[1] for x in old}!={1,2} or not set(old)<set(new):return False
    added=tuple(set(new)-set(old))
    return len(added)==1 and added[0][1]==3 and added[0][2]==p[3] and all(x[2]==p[3 if x[1]==1 else 2] and x[3]==added[0][3] for x in old)

def all_direct_identities(c,before,after):
    b=dict(before);a=dict(after)
    return b.keys()==a.keys() and c.name in b and all(direct_identity_effect(c,v,a[k]) if k==c.name else v==a[k] for k,v in b.items())

def direct_physical_effect(c,before,after,before_identity,after_identity):
    # TypedLab.physical is not just the table and heap identity: its last
    # query appends the very same complete allocation rows as native_identity.
    # Do not require contradictory physical equality for a reviewed addition.
    # Bind the actual original/new allocation suffix independently and insist
    # every byte of the remaining table/heap prefix is unchanged.
    if not requires_overflow(c):return before==after and direct_identity_effect(c,before_identity,after_identity)
    if not direct_identity_effect(c,before_identity,after_identity):return False
    old_suffix='\n'+'\n'.join(before_identity.splitlines()[1:]);new_suffix='\n'+'\n'.join(after_identity.splitlines()[1:])
    return before.endswith(old_suffix) and after.endswith(new_suffix) and bool(before[:-len(old_suffix)]) and before[:-len(old_suffix)]==after[:-len(new_suffix)]

def check_committed_direct(lab,c,src,dst,old,physical,identity,initial,committed):
    observed_identity=lab.native_identity(dst,c.name)
    checks={'exactCatalog':lab.catalog(dst,c.name)==lab.catalog(src,c.name),
        'exactHistoricalRows':lab.all_rows(dst,c.name)==old,
        'exactPhysicalPrefixAndReviewedAllocation':direct_physical_effect(c,physical,lab.physical(dst,c.name),identity,observed_identity),
        'exactNativeSelectedIdentityEffect':direct_identity_effect(c,identity,observed_identity),
        'exactAllNativeIdentities':all_direct_identities(c,initial[2],committed[2])}
    if not all(checks.values()):print('ADDITIONAL DIRECT INDEPENDENT DIAGNOSTIC '+json.dumps({'case':c.name,**checks},sort_keys=True),flush=True)
    lab.h.check(all(checks.values()),'actual selected declaration, original full rows and heap; only MAX tightening exact reviewed allocation addition, all unrelated native IDs exact')

class DirectLab(FillLab):
    def __init__(self,h):super().__init__(h);self.cases=CASES
    def qname(self,name):assert name in {c.name for c in CASES}|{GUARD};return 'dbo.'+name
    def seed(self,node,c,source):
        assert c in CASES;required=c.required if source else not c.required
        typ=c.typ+(' COLLATE '+c.coll if c.coll else '')
        self.tx(node,self.batch(f'CREATE TABLE {self.qname(c.name)}(seed bigint NOT NULL, n {typ} '+('NOT NULL' if required else 'NULL')+');'),'COMMIT')
        vals=f'(91,{c.explicit}),(92,{c.explicit2})' if source else f'(-7,{c.explicit}),(-7,{c.explicit}),(9,{c.explicit2}),(10,'+('NULL' if c.reject else c.literal)+')'
        self.tx(node,self.batch(f'INSERT {self.qname(c.name)}(seed,n) VALUES {vals};'),'COMMIT')
    def target_exact(self,node,c):
        a=self.native_cert(node,c,c.explicit);b=self.native_cert(node,c,c.explicit2);d='N' if c.reject else self.native_cert(node,c,c.literal)
        rows=self.all_rows(node,c.name)
        assert tuple(sorted(rows.splitlines()))==tuple(sorted(('-7|'+a,'-7|'+a,'9|'+b,'10|'+d)))
        return rows
    def max_direct_history(self,node,c,source=False):
        if c.full1 is None:return
        for seed,value,mult in ((91,c.full1,1),(92,c.full2,1)) if source else ((-7,c.full1,2),(9,c.full2,1)):
            output=self.admin(node,self.chunk_query(c,seed,len(value))).splitlines();chosen=chunks_for_seed(output,seed)
            actual=decode_duplicate_chunks(chosen,len(value),mult)
            self.h.check(actual==value,'every historical MAX payload independently reconstructed including duplicate multiplicity')
    def future_direct(self,node,c):
        table=self.qname(c.name);old=self.all_rows(node,c.name);stmt=f'INSERT {table}(seed,n) OUTPUT '+self.cert_expr('inserted.n')+' VALUES(111,NULL);'
        if c.required:self.reject(node,self.batch(stmt),OWNER,'515')
        else:self.h.check(self.tx(node,self.batch(stmt),'ROLLBACK')=='N','actual relaxed column accepts explicit NULL in independent rolled-back probe')
        self.h.check(self.all_rows(node,c.name)==old,'future NULL probe leaves all old rows exact')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed additional direct native selector required')
    selected=tuple(c for c in CASES if not a.case or c.name in a.case);assert selected and (not a.case or len(selected)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=DirectLab(h);src,dst=lab.names;names=tuple(c.name for c in selected)+(GUARD,);results=[];made=False;batcher=None;failure=None
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-direct-native-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in selected:
            lab.seed(src,c,True);lab.seed(dst,c,False);lab.source_exact(src,c);lab.target_exact(dst,c);lab.max_direct_history(dst,c)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        for c in selected:lab.max_direct_history(backup,c)
        if a.batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored native declarations, complete data and unrelated allocator')
        h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'independent fixture statistics-free inventory')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',n,h.NETS[0])) for n in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in selected:
                start=h.N;initial=lab.state_columns(dst,names);old=lab.target_exact(dst,c);physical=lab.physical(dst,c.name);identity=lab.native_identity(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                payload={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectRejected':c.reject}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=260)
                safe=safe_driver_log(result.stdout,result.stderr);log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                passes=tuple(l for l in safe.splitlines() if l.startswith('PASS '))
                if result.returncode or passes!=(PASS_NEG if c.reject else PASS_POS):
                    h.check(lab.state_columns(dst,names)==initial,'failed closed trial preserved complete target state')
                    raise AssertionError('additional direct native qualification failed: '+c.name)
                h.check(result.returncode==0 and passes==(PASS_NEG if c.reject else PASS_POS),'complete actual native direct driver proof sequence')
                if c.reject:h.check(lab.state_columns(dst,names)==initial,'NULL incompatible negative leaves all native state unchanged')
                else:
                    committed=lab.state_columns(dst,names);check_committed_direct(lab,c,src,dst,old,physical,identity,initial,committed)
                    lab.max_direct_history(dst,c);lab.future_direct(dst,c)
                    h.check(lab.state_columns(dst,names)==committed,"future native probes preserve exact committed physical and historical state")
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.counter(dst)=='12' and lab.marker(dst)==initial[0][1],'unselected data, metadata, ACL, roles and allocator exact')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(src)==lab.counter(backup)=='12','exact original source and independently restored backup unchanged')
                h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'complete independent statistics inventory remains unchanged')
                results.append({'case':c.name,'state':'blocked' if c.reject else 'committed','driverPassLines':len(passes),'harnessChecks':h.N-start,'driverLogSha256':sha(log)})
    except Exception as e:failure=type(e).__name__;raise
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'failure':failure,'completedMatrix':failure is None and len(results)==len(selected),'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'snapshotBatching':batcher.receipt() if batcher is not None else None,'scope':'Closed native additional direct immutable-data nullability only, no Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedMatrix'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
