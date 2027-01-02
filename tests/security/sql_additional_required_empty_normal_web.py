#!/usr/bin/env python3
"""Ordinary Web extra-native required suffix on genuinely empty target; no gate edits."""
import argparse
from contextlib import ExitStack
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from column_direct_null_normal_web import sql_endpoint_diagnostic,sql_diagnostic_digest
from sql_additional_required_empty_native import RequiredLab,CASES,MAX
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_F1_SQL_ADDITIONAL_REQUIRED_EMPTY_WEB_ONLY'
LABEL='Independently reviewed SQL Server additional native required append on empty table'
DRAFT='Catalog-verified SQL Server additional native required append on empty table (application-only review)'
EVIDENCE='sqlAdditionalRequiredEmptyAppendEvidenceSha256'
ROWS='sqlAdditionalRequiredEmptyAppendHistoricalRows'
PHYSICAL='sqlAdditionalRequiredEmptyAppendPhysicalEffect'
FINITE_EFFECT='sql16_empty_required_preserve_allocation_units_v1'
MAX_EFFECT='sql16_empty_required_add_lob_and_row_overflow_units_v2'
MODES=('closed','finite-admitted','admitted')

def expected_eligible(mode,c):
    assert mode in MODES
    return mode!='closed' and c.negative!='nonempty' and (c.columns!=MAX or mode=='admitted')

def expected_effect(c):
    return MAX_EFFECT if c.columns==MAX else FINITE_EFFECT

def expected_result(mode,c):
    if c.negative=='nonempty' and mode!='closed':return 'nonempty-rejected'
    if not expected_eligible(mode,c):return 'closed'
    return 'late-review-rejected' if c.negative=='late' else 'committed'
# A committed row between review and normal Apply is deterministic. Fresh
# Export qualification occurs before the actual writer lock, so this is a
# distinct Web stale-review test, not the native lock-first race proof.
LATE_CODE='stale_plan'

def expected_sql(c):
    return f'ALTER TABLE [dbo].[{c.name}] ADD '+', '.join(f'[{name}] {typ} NOT NULL' for name,typ,_ in c.columns)+';'

def exact_command(actual,c):
    # The provider's generated SafeColumnDefinition and grouped ADD have
    # fixed quoting, punctuation, collation, ordinal and NOT NULL spelling.
    return actual.strip()==expected_sql(c)

