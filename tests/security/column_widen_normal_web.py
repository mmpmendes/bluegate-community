#!/usr/bin/env python3
"""Test-only normal Web scalar widening reference, exact native before/after.

New bridge field names are deliberately not inferred. An admitted run must
specify its frozen contract (evidence/label/rewrite confirmation and effect);
legacy compatibility uses previously qualified known path. No generic SQL
fallback, no product gate edits.
"""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass, replace
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import urllib.request

from column_widen_native_reference import WidenLab, SQL_CASES, SQL_EXTRA_INTEGER_CASES, PG_CASES, canonical_rows, digest
from pg_scalar_widen_extra_typed_native import EXTRA_CASES, ELIGIBLE as PG_EXTRA, EXPECTED_REWRITE as PG_EXTRA_REWRITE
from column_append_normal_web import body, preview, refused, normalize
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER, inventory

SELECTOR='BLUEGATE_F1_COLUMN_WIDEN_WEB_ONLY'
LEGACY='bg_col_widen_legacy'
REVERSE='bg_col_widen_reverse'
STALE='bg_col_widen_stale'
PG_BIGINT='bg_col_widen_bigint'
OLD_SQL_LABEL='Independent reviewed finite widening (fresh physical and statistics evidence required)'
SQL_LEGACY_CASES=frozenset(('bg_sql_widen_varchar','bg_sql_widen_nvarchar',LEGACY,STALE))
PG_WIDEN_LABEL='Independent PostgreSQL native scalar widening (typed review)'
SQL_WIDEN_LABEL='Independently reviewed SQL Server native widening'

@dataclass(frozen=True)
class Bridge:
    evidence:str
    label:str
    terminal:str
    rewrite_confirm:str
    rewrite_effect_path:str
    required_value:object=True
    not_required_value:object=False
    def __post_init__(self):
        assert re.fullmatch('[A-Za-z][A-Za-z0-9_]*',self.evidence) and re.fullmatch('[A-Za-z][A-Za-z0-9_]*',self.rewrite_confirm)
        assert re.fullmatch(r'[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)*',self.rewrite_effect_path)
        assert self.label and re.fullmatch('[a-zA-Z0-9_:]{1,128}',self.terminal)
        assert self.required_value!=self.not_required_value
    def effect(self,r):
        v=r
        for i,name in enumerate(self.rewrite_effect_path.split('.')):
            assert isinstance(v,dict)
            if name not in v:
                assert i==len(self.rewrite_effect_path.split('.'))-1 and self.not_required_value is None
                return None
            v=v[name]
        return v

class WebWidenLab(WidenLab):
    def __init__(self,h,engine,include_bigint=False,include_extra=False,include_sql_extra_integer=False):
        super().__init__(h,engine,include_sql_extra_integer)
        selected=tuple(c for c in PG_CASES if include_bigint or c.name!=PG_BIGINT) if self.pg else SQL_CASES
        if self.pg and include_extra:selected+=EXTRA_CASES
        if include_sql_extra_integer:selected+=SQL_EXTRA_INTEGER_CASES
        base=selected[0]
        if self.pg:
            self.legacy=replace(base,name=LEGACY,old_type='character varying(12)',new_type='character varying(48)',nullable=False,with_id=False)
            self.reverse=replace(base,name=REVERSE,old_type='character varying(32)',new_type='character varying(8)',old_values=("'longer than eight'","'small'"),new_value="'tiny'")
        else:
            self.legacy=replace(base,name=LEGACY,old_type='varchar(8)',new_type='varchar(16)',new_value="'longer value'")
            self.reverse=replace(base,name=REVERSE,old_type='varchar(32)',new_type='varchar(8)',old_values=("'longer than eight'","'small'"),new_value="'tiny'")
        self.stale=replace(base,name=STALE)
        self.cases=selected+(self.legacy,self.reverse,self.stale)
    def expected_sql(self,c):
        n=self.qname(c.name)
        if self.pg:
            t={'integer':'pg_catalog.int4','bigint':'pg_catalog.int8'}.get(c.new_type)
            if t is None:
                if m:=re.fullmatch(r'character varying\((\d+)\)',c.new_type):
                    t='pg_catalog.varchar('+m.group(1)+')'
                elif m:=re.fullmatch(r'numeric\((\d+),(-?\d+)\)',c.new_type):
                    t='pg_catalog.numeric('+m.group(1)+','+m.group(2)+')'
                elif m:=re.fullmatch(r'(time|timestamp)\((\d+)\) (without|with) time zone',c.new_type):
                    kind,scale,zone=m.groups()
                    assert kind=='timestamp' or zone=='without'
                    t='pg_catalog.'+('timestamptz' if zone=='with' else kind)+'('+scale+')'
                else:raise AssertionError('unqualified PostgreSQL widening type')
            return f'ALTER TABLE {n} ALTER COLUMN payload TYPE {t};'
        typ=c.new_type
        if c.family in ('character','unicode'):
            coll=self.admin(self.names[0],f"SELECT collation_name FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') AND name=N'payload';")
            assert re.fullmatch('[A-Za-z0-9_]+',coll)
            typ+=' COLLATE '+coll
        return f'ALTER TABLE {n} ALTER COLUMN payload {typ}'+(' NULL' if c.nullable else ' NOT NULL')+';'

