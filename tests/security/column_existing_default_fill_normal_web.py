#!/usr/bin/env python3
"""Normal reviewed historical NULL fill; native original backup and row oracle."""
import argparse
from contextlib import ExitStack
from dataclasses import replace
import hashlib,json,os,re,shutil,subprocess,tempfile,urllib.request
from pathlib import Path
from column_append_normal_web import body,preview,refused,selected_rows
from table_compound_variable_normal_web import exact_build
from table_compound_variable_writer_native import sha
from schema_composition_variable_native import OWNER,inventory
from pg_fill_native_attribute_revision import exact_fill_attribute_revision
import pg_native_null_fill_typed as P
import pg_broad_null_fill_typed_native as PB
import pg_additional_null_fill_typed_native as PA
import sql_existing_default_fill_typed_native as S
import sql_broad_existing_default_fill_native as SB
import sql_additional_existing_default_fill_typed_native as SA
from sql_additional_literal_default_normal_web import native_literal

SELECTOR='BLUEGATE_F1_EXISTING_DEFAULT_FILL_WEB_ONLY'
SQL_LABEL='Independently reviewed SQL Server native existing DEFAULT fill'
SQL_DRAFT='Catalog-verified native existing DEFAULT fill (application-only review)'
PG_LABEL='Independent PostgreSQL existing DEFAULT NULL fill (typed review)'
SQL_EVIDENCE='sqlNativeFillEvidenceSha256'
SQL_EFFECT='sqlNativeFillEffectSha256'
SQL_COUNT='sqlNativeFillNullCount'
PG_EVIDENCE='pgFillProductEvidenceSha256'
PG_COUNT='pgFillProductAffected'
LOW='dbcmp_fill_low'
LEGACY_PG='bg_col_fill_legacy'
LEGACY_PG_SECOND='bg_col_fill_legacy_two'
LEGACY_PG_UNSUPPORTED='bg_col_fill_legacy_unrelated'
LEGACY_PG_NAMES=(LEGACY_PG,LEGACY_PG_SECOND,LEGACY_PG_UNSUPPORTED)
LEGACY_SQL='bg_sql_fill_legacy'
PG_LITERALS={
 'bg_broad_fill_bool':'true::pg_catalog.bool',
 'bg_broad_fill_uuid':"E'00112233-4455-6677-8899-aabbccddeeff'::pg_catalog.uuid",
 'bg_broad_fill_text':"E'é '' value '::pg_catalog.text",
 'bg_broad_fill_bytes':r"E'\\xff00ff'::pg_catalog.bytea",
 'bg_broad_fill_numeric':"E'12.3400'::pg_catalog.numeric",
 'bg_broad_fill_date':"E'2000-02-29'::pg_catalog.date",
 'bg_broad_fill_time':"E'00:00:01.234567'::pg_catalog.time",
 'bg_broad_fill_stamp':"E'1999-12-31T23:59:59.999999'::pg_catalog.timestamp",
 'bg_broad_fill_tz':"E'2000-01-01T00:00:00.001000+00'::pg_catalog.timestamptz",
 'bg_broad_fill_smallint':'32767::pg_catalog.int2',
 'bg_broad_fill_bigint':'9223372036854775807::pg_catalog.int8',
 'bg_broad_fill_char':"E'é   '::pg_catalog.bpchar(4)",
 'bg_broad_fill_varchar_bounded':"E'Å''漢  '::pg_catalog.varchar(12)",
 'bg_broad_fill_varchar_unbounded':"E'Ω尾 '::pg_catalog.varchar",
 'bg_extra_fill_real':"'-0'::pg_catalog.float4",
 'bg_extra_fill_double':"'-0'::pg_catalog.float8",
 'bg_extra_fill_timetz':"'24:00:00.000000+05:30:00'::pg_catalog.timetz",
 'bg_extra_fill_interval':"'-2 mons 3 days -1234567 microseconds'::pg_catalog.interval",
}

def low_user(lab,node):
    h=lab.h
    if lab.pg:lab.admin(node,f"CREATE ROLE {LOW} LOGIN PASSWORD '{h.WRITE}';",False)
    else:
        lab.admin(node,f"CREATE LOGIN {LOW} WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;",False,'master')
        lab.admin(node,f'CREATE USER {LOW} FOR LOGIN {LOW};',False)