def expected_artifact(c):
    return ("-- Application-only additional native required empty append review\n"
        "IF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\n"
        "THROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c))

def exact_artifact(actual,c):
    return actual.strip()==expected_artifact(c).strip()

def review(api,lab,c,selected,eligible):
    h=lab.h;status,res,p,r=preview(api,selected)
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal complete required suffix preview')
    ids=set(selected)
    h.check(len(ids)==len(p['requested'])==len(p['included'])==len(p['changes'])==len(selected) and
            set(p['requested'])==ids==set(p['included']) and not p['addedDependencies'] and not p['dependenciesAllowed'] and
            not p['destructiveAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],
            'exact complete selected suffix IDs, reviewed script and plan hashes, no extra or destructive operations')
    h.check(exact_artifact(p['script'],c),'exact grouped native ordered ADD NOT NULL with application-only standalone guard, no DEFAULT')
    h.check(all(x['selectionGranularity']==(LABEL if eligible else DRAFT) for x in p['changes']),'exact independent typed route or its closed draft')
    h.check(not r.get('existingRowsEffect'),'no historical fill/default/delete/rewrite effect approved')
    if eligible:
        ddl=r.get('ddl') or {}
        h.check(r['eligible'] is True and not r['destructive'] and exact_command(ddl.get('sql',''),c) and
                re.fullmatch('[0-9a-f]{64}',ddl.get(EVIDENCE,'')) is not None and type(ddl.get(ROWS)) is int and ddl[ROWS]==0 and
                ddl.get(PHYSICAL)==expected_effect(c) and r['source'] and r['target'] and r['source']!=r['target'],'exact native SQL, independent digest, observed historical row count zero and exact physical effect, distinct endpoint identities')
        h.check(any('actual complete native target count was zero at review' in w for w in p['warnings']),'review states zero-count observation must be rechecked under lock')
    else:h.check(r['eligible'] is False and r.get('ddl') is None,'closed or genuinely nonempty target cannot fall back to generic executable DDL')
    return r

def independent_insert(lab,c):
    # The native oracle hashes length and native bytes of every value, including
    # MAX payloads past 8000 bytes, with NULL and tuple boundaries, then rolls
    # back the complete typed insertion. Source is a separate endpoint.
    expected=lab.future_witness(lab.names[0],c)
    actual=lab.future_witness(lab.names[1],c,True)
    return bool(re.fullmatch('[0-9A-Fa-f]{64}',expected)) and actual==expected

def statistics(lab,node,name):
    n=lab.qname(name)
    return lab.admin(node,f"""SELECT s.stats_id,s.name,s.auto_created,s.user_created,s.no_recompute,s.has_filter,s.filter_definition,sc.stats_column_id,sc.column_id
FROM sys.stats s LEFT JOIN sys.stats_columns sc ON sc.object_id=s.object_id AND sc.stats_id=s.stats_id
WHERE s.object_id=OBJECT_ID(N'{n}') ORDER BY s.stats_id,sc.stats_column_id;""")

def physical_inventory(lab,node,names):
    return {n:(lab.allocation(node,n),statistics(lab,node,n)) for n in names}

def outcome_diagnostic(outcome):
    o=outcome if isinstance(outcome,dict) else {};state=o.get('state');code=o.get('code');count=o.get('changes')
    return {'state':state if state in ('committed','rejected','rolled_back','unknown') else None,
            'code':code if isinstance(code,str) and re.fullmatch('[a-zA-Z0-9_:]{1,128}',code) else None,
            'changes':count if type(count) is int and 0<=count<=1024 else None}

def exercise(api,lab,cases,names,mode,writer,reader,source,restored,backup,source_inventory,restore_inventory,results,failures):
    h=lab.h;src,dst=lab.names
    for c in cases:
        name=c.name;start=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,name)
        physical=lab.physical(dst,name);ordinal=lab.ordinal(dst,name);declarations=lab.declarations(dst,name)
        unrelated=lab.unrelated(dst,name,names);old_inventory=physical_inventory(lab,dst,names);allocation,stats=old_inventory[name];outcome=None;stage='compare'
        state=lambda:lab.state_columns(dst,names)
        try:
            api.compare('ddl');rr=selected_rows(api,lab,name,[n for n,_,_ in c.columns]);assert all(x['state']=='SourceOnly' for x in rr.values())
            selected=[rr[n]['differenceId'] or rr[n]['id'] for n,_,_ in reversed(c.columns)]
            eligible=expected_eligible(mode,c)
            if len(selected)>1:
                # The complete contiguous suffix is mandatory even if first
                # requested column alone would be legal native DDL.
                refused(api,h,selected[:-1],writer,name+' skipped first suffix ordinal')
                refused(api,h,selected[-1:],writer,name+' partial suffix')
                h.check(state()==initial,'partial/skipped ordinal selections leave raw target exact')
            stage='review'
            if not eligible and any(not x['selectable'] for x in rr.values()):
                refused(api,h,selected,writer,name)
                kind='nonempty-rejected' if mode!='closed' and c.negative=='nonempty' else 'closed'
            else:
                r=review(api,lab,c,selected,eligible)
                if not eligible:
                    code,err=api.req('apply',body(r,writer));h.check(code==409 and err.get('code')=='approval_invalid','ineligible complete review rejected before dispatcher')
                    h.check(api.req('status')[1].get('applyOutcome') is None,'no terminal dispatch')
                    kind='nonempty-rejected' if mode!='closed' and c.negative=='nonempty' else 'closed'
                else:
                    stage='approval negatives'
                    code,e=api.req('apply',body(r,writer,backupConfirmed=False));h.check(code==409 and e.get('code')=='confirmation_required','missing verified backup rejects before dispatch')
                    code,e=api.req('apply',body(r,writer,maintenanceConfirmed=False));h.check(code==409 and e.get('code')=='confirmation_required','missing exclusive maintenance rejects before dispatch')
                    code,e=api.req('apply',body(r,reader));h.check(code==409 and e.get('code')=='separate_writer','same comparison read principal rejects before dispatch')
                    code,current=api.req('review');h.check(code==200 and current['revisionId']==r['revisionId'] and state()==initial and physical_inventory(lab,dst,names)==old_inventory,'predispatch negatives preserve exact native state and usable approved revision')
                    if c.negative=='late':
                        stage='actual competing insert after review'
                        lab.tx(dst,lab.batch(f'INSERT INTO {lab.qname(name)}(id,keep) VALUES(17,NULL);'),'COMMIT')
                        competing=state()
                        h.check(lab.all_rows(dst,name)==('V00000011:N',) and lab.ordinal(dst,name)==ordinal and lab.declarations(dst,name)==declarations and physical_inventory(lab,dst,names)==old_inventory,'legitimate competing native row 17 committed after actual Web review')
                    stage='actual normal Apply'
                    code,_=api.req('apply',body(r,writer));h.check(code==202,'actual normal Apply accepted')
                    outcome=api.wait().get('applyOutcome');diag=outcome_diagnostic(outcome)
                    expected={'state':'rejected','code':LATE_CODE,'changes':0} if c.negative=='late' else {'state':'committed','code':'ok','changes':len(selected)}
                    h.check(diag==expected,'exact expected normal Apply terminal state/code/selected count')
                    api.assert_consumed(r,writer)
                    if c.negative=='late':
                        h.check(state()==competing and lab.physical(dst,name)==physical and lab.declarations(dst,name)==declarations and physical_inventory(lab,dst,names)==old_inventory,'late existing row preserved and no ALTER attempted; native lock-first proof remains separately qualified')
                        kind='late-review-rejected'
                    else:
                        stage='native committed readback'
                        api.compare('ddl');after=selected_rows(api,lab,name,[n for n,_,_ in c.columns]);h.check(all(x['state']=='Equal' for x in after.values()),'fresh normal comparison every exact appended column equal')
                        h.check(lab.ordinal(dst,name)[:len(ordinal)]==ordinal and lab.ordinal(dst,name)==lab.ordinal(src,name) and lab.catalog(dst,name)==lab.catalog(src,name) and lab.no_defaults(dst,name),'native exact ordered required suffix and source type/size/scale/collation equality, no copied DEFAULT')
                        h.check(lab.all_rows(dst,name)==old==() and lab.physical(dst,name)==physical and lab.declarations(dst,name).splitlines()[:len(ordinal)]==declarations.splitlines() and lab.high_water(dst,name)==len(lab.ordinal(src,name)) and lab.allocations_exact(allocation,lab.allocation(dst,name),c) and statistics(lab,dst,name)==stats,'old heap identity and prefix intact, exact finite retained/MAX exact new LOB + ROW_OVERFLOW units, native high-water/statistics unchanged except append; target genuinely empty, source row not copied')
                        post=state();post_inventory=physical_inventory(lab,dst,names);stage='independent future insertion probes'
                        lab.reject(dst,lab.batch(f'INSERT INTO {lab.qname(name)}(id,keep) VALUES(17,NULL);'),OWNER,'Msg 515')
                        h.check(state()==post and physical_inventory(lab,dst,names)==post_inventory,'future missing required value SQL Server 515 rejects; postcommit catalog and rows intact')
                        h.check(independent_insert(lab,c) and state()==post and physical_inventory(lab,dst,names)==post_inventory,'future complete explicit native tuple length/hash equals independent source bytes; rollback exact empty target and allocation inventory')
                        kind='committed'
            if kind in ('closed','nonempty-rejected'):
                h.check(state()==initial and physical_inventory(lab,dst,names)==old_inventory,'ineligible required suffix no target mutation or terminal dispatch')
            h.check(lab.unrelated(dst,name,names)==unrelated and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],
                    'all unselected raw objects, native rows, ACL and witness marker unchanged')
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and physical_inventory(lab,src,names)==source_inventory and physical_inventory(lab,backup,names)==restore_inventory,'actual source and physically independent restored baseline including allocations/statistics unchanged')
            current_inventory=physical_inventory(lab,dst,names)
            h.check(all(current_inventory[n]==a for n,a in old_inventory.items() if n!=name),'unselected fixture allocations/statistics unchanged')
            h.check(kind==expected_result(mode,c),'exact case outcome for dedicated requested proof mode')
            results.append({'case':name,'state':kind,'terminal':outcome_diagnostic(outcome),'checks':h.N-start,
                            'targetBeforeSha256':sql_diagnostic_digest(initial),'targetAfterSha256':sql_diagnostic_digest(state()),
                            'allocationBeforeSha256':sql_diagnostic_digest(allocation),'allocationAfterSha256':sql_diagnostic_digest(lab.allocation(dst,name))})
        except Exception as exc:
            findings={}
            for role,node,before in (('target',dst,initial),('source',src,source),('restore',backup,restored)):
                try:findings[role]=sql_endpoint_diagnostic(before,lab.state_columns(node,names))
                except Exception as read_error:findings[role]={'observed':False,'errorType':type(read_error).__name__}
            failures.append({'case':name,'stage':stage,'errorType':type(exc).__name__,'terminal':outcome_diagnostic(outcome),'readback':findings})
            print('Failure:',failures[-1],flush=True);raise

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=MODES,required=True);p.add_argument('--candidate',type=Path,required=True)
    p.add_argument('--src',required=True);p.add_argument('--case',choices=tuple(c.name for c in CASES),action='append');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable required empty normal Web selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    names=tuple(c.name for c in cases);root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-additional-required-empty-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=RequiredLab(h);src,dst=lab.names;made=False;results=[];failures=[];log=out/'web.log'
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        source_inventory=physical_inventory(lab,src,names);restore_inventory=physical_inventory(lab,backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independently restored baseline with exact initial native catalog and binary rows')
        h.check(all(lab.no_defaults(src,c.name) and lab.no_defaults(dst,c.name) and len(lab.all_rows(src,c.name))==1 and len(lab.all_rows(dst,c.name))==int(c.negative=='nonempty') for c in cases),'actual independent native source data, intended initial zero/nonzero target, no DEFAULT')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            sc=h.connection('SqlServer',sp,'dbcmp_reader',h.READ);tc=h.connection('SqlServer',tp,'dbcmp_reader',h.READ);writer=h.connection('SqlServer',tp,OWNER,h.WRITE)
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        api.connect('SqlServer',sc,tc);exercise(api,lab,cases,names,a.mode,writer,tc,source,restored,backup,source_inventory,restore_inventory,results,failures)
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
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'mode':a.mode,'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'requestedCases':names,
                     'results':results,'failures':failures,'checks':h.N,'completedMatrix':len(results)==len(cases) and not failures and [(r['case'],r['state']) for r in results]==[(c.name,expected_result(a.mode,c)) for c in cases],
                     'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,
                     'scope':'Normal Web additional required suffix no DEFAULT: finite and MAX separately scoped; competing committed row after review; native lock-first proof separate'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedMatrix'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