def rewrite(case):
    # All proved SQL native integer/numeric/temporal recuts require explicit
    # may-rewrite consent. PG same-zone time/timestamp precision preserves
    # representation; PG scale and integer changes require native rewrite.
    if case.name in PG_EXTRA_REWRITE:return PG_EXTRA_REWRITE[case.name]
    return case.family in ('integer','numeric') or case.family=='temporal' and not case.with_id

def row(api,lab,c):
    code,page=api.req(f'ddl/page?filter=All&offset=0&limit=100&search={c.name}')
    assert code==200 and page['total']==len(page['rows'])
    rows=[x['row'] for x in page['rows'] if x['row']['key']=={'kind':'Column','schema':lab.schema,'name':'payload','parent':c.name}]
    assert len(rows)==1
    return rows[0]

def command_matches(actual,expected,display=False,legacy_sql_display=False):
    # Extract only ALTER TABLE clauses; never confuse required guard text
    # with executable typed SQL, nor accept an extra ALTER or mutation.
    if legacy_sql_display:
        assert display
        # Exact one literal sp_executesql wrapper is the historical SQL
        # ModuleExport display shape. The surrounding fixed transaction/SET
        # guards are not commands selected by the user. No dynamic arguments,
        # second EXEC, extra mutation, or embedded SQL statement is accepted.
        wrappers=re.findall(r"(?im)^\s*EXEC sys\.sp_executesql N'((?:''|[^'])*)';[ \t]*$",actual)
        if len(wrappers)!=1:return False
        if normalize(wrappers[0].replace("''","'"))!=normalize(expected):return False
        remainder=re.sub(r"(?im)^\s*EXEC sys\.sp_executesql N'(?:''|[^'])*';[ \t]*$",'',actual,count=1)
        allowed={"SET XACT_ABORT ON;","SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;","SET ANSI_NULLS ON;","SET ANSI_PADDING ON;","SET ANSI_WARNINGS ON;","SET ARITHABORT ON;","SET CONCAT_NULL_YIELDS_NULL ON;","SET QUOTED_IDENTIFIER ON;","SET NUMERIC_ROUNDABORT OFF;","IF DB_NAME() <> N'dbcmp' THROW 50000, 'Review target database', 1;","BEGIN TRY","BEGIN TRANSACTION;","COMMIT;","END TRY","BEGIN CATCH","IF @@TRANCOUNT > 0 ROLLBACK;","THROW;","END CATCH;"}
        return all(not line.strip() or line.strip().startswith('--') or line.strip() in allowed for line in remainder.splitlines())
    lines='\n'.join(line.removeprefix('-- ') for line in actual.splitlines()) if display else actual
    clauses=re.findall(r'(?im)^[ \t]*ALTER\s+TABLE\s+[^;]+;',lines)
    if len(clauses)!=1 or normalize(clauses[0])!=normalize(expected):return False
    remainder=lines.replace(clauses[0],'',1)
    if re.search(r'(?im)^\s*(?:INSERT|UPDATE|DELETE|MERGE|DROP|CREATE|TRUNCATE|ALTER)\s+',remainder):return False
    return True