def sql_seed(lab,node,c,source,broad):
    # Product bridge has a deliberately narrower ordinary scope than the
    # typed driver: no unrelated CHECK/IX or explicit ACL in admitted cases.
    # Initial fixture is created in that scope; no permissions are changed
    # to force eligibility after comparison. ACL is its own negative fixture.
    n=lab.qname(c.name);single=getattr(c,'single',False)
    typ=c.typ+(' COLLATE '+c.collation if getattr(c,'collation',None) else '')
    reject=getattr(c,'reject',None);lit=str(c.literal)
    expr='0' if reject=='changed' and not source else lit
    payload=f'payload {typ} '+('NOT NULL' if source else 'NULL')
    if reject!='missing':payload+=f' CONSTRAINT df_{c.name} DEFAULT(({expr}))'
    fields=[payload] if single else ['id bigint NOT NULL' if broad else 'id int NOT NULL',payload,'keep int NULL']
    lab.tx(node,lab.batch(f'CREATE TABLE {n}('+','.join(fields)+');'),'COMMIT')
    if single:vals='(7)' if source else '(NULL),(NULL),(-7),(0),(2147483647)';cols='payload'
    else:
        explicit=c.explicit if broad else '-7'
        vals=f'(99,{explicit},1)' if source else f'(1,{explicit},9),(1,{explicit},9),(2,{literal_sql_value(c)},NULL)' if reject=='no_null' else f'(1,NULL,9),(1,NULL,9),(2,{explicit},NULL),(3,{explicit},4),(4,{explicit},4)'
        cols='id,payload,keep'
    lab.tx(node,lab.batch(f'INSERT INTO {n}({cols}) VALUES {vals};'),'COMMIT')
    if c.acl:lab.admin(node,f'GRANT SELECT ON OBJECT::{n}(payload) TO dbcmp_acl_probe; DENY SELECT ON OBJECT::{n}(keep) TO dbcmp_acl_probe; GRANT UPDATE ON OBJECT::{n} TO dbcmp_writer;',False)
def literal_sql_value(c):return str(c.literal)
class SignedLab(S.FillLab):
    def __init__(self,h,legacy=False):
        super().__init__(h)
        self.cases=(S.Case(LEGACY_SQL,'int',7,True),) if legacy else tuple(replace(c,acl=False,single=False) for c in S.CASES)+(S.Case('bg_sql_fill_acl_negative','bigint',-7,acl=True),)
    def seed(self,node,c,source):sql_seed(self,node,c,source,False)
    def num_null(self,node,c):
        # Read the complete native tuple witness without a WHERE predicate that
        # could itself create optimizer statistics after the approved review.
        return sum(row.split(":")[0 if c.single else 1]=="N" for row in self.rows(node,c.name))
    def initialize(self,node,source):super().initialize(node,source);low_user(self,node)
    def future(self,node,c):
        n=self.qname(c.name);old=self.all_rows(node,c.name)
        stmt=f'INSERT {n} OUTPUT CONVERT(varchar(max),CONVERT(varbinary(max),inserted.payload),2) DEFAULT VALUES;' if c.single else f'INSERT {n}(id,keep) OUTPUT CONVERT(varchar(max),CONVERT(varbinary(max),inserted.payload),2) VALUES(111,3);'
        expected=self.admin(node,f'SELECT CONVERT(varchar(max),CONVERT(varbinary(max),CONVERT({c.typ},{c.literal})),2);')
        self.h.check(self.tx(node,self.batch(stmt),'ROLLBACK')==expected,'native future omission retains exact named DEFAULT')
        stmt=f'INSERT {n}(payload) VALUES(NULL);' if c.single else f'INSERT {n}(id,payload,keep) VALUES(111,NULL,3);'
        self.reject(node,self.batch(stmt),OWNER,'515')
        self.h.check(self.all_rows(node,c.name)==old,'future explicit NULL rejected, old rows exact')
class BroadLab(SB.FillLab):
    def __init__(self,h):
        super().__init__(h)
        self.cases=tuple(replace(c,acl=False) for c in SB.CASES)+(replace(next(c for c in SB.CASES if c.acl),name='bg_tf_acl_negative'),)
    def qname(self,name):
        assert name in {c.name for c in self.cases}|{SB.GUARD};return 'dbo.'+name
    def initialize(self,node,source):super().initialize(node,source);low_user(self,node)
    def seed(self,node,c,source):sql_seed(self,node,c,source,True)

class BroadRemainingLab(BroadLab):
    def __init__(self,h):
        super().__init__(h)
        self.cases=SB.REMAINING_CASES

class AdditionalLab(SA.FillLab):
    additional=True
    def initialize(self,node,source):super().initialize(node,source);low_user(self,node)
    def seed(self,node,c,source):self.tx(node,self.create_case(c,source),'COMMIT');self.insert_case(node,c,source)

class LegacyPgLab(P.FillLab):
    def qname(self,name):assert name in LEGACY_PG_NAMES;return self.schema+'.'+name
    def seed(self):
        for node,source in ((self.names[0],True),(self.names[1],False)):
            for name,value in ((LEGACY_PG,7),(LEGACY_PG_SECOND,11)):
                n=self.qname(name)
                self.tx(node,f"CREATE TABLE {n}(n integer DEFAULT {value} "+('NOT NULL' if source else 'NULL')+f"); INSERT INTO {n} VALUES "+('(99);' if source else '(NULL),(NULL),(-7),(8),(8);')+f" GRANT SELECT ON {n} TO dbcmp_reader;",'COMMIT')
            n=self.qname(LEGACY_PG_UNSUPPORTED)
            self.tx(node,f"CREATE TABLE {n}(n "+("text NOT NULL); INSERT INTO "+n+" VALUES('unrelated');" if source else "integer NULL); INSERT INTO "+n+" VALUES(NULL),(13);")+f" GRANT SELECT ON {n} TO dbcmp_reader;",'COMMIT')
