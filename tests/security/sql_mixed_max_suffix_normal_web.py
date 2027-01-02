#!/usr/bin/env python3
"""Separate closed/admitted mixed MAX Web scope, full independent >8KiB native bytes and physical consent."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from sql_mixed_additional_suffix_reference import CASES as OTHER_CASES,MAX_LARGE,MixedLab,LargeMaxLab,stage_query,parse_stages,assess,tokens_of
CASES=(MAX_LARGE,OTHER_CASES[1])
from column_direct_null_normal_web import sql_diagnostic_digest,sql_endpoint_diagnostic
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_MIXED_MAX_SUFFIX_WEB_ONLY'
LABEL='Independently reviewed SQL Server mixed MAX native suffix'
DRAFT='Catalog-verified mixed MAX native suffix (application-only review)'
EVIDENCE='sqlMixedMaxSuffixEvidenceSha256'
EFFECT='sqlMixedMaxSuffixEffectSha256'
ROWS='sqlMixedMaxSuffixHistoricalRows'
CELLS='sqlMixedMaxSuffixRequiredCells'
HISTORY='sqlMixedMaxSuffixHistoryRequired'
ITEMS='sqlMixedMaxSuffixEffects'
PHYSICAL='sqlMixedMaxSuffixPhysicalEffectSha256'
REFERENCE='sqlMixedMaxSuffixPhysicalReferenceSha256'
PHYSICAL_ID='sqlMixedMaxSuffixPhysicalEffect'
PHYSICAL_REQUIRED='sqlMixedMaxSuffixPhysicalEffectRequired'
PHYSICAL_WARNING='sqlMixedMaxSuffixPhysicalWarning'
REFERENCE_SHA='7b6a3334cf004f187944a3ebd9eba69907f7cec71719ec6cbbfc3ced3fccc37f'
EFFECT_ID='sql16_mixed_max_add_lob_and_row_overflow_v1'
def literal(c):
    if c.literal is None:return None
    return '('+(('0x'+c.literal[2:].upper()) if c.literal.startswith('0x') else c.literal)+')'
def expected_sql(c):
    defs=[]
    for x in c.added:
        d=f'[{x.name}] {x.typ}'+(' COLLATE '+x.collation if x.collation else '')+(' NOT NULL' if x.required else ' NULL')
        if x.literal is not None:d+=f' CONSTRAINT [DF_{c.name}_{x.name}] DEFAULT '+literal(x)
        defs.append(d)
    return f'ALTER TABLE [dbo].[{c.name}] ADD '+', '.join(defs)+';'
def effects(c):
    return [{'column':f'dbo.{c.name}.{x.name}','futureDefaultSql':literal(x),'historicalValueSql':literal(x) if x.required else 'NULL','historicalNull':not x.required} for x in c.added]
def expected_display(c):
    return "-- Application-only exact mixed MAX native suffix review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)+"\n"
def bound_body(r,writer,**overrides):
    d=r['ddl']
    return body(r,writer,**{EFFECT:d[EFFECT],ROWS:d[ROWS],CELLS:d[CELLS],PHYSICAL:d[PHYSICAL],'existingRowsConfirmed':True,'physicalRewriteConfirmed':True,**overrides})
def review(api,h,c,ids,admitted):
    status,result,p,r=preview(api,ids)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal mixed DEFAULT reviewed preview')
    h.check(set(ids)==set(p['requested'])==set(p['included']) and len(p['changes'])==len(p['requested'])==len(p['included'])==len(ids)==len(c.selected) and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected ordinal prefix and reviewed hashes, no separate constraints or destructive mode')
    h.check(p['script'].replace('\r\n','\n')==expected_display(c),'exact guarded standalone display, literal whitespace/case/Unicode preserved, no WITH VALUES or extra command')
    h.check(all(x['selectionGranularity']==(LABEL if admitted else DRAFT) for x in p['changes']),'exact mixed group label, no generic per-column fallback')
    if not admitted:h.check(r['eligible'] is False and r.get('ddl') is None,'gate-closed scope cannot dispatch')
    else:
        d=r.get('ddl') or {}
        h.check(r['eligible'] is True and not r['destructive'] and d.get('sql')==expected_sql(c),'exact executable grouped ALTER and typed declarations')
        h.check(re.fullmatch('[0-9a-f]{64}',d.get(EVIDENCE,'')) is not None and re.fullmatch('[0-9a-f]{64}',d.get(EFFECT,'')) is not None,'native evidence and effect digests separately bound')
        h.check(type(d.get(ROWS)) is int and d[ROWS]==3 and type(d.get(CELLS)) is int and d[CELLS]==c.required_cells and d.get(HISTORY) is (c.required_cells>0),'exact historical rows/cells and required-confirmation classification')
        h.check(r['source'] and r['target'] and r['source']!=r['target'],'exact distinct physical endpoints in normal review')
        h.check(d.get(ITEMS)==effects(c),'exact per-column future literal and historical literal/NULL effects')
        h.check(re.fullmatch('[0-9a-f]{64}',d.get(PHYSICAL,'')) is not None and d[PHYSICAL]!=d[EFFECT] and
            d.get(REFERENCE)==REFERENCE_SHA and d.get(PHYSICAL_ID)==EFFECT_ID and d.get(PHYSICAL_REQUIRED) is True and
            'LOB' in d.get(PHYSICAL_WARNING,'') and 'ROW_OVERFLOW' in d.get(PHYSICAL_WARNING,''),
            'independent exact native allocation effect digest and actual reference proof ID, explicit physical confirmation required')
        if c.required_cells:
            e=r.get('existingRowsEffect','')
            h.check(isinstance(e,str) and str(c.required_cells) in e and all(x['column']+' = '+x['historicalValueSql'] in e for x in effects(c) if not x['historicalNull']),'user-visible required cell count and literal effects')
        else:h.check(not r.get('existingRowsEffect'),'nullable-only future DEFAULT does not request historical fill')
    return r
def native_stage(lab,node,c,stage):
    return parse_stages(c,lab.login(node,stage_query(lab,c,stage)),(stage,))[stage]

# Exact independent native int byte-length and tuple multiset of the
# pinned fixture (duplicates and NULL association included). The late
# change uses a table-wide arithmetic assignment: NULL + 2 is still NULL,
# while the only non-NULL n value becomes 11. No row predicate means the
# optimizer need not create native statistics on id or n for selectivity.
LATE_BEFORE=(('4','00000001','N','N'),('4','00000001','N','N'),('4','00000002','4','00000009'))
LATE_AFTER=(('4','00000001','N','N'),('4','00000001','N','N'),('4','00000002','4','0000000B'))

def late_update_sql(lab,c):
    assert c==MAX_LARGE and c.prefix==('id','n')
    return lab.batch(f'UPDATE {lab.qname(c.name)} SET n=n+2;')

def late_change_diagnostic(before,after):
    keys=set(before)|set(after)
    before_hash=before.get('hashes',{});after_hash=after.get('hashes',{})
    return {'exactOriginalRowMultiset':before.get('rows')==LATE_BEFORE,
        'exactCompetingRowMultiset':after.get('rows')==LATE_AFTER,
        'allOtherNativeFactsExact':set(before)==set(after) and all(before[k]==after[k] for k in keys-{'rows'}),
        'changedFields':sorted(k for k in keys if before.get(k)!=after.get(k)),
        'changedHashLabels':sorted(k for k in set(before_hash)|set(after_hash) if before_hash.get(k)!=after_hash.get(k)),
        'componentCountsBefore':before.get('componentCounts'),'componentCountsAfter':after.get('componentCounts')}

def expected_result(mode,c,gap=False,late=False):
    if c!=MAX_LARGE or gap:return 'blocked'
    return 'closed' if mode=='closed' else 'late-rejected' if late else 'committed'

def diagnostic(outcome):
    o=outcome if isinstance(outcome,dict) else {}
    return {'state':o.get('state') if o.get('state') in ('committed','rejected','rolled_back','unknown') else None,
            'code':o.get('code') if isinstance(o.get('code'),str) and re.fullmatch('[a-zA-Z0-9_:]{1,128}',o['code']) else None,
            'changes':o.get('changes') if type(o.get('changes')) is int and 0<=o['changes']<=1024 else None}

def exercise(api,lab,cases,names,mode,writer,reader,source,restored,backup,source_native,restore_native,results,failures,gap=False,late=False):
    h=lab.h;src,dst=lab.names
    for c in cases:
        start=h.N;initial=lab.state_columns(dst,names);before=native_stage(lab,dst,c,'B');outcome=None;late_diagnostic=None;stage='compare'
        try:
            api.compare('ddl');rows=selected_rows(api,lab,c.name,c.selected)
            h.check(all(x['state']=='SourceOnly' for x in rows.values()),'actual native mixed suffix all source-only before review')
            ids=[rows[x]['differenceId'] or rows[x]['id'] for x in reversed(c.selected)]
            h.check(len(set(ids))==len(ids),'exact distinct selected IDs')
            stage='negative group selection'
            refused(api,h,ids[:-1],writer,'skipped first native ordinal')
            refused(api,h,ids[-1:],writer,'partial singleton first native ordinal')
            h.check(lab.state_columns(dst,names)==initial and native_stage(lab,dst,c,'B')==before,'gap and singleton selection refuse without any native state change')
            if c!=MAX_LARGE or gap:
                if c!=MAX_LARGE:
                    # Same logical shape but small values: independent
                    # native reader must not admit it even after MAX gate.
                    if all(x['selectable'] for x in rows.values()):
                        _=review(api,h,c,ids,False)
                    refused(api,h,ids,writer,'small MAX source outside exact complete-byte proof; no fallback')
                state='blocked'
            else:
                stage='exact normal review'
                r=review(api,h,c,ids,mode=='admitted')
                if mode=='closed':
                    code,err=api.req('apply',body(r,writer));h.check(code==409 and err.get('code')=='approval_invalid','closed exact guarded draft refuses normal Apply')
                    h.check(api.req('status')[1].get('applyOutcome') is None,'no terminal dispatch of closed group')
                    state='closed'
                else:
                    stage='predispatch approvals'
                    d=r['ddl']
                    for wrong,code_expected in (({'backupConfirmed':False},'confirmation_required'),({'maintenanceConfirmed':False},'confirmation_required'),
                        ({EFFECT:None},'mixed_max_effect_confirmation'),({EFFECT:'0'*64},'mixed_max_effect_confirmation'),
                        ({ROWS:d[ROWS]+1},'mixed_max_effect_confirmation'),({CELLS:d[CELLS]+1},'mixed_max_effect_confirmation'),
                        ({'existingRowsConfirmed':False},'mixed_max_effect_confirmation'),({PHYSICAL:None},'mixed_max_effect_confirmation'),({PHYSICAL:'0'*64},'mixed_max_effect_confirmation'),({'physicalRewriteConfirmed':False},'physical_rewrite_confirmation_required')):
                        code,err=api.req('apply',bound_body(r,writer,**wrong));h.check(code==409 and err.get('code')==code_expected,'missing or mismatched exact backup/maintenance/effect/count/confirmation refused')
                    code,err=api.req('apply',bound_body(r,reader));h.check(code==409 and err.get('code')=='separate_writer','same comparison reader denied before writer dispatch')
                    h.check(api.req('review')[1]['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial and native_stage(lab,dst,c,'B')==before,'predispatch failures retain revision and entire native state')
                    if late:
                        stage='actual competing row change after review'
                        h.check(before['rows']==LATE_BEFORE and lab.all_rows(dst,c.name)==tokens_of(before),'pinned complete native old multiset (two NULL duplicates and single n=9) independently observed before competing write')
                        lab.tx(dst,late_update_sql(lab,c),'COMMIT')
                        competing=lab.state_columns(dst,names);changed=native_stage(lab,dst,c,'B')
                        late_diagnostic=late_change_diagnostic(before,changed)
                        print('Late native diagnostic: '+json.dumps(late_diagnostic,sort_keys=True),flush=True)
                        h.check(late_diagnostic['exactOriginalRowMultiset'] and late_diagnostic['exactCompetingRowMultiset'] and lab.all_rows(dst,c.name)==tokens_of(changed),
                            'exact complete intended late n=9 to n=11 native tuple multiset, all duplicates and NULL association retained')
                        h.check(late_diagnostic['allOtherNativeFactsExact'],
                            'only legitimate late existing-row values changed; exact metadata, ACL, layout, statistics and unrelated state')
                    stage='actual normal Apply'
                    expected=lab.expected_history(dst,c)
                    code,_=api.req('apply',bound_body(r,writer));h.check(code==202,'mixed native suffix normal Apply accepted')
                    outcome=api.wait()['applyOutcome']
                    terminal={'state':'rejected','code':'mixed_max_stale_review','changes':0} if late else {'state':'committed','code':'ok','changes':len(ids)}
                    h.check(diagnostic(outcome)==terminal,'exact terminal state/code/count')
                    code,err=api.req('apply',bound_body(r,writer));h.check(code==409 and err.get('code')=='approval_invalid','exact consumed revision and effect cannot replay')
                    if late:
                        h.check(lab.state_columns(dst,names)==competing and native_stage(lab,dst,c,'B')==changed,'late row preserved exactly; no ALTER or additional effect')
                        state='late-rejected'
                    else:
                        stage='independent native committed readback'
                        api.compare('ddl');h.check(all(x['state']=='Equal' for x in selected_rows(api,lab,c.name,c.selected).values()),'fresh actual normal comparison all required selected columns equal')
                        after=native_stage(lab,dst,c,'C');effect=assess(c,source_native[c.name],before,after,expected)
                        h.check(all(v is True for k,v in effect.items() if k!='layout') and effect['layout']['oneLobAndOneRowOverflowAddition'] and not effect['layout']['oneLobAddition'] and lab.check_associations(dst,c),'exact selected native ordinals, types, codepages, named DEFAULT associations, all old tuple bytes/duplicates, historical literal/NULL, original heap/partition/IN_ROW, exactly new LOB + ROW_OVERFLOW, ACL, statistics and unrelated objects')
                        committed=lab.state_columns(dst,names);stage='independent future typed probes'
                        h.check(lab.future_probe(dst,c),'independent native omission/default/explicit/NULL and original allocator preserved')
                        h.check(lab.state_columns(dst,names)==committed and native_stage(lab,dst,c,'C')==after,'all committed native state exact after future probe rollback')
                        state='committed'
            if state in ('closed','blocked'):
                h.check(lab.state_columns(dst,names)==initial and native_stage(lab,dst,c,'B')==before,'ineligible whole native target graph/rows/ACL/physical untouched')
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(dst)=='12' and
                native_stage(lab,src,c,'S')==source_native[c.name] and native_stage(lab,backup,c,'B')==restore_native[c.name],
                'actual source, physically independent restored backup and unrelated allocator/physical/ACL inventories exact')
            h.check(state==expected_result(mode,c,gap,late),'case exact expected outcome for dedicated proof mode')
            results.append({'case':c.name,'state':state,'terminal':diagnostic(outcome),'checks':h.N-start,'requiredHistoricalCells':c.required_cells,'lateNativeDiagnostic':late_diagnostic,
                'targetBeforeSha256':sql_diagnostic_digest(initial),'targetAfterSha256':sql_diagnostic_digest(lab.state_columns(dst,names))})
        except Exception as exc:
            findings={}
            for role,node,original in (('target',dst,initial),('source',src,source),('restore',backup,restored)):
                try:findings[role]=sql_endpoint_diagnostic(original,lab.state_columns(node,names))
                except Exception as e:findings[role]={'observed':False,'errorType':type(e).__name__}
            failures.append({'case':c.name,'stage':stage,'errorType':type(exc).__name__,'terminal':diagnostic(outcome),'readback':findings,'lateNativeDiagnostic':late_diagnostic})
            print('Failure:',failures[-1],flush=True);raise

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--gap-negative',action='store_true');p.add_argument('--late-negative',action='store_true');a=p.parse_args()
    if a.gap_negative or a.late_negative:assert a.case==[MAX_LARGE.name] and not (a.gap_negative and a.late_negative) and (not a.late_negative or a.mode=='admitted')
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated exact mixed MAX native suffix Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine='SqlServer';h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    cases=tuple(c for c in CASES if c.name==(a.case[0] if a.case else MAX_LARGE.name));assert len(cases)==1 and (not a.case or len(a.case)==1);c=cases[0];lab=LargeMaxLab(h) if c==MAX_LARGE else MixedLab(h);src,dst=lab.names;names=(c.name,)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-mixed-max-suffix-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];failures=[];made=False;log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create(c,is_source),'COMMIT');lab.insert(node,c,is_source)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        source_native={c.name:native_stage(lab,src,c,"S") for c in cases};restore_native={c.name:native_stage(lab,backup,c,"B") for c in cases}
        h.check(all(tokens_of(source_native[c.name])==lab.all_rows(src,c.name) and tokens_of(restore_native[c.name])==lab.all_rows(backup,c.name) for c in cases),"independent full byte tuple projections agree on source/restore")
        if c==MAX_LARGE:h.check(tokens_of(source_native[c.name])==lab.expected_source(src,c),'all three >8000 MAX source values independently reconstructed in every complete tuple, including duplicate row')
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored target shape and old data')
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
                        exercise(api,lab,cases,names,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader,source,restored,backup,source_native,restore_native,results,failures,a.gap_negative,a.late_negative)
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
        clean=inventory(h)==before;h.check(clean,'exact Docker inventory restored')
        receipt={'engine':engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'failures':failures,'gapNegative':a.gap_negative,'lateNegative':a.late_negative,'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert [(r['case'],r['state']) for r in results]==[(c.name,expected_result(a.mode,c,a.gap_negative,a.late_negative)) for c in cases] and not failures and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