def safe_review_diagnostic(case,expected,plan,review):
    # Static fixture names only; do not print full review, physical endpoint
    # identities, raw runtime guard SQL or any connection/credential text.
    d=review.get('ddl') or {};sql=d.get('sql') or ''
    reason=review.get('reason')
    known_reasons={
        'This DDL is export-only. Review the generated SQL and its dependencies before manual execution.',
        'Actual destination identity could not be established; export only.',
        'Exact native widening review is not bound to physical endpoints.',
        'Exact reviewed scalar widening metadata is not bound to physical endpoints.',
    }
    safe_reason=reason if reason is None or reason in known_reasons else '[redacted reason sha256:'+hashlib.sha256(str(reason).encode()).hexdigest()+']'
    # Widening of one fixture column only, with a bounded structural grammar.
    # No quotes/literals, identifiers other than the exact fixture, or
    # subsequent SQL statements can appear in printed output.
    n=re.escape(case.name)
    alter=r'(?im)^[ \t]*(?:-- )?(ALTER TABLE (?:\[dbo\]\.|dbo\.|"bg_id_scope"\.|bg_id_scope\.)(?:\['+n+r'\]|"'+n+r'"|'+n+r') ALTER COLUMN (?:\[payload\]|"payload"|payload) (?:TYPE )?(?:pg_catalog\.)?[A-Za-z0-9]+(?:\([0-9]+(?:,-?[0-9]+)?\))?(?: COLLATE [A-Za-z0-9_]+)?(?: NOT NULL| NULL)?;)'
    seen=re.findall(alter,sql)
    allowed_labels={OLD_SQL_LABEL,SQL_WIDEN_LABEL,PG_WIDEN_LABEL,'Catalog-verified native widening (application-only review)'}
    label=plan['changes'][0].get('selectionGranularity')
    return {'case':case.name,'eligible':review.get('eligible'),'destructive':review.get('destructive'),'reason':safe_reason,
            'label':label if label in allowed_labels else '[other label]',
            'expected':expected,'observedAlterCommands':seen[:3],'sqlPresent':bool(sql),
            'wrapperCount':len(re.findall(r'(?im)^\s*EXEC sys\.sp_executesql\b',sql)),
            'oldEvidencePresent':bool(re.fullmatch('[0-9a-f]{64}',d.get('wideningEvidenceSha256') or '')),
            'sqlNativeEvidencePresent':bool(re.fullmatch('[0-9a-f]{64}',d.get('sqlNativeWideningEvidenceSha256') or '')),
            'pgNativeEvidencePresent':bool(re.fullmatch('[0-9a-f]{64}',d.get('pgScalarWidenEvidenceSha256') or '')),
            'sourcePhysicalPresent':review.get('source') is not None,'targetPhysicalPresent':review.get('target') is not None}

def preview_failure(case,stage,http,payload):
    # Bounded static status fields only. Provider messages can contain raw
    # connection strings or native server metadata; never print them.
    x=payload if isinstance(payload,dict) else {}
    known={'complete','blocked','failed','running','idle','error','cancelled'}
    code=x.get('code');message=x.get('message') or x.get('reason')
    message=str(message) if message is not None else ''
    lower=message.lower()
    classification='permission_denied' if ('permission denied' in lower or '42501' in lower) else 'varchar_review_required' if 'native varchar review required' in lower else 'scalar_widen_review_required' if 'scalar widening review' in lower else 'other' if message else None
    return {'case':case.name,'stage':stage,'http':http if isinstance(http,int) else None,
            'state':x.get('state') if x.get('state') in known else None,'hasPreview':x.get('hasPreview') if isinstance(x.get('hasPreview'),bool) else None,
            'code':code if isinstance(code,str) and re.fullmatch('[A-Za-z0-9_:]{1,100}',code) else None,
            'messageClass':classification,'messageSha256':hashlib.sha256(message.encode('utf-8')).hexdigest() if message else None}