def seed_pg(lab,module,cases):
    module.seed(lab,cases[0])
    # Closed native driver negatives use owner-only observations. The Web
    # controls instead require an independently readable complete row set,
    # while the ordinary comparison role still cannot mutate any table.
    # Provision this scope only in fresh synthetic fixture setup, before
    # comparison, backup or review; never change grants after observations.
    for node in lab.names:
        lab.tx(node,f'GRANT USAGE ON SCHEMA {lab.schema} TO dbcmp_reader;','COMMIT')
        for name in module.NEG:
            table=lab.qname(name)
            lab.tx(node,f'GRANT SELECT ON {table} TO dbcmp_reader;','COMMIT')
            lab.h.check(lab.login(node,f"SELECT count(*)=1 AND NOT has_table_privilege(current_user,'{table}','UPDATE') FROM {table};",'dbcmp_reader')=='t','fresh negative control reader observes actual row, no UPDATE privilege')
    # Reuse one native lab across selected positive scopes and create shared
    # negative tables only once; same exact native seed as closed fixture.
    src,dst=lab.names
    for case in cases[1:]:
        n=lab.qname(case)
        if module is P:
            typ='integer';historical='8';current=P.literal(P.CASES[case]);source_values=f"INSERT INTO {n} VALUES (99,NULL,17),(NULL,21,19);"
        else:
            typ,_,historical,current=module.CASES[case];source_values=f"INSERT INTO {n}(a,b) VALUES (99,NULL),(NULL,21);"
        acl=f' GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(b) ON {n} TO dbcmp_reader;'
        lab.tx(src,f'CREATE TABLE {n}(a integer NULL,b integer NULL,n {typ} DEFAULT {current} NOT NULL); '+source_values+acl,'COMMIT')
        lab.tx(dst,f'CREATE TABLE {n}(a integer NULL,b integer NULL); INSERT INTO {n} VALUES (1,2),(1,2),(NULL,-3); ALTER TABLE {n} ADD COLUMN n {typ} DEFAULT {historical}; ALTER TABLE {n} ALTER COLUMN n SET DEFAULT {current}; INSERT INTO {n}(a,b,n) VALUES (7,NULL,NULL),(NULL,4,NULL);'+acl,'COMMIT')
def commands(lab,name,case=None):
    if lab.pg:
        t=f'"{lab.schema}"."{name}"';col='"n"'
        return f'UPDATE ONLY {t} SET {col} = DEFAULT WHERE {col} IS NULL;\nALTER TABLE ONLY {t} ALTER COLUMN {col} SET NOT NULL;'
    t=f'[dbo].[{name}]';col='[n]' if getattr(lab,'additional',False) else '[payload]';collation=getattr(case,'collation',None) or getattr(case,'coll',None);typ=case.typ+(' COLLATE '+collation if collation else '')
    return f'UPDATE {t} SET {col} = DEFAULT WHERE {col} IS NULL;\nALTER TABLE {t} ALTER COLUMN {col} {typ} NOT NULL;'
def fill_body(r,writer,pg,legacy,**overrides):
    echo={} if pg or legacy else {SQL_EFFECT:r['ddl'][SQL_EFFECT],SQL_COUNT:r['ddl'][SQL_COUNT]}
    return body(r,writer,**{'existingRowsConfirmed':True,'physicalRewriteConfirmed':bool((r.get('ddl') or {}).get('sqlNativeFillPhysicalEffectRequired')),**echo,**overrides})
def fill_history_preserved(before,after,legacy):
    if not legacy:return exact_fill_attribute_revision(before,after)
    # The independent older route had a different physical revision contract.
    # Retain exact old metadata and attrdef, permit only selected attribute
    # nullability and its own revision fields to change.
    ignored={'notnull','version','attrXmin','attrCtid'}
    return before['notnull'] is False and after['notnull'] is True and {k:v for k,v in before.items() if k not in ignored}=={k:v for k,v in after.items() if k not in ignored}
def find(api,lab,name):
    col='n' if lab.pg or getattr(lab,'additional',False) else 'payload'
    return selected_rows(api,lab,name,(col,))[col]
