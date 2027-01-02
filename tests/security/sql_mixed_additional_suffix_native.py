#!/usr/bin/env python3
"""Closed mixed native driver + exact independent fixed reference oracle."""
import argparse,json,os,secrets,shutil,subprocess,tempfile
from contextlib import ExitStack
from pathlib import Path
from sql_mixed_additional_suffix_reference import CASES,MAX_LARGE,MixedLab,LargeMaxLab,stage_query,parse_stages,assess,tokens_of
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_MIXED_ADDITIONAL_SUFFIX_NATIVE_ONLY'
MAX_SELECTOR='BLUEGATE_SQL_MIXED_MAX_SUFFIX_NATIVE_ONLY'
DRIVER='--mixed-additional-suffix-native-lab'

def selection(c,gap=False):
    assert c in CASES+(MAX_LARGE,) and (not gap or c.name=='bg_mixed_extra_scalar')
    return tuple(c.selected[1:] if gap else c.selected),gap or c.name=='bg_mixed_extra_max'

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True)
    p.add_argument('--case',choices=tuple(c.name for c in CASES+(MAX_LARGE,)),default=CASES[0].name)
    p.add_argument('--gap-negative',action='store_true');a=p.parse_args()
    c=next(x for x in CASES+(MAX_LARGE,) if x.name==a.case);max_trial=c==MAX_LARGE
    selected,negative=selection(c,a.gap_negative)
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={MAX_SELECTOR if max_trial else SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated closed mixed suffix native selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    out=Path(tempfile.mkdtemp(prefix='f103-sql-mixed-additional-suffix-native.',dir=root.parent));print('Evidence:',out,flush=True)
    lab=LargeMaxLab(h) if max_trial else MixedLab(h);src,dst=lab.names;names=(c.name,);made=False;result=None;failure=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            lab.tx(node,lab.create(c,i==0),'COMMIT');lab.insert(node,c,i==0)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        initial=lab.state_columns(dst,names);source_state=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and
            lab.catalog(dst,c.name)==lab.catalog(backup,c.name) and lab.all_rows(dst,c.name)==lab.all_rows(backup,c.name),
            'independent physically restored original target complete data/catalogue/counter')
        independent=parse_stages(c,lab.login(dst,stage_query(lab,c,'B')),('B',))['B']
        source=parse_stages(c,lab.login(src,stage_query(lab,c,'S')),('S',))['S']
        expected=lab.expected_history(dst,c)
        h.check(tokens_of(source)==lab.all_rows(src,c.name) and tokens_of(independent)==lab.all_rows(dst,c.name),'independent full byte tuple projections agree')
        if max_trial:h.check(tokens_of(source)==lab.expected_source(src,c),'complete independent >8000-byte source tuples incl duplicates and all three MAX families')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':c.name,'columns':list(selected),
                'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectedRows':3,'expectedRequiredCells':c.required_cells,'expectRejected':negative}
            run=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=260)
            safe=run.stdout+'\n'+run.stderr
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log=out/'driver.log';log.write_text(safe);print(safe,flush=True)
            count=sum(x.startswith('PASS ') for x in safe.splitlines())
            result={'case':c.name,'gapNegative':a.gap_negative,'expectedRejected':negative,'driverExitCode':run.returncode,'driverPassLines':count,
                'driverLogSha256':sha(log),'nativeQualificationPassed':False,'webAdmission':False}
            if run.returncode or count!=(3 if negative else 7):
                result.update(targetRawUnchanged=lab.state_columns(dst,names)==initial,sourceUnchanged=lab.state_columns(src,names)==source_state,restoreUnchanged=lab.state_columns(backup,names)==restored)
                raise AssertionError('closed mixed typed native driver failure; independent diagnostic recorded')
            if negative:
                after=parse_stages(c,lab.login(dst,stage_query(lab,c,'B')),('B',))['B']
                h.check(after==independent and lab.state_columns(dst,names)==initial,'MAX/partial suffix refused before dispatch; exact original data/catalogue/ACL/layout')
            else:
                after=parse_stages(c,lab.login(dst,stage_query(lab,c,'C')),('C',))['C']
                effects=assess(c,source,independent,after,expected);result['effects']=effects
                layout_ok=effects['layout']['oneLobAndOneRowOverflowAddition'] if max_trial else effects['layout']['unchanged']
                h.check(all(v is True for k,v in effects.items() if k!='layout') and layout_ok and lab.check_associations(dst,c),'independent exact native history/metadata/default associations and all original allocations retained')
                if max_trial:result['physicalObservations']={'source':source,'before':independent,'after':after};result['futureProbes']=lab.future_evidence
                h.check(lab.future_probe(dst,c),'omitted/DEFAULT/explicit/NULL exact typed future probes; no persisted rows')
                h.check(after==parse_stages(c,lab.login(dst,stage_query(lab,c,'C')),('C',))['C'],'future probe rollback preserves committed native IDs, ACL and full bytes')
            h.check(lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored and lab.counter(dst)=='12','independent source/restore and unrelated allocator intact')
            result['nativeQualificationPassed']=True # native closed driver only, not public Web admission
    except Exception as exc:failure=type(exc).__name__;raise
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                'fixtureSha256':sha(Path(__file__)),'referenceFixtureSha256':sha(root/'tests/security/sql_mixed_additional_suffix_reference.py'),
                'scope':'Separate closed large MAX typed native trial; no normal Web admission' if max_trial else 'Closed narrow mixed finite/additional native typed driver; no normal Web admission or MAX proof','result':result,'checks':h.N,'failure':failure,
                'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged'] and result is not None and result['nativeQualificationPassed'] and not failure

if __name__=='__main__':main()