def checked_preview(api,case,identifier):
    status,result=api.req('preview',{'mode':'ddl','selected':[identifier],'includeDependencies':False,'allowDestructive':False})
    if status!=202:
        print('DIAGNOSTIC widening preview '+json.dumps(preview_failure(case,'start',status,result)),flush=True);return status,result,None,None
    result=api.wait()
    if result.get('state')!='complete':
        print('DIAGNOSTIC widening preview '+json.dumps(preview_failure(case,'terminal',status,result)),flush=True);return status,result,None,None
    ps,p=api.req('preview');rs,r=api.req('review')
    if ps!=200 or rs!=200:
        if ps!=200:print('DIAGNOSTIC widening preview '+json.dumps(preview_failure(case,'get-plan',ps,p)),flush=True)
        if rs!=200:print('DIAGNOSTIC widening preview '+json.dumps(preview_failure(case,'get-review',rs,r)),flush=True)
        return status,result,None,None
    return status,result,p,r

def exact_review(api,lab,c,identifier,admitted,bridge,legacy=False):
    h=lab.h;status,result,p,r=checked_preview(api,c,identifier)
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'selected scalar widening normal preview complete')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and p['destructiveAllowed'] is False and p['dependenciesAllowed'] is False and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'exact one selected widening review, no added dependencies or destructive mode, bound hashes')
    expected=lab.expected_sql(c)
    label=p['changes'][0].get('selectionGranularity')
    historical_sql_display=not lab.pg and legacy and label==OLD_SQL_LABEL
    h.check(command_matches(p['script'],expected,True,historical_sql_display),'displayed single exact native widening SQL; no extra DDL/mutation')
    if not admitted:
        h.check(r['eligible'] is False and r.get('ddl') is None,'gate-closed reviewed new widening cannot dispatch')
        return r,False
    ddl=r.get('ddl') or {};label=p['changes'][0].get('selectionGranularity')
    eligible=r['eligible'] is True;safe=not r['destructive'];sql_matches=command_matches(ddl.get('sql',''),expected)
    if not (eligible and safe and sql_matches):
        print('DIAGNOSTIC widening review '+json.dumps(safe_review_diagnostic(c,expected,p,r),ensure_ascii=True),flush=True)
    h.check(eligible,'normal widening review is eligible for Apply')
    h.check(safe,'review is nondestructive')
    h.check(sql_matches,'executable exact single typed widening SQL')
    is_new=bridge is not None and label==bridge.label
    if legacy and not is_new:
        if not lab.pg:
            h.check(label==OLD_SQL_LABEL and re.fullmatch('[0-9a-f]{64}',ddl.get('wideningEvidenceSha256','')) is not None,'historical SQL finite typed widening independently bound')
        else:
            h.check(ddl.get('requiredDatabasePrincipal')==OWNER,'historical PG VARCHAR owner-bound typed path')
        return r,False
    h.check(is_new and re.fullmatch('[0-9a-f]{64}',ddl.get(bridge.evidence,'')) is not None and r['source'] and r['target'] and r['source']!=r['target'],'new bridge exact label/evidence and independently identified endpoints; no generic fallback')
    h.check(bridge.effect(r)==(bridge.required_value if rewrite(c) else bridge.not_required_value),'explicit reviewed physical rewrite classification')
    if bridge.rewrite_confirm=='existingRowsConfirmed' and rewrite(c):
        h.check(isinstance(r.get('existingRowsEffect'),str) and bool(r['existingRowsEffect'].strip()),'review displays exact separate existing-row/physical rewrite effect before consent')
    if lab.pg and not rewrite(c):
        h.check(not r.get('existingRowsEffect'),'same-representation PG widening does not invent a physical rewrite confirmation')
    return r,True