def review(api,lab,name,case,identifier,mode,scope,admitted,literal):
    h=lab.h;status,result,p,r=preview(api,[identifier])
    h.check(status==202 and result['state']=='complete' and p is not None and r is not None,'normal explicit historical fill review completed')
    h.check(p['requested']==p['included']==[identifier] and len(p['changes'])==1 and not p['addedDependencies'] and not p['destructiveAllowed'] and not p['dependenciesAllowed'] and p['planSha256']==r['planHash'] and hashlib.sha256(p['script'].encode()).hexdigest()==p['scriptSha256'],'one reviewed selected column and exact hashes')
    sql=commands(lab,name,case);display=[line[3:] for line in p['script'].splitlines() if line.startswith('-- ') and line[3:].startswith(('UPDATE ','ALTER TABLE '))]
    h.check(display==sql.splitlines() and all(not line.strip() or line.startswith('--') for line in p['script'].splitlines()),'comment-only exact selected historical UPDATE and native NOT NULL, no extra statement')
    if not admitted:
        h.check(not r['eligible'] and r.get('ddl') is None,'closed historical fill not executable');return r
    d=r.get('ddl') or {};legacy=scope=='legacy';label=p['changes'][0].get('selectionGranularity')
    h.check(r['eligible'] and not r['destructive'] and d.get('sql')==sql,'exact ordinary Apply two typed commands only')
    if legacy:
        h.check(label.startswith('pg17-fill-int4-v1:' if lab.pg else 'sql16-fill-int-v1:') and not d.get(PG_EVIDENCE if lab.pg else SQL_EVIDENCE),'legacy historical fill route preserved, not relabelled')
    else:
        key=PG_EVIDENCE if lab.pg else SQL_EVIDENCE
        h.check(label==(PG_LABEL if lab.pg else SQL_LABEL) and re.fullmatch('[0-9a-f]{64}',d.get(key,'')) is not None and d.get(PG_COUNT if lab.pg else SQL_COUNT)==2,'native exact review identity and two affected historical NULL rows')
        if not lab.pg:h.check(re.fullmatch('[0-9a-f]{64}',d.get(SQL_EFFECT,'')) is not None,'exact separately bound historical effect hash')
    effect=r.get('existingRowsEffect','')
    if scope=='additional':
        max_effect=case.full1 is not None
        h.check(bool(d.get('sqlNativeFillPhysicalEffectRequired'))==max_effect and ('ROW_OVERFLOW' in effect)==max_effect,'exact MAX-only separately reviewed physical allocation effect and confirmation')
    display_name=f'{lab.schema}.{name}.'+('n' if lab.pg or getattr(lab,'additional',False) else 'payload')
    h.check(isinstance(effect,str) and display_name in effect and literal in effect and '2 ' in effect and 'NOT NULL' in effect,'visible exact current literal, count and NOT NULL data effect')
    return r
def state_digest(value):return hashlib.sha256(json.dumps(value,sort_keys=True,separators=(',',':'),ensure_ascii=True).encode()).hexdigest()
def safe_status(value):
    v=value if isinstance(value,dict) else {};out=v.get('applyOutcome') or {};msg=v.get('message','')
    # Never retain arbitrary messages, SQL, endpoint data or credentials.
    blocked=msg.split(': ',1)[0] if isinstance(msg,str) and ': ' in msg else None
    error=re.fullmatch(r'Operation failed \(([A-Za-z][A-Za-z0-9]{0,90})\); no SQL executed\.',msg) if isinstance(msg,str) else None
    code=out.get('code') if isinstance(out,dict) else None
    return {'state':v.get('state') if v.get('state') in ('complete','blocked','failed','cancelled','running','idle') else None,
            'hasPreview':v.get('hasPreview') if type(v.get('hasPreview')) is bool else None,
            'blockedCode':blocked if isinstance(blocked,str) and re.fullmatch(r'[a-z][a-z0-9_]{0,110}',blocked) else None,
            'errorType':error.group(1) if error else None,
            'terminalState':out.get('state') if isinstance(out,dict) and out.get('state') in ('committed','rejected','rolled_back','unknown') else None,
            'terminalCode':code if isinstance(code,str) and re.fullmatch(r'[a-z][a-z0-9_]{0,110}(?::[a-z][a-z0-9_]{0,110})?',code) else None,
            'terminalChanges':out.get('changes') if isinstance(out,dict) and type(out.get('changes')) is int and 0<=out['changes']<=1000000 else None}
def failure_readback(api,lab,state,initial,source,restored,backup):
    findings={}
    try:findings['status']=safe_status(api.req('status')[1])
    except Exception:findings['status']={}
    for role,node,prior in (('target',lab.names[1],initial),('source',lab.names[0],source),('restore',backup,restored)):
        try:
            current=state(node);findings[role]={'observed':True,'exactEqual':current==prior,'beforeSha256':state_digest(prior),'observedSha256':state_digest(current)}
        except Exception as e:findings[role]={'observed':False,'errorType':type(e).__name__}
    return findings
def guard_negative(api,lab,name,writer,state,mode,case=None):
    h=lab.h;api.compare('ddl');rr=find(api,lab,name);assert rr['state']=='Different';initial=state();i=rr['differenceId'] or rr['id']
    status,result,p,r=preview(api,[i])
    if status!=202:h.check(status in (400,409,422),'negative selection denied')
    elif p is None:
        diagnostic=safe_status(result);print('DIAGNOSTIC negative preview '+json.dumps({'case':name,**diagnostic}),flush=True)
        h.check(result['state']=='blocked' and not result['hasPreview'],'negative selection blocked')
    elif r['eligible']:
        d=r.get('ddl') or {}
        h.check(not d.get(PG_EVIDENCE if lab.pg else SQL_EVIDENCE) and not r.get('existingRowsEffect') and 'UPDATE ' not in d.get('sql','').upper(),'no unsafe implicit fill; any separately recognized direct path remains distinct')
    else:
        h.check(r.get('ddl') is None,'negative historical fill ineligible')
        api.apply(r,writer,'export-only')
    h.check(state()==initial and api.req('status')[1].get('applyOutcome') is None,'negative scope no historical write dispatch or mutation')
