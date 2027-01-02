#!/usr/bin/env python3
"""Normal direct NULL/NOT NULL Web qualification; exact native fixture reuse.

New gates stay separate from legacy ordinary/explicit ACL routes. Explicit
owner is a comparison credential only when actual bridge contract requires;
never grants rights, fills NULL or rebuilds a table.
"""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,normalize
from column_widen_normal_web import command_matches
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
import sql_direct_nullability_typed_native as S
import sql_direct_nullability_family_typed_native as SF
import pg_direct_null_typed_native as P
import pg_broad_direct_null_typed_native as PF
import pg_additional_direct_null_typed_native as PA
from native_snapshot_batch import SnapshotBatcher

SELECTOR='BLUEGATE_F1_DIRECT_NULL_WEB_ONLY'
PG_LABEL='Independent PostgreSQL direct nullability (typed review)'
PG_EVIDENCE='pgDirectNullProductEvidenceSha256'
PG_BASIC='pg_direct_null_commit_verified'
PG_BROAD='pg_broad_direct_commit_verified'
PG_ADDITIONAL='pg_additional_direct_commit_verified'
SQL_INCOMPATIBLE_CODE='native_direct_nullability_pre:native_nullability_historical_null'

@dataclass(frozen=True)
class Bridge:
    label:str
    evidence:str
    terminal:str
    owner_reader:bool=False
    def __post_init__(self):
        assert self.label and re.fullmatch('[A-Za-z][A-Za-z0-9_]*',self.evidence) and re.fullmatch('[A-Za-z0-9_:]+',self.terminal)

def expected_sql(lab,name,typ,tight,legacy=False):
    table=lab.qname(name)
    if lab.pg:return f'ALTER TABLE '+('' if legacy else 'ONLY ')+f'{table} ALTER COLUMN n '+('SET NOT NULL;' if tight else 'DROP NOT NULL;')
    return f'ALTER TABLE {table} ALTER COLUMN payload {typ} '+('NOT NULL;' if tight else 'NULL;')

def find(api,lab,name):
    code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={name}')
    assert code==200 and page['total']==len(page['rows'])
    n='n' if lab.pg else 'payload'
    found=[x['row'] for x in page['rows'] if x['row']['key']=={'kind':'Column','schema':lab.schema,'parent':name,'name':n}]
    assert len(found)==1
    return found[0]

