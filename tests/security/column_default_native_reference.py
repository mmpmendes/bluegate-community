#!/usr/bin/env python3
"""Native F1-03 literal DEFAULT reference, not product admission.

Fixed synthetic values, separate historical append effect and future omission.
No user SQL, schema comparison mutation gate, or automatic data repair.
"""
import argparse
from dataclasses import asdict, dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile

from column_widen_native_reference import WidenLab, MAX_ROWS, MAX_BYTES, digest
from schema_composition_variable_native import OWNER, ROOT, inventory

SELECTORS={'SqlServer':'BLUEGATE_SQL_COLUMN_DEFAULT_NATIVE_ONLY','PostgreSql':'BLUEGATE_PG_COLUMN_DEFAULT_NATIVE_ONLY'}
@dataclass(frozen=True)
class LiteralCase:
    name:str
    typ:str
    family:str
    literal:str
    send:str=''

SQL_CASES=(
 LiteralCase('bg_sql_def_bit','bit','boolean','1'),
 LiteralCase('bg_sql_def_guid','uniqueidentifier','uuid',"'12345678-0123-4567-89ab-0123456789ab'"),
 LiteralCase('bg_sql_def_unicode','nvarchar(17)','unicode',"N'Å漢𝄞 é '"),
 LiteralCase('bg_sql_def_binary','varbinary(12)','binary','0xFF000100'),
 LiteralCase('bg_sql_def_numeric','numeric(38,6)','numeric','12345678901234567890123456789012.123456'),
 LiteralCase('bg_sql_def_temporal','datetimeoffset(7)','temporal',"'2024-02-29T12:34:56.1234567+05:30'"),
)
PG_CASES=(
 LiteralCase('bg_pg_def_bool','boolean','boolean','true','boolsend'),
 LiteralCase('bg_pg_def_uuid','uuid','uuid',"'12345678-0123-4567-89ab-0123456789ab'",'uuid_send'),
 LiteralCase('bg_pg_def_text','text','unicode',"'Å漢𝄞 é '",'textsend'),
 LiteralCase('bg_pg_def_bytea','bytea','binary',"'\\xFF000100'::bytea",'byteasend'),
 LiteralCase('bg_pg_def_numeric','numeric(40,6)','numeric','1234567890123456789012345678901234.123456','numeric_send'),
 LiteralCase('bg_pg_def_temporal','timestamp(6) with time zone','temporal',"'2024-02-29 12:34:56.123456+05:30'",'timestamptz_send'),
)