def pg_state(lab,node,names):
    return lab.state_columns(node,names),tuple(lab.raw_metadata(node,n) for n in names),tuple(lab.permissions(node,n) for n in names)
def exercise(api,lab,cases,names,scope,mode,writer,reader,low,source,restored,backup,results,bounded=False):
    h=lab.h;src,dst=lab.names;legacy=scope=='legacy';broad=scope in ('broad','broad-remaining','pg-additional','pg-broad-extension');additional=scope=='additional';pg_additional=lab.pg and scope=='pg-additional';pg_extension=lab.pg and scope=='pg-broad-extension'
    pg_module=PA if pg_additional else PB if broad else P
    state=lambda node:pg_state(lab,node,names) if lab.pg else lab.state_columns(node,names)
    auth_done=False
    source_stats=lab.statistics_inventory(src) if scope=="broad-remaining" else None
    restored_stats=lab.statistics_inventory(backup) if scope=="broad-remaining" else None
    if lab.pg and not legacy:
        for name in pg_module.NEG:
            start=h.N;initial=state(dst)
            try:
                guard_negative(api,lab,name,writer,lambda:state(dst),mode)
                results.append({'case':name,'state':'blocked','checks':h.N-start})
            except Exception as failed:
                diag=failure_readback(api,lab,state,initial,source,restored,backup);results.append({'case':name,'state':'failed','checks':h.N-start,'failureType':type(failed).__name__,'diagnostics':diag});print('DIAGNOSTIC historical fill '+json.dumps(diag),flush=True);raise
    for c in cases:
        name=c if lab.pg else c.name;start=h.N;initial=state(dst)
        remaining=scope=='broad-remaining';stats_before=lab.statistics_inventory(dst) if remaining else None
        try:
            if not lab.pg and (getattr(c,'acl',False) or getattr(c,'reject',None)):
                guard_negative(api,lab,name,writer,lambda:state(dst),mode,c);kind='blocked'
            else:
                api.compare('ddl');rr=find(api,lab,name);assert rr['state']=='Different';identifier=rr['differenceId'] or rr['id'];admitted=mode=='admitted' or legacy
                if lab.pg and legacy:
                    second=find(api,lab,LEGACY_PG_SECOND);unsupported=find(api,lab,LEGACY_PG_UNSUPPORTED)
                    h.check(rr['selectable'] and second['state']=='Different' and second['selectable'] and unsupported['state']=='Different' and not unsupported['selectable'],'two independent eligible legacy fills coexist with unrelated unsupported difference')
                if not admitted and (bounded or not rr['selectable']):
                    refused(api,h,[identifier],writer,name);kind='closed'
                else:
                    literal=('7' if legacy else PG_LITERALS[name] if broad else str(P.CASES[name])) if lab.pg else (native_literal(lab,c) if additional else '('+str(c.literal)+')' if broad else str(c.literal))
                    r=review(api,lab,name,None if lab.pg else c,identifier,mode,scope,admitted,literal)
                    if not admitted:api.apply(r,writer,'export-only');kind='closed'
                    else:
                        if lab.pg:
                            old=lab.rows(dst,name);hist=lab.history(dst,name);raw=lab.raw_metadata(dst,name,True);acl=lab.permissions(dst,name);siblings=lab.sibling_revisions(dst,name) if pg_additional or pg_extension else None
                            if broad:
                                current=lab.wire(dst,name,pg_module.CASES[name][3]);historical=lab.wire(dst,name,pg_module.CASES[name][2]);missing=bytes.fromhex(hist['missingWire'])
                                h.check(current!=historical and hist['hasMissing'] and missing[24:].hex()==historical,'native broad old missing history and current typed default distinct')
                                if pg_extension:
                                    h.check(PB.extension_oracle(lab,dst,name,hist,historical,current,bounded),'exact extension native tree, typmod/default collation, signed integer and padded bytes')
                                    oid={'int2send':21,'int8send':20,'bpcharsend':1042,'varcharsend':1043}[pg_module.CASES[name][1]]
                                    h.check([int.from_bytes(missing[i:i+4],'big',signed=True) for i in range(0,24,4)]==[1,0,oid,1,1,len(missing)-24] and all(x[2]==historical for x in old if x[2] is not None),'exact native missing array and every historical non-NULL binary cell')
                                    source_binary=lab.rows(src,name);restore_binary=lab.rows(backup,name)
                                    h.check(all(x[2]==current for x in source_binary) and P.canonical(restore_binary)==P.canonical(old),'independent source/actual restore complete binary vectors')
                                expected=[x[:2]+[current] if x[2] is None else x for x in old]
                                h.check(sum(x[2] is None for x in old)==2 and len(old)==5,'exact independent historical binary NULL count')
                            else:
                                current=7 if legacy else P.CASES[name]
                                expected=[dict(x,n=current) if x['n'] is None else x for x in old]
                                h.check(sum(x['n'] is None for x in old)==2 and len(old)==5 and (legacy or hist['hasMissing'] and hist['missing']=='{8}' and hist['default']==P.literal(current)),'exact independent current default and historical missing distinction')
                        elif additional:
                            old=lab.all_rows(dst,name);expected=lab.expected_after(dst,c,old);components=lab.native_identity(dst,name)
                            h.check(tuple(sorted(old.splitlines()))==lab.target_original(dst,c),'independent exact native fixture original tuple witness')
                            h.check(lab.nulls(dst,c)==2 and len(old.splitlines())==len(expected)==5,'exact complete original SQL additional tuple witness and two affected NULLs')
                            lab.max_history(dst,c)
                        else:
                            old=lab.all_rows(dst,name);expected=lab.rows(dst,name,True);components=lab.components(dst,name)
                            h.check(lab.num_null(dst,c)==2 and len(old)==len(expected)==5,'exact complete original SQL tuple witness and two affected NULLs')
                            if remaining:h.check(lab.validate_history(dst,c,old),'exact independent historical native storage, padding and codepage bytes')
                        physical=lab.physical(dst,name);unrelated=lab.unrelated(dst,name,names)
                        if additional:
                            max_effect=c.full1 is not None
                            code,e=api.req('apply',fill_body(r,writer,False,False,physicalRewriteConfirmed=not max_effect))
                            h.check(code==409 and e.get('code')=='physical_rewrite_confirmation_required' and api.req('review')[1]['revisionId']==r['revisionId'] and state(dst)==initial,'MAX requires explicit physical effect consent; non-MAX rejects unexpected physical consent before dispatch')
                        if remaining:
                            code,e=api.req('apply',fill_body(r,writer,False,False,physicalRewriteConfirmed=True))
                            h.check(code==409 and e.get('code')=='physical_rewrite_confirmation_required' and api.req('review')[1]['revisionId']==r['revisionId'] and state(dst)==initial,'finite typed historical fill rejects unexpected MAX physical consent before mutation')
                        if not auth_done:
                            for wrong in ({'backupConfirmed':False},{'existingRowsConfirmed':False},{'reviewHash':'0'*64}):
                                code,err=api.req('apply',fill_body(r,writer,lab.pg,legacy,**wrong));h.check(code==409 and isinstance(err.get('code'),str),'invalid backup, effect confirmation or exact review binding refused')
                            if not lab.pg and not legacy:
                                for wrong in ({SQL_EFFECT:None},{SQL_EFFECT:'0'*64},{SQL_COUNT:None},{SQL_COUNT:1},{SQL_COUNT:3}):
                                    code,e=api.req('apply',fill_body(r,writer,False,False,**wrong));h.check(code==409,'missing/changed digest or count refuses before dispatch')
                            code,e=api.req('apply',fill_body(r,reader,lab.pg,legacy));h.check(code==409 and e.get('code')=='separate_writer','same comparison reader refused')
                            h.check(api.req('review')[1]['revisionId']==r['revisionId'] and state(dst)==initial,'predispatch refusals preserve exact review and target')
                            code,_=api.req('apply',fill_body(r,low,lab.pg,legacy));h.check(code==202,'distinct insufficient writer reaches native guarded dispatcher')
                            low_result=api.wait()['applyOutcome'];h.check(low_result['state'] in ('rejected','rolled_back') and low_result['changes']==0 and state(dst)==initial,'insufficient writer no mutation, no unknown or commit')
                            code,e=api.req('apply',fill_body(r,low,lab.pg,legacy));h.check(code==409 and e.get('code')=='approval_invalid','insufficient write attempt consumed revision')
                            api.compare('ddl');r=review(api,lab,name,None if lab.pg else c,identifier,mode,scope,True,literal);auth_done=True
                        code,_=api.req('apply',fill_body(r,writer,lab.pg,legacy));h.check(code==202,'normal reviewed historical fill Apply accepted')
                        terminal='ok' if not lab.pg or legacy else 'pg_additional_fill_commit_verified' if pg_additional else 'pg_broad_fill_commit_verified' if broad else 'pg_native_fill_commit_verified'
                        outcome=api.wait()['applyOutcome'];h.check(outcome['state']=='committed' and outcome['code']==terminal and outcome['changes']==1,'exact historical fill committed terminal, one selected column')
                        code,e=api.req('apply',fill_body(r,writer,lab.pg,legacy));h.check(code==409 and e.get('code')=='approval_invalid','consumed historical effect cannot replay')
                        api.compare('ddl');h.check(find(api,lab,name)['state']=='Equal','fresh normal selected NOT NULL equal')
                        if lab.pg and legacy:
                            second=find(api,lab,LEGACY_PG_SECOND);unsupported=find(api,lab,LEGACY_PG_UNSUPPORTED)
                            h.check(second['state']=='Different' and second['selectable'] and unsupported['state']=='Different' and not unsupported['selectable'],'only chosen legacy fill applied; other eligible and unsupported changes remain independent')
                        if lab.pg:
                            now=lab.history(dst,name)
                            h.check(P.canonical(lab.rows(dst,name))==P.canonical(expected) and now['notnull'],'exact all historical tuples, only selected NULLs changed and native NOT NULL')
                            h.check(fill_history_preserved(hist,now,legacy) and lab.raw_metadata(dst,name,True)==raw and lab.permissions(dst,name)==acl,'native current default OID/tree/revision, selected attribute revision, missing history, all permissions and other raw attributes intact')
                            if pg_additional or pg_extension:h.check(lab.sibling_revisions(dst,name)==siblings,'all sibling native attribute revisions unchanged')
                            if pg_extension:h.check(PB.extension_oracle(lab,dst,name,now,historical,current,bounded) and lab.rows(src,name)==source_binary and lab.rows(backup,name)==restore_binary,'exact typmod/collation and independent complete binary source/restore unchanged')
                            n=lab.qname(name);fields='(n) VALUES(NULL)' if legacy else '(a,b,n) VALUES(99,98,NULL)'
                            lab.reject(dst,f'INSERT INTO {n}{fields};',OWNER,'null value')
                            probe=f'INSERT INTO {n} DEFAULT VALUES' if legacy else f'INSERT INTO {n}(a,b) VALUES(99,98)'
                            ret='n' if not broad else f"encode(pg_catalog.{pg_module.CASES[name][1]}(n),'hex')"
                            h.check(lab.tx(dst,probe+' RETURNING '+ret+';','ROLLBACK')==str(current) and P.canonical(lab.rows(dst,name))==P.canonical(expected),'native future omission uses exact current DEFAULT, explicit NULL rejected and rollback exact')
                        elif additional:
                            h.check(tuple(sorted(lab.all_rows(dst,name).splitlines()))==expected and lab.nulls(dst,c)==0 and SA.native_fill_identity_effect(c,components,lab.native_identity(dst,name)) and SA.all_native_fill_identities(c,initial[2],state(dst)[2]),'native exact full tuple byte digests, original DEFAULT association, exact unrelated and expected selected allocation identity effect')
                            lab.max_history(dst,c);lab.future(dst,c)
                            h.check(lab.counter(dst)==lab.counter(src)==lab.counter(backup)=='12','unrelated actual allocator unchanged')
                        else:
                            h.check(lab.all_rows(dst,name)==expected and lab.num_null(dst,c)==0 and lab.components(dst,name)==components,'native exact complete tuple bytes and DEFAULT/other physical components preserved')
                            committed=state(dst) if remaining else None
                            lab.future(dst,c)
                            if remaining:h.check(state(dst)==committed and lab.components(dst,name)==components,'future probes retain exact committed association, physical graph and tuples')
                        h.check(lab.catalog(dst,name)==lab.catalog(src,name) and lab.physical(dst,name)==physical and lab.unrelated(dst,name,names)==unrelated,'native selected shape and physical heap, unselected objects intact')
                        initial_base=initial[0] if lab.pg else initial
                        h.check(lab.snapshot_exact(dst)[0][1:3]==initial_base[0][0][1:3] and lab.marker(dst)==initial_base[0][1],'all global permissions and marker exact')
                        kind='committed'
                if kind=='closed':h.check(state(dst)==initial,'closed native state exact')
            h.check(state(src)==source and state(backup)==restored,'exact original source and independently restored old target')
            if additional:h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'independent original and committed complete fixture statistics inventories unchanged')
            if remaining:
                stats_after=lab.statistics_inventory(dst);actual_components=dict(state(dst)[2])
                h.check(all(actual_components[n]==v for n,v in initial[2] if n!=name),"all independently observed unrelated native DEFAULT/allocation identities exact")
                h.check((SB.exact_stats_effect(stats_before,stats_after,name) if kind=='committed' else stats_after==stats_before) and lab.statistics_inventory(src)==source_stats and lab.statistics_inventory(backup)==restored_stats,'independent unrelated/source/restore statistics exact; only witnessed selected auto-stat scope')
            results.append({'case':name,'state':kind,'checks':h.N-start})
        except Exception as failed:
            diag=failure_readback(api,lab,state,initial,source,restored,backup);results.append({'case':name,'state':'failed','checks':h.N-start,'failureType':type(failed).__name__,'diagnostics':diag});print('DIAGNOSTIC historical fill '+json.dumps(diag),flush=True);raise
    return results