def review(api,lab,name,typ,tight,identifier,bridge,admitted,legacy=False,legacy_acl=False):
    h=lab.h;status,res,p,r=preview(api,[identifier])
    h.check(status==202 and res['state']=='complete' and p is not None and r is not None,'normal single direct nullability preview complete')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and r['planHash']==p['planSha256'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact selected column, no dependencies/destruction, bound review/SQL hash')
    expected=expected_sql(lab,name,typ,tight,legacy)
    h.check(command_matches(p['script'],expected,True),'displayed single exact direct NULL/NOT NULL SQL; no fill or rebuild')
    if not admitted:
        h.check(r['eligible'] is False and r.get('ddl') is None,'new gate closed, no generic execution fallback')
        return r
    ddl=r.get('ddl') or {}
    h.check(r['eligible'] and not r['destructive'] and command_matches(ddl.get('sql',''),expected),'normal exact reviewed executable direct nullability SQL only')
    h.check(not r.get('existingRowsEffect'),'direct NULL route does not request filling or changing old values')
    if not legacy:
        h.check(p['changes'][0]['selectionGranularity']==bridge.label and re.fullmatch('[0-9a-f]{64}',ddl.get(bridge.evidence,'')) and r['source'] and r['target'] and r['source']!=r['target'],'exact native evidence/label and distinct endpoint identities, no generic fallback')
    else:
        h.check(bridge.evidence not in ddl,'legacy route did not masquerade as new native direct bridge')
        if lab.pg:h.check(ddl.get('requiredDatabasePrincipal')==OWNER,'legacy PG exact ordinary owner-bound route')
        elif legacy_acl:
            h.check(p['changes'][0]['selectionGranularity'].startswith('sql16-explicit-acl-int-v1:'),'old separately-reviewed SQL explicit ACL route retained')
        else:
            label='Independent reviewed integer nullability tightening' if tight else 'Independent reviewed integer nullability relaxation'
            h.check(p['changes'][0]['selectionGranularity']==label,'old ordinary integer direct route retained')
    return r

def auth(api,lab,reviewed,writer,reader,state):
    h=lab.h;before=state()
    code,e=api.req('apply',body(reviewed,writer,backupConfirmed=False))
    h.check(code==409 and e.get('code')=='confirmation_required','missing backup confirms rejected before dispatch')
    code,e=api.req('apply',body(reviewed,reader))
    h.check(code==409 and e.get('code')=='separate_writer','same comparison credential refused before dispatch')
    code,current=api.req('review')
    h.check(code==200 and current['revisionId']==reviewed['revisionId'] and state()==before,'predispatch rejection preserves exact revision and native state')

def apply(api,h,r,writer,terminal):
    result=api.apply(r,writer,'committed')
    h.check(result.get('changes')==1 and result.get('code')==terminal,'actual exact direct nullability committed terminal')
    api.assert_consumed(r,writer)

def seed_pg_many(lab,cases,module):
    first=cases[0];module.seed(lab,first)
    for name in cases[1:]:
        typ,tight,values=module.CASES[name][:3];n=lab.qname(name)
        for node,source in ((lab.names[0],True),(lab.names[1],False)):
            required=tight if source else not tight
            # Exact same source/target shape and ACLs as prior native seed;
            # only avoids recreating the shared negative fixture namespace.
            lab.tx(node,f"CREATE TABLE {n}(n {typ} {'NOT NULL' if required else 'NULL'}, sentinel integer NULL, flag boolean NULL); INSERT INTO {n} VALUES {values}; GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(sentinel) ON {n} TO dbcmp_reader;",'COMMIT')
            if source:lab.tx(node,f"UPDATE {n} SET sentinel=777 WHERE sentinel IS NOT NULL;",'COMMIT')

def pg_state(lab,node,names):
    return (lab.state_columns(node,names),tuple(lab.raw_affected(node,n,False) for n in names),tuple(lab.permissions(node,n) for n in names))

def pg_values(lab,node,name,broad):return lab.binary_rows(node,name) if broad else lab.all_rows(node,name)

def negative(api,lab,name,writer,state,allow_engine_rejection=False,bridge=None):
    h=lab.h;api.compare('ddl');rr=find(api,lab,name);assert rr['state']=='Different'
    previous=state();identifier=rr['differenceId'] or rr['id']
    if not allow_engine_rejection:
        refused(api,h,[identifier],writer,name)
    else:
        status,res,p,r=preview(api,[identifier])
        # Incompatible data can be rejected at native review or by the
        # legitimate writer's lock-first guard. Never accept generic fill.
        if status==202 and p is not None and r.get('eligible'):
            ddl=r.get('ddl') or {}
            h.check(command_matches(ddl.get('sql',''),expected_sql(lab,name,'integer' if lab.pg else 'int',True)) and not r.get('existingRowsEffect'),'incompatible NULL reviewed as direct no-fill only')
            h.check(bridge is not None and re.fullmatch('[0-9a-f]{64}',ddl.get(bridge.evidence,'')) is not None,'incompatible direct attempt uses exact typed guard, not generic route')
            code,_=api.req('apply',body(r,writer));h.check(code==202,'incompatible direct guard entered')
            outcome=api.wait()['applyOutcome'];h.check(outcome['state']=='rejected' and outcome['changes']==0 and outcome['code']==('pg_direct_null_product_preflight' if lab.pg else SQL_INCOMPATIBLE_CODE),'incompatible existing NULL refuses at exact native preflight; no mutation')
            api.assert_consumed(r,writer)
        elif status==202 and p is None:h.check(res['state']=='blocked' and not res['hasPreview'],'incompatible existing NULL blocked before review')
        elif status!=202:h.check(status in (400,409,422) and isinstance(res.get('code'),str),'incompatible selection denied before dispatch')
        else:
            h.check(not r['eligible'] and r.get('ddl') is None,'incompatible direct review ineligible')
            api.apply(r,writer,'export-only')
    h.check(state()==previous,name+' exact target data/catalogue unchanged')

SQL_LABEL='Independently reviewed SQL Server native direct nullability'
SQL_EVIDENCE='sqlNativeNullabilityEvidenceSha256'

class LegacySqlLab(S.NullLab):
    def __init__(self,h,acl):
        super().__init__(h)
        self.cases=(S.Case('bg_sql_legacy_null_set','int',True,acl=acl,indexed=False),S.Case('bg_sql_legacy_null_drop','int',False,acl=acl,indexed=False))
    def seed(self,node,c,source):
        n=self.qname(c.name);required=c.tight if source else not c.tight
        vals='(99)' if source else '(-7),(-7),(2147483647)'
        self.tx(node,self.batch(f'CREATE TABLE {n}(payload int '+('NOT NULL' if required else 'NULL')+f'); INSERT INTO {n} VALUES {vals};'),'COMMIT')
        if c.acl:self.admin(node,f'GRANT SELECT ON OBJECT::{n}(payload) TO dbcmp_acl_probe; GRANT UPDATE ON OBJECT::{n} TO dbcmp_writer;',False)
    def all_rows(self,node,name):
        n=self.qname(name)
        return tuple(sorted(self.admin(node,f"SELECT CASE WHEN payload IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),payload),2) END FROM {n};").splitlines()))

class LegacyPgLab(P.NullLab):
    def __init__(self,h,acl):
        super().__init__(h);self.acl=acl;self.legacy_names=('bg_col_legacy_null_set','bg_col_legacy_null_drop')
    def qname(self,name):
        assert name in self.legacy_names
        return self.schema+'.'+name
    def seed(self):
        for node,source in ((self.names[0],True),(self.names[1],False)):
            if self.acl:self.admin(node,'GRANT USAGE ON SCHEMA bg_id_scope TO dbcmp_reader;',False)
            for i,name in enumerate(self.legacy_names):
                n=self.qname(name);required=(i==0) if source else (i!=0)
                self.tx(node,f'CREATE TABLE {n}(n integer '+('NOT NULL' if required else 'NULL')+'); INSERT INTO '+n+(' VALUES (99);' if source else ' VALUES (-7),(-7),(2147483647);')+(f' GRANT SELECT ON {n} TO dbcmp_reader;' if self.acl else ''),'COMMIT')

def sql_diagnostic_digest(value):
    return hashlib.sha256(json.dumps(value,ensure_ascii=True,sort_keys=True,separators=(',',':')).encode('utf-8')).hexdigest()
def sql_terminal_diagnostic(outcome,expected_state,expected_code,expected_count):
    o=outcome if isinstance(outcome,dict) else {};state=o.get('state');code=o.get('code');n=o.get('changes')
    known={'committed','rejected','rolled_back','unknown'}
    general={'ok','execution_unconfirmed','execution_cancelled','endpoint_changed','stale_plan','separate_writer','approval_invalid','destination_identity','confirmation_required','apply_unconfirmed','plan_blocked'}
    safe=code if isinstance(code,str) and len(code)<=128 and (code in general or re.fullmatch(r'(?:native_(?:direct_)?nullability|sql_(?:explicit_acl|nullability|fill))_[a-z_0-9]+(?::[a-z_0-9]+)?',code)) else None
    return {'expected':{'state':expected_state,'code':expected_code,'changes':expected_count},
            'actual':{'state':state if isinstance(state,str) and state in known else 'unreported','code':safe,
                      'unrecognizedCodeSha256':sql_diagnostic_digest(code) if code is not None and safe is None else None,
                      'changes':n if type(n) is int and 0<=n<=1000000 else None}}
def sql_endpoint_diagnostic(previous,current):
    # Compare the original full native oracle, preserving all rows/ordinals,
    # actual native table/index IDs, catalogues and database/server ACL.
    # Export only hashes, equality flags, and bounded counts.
    old={r[0]:r[1:] for r in previous[1]};new={r[0]:r[1:] for r in current[1]}
    same_names=set(old)==set(new)
    def eq(i):return same_names and all(old[k][i]==new[k][i] for k in old)
    return {'observed':True,'fullStateEqual':previous==current,'rawGlobalCatalogEqual':previous[0][0][0]==current[0][0][0],
            'globalSecurityEqual':previous[0][0][1:3]==current[0][0][1:3],'markerEqual':previous[0][1]==current[0][1],
            'allNativePhysicalEqual':eq(0),'allOrdinalHighWaterEqual':eq(1),'allNativeLogicalCatalogEqual':eq(2),'allCompleteRowsEqual':eq(3),
            'beforeStateSha256':sql_diagnostic_digest(previous),'observedStateSha256':sql_diagnostic_digest(current),
            'beforeRowsSha256':sql_diagnostic_digest(tuple((k,old[k][3]) for k in sorted(old))),
            'observedRowsSha256':sql_diagnostic_digest(tuple((k,new[k][3]) for k in sorted(new))),
            'beforeCatalogSha256':sql_diagnostic_digest(tuple((k,old[k][2]) for k in sorted(old))),
            'observedCatalogSha256':sql_diagnostic_digest(tuple((k,new[k][2]) for k in sorted(new))),
            'observedTableCount':len(new)}
def sql_failure_readback(lab,name,names,initial,source,restored,backup,old_components):
    findings={}
    for role,node,prior in (('target',lab.names[1],initial),('source',lab.names[0],source),('restore',backup,restored)):
        try:
            current=lab.state_columns(node,names);findings[role]=sql_endpoint_diagnostic(prior,current)
            if role=='target':
                before_item=next(x for x in prior[1] if x[0]==name);actual=next(x for x in current[1] if x[0]==name)
                desired=next(x for x in source[1] if x[0]==name)
                findings[role].update({'selectedCompleteRowsEqual':before_item[4]==actual[4],
                    'selectedPhysicalEqual':before_item[1]==actual[1],'selectedNativeDesiredCatalogEqual':desired[3]==actual[3]})
                try:
                    components=lab.components(node,name)
                    findings[role].update({'selectedComponentsObserved':True,'selectedComponentsEqual':components==old_components,
                        'selectedBeforeComponentSha256':sql_diagnostic_digest(old_components),'selectedObservedComponentSha256':sql_diagnostic_digest(components)})
                except Exception as e:findings[role].update({'selectedComponentsObserved':False,'selectedComponentsReadErrorType':type(e).__name__})
        except Exception as e:
            # No conclusion from unreadable endpoint; continue independent
            # source/restore observations without repeating any DDL.
            findings[role]={'observed':False,'errorType':type(e).__name__}
    return findings

def sql_exercise(api,lab,cases,names,mode,bridge,source,restored,backup,source_conn,target_conn,owner_conn,writer,legacy,results):
    h=lab.h;src,dst=lab.names;assert isinstance(results,list);auth_done=False
    for c in cases:
        start=h.N
        # Only the separately qualified explicit ACL comparison uses the
        # actual owner read credential; writer remains distinct nonadmin.
        read=owner_conn if c.acl and (legacy or bridge.owner_reader) else target_conn
        api.connect('SqlServer',source_conn,read)
        state=lambda:lab.state_columns(dst,names)
        initial=state();old=lab.all_rows(dst,c.name);physical=lab.physical(dst,c.name);components=lab.components(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
        outcome=None
        expected_state='committed';expected_code='ok' if legacy else bridge.terminal;expected_count=1
        if c.incompatible:
            expected_state='rejected';expected_code=SQL_INCOMPATIBLE_CODE;expected_count=0
        elif c.acl and not legacy and not bridge.owner_reader or mode=='closed' and not legacy:
            expected_state='blocked';expected_code=None;expected_count=0
        try:
            if c.incompatible:
                negative(api,lab,c.name,writer,state,bridge.owner_reader and mode=='admitted',bridge);kind='blocked'
            elif c.acl and not legacy and not bridge.owner_reader:
                # Ordinary-only scoped run must not claim explicit ACL coverage.
                negative(api,lab,c.name,writer,state,False,bridge);kind='acl-scope-blocked'
            else:
                if c.acl and not legacy and bridge.owner_reader:
                    # Exact explicit ACL scopes require the genuine destination
                    # DB owner reference at comparison, not just metadata access.
                    # First prove the already-provisioned ordinary reader cannot
                    # qualify it; then reconnect with the independent owner.
                    api.connect('SqlServer',source_conn,target_conn)
                    api.compare('ddl');rr=find(api,lab,c.name);assert rr['state']=='Different'
                    refused(api,h,[rr['differenceId'] or rr['id']],writer,c.name+' missing actual owner reference')
                    h.check(state()==initial,'ordinary metadata reader cannot qualify explicit ACL; raw target untouched')
                    api.connect('SqlServer',source_conn,owner_conn)
                api.compare('ddl');rr=find(api,lab,c.name);assert rr['state']=='Different'
                identifier=rr['differenceId'] or rr['id'];admitted=mode=='admitted' or legacy
                if not admitted and not rr['selectable']:
                    refused(api,h,[identifier],writer,c.name);kind='closed'
                else:
                    r=review(api,lab,c.name,c.kind,c.tight,identifier,bridge,admitted,legacy,legacy and c.acl)
                    if not admitted:
                        api.apply(r,writer,'export-only');kind='closed'
                    else:
                        if not auth_done:auth(api,lab,r,writer,read,state);auth_done=True
                        code,_=api.req('apply',body(r,writer));h.check(code==202,'apply accepted')
                        outcome=api.wait().get('applyOutcome')
                        h.check(isinstance(outcome,dict) and outcome.get('state')=='committed','apply terminal committed')
                        h.check(outcome.get('changes')==1 and outcome.get('code')==('ok' if legacy else bridge.terminal),'actual exact direct nullability committed terminal')
                        api.assert_consumed(r,writer)
                        api.compare('ddl');h.check(find(api,lab,c.name)['state']=='Equal','fresh normal direct NULL comparison equal')
                        h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==old and lab.physical(dst,c.name)==physical and lab.components(dst,c.name)==components,'exact old full tuple values and physical/default/check/index identities retained')
                        n=lab.qname(c.name)
                        sql=f'INSERT INTO {n}(payload) VALUES (NULL);' if legacy and not getattr(c,'empty',False) else f'INSERT INTO {n}(id,payload,keep) VALUES (9191,NULL,0);'
                        if c.tight:lab.reject(dst,lab.batch(sql),OWNER,'515')
                        else:lab.tx(dst,lab.batch(sql),'ROLLBACK')
                        h.check(lab.all_rows(dst,c.name)==old,'independent future NULL semantics and rollback exact')
                        h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'unselected native objects, ACL/roles, rows and marker exact')
                        kind='committed'
            if kind!='committed':h.check(state()==initial,'nonadmitted/negative actual target untouched')
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'source and independently restored baseline untouched')
            results.append({'case':c.name,'state':kind,'checks':h.N-start})
        except Exception as failed:
            if outcome is None:
                # A failing assertion in a negative route may have received
                # a terminal before the helper raised. Status is read-only.
                try:outcome=api.req('status')[1].get('applyOutcome')
                except Exception:outcome=None
            diagnosis={'terminal':sql_terminal_diagnostic(outcome,expected_state,expected_code,expected_count),
                'nativeReadback':sql_failure_readback(lab,c.name,names,initial,source,restored,backup,components),
                'failureType':type(failed).__name__,'qualificationPassed':False}
            results.append({'case':c.name,'state':'failed','checks':h.N-start,'diagnostics':diagnosis})
            print('DIAGNOSTIC direct SQL nullability '+json.dumps(diagnosis,ensure_ascii=True),flush=True)
            raise
    return results