TOKEN=re.compile(r'(?:N|V(?:[0-9a-fA-F]{2})*)\Z')
def rows_exact(output,fields,expected=None):
    lines=output.splitlines()
    assert len(lines)<=MAX_ROWS and (expected is None or len(lines)==expected)
    rows=[];size=0
    for line in lines:
        parts=line.split(':');assert len(parts)==fields and all(TOKEN.fullmatch(p) for p in parts)
        size+=sum(5+(len(p)-1)//2 for p in parts);assert size<=MAX_BYTES
        rows.append(tuple(p.upper() for p in parts))
    return tuple(sorted(rows))

class DefaultLab(WidenLab):
    def __init__(self,h,engine):
        super().__init__(h,engine);self.cases=PG_CASES if self.pg else SQL_CASES

    def initialize(self,node,source):
        super().initialize(node,source)
        if self.pg:self.admin(node,'GRANT USAGE ON SCHEMA bg_id_scope TO dbcmp_reader; CREATE INDEX bg_keep_default_ix ON public.bg_keep(n);',False)
        else:self.admin(node,'CREATE INDEX bg_keep_default_ix ON dbo.bg_keep(n);',False)

    def names_for(self,c):return ('id','old_value','payload','future_value')+(() if self.pg else ('filled_value',))

    def definition(self,c,name,required,default):
        assert c in self.cases and name in ('payload','future_value','filled_value','no_default')
        value=f'{name} {c.typ} '+('NOT NULL' if required else 'NULL')
        if default:
            value+=('' if self.pg else f' CONSTRAINT df_{c.name}_{name}')+f' DEFAULT ({c.literal})'
        return value

    def create_case(self,c,source):
        cols=['id int NOT NULL','old_value int NULL']
        if source:
            cols += [self.definition(c,'payload',True,True),self.definition(c,'future_value',False,True)]
            if not self.pg:cols.append(self.definition(c,'filled_value',False,True))
        return self.batch(f'CREATE TABLE {self.qname(c.name)}('+','.join(cols)+');')

    def add(self,c,name,required,default,with_values=False):
        assert not with_values or not self.pg and default and not required
        return self.batch(f'ALTER TABLE {self.qname(c.name)} ADD '+('COLUMN ' if self.pg else '')+
                          self.definition(c,name,required,default)+(' WITH VALUES' if with_values else '')+';')

    def set_default(self,c):
        n=self.qname(c.name)
        sql=(f'ALTER TABLE {n} ALTER COLUMN future_value SET DEFAULT ({c.literal});' if self.pg else
             f'ALTER TABLE {n} ADD CONSTRAINT df_{c.name}_future_value DEFAULT ({c.literal}) FOR future_value;')
        return self.batch(sql)

    def probe(self,c):
        return self.batch(f'INSERT INTO {self.qname(c.name)}(id,old_value) VALUES (99,17);')

    def grant_explicit(self,node,c):
        n=self.qname(c.name)
        if self.pg:self.admin(node,f'GRANT SELECT ON {n} TO dbcmp_reader; GRANT SELECT(old_value) ON {n} TO dbcmp_reader;',False)
        else:self.admin(node,f'GRANT SELECT,ALTER,UPDATE ON OBJECT::{n} TO {OWNER}; GRANT SELECT ON OBJECT::{n} TO dbcmp_reader; GRANT SELECT ON OBJECT::{n}(old_value) TO dbcmp_reader;',False)

    def acl(self,node,c):
        n=self.qname(c.name)
        if self.pg:
            sql=f"""SELECT relacl::text FROM pg_class WHERE oid='{n}'::regclass;
SELECT attnum,attacl::text FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0 AND attacl IS NOT NULL ORDER BY attnum;"""
        else:
            sql=f"""SELECT class,major_id,minor_id,permission_name,state,grantee_principal_id,grantor_principal_id
FROM sys.database_permissions WHERE class=1 AND major_id=OBJECT_ID(N'{n}') ORDER BY minor_id,permission_name,state,grantee_principal_id,grantor_principal_id;"""
        acl=self.admin(node,sql);assert acl
        return acl

    def catalog(self,node,name):
        base=super().catalog(node,name);n=self.qname(name)
        if self.pg:return base
        defaults=self.admin(node,f"""SELECT c.column_id,d.name,d.definition,d.is_system_named FROM sys.default_constraints d
JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
WHERE d.parent_object_id=OBJECT_ID(N'{n}') ORDER BY c.column_id;""")
        return base+'\n'+defaults

    def pg_effect(self,node,c,name):
        assert self.pg and name in ('payload','future_value')
        n=self.qname(c.name)
        return self.admin(node,f"""SELECT a.atthasdef::text||':'||a.atthasmissing::text||':'||(a.attmissingval IS NOT NULL)::text||':'||EXISTS(
SELECT 1 FROM pg_attrdef d WHERE d.adrelid=a.attrelid AND d.adnum=a.attnum)::text
FROM pg_attribute a WHERE a.attrelid='{n}'::regclass AND a.attname='{name}';""")

    def row_sql(self,c,fields):
        assert tuple(fields)==self.names_for(c)[:len(fields)]
        parts=[]
        for name in fields:
            if self.pg:
                send='int4send' if name in ('id','old_value') else c.send
                assert re.fullmatch('[a-z0-9_]+',send)
                value=f"encode(pg_catalog.{send}({name}),'hex')";concat='||'
            else:
                value=f'CONVERT(varchar(max),CONVERT(varbinary(max),{name}),2)';concat='+'
            parts.append(f"(CASE WHEN {name} IS NULL THEN 'N' ELSE 'V'{concat}{value} END)")
        token=(concat+"':'"+concat).join(parts)
        return f"SELECT {token} FROM {self.qname(c.name)};"

    def snapshot_rows(self,node,c,fields,expected=None):
        return rows_exact(self.admin(node,self.row_sql(c,fields)),len(fields),expected)

    def all_rows(self,node,name):
        c=self.case(name)
        fields=tuple(s.split(':',1)[1] for s in self.ordinal(node,name))
        return self.snapshot_rows(node,c,fields)

    def native_default(self,cases):
        h=self.h;src,dst=self.names
        for i,node in enumerate(self.names):
            actual,_=h.launch(self.engine,('src','dst')[i]);assert actual==node;self.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                self.tx(node,self.create_case(c,source),'COMMIT')
                self.tx(node,self.probe(c) if source else self.batch(f'INSERT INTO {self.qname(c.name)}(id,old_value) VALUES (1,7),(1,7),(2,NULL);'),'COMMIT')
                self.grant_explicit(node,c)
        names=tuple(c.name for c in cases)
        backup,db,_=self.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source_state=self.state_columns(src,names);restore_state=self.state_columns(backup,names)
        source_acl=tuple(self.acl(src,c) for c in cases);restore_acl=tuple(self.acl(backup,c) for c in cases)
        h.check(self.marker(dst)==self.marker(backup) and self.marker(src)!=self.marker(dst) and
                all(self.catalog(dst,n)==self.catalog(backup,n) and self.all_rows(dst,n)==self.all_rows(backup,n) for n in names),
                'independent restored target matches original native declarations and exact old rows')
        for c in cases:
            first=h.N;name=c.name;fields=self.names_for(c)
            orig=self.state_columns(dst,names);unselected=self.unrelated(dst,name,names)
            old=self.snapshot_rows(dst,c,fields[:2],3);acl=self.acl(dst,c)
            physical=self.physical_parts(dst,c)
            ref=self.snapshot_rows(src,c,fields,1)[0];literal=ref[2]
            h.check(literal!='N' and all(t==literal for t in ref[2:]) and len(set(old))==2 and any(r[-1]=='N' for r in old),
                    name+' independent native source omitted literal; old tuple witness includes NULL and duplicate')
            self.reject(dst,self.add(c,'payload',True,True),'dbcmp_reader','must be owner' if self.pg else 'permission')
            h.check(self.state_columns(dst,names)==orig,name+' legitimate SELECT reader cannot add DEFAULT')
            self.reject(dst,self.add(c,'no_default',True,False),OWNER,'contains null values' if self.pg else 'only allows columns to be added')
            h.check(self.state_columns(dst,names)==orig,name+' nonempty required ADD without DEFAULT rejected; no invented value')
            required=self.add(c,'payload',True,True)
            expected=tuple(sorted(r+(literal,) for r in old))
            trial=self.tx(dst,required+self.batch(self.row_sql(c,fields[:3])),'ROLLBACK')
            h.check(rows_exact(trial,3,3)==expected and self.state_columns(dst,names)==orig,name+' required literal historical fill inside trial and exact rollback')
            self.reject(dst,required+required,OWNER,'already exists' if self.pg else 'specified')
            h.check(self.state_columns(dst,names)==orig,name+' later duplicate native DDL failure rolls back first historical effect')
            self.tx(dst,required,'COMMIT')
            req_state=self.state_columns(dst,names)
            h.check(self.snapshot_rows(dst,c,fields[:3],3)==expected and self.acl(dst,c)==acl,name+' required literal fills all historical rows, old values and ACL exact')
            if self.pg:
                h.check(self.pg_effect(dst,c,'payload')=='true:true:true:true' and self.pg_effect(src,c,'payload')=='true:false:false:true',
                        name+' native stored missing-value observation distinct from plain source current pg_attrdef')
            self.tx(dst,self.add(c,'future_value',False,False),'COMMIT')
            future=tuple(sorted(r+('N',) for r in expected))
            h.check(self.snapshot_rows(dst,c,fields[:4],3)==future,name+' nullable ADD without DEFAULT leaves existing rows NULL')
            if self.pg:h.check(self.pg_effect(dst,c,'future_value')=='false:false:false:false',name+' no historical missing value or pg_attrdef for nullable ADD without default')
            future_state=self.state_columns(dst,names)
            trial=self.tx(dst,self.set_default(c)+self.probe(c)+self.batch(self.row_sql(c,fields[:4])),'ROLLBACK')
            h.check(rows_exact(trial,4,4)==tuple(sorted(future+(ref[:4],))) and self.state_columns(dst,names)==future_state,
                    name+' future-only SET DEFAULT omission works but historical NULLs remain; rollback exact')
            self.tx(dst,self.set_default(c),'COMMIT')
            h.check(self.snapshot_rows(dst,c,fields[:4],3)==future,name+' SET DEFAULT changes future omission only, not historical data')
            if self.pg:h.check(self.pg_effect(dst,c,'future_value')=='true:false:false:true',name+' current pg_attrdef present without native historical missing value')
            else:
                # SQL nullable WITH VALUES deliberately has historical effect;
                # this is a separate explicit native operation.
                fill_before=self.state_columns(dst,names)
                fill=self.add(c,'filled_value',False,True,True)
                final=tuple(sorted(r+(literal,) for r in future))
                trial=self.tx(dst,fill+self.batch(self.row_sql(c,fields)),'ROLLBACK')
                h.check(rows_exact(trial,5,3)==final and self.state_columns(dst,names)==fill_before,
                        name+' nullable ADD DEFAULT WITH VALUES explicit historical effect and rollback')
                self.tx(dst,fill,'COMMIT');future=final
            final_state=self.state_columns(dst,names);after_phys=self.physical_parts(dst,c)
            h.check(self.catalog(dst,name)==self.catalog(src,name) and self.snapshot_rows(dst,c,fields,3)==future and self.acl(dst,c)==acl,
                    name+' native final declarations match source, historical effects exactly distinct, selected ACL unchanged')
            trial=self.tx(dst,self.probe(c)+self.batch(self.row_sql(c,fields)),'ROLLBACK')
            h.check(rows_exact(trial,len(fields),4)==tuple(sorted(future+(ref,))) and self.state_columns(dst,names)==final_state,
                    name+' independent source and target omitted literals equal; rolled-back insert retains old rows')
            h.check(after_phys[0]==physical[0],name+' selected table native identity retained; storage observed not inferred')
            h.check(self.unrelated(dst,name,names)==unselected and self.snapshot_exact(dst)[0][1:3]==orig[0][0][1:3] and self.marker(dst)==orig[0][1],
                    name+' unrelated objects/index, rows, ACL/roles and marker unchanged')
            h.check(self.state_columns(src,names)==source_state and self.state_columns(backup,names)==restore_state and
                    tuple(self.acl(src,x) for x in cases)==source_acl and tuple(self.acl(backup,x) for x in cases)==restore_acl,
                    name+' source and physically distinct restored target unchanged')
            yield {'name':name,'family':c.family,'checks':h.N-first,'historicalRows':3,'valueSha256':digest(future),
                   'physicalIdentityRetained':True,'storageIdentifierChanged':after_phys[1]!=physical[1],
                   'note':'Native observation only; no product admission or no-rewrite claim.'}

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=tuple(SELECTORS),required=True);p.add_argument('--case',action='append')
    p.add_argument('--manifest',action='store_true');p.add_argument('--candidate',type=Path,default=ROOT);p.add_argument('--src')
    a=p.parse_args();eligible=PG_CASES if a.engine=='PostgreSql' else SQL_CASES
    cases=tuple(c for c in eligible if not a.case or c.name in a.case)
    if not cases or a.case and len(cases)!=len(a.case):p.error('unknown or duplicate fixed case')
    if a.manifest:
        print(json.dumps({'engine':a.engine,'cases':[asdict(c) for c in cases],
                          'limits':{'rows':MAX_ROWS,'bytes':MAX_BYTES},'scope':'native literal references; historical vs future-only; no product admission'},indent=2));return
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTORS[a.engine]} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':
        raise SystemExit('Dedicated labelled disposable native DEFAULT selector required')
    root=a.candidate.resolve()
    def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
    assert root==ROOT and a.src and re.fullmatch('[0-9a-f]{40}',a.src) and git('rev-parse','HEAD:src')==a.src
    fixture='tests/security/column_default_native_reference.py'
    assert not git('status','--porcelain','--','src',fixture)
    head=git('rev-parse','HEAD')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip(),'exclusive Docker slot required'
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE])
    initial=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=DefaultLab(h,a.engine);made=False;passed=False;results=[]
    out=Path(tempfile.mkdtemp(prefix='f1-column-default-reference-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for result in lab.native_default(cases):results.append(result)
        passed=len(results)==len(cases)
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==initial;h.check(clean,'exact isolated Docker inventory restored')
        unchanged=git('rev-parse','HEAD')==head and git('rev-parse','HEAD:src')==a.src and not git('status','--porcelain','--','src',fixture)
        receipt={'engine':a.engine,'candidateCommit':head,'src':a.src,'fixtureSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                 'cases':[c.name for c in cases],'checks':h.N,'results':results,'passed':passed and clean and unchanged,
                 'inventoryUnchanged':clean,'sourceUnchanged':unchanged,'scope':'native reference only; neither typed writer nor Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert passed and clean and unchanged
if __name__=='__main__':main()