def main():
    p=argparse.ArgumentParser();p.add_argument('--mode',choices=('closed','admitted'),required=True);p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--engine',choices=('SqlServer','PostgreSql'),required=True);p.add_argument('--scope',choices=('basic','broad','broad-remaining','legacy','additional','pg-additional','pg-broad-extension'),required=True);p.add_argument('--batch-snapshots',action='store_true');p.add_argument('--bounded-coercion-proof',action='store_true');a=p.parse_args()
    if a.engine=='PostgreSql' and a.scope in ('additional','broad-remaining'):p.error('additional SQL Server scope only')
    if a.engine!='PostgreSql' and a.scope in ('pg-additional','pg-broad-extension'):p.error('additional PostgreSQL scope only')
    if a.bounded_coercion_proof and (a.engine!='PostgreSql' or a.scope!='pg-broad-extension' or not a.case or not set(a.case).issubset({'bg_broad_fill_char','bg_broad_fill_varchar_bounded'})):p.error('bounded coercion proof requires exact selected bounded character PostgreSQL fill cases')
    if a.batch_snapshots and a.scope not in ('additional','broad-remaining'):p.error('batching currently restricted to additional or remaining finite SQL Server oracle')
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated historical NULL fill normal Web selector required')
    root=a.candidate.resolve();frozen=exact_build(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    engine=a.engine;pg=engine=='PostgreSql';h.cmd(['docker','image','inspect',h.PG_IMAGE if pg else h.SQL_IMAGE]);before=inventory(h)
    module=PA if a.scope=='pg-additional' else PB if a.scope in ('broad','pg-broad-extension') else P
    if pg:
        lab=LegacyPgLab(h) if a.scope=='legacy' else module.FillLab(h)
        candidates=(LEGACY_PG,) if a.scope=='legacy' else tuple(PB.EXTENSION_CASES if a.scope=='pg-broad-extension' else PB.STANDARD_CASES if a.scope=='broad' else module.CASES)
        cases=tuple(c for c in candidates if not a.case or c in a.case);names=LEGACY_PG_NAMES if a.scope=='legacy' else cases+module.NEG
    else:
        lab=AdditionalLab(h) if a.scope=='additional' else BroadRemainingLab(h) if a.scope=='broad-remaining' else BroadLab(h) if a.scope=='broad' else SignedLab(h,a.scope=='legacy')
        cases=tuple(c for c in lab.cases if not a.case or c.name in a.case);names=tuple(c.name for c in cases)+((SA.GUARD,) if a.scope=='additional' else (SB.GUARD,) if a.scope in ('broad','broad-remaining') else ())
    src,dst=lab.names;assert cases and (not a.case or len(cases)==len(a.case))
    out=Path(tempfile.mkdtemp(prefix='f103-historical-null-fill-web-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[];made=False;log=out/'web.log';batcher=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch(engine,('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        if pg:
            for node in lab.names:low_user(lab,node)
            if a.scope=='legacy':lab.seed()
            else:seed_pg(lab,module,cases)
        else:
            for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if a.scope=='additional':
            for c in cases:lab.source_exact(src,c);lab.target_original(dst,c);lab.max_history(backup,c)
            h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'initial complete fixture statistics-free native inventory')
        if a.scope=='broad-remaining':h.check(all(row[0] not in names for n in (src,dst,backup) for row in lab.statistics_inventory(n)),'initial selected finite fixture stats-free; observe complete native inventory')
        if a.batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=pg_state(lab,src,names) if pg else lab.state_columns(src,names);restored=pg_state(lab,backup,names) if pg else lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored target shape and old data')
        if a.bounded_coercion_proof:
            from pg_broad_default_extension_native import pinned_coercion_catalog,exact_coercion_catalog
            catalogs=[pinned_coercion_catalog(lab,node) for node in (src,dst,backup)]
            (out/'coercion-identities.json').write_text(json.dumps(catalogs,indent=2)+'\n')
            h.check(all(exact_coercion_catalog(c) for c in catalogs) and catalogs[0]==catalogs[1]==catalogs[2],'exact independently observed self-cast catalog identities')
            for name in cases:
                own=lab.history(dst,name);current=lab.wire(dst,name,PB.CASES[name][3]);historical=lab.wire(dst,name,PB.CASES[name][2])
                (out/(name+'-default-ast.json')).write_text(json.dumps(own,indent=2,default=str)+'\n')
                h.check(PB.extension_oracle(lab,dst,name,own,historical,current,True),'actual native bounded AST and current/historical wire before normal Web review')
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
                        exercise(api,lab,cases,names,a.scope,a.mode,h.connection(engine,tp,OWNER,h.WRITE),reader,h.connection(engine,tp,LOW,h.WRITE),source,restored,backup,results,a.bounded_coercion_proof)
                    finally:api.close()
                finally:
                    if server.poll() is None:server.terminate()
                    try:server.wait(timeout=10)
                    except subprocess.TimeoutExpired:server.kill();server.wait(timeout=5)
    finally:
        if log.exists():
            safe=log.read_text(errors='replace')
            for secret in (h.READ,h.WRITE,h.PASSWORD,getattr(lab,'owner_password',h.PASSWORD),lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
            log.write_text(safe)
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact Docker inventory restored')
        receipt={'engine':engine,'candidateCommit':frozen[0],'src':a.src,'mode':a.mode,'scope':a.scope,'boundedCoercionProof':a.bounded_coercion_proof,'build':frozen[2],'fixtureSha256':sha(Path(__file__)),'results':results,'checks':h.N,'inventoryUnchanged':clean,'sourceAndBuildUnchanged':exact_build(root,a.src)==frozen,'snapshotBatching':batcher.receipt() if batcher is not None else None}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases)+(len(module.NEG) if pg and a.scope!='legacy' else 0) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