def apply_body(r,writer,bridge,is_new,c,confirmed=True,**extra):
    if is_new:extra={bridge.rewrite_confirm:confirmed if rewrite(c) else False,**extra}
    return body(r,writer,**extra)

def consumed(api,h,r,writer,bridge,is_new,c):
    status,error=api.req('apply',apply_body(r,writer,bridge,is_new,c))
    h.check(status==409 and error.get('code')=='approval_invalid','consumed exact widening review cannot replay')

def apply(api,h,r,writer,bridge,is_new,c,expected):
    status,_=api.req('apply',apply_body(r,writer,bridge,is_new,c))
    h.check(status==202,'normal widening Apply accepted')
    outcome=api.wait()['applyOutcome'];h.check(outcome['state']==expected,'actual terminal '+expected)
    if expected=='committed':
        h.check(outcome['changes']==1 and outcome['code']==(bridge.terminal if is_new else 'ok'),'exact widening command count and observed terminal code')
    else:h.check(outcome['changes']==0,'no mutation acknowledged after stale rejection')
    return outcome

def observe_post(lab,c,count,expected,physical,initial,unselected,names,source,restored,backup):
    h=lab.h;src,dst=lab.names
    h.check(lab.witness(dst,c,True,count)==expected and lab.catalog(dst,c.name)==lab.catalog(src,c.name),'fresh native desired-type bytes, duplicates/NULL/exact values and selected type/ordinal/nullability/collation')
    after=lab.physical_parts(dst,c)
    h.check(after[0]==physical[0],'native table/row-type/schema/owner identity preserved')
    storage_changed=after[1]!=physical[1]
    # Exact representative observed behavior, not a proof that stable storage
    # means a physical rewrite could never occur.
    h.check(storage_changed==(lab.pg and rewrite(c)),'observed representative native storage identity change matches declared PG integer rewrite')
    n=lab.qname(c.name);fields='id,payload' if c.with_id else 'payload'
    values='99,'+c.new_value if c.with_id else c.new_value
    native_insert=lab.batch(f'INSERT INTO {n}({fields}) VALUES ({values});')
    probe=lab.witness(src,c,True,1)
    combined=lab.tx(dst,native_insert+lab.batch(lab.query_rows(c,True)),'ROLLBACK')
    h.check(canonical_rows(combined,c.with_id,count+1)==tuple(sorted(expected+probe)) and lab.witness(dst,c,True,count)==expected,'independent future wider value insert equal to native source reference and rolled back')
    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],'all unselected native identities/data and ACL/roles/marker exact')
    h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'source and actual physically independent restored backup exact')
    return {'rowCount':count,'desiredValueSha256':digest(expected),'observedStorageIdentifierChanged':storage_changed}