def pg_exercise(api,lab,cases,module,names,mode,bridge,source,restored,backup,reader,writer,legacy,results):
    h=lab.h;src,dst=lab.names;assert isinstance(results,list);auth_done=False
    state=lambda:pg_state(lab,dst,names)
    if not legacy:
        for i,n in enumerate(module.NEG):
            start=h.N
            negative(api,lab,n,writer,state,i==0 and mode=='admitted',bridge)
            results.append({'case':n,'state':'blocked','checks':h.N-start})
    for i,n in enumerate(cases):
        start=h.N;initial=state();old=pg_values(lab,dst,n,module in (PF,PA) and not legacy)
        acl=lab.permissions(dst,n);raw=lab.raw_affected(dst,n,True);physical=lab.physical(dst,n);native=lab.selected_native(dst,n)
        siblings=lab.sibling_revisions(dst,n) if module in (PF,PA) and not legacy else None
        unrelated=lab.unrelated(dst,n,names);typ,tight=('integer',i==0) if legacy else module.CASES[n][:2]
        api.compare('ddl');rr=find(api,lab,n);assert rr['state']=='Different'
        identifier=rr['differenceId'] or rr['id'];admitted=mode=='admitted' or legacy
        if not admitted and not rr['selectable']:
            refused(api,h,[identifier],writer,n);kind='closed'
        else:
            r=review(api,lab,n,typ,tight,identifier,bridge,admitted,legacy)
            if not admitted:
                api.apply(r,writer,'export-only');kind='closed'
            else:
                if not auth_done:auth(api,lab,r,writer,reader,state);auth_done=True
                apply(api,h,r,writer,'ok' if legacy else bridge.terminal)
                api.compare('ddl');h.check(find(api,lab,n)['state']=='Equal','fresh normal direct NULL comparison equal')
                after=lab.selected_native(dst,n)
                h.check(after.split('|')[0]==('t' if tight else 'f') and native.split('|')[0]!=after.split('|')[0],'native attnotnull changed exact direction')
                if module in (PF,PA) and not legacy:
                    old_rev,new_rev=native.split('|'),after.split('|')
                    h.check(len(old_rev)==len(new_rev)==4 and old_rev[1]==new_rev[1] and old_rev[2]!=new_rev[2] and old_rev[3]!=new_rev[3],
                        'native stable attoptions and independently revised xmin/ctid')
                if module in (PF,PA) and not legacy:h.check(lab.sibling_revisions(dst,n)==siblings,'all sibling native attribute revisions unchanged')
                h.check(lab.catalog(src,n)==lab.catalog(dst,n) and pg_values(lab,dst,n,module in (PF,PA) and not legacy)==old and lab.raw_affected(dst,n,True)==raw and lab.permissions(dst,n)==acl and lab.physical(dst,n)==physical,'native complete values, physical heap, other metadata and ACL exactly preserved')
                q=f'INSERT INTO {lab.qname(n)}(n) VALUES (NULL);' if legacy else f'INSERT INTO {lab.qname(n)}(n,sentinel,flag) VALUES(NULL,9191,true);'
                if tight:lab.reject(dst,q,OWNER,'null value')
                else:lab.tx(dst,q,'ROLLBACK')
                h.check(pg_values(lab,dst,n,module in (PF,PA) and not legacy)==old,'independent future NULL insertion semantics, no persisted probe')
                h.check(lab.unrelated(dst,n,names)==unrelated and lab.security(dst)==initial[0][0][0][1] and lab.marker(dst)==initial[0][0][1],'unrelated native rows/catalogue ACL and marker unchanged')
                kind='committed'
        if kind!='committed':h.check(state()==initial,'nonadmitted native target exact')
        h.check(pg_state(lab,src,names)==source and pg_state(lab,backup,names)==restored,'source and actual physically restored backup unchanged')
        results.append({'case':n,'state':kind,'checks':h.N-start})
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=('SqlServer','PostgreSql'),required=True);p.add_argument('--scope',choices=('initial','families','compatible','families-acl','legacy','legacy-acl','legacy-empty','pg-additional','pg-direct-extension'),required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append')
    p.add_argument('--label');p.add_argument('--evidence-key');p.add_argument('--terminal-code');p.add_argument('--acl-target-owner',action='store_true');p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable direct NULL normal Web selector required')
    pg=a.engine=='PostgreSql';legacy=a.scope.startswith('legacy');acl=a.scope=='legacy-acl'
    compatible=a.scope in ('compatible','families-acl')
    if pg and (compatible or a.acl_target_owner or a.scope=='legacy-empty'):p.error('SQL explicit ACL owner reference scope only')
    if not pg and a.scope in ('pg-additional','pg-direct-extension'):p.error('PostgreSQL additional scalar scope only')
    extension=pg and a.scope=='pg-direct-extension'
    families=a.scope in ('families','families-acl') or extension
    additional=pg and a.scope=='pg-additional'
    bridge=Bridge(a.label or (PG_LABEL if pg else SQL_LABEL),a.evidence_key or (PG_EVIDENCE if pg else SQL_EVIDENCE),
                  a.terminal_code or (PG_ADDITIONAL if additional else PG_BROAD if pg and families else PG_BASIC if pg else 'ok'),a.acl_target_owner or compatible)
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if pg else h.SQL_IMAGE]);before=inventory(h)
    module=(PA if additional else PF if families else P) if pg else (SF if families else S)
    if pg:
        lab=LegacyPgLab(h,acl) if legacy else module.NullLab(h)
        all_cases=lab.legacy_names if legacy else tuple(PF.EXTENSION_CASES if extension else PF.STANDARD_CASES if module is PF else module.CASES)
        cases=tuple(x for x in all_cases if not a.case or x in a.case);names=cases if legacy else (*cases,*module.NEG)
    else:
        lab=SF.FamilyLab(h) if a.scope=='legacy-empty' else LegacySqlLab(h,acl) if legacy else SF.FamilyLab(h) if families else S.NullLab(h)
        cases=tuple(c for c in lab.cases if (a.scope!='legacy-empty' or getattr(c,'empty',False)) and (not a.case or c.name in a.case));names=tuple(c.name for c in cases)
    assert cases and (not a.case or len(cases)==len(a.case))
    if legacy:assert not a.case,'run both directions of each legacy profile together'
    src,dst=lab.names;out=Path(tempfile.mkdtemp(prefix='f103-direct-null-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);made=False;results=[];failure=None;log=out/'web.log'
    batcher=SnapshotBatcher(lab) if a.batch_snapshots else None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(a.engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        if pg:
            if legacy:lab.seed()
            else:seed_pg_many(lab,cases,module)
        else:
            for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if batcher is not None:lab.state_columns=batcher
        state=(lambda node:pg_state(lab,node,names)) if pg else (lambda node:lab.state_columns(node,names))
        source,restored=state(src),state(backup)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored target logical shape and exact native tuple values')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(a.engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            source_conn=h.connection(a.engine,sp,'dbcmp_reader',h.READ);target_conn=h.connection(a.engine,tp,'dbcmp_reader',h.READ);writer=h.connection(a.engine,tp,OWNER,h.WRITE)
            owner_conn=None if pg else h.connection(a.engine,tp,'dbcmp_owner',lab.owner_password)
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        if pg:
                            api.connect(a.engine,source_conn,target_conn)
                            pg_exercise(api,lab,cases,module,names,a.mode,bridge,source,restored,backup,target_conn,writer,legacy,results)
                        else:sql_exercise(api,lab,cases,names,a.mode,bridge,source,restored,backup,source_conn,target_conn,owner_conn,writer,legacy,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    except Exception as e:
        failure=type(e).__name__;raise
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,lab.nonce,*lab.markers,*([] if pg else [lab.owner_password])):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact owned Docker inventory restored')
        receipt={'engine':a.engine,'scope':a.scope,'mode':a.mode,'candidateCommit':frozen[0],'src':a.src,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'snapshotBatching':batcher.receipt() if batcher is not None else None,'results':results,'failureType':failure,'completedMatrix':failure is None and len(results)==len(cases)+(len(module.NEG) if pg and not legacy else 0),'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases)+(len(module.NEG) if pg and not legacy else 0) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