def exercise(api,lab,mode,bridge,writer,reader,cases,counts,names,source,restored,backup,results):
    h=lab.h;src,dst=lab.names;assert isinstance(results,list)
    # reverse/narrow true source different, never generic Apply even if
    # export is possible; native source itself is deliberately valid.
    if lab.reverse in cases:
        c=lab.reverse;api.compare('ddl');rr=row(api,lab,c);assert rr['state']=='Different'
        snapshot=lab.state_columns(dst,names);n0=h.N
        refused(api,h,[rr['differenceId'] or rr['id']],writer,c.name)
        h.check(lab.state_columns(dst,names)==snapshot,'reverse/shrink rejection leaves native data/catalogue untouched')
        results.append({'case':c.name,'state':'blocked','checks':h.N-n0})
    auth_done=False
    for c in cases:
        if c.name==REVERSE:continue
        api.compare('ddl');rr=row(api,lab,c);assert rr['state']=='Different'
        identifier=rr['differenceId'] or rr['id'];legacy=(c.name==LEGACY or not lab.pg and c.name in SQL_LEGACY_CASES)
        admitted=mode=='admitted' or legacy
        initial=lab.state_columns(dst,names);n0=h.N
        if not admitted and not rr['selectable']:
            refused(api,h,[identifier],writer,c.name)
            h.check(lab.state_columns(dst,names)==initial,'closed nonselectable widening native state untouched')
            results.append({'case':c.name,'state':'closed','checks':h.N-n0});continue
        r,is_new=exact_review(api,lab,c,identifier,admitted,bridge,legacy)
        if not admitted:
            api.apply(r,writer,'export-only');h.check(lab.state_columns(dst,names)==initial,'closed reviewed widening exact native target unchanged')
            results.append({'case':c.name,'state':'closed','checks':h.N-n0});continue
        if not auth_done:
            code,err=api.req('apply',apply_body(r,writer,bridge,is_new,c,backupConfirmed=False))
            h.check(code==409 and err.get('code')=='confirmation_required','backup confirmation refused before dispatch')
            code,err=api.req('apply',apply_body(r,reader,bridge,is_new,c))
            h.check(code==409 and err.get('code')=='separate_writer','same metadata reader refused before dispatch')
            auth_done=True
        if is_new and rewrite(c):
            code,err=api.req('apply',apply_body(r,writer,bridge,is_new,c,confirmed=False))
            h.check(code==409 and isinstance(err.get('code'),str),'missing physical rewrite confirmation rejected before dispatch')
        code,latest=api.req('review')
        h.check(code==200 and latest['revisionId']==r['revisionId'] and lab.state_columns(dst,names)==initial,'pre-dispatch controls preserve exact revision and native target')
        if c.name==STALE:
            # Reviewed metadata, not the live row snapshot, is the stale
            # boundary. A legitimate competing width change advances exactly
            # the reviewed target declaration without modifying old values.
            intermediate='character varying(12)' if lab.pg else 'varchar(12)'
            change=replace(c,new_type=intermediate)
            count=counts[c.name];old=lab.witness(dst,c,False,count);before_catalog=lab.catalog(dst,c.name)
            lab.tx(dst,lab.batch(lab.expected_sql(change)),'COMMIT')
            stale=lab.state_columns(dst,names)
            h.check(lab.catalog(dst,c.name)!=before_catalog and lab.witness(dst,c,False,count)==old,'competing native width change preserved old data')
            apply(api,h,r,writer,bridge,is_new,c,'rejected')
            h.check(lab.state_columns(dst,names)==stale and lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,'stale metadata witness rejected; competing width change, source and restore intact')
            consumed(api,h,r,writer,bridge,is_new,c)
            results.append({'case':c.name,'state':'stale-rejected','checks':h.N-n0});continue
        count=counts[c.name];old=lab.witness(dst,c,False,count);desired=lab.witness(dst,c,True,count)
        h.check(lab.witness(dst,c,False,count,roundtrip=True)==old,'exact old type cast to desired and back without loss')
        physical=lab.physical_parts(dst,c);unselected=lab.unrelated(dst,c.name,names)
        extra_storage=lab.sql_integer_storage(dst,c) if c in SQL_EXTRA_INTEGER_CASES else None
        if extra_storage is not None:lab.sql_integer_storage(src,c);lab.sql_integer_storage(backup,c)
        apply(api,h,r,writer,bridge,is_new,c,'committed');consumed(api,h,r,writer,bridge,is_new,c)
        api.compare('ddl');h.check(row(api,lab,c)['state']=='Equal','fresh normal comparison exact widening equal')
        observed=observe_post(lab,c,count,desired,physical,initial,unselected,names,source,restored,backup)
        if extra_storage is not None:
            h.check(lab.sql_integer_storage(dst,c)==extra_storage,'all native allocation unit identities and empty statistics retained')
            observed.update(allocationInventorySha256=digest(extra_storage),statisticsCount=0)
        results.append({'case':c.name,'state':'committed','checks':h.N-n0,**observed})
    return results

def matrix_cases(lab,mode,scope,requested):
    # Legacy SQL statistics capture currently admits only one eligible
    # widening candidate across the comparison. Keep the original full
    # multi-difference matrix available to prove the eventual product fix;
    # separate qualification runs must explicitly select that older scope.
    eligible=tuple(c for c in lab.cases if c.name!=REVERSE and (mode=='admitted' or c.name!=STALE))
    if scope=='sql-extra-integer':
        allowed={c.name for c in SQL_EXTRA_INTEGER_CASES}
        if lab.pg or requested and (len(requested)!=len(set(requested)) or any(n not in allowed for n in requested)):
            raise ValueError('Choose SQL additional integer widening cases only')
        selected=tuple(c for c in eligible if c.name in allowed and (not requested or c.name in requested))
        if len(selected)!=(len(requested) if requested else len(allowed)):
            raise ValueError('Isolated additional SQL integer fixture not selected')
        return selected+(lab.reverse,)
    if scope=='pg-extra':
        if not lab.pg or requested and (len(requested)!=len(set(requested)) or any(n not in PG_EXTRA for n in requested)):
            raise ValueError('Choose PostgreSQL additional native widening cases only')
        selected=tuple(c for c in eligible if c.name in PG_EXTRA and (not requested or c.name in requested))
        if len(selected)!=(len(requested) if requested else len(PG_EXTRA)):
            raise ValueError('Isolated additional widening fixture not selected')
        return selected
    if scope=='bigint-single':
        if not lab.pg or requested!=[PG_BIGINT]:raise ValueError('exact PostgreSQL integer→bigint --case required')
        only=tuple(c for c in eligible if c.name==PG_BIGINT)
        if len(only)!=1:raise ValueError('isolated bigint fixture not selected')
        return only
    isolated_legacy={LEGACY} if lab.pg else SQL_LEGACY_CASES
    if scope=='native':
        excluded={LEGACY,STALE} if lab.pg else SQL_LEGACY_CASES
        eligible=tuple(c for c in eligible if c.name not in excluded)
    elif scope=='legacy-single':
        if requested is None or len(requested)!=1 or requested[0] not in isolated_legacy:
            raise ValueError('Choose one known legacy case using --case per isolated lab')
        eligible=tuple(c for c in eligible if c.name in isolated_legacy)
    elif scope=='stale-single':
        if requested!=[STALE]:raise ValueError('Choose exactly --case bg_col_widen_stale')
        eligible=tuple(c for c in eligible if c.name==STALE)
    selected=tuple(c for c in eligible if not requested or c.name in requested)
    if not selected or requested and len(selected)!=len(requested):raise ValueError('Unknown or mixed matrix scope')
    return selected+(lab.reverse,)

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=('SqlServer','PostgreSql'),required=True);p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--scope',choices=('multi','native','legacy-single','stale-single','bigint-single','pg-extra','sql-extra-integer'),default='multi')
    p.add_argument('--evidence-key');p.add_argument('--label');p.add_argument('--terminal-code');p.add_argument('--rewrite-confirm-key');p.add_argument('--rewrite-effect-path');p.add_argument('--rewrite-required-value',default='true');p.add_argument('--rewrite-not-required-value',default='false');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated synthetic normal widening Web selector required')
    bridge=None
    if a.mode=='admitted':
        if a.engine=='PostgreSql' and not any((a.evidence_key,a.label,a.terminal_code,a.rewrite_confirm_key,a.rewrite_effect_path)):
            a.evidence_key='pgScalarWidenEvidenceSha256';a.label=PG_WIDEN_LABEL;a.terminal_code='pg_scalar_widen_commit_verified';a.rewrite_confirm_key='existingRowsConfirmed';a.rewrite_effect_path='ddl.pgScalarWidenRewrite'
        if a.engine=='SqlServer' and not any((a.evidence_key,a.label,a.terminal_code,a.rewrite_confirm_key,a.rewrite_effect_path)):
            a.evidence_key='sqlNativeWideningEvidenceSha256';a.label=SQL_WIDEN_LABEL;a.terminal_code='ok';a.rewrite_confirm_key='physicalRewriteConfirmed';a.rewrite_effect_path='ddl.sqlNativeWideningRewriteRequired';a.rewrite_not_required_value='null'
        if not all((a.evidence_key,a.label,a.terminal_code,a.rewrite_confirm_key,a.rewrite_effect_path)):p.error('admitted requires exact frozen bridge API contract fields')
        bridge=Bridge(a.evidence_key,a.label,a.terminal_code,a.rewrite_confirm_key,a.rewrite_effect_path,json.loads(a.rewrite_required_value),json.loads(a.rewrite_not_required_value))
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h)
    lab=WebWidenLab(h,a.engine,include_bigint=a.scope=='bigint-single',include_extra=a.scope=='pg-extra',include_sql_extra_integer=a.scope=='sql-extra-integer');src,dst=lab.names
    cases=matrix_cases(lab,a.mode,a.scope,a.case);names=tuple(c.name for c in cases)
    out=Path(tempfile.mkdtemp(prefix='f1-column-widen-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);made=False;results=[];failure=None;log=out/'web.log'
    legacy_pg_reader=lab.pg and set(names)=={LEGACY,REVERSE}
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(a.engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        counts={}
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_widen(c,source),'COMMIT');statement,count=lab.seed_rows(c,source);lab.tx(node,statement,'COMMIT')
                if not source:counts[c.name]=count
        if legacy_pg_reader:
            # The legacy observer reads exact target VARCHAR data through
            # the distinct comparison reader. New scalar writer metadata
            # requires schema ACL NULL, so that path stays in its own lab.
            # This is initial synthetic provisioning only, equal on the
            # independently created source and target, before any review.
            for node in (src,dst):
                lab.admin(node,f'GRANT USAGE ON SCHEMA {lab.schema} TO dbcmp_reader; GRANT SELECT ON {lab.qname(LEGACY)} TO dbcmp_reader;',False)
                h.check(lab.login(node,f"SELECT has_schema_privilege(current_user,'{lab.schema}','USAGE') AND has_table_privilege(current_user,'{lab.qname(LEGACY)}','SELECT') AND NOT has_table_privilege(current_user,'{lab.qname(LEGACY)}','UPDATE');",'dbcmp_reader')=='t','legitimate separate legacy reader can observe rows but not update')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=lab.state_columns(backup,names);source=lab.state_columns(src,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,c.name)==lab.catalog(backup,c.name) and lab.all_rows(dst,c.name)==lab.all_rows(backup,c.name) for c in cases),'actual independent restored target logical shape and complete rows, distinct source')
        with ExitStack() as stack:
            sp,tp=(stack.enter_context(h.relay_endpoint(a.engine,node,h.NETS[0])) for node in (src,dst));assert sp!=tp
            work=stack.enter_context(tempfile.TemporaryDirectory(prefix='web-',dir=out));port=h.freeport()
            env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            with log.open('w') as stream:
                server=subprocess.Popen([str(h.DOTNET),str(frozen[1])],cwd=root/'src/DbCompare.Web',env=env,stdout=stream,stderr=stream)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,30);api=h.Api(url)
                    try:
                        reader=h.connection(a.engine,tp,'dbcmp_reader',h.READ);api.connect(a.engine,h.connection(a.engine,sp,'dbcmp_reader',h.READ),reader)
                        exercise(api,lab,a.mode,bridge,h.connection(a.engine,tp,OWNER,h.WRITE),reader,cases,counts,names,source,restored,backup,results)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    except Exception as e:
        failure=type(e).__name__;raise
    finally:
        if log.exists():log.write_text(log.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]'))
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact owned Docker inventory restored')
        receipt={'engine':a.engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'matrixScope':a.scope,'matrixCases':names,'legacyPgReaderProvisioned':legacy_pg_reader,'completedMatrix':failure is None and len(results)==len(cases),'failureType':failure,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
