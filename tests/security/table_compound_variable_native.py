#!/usr/bin/env python3
"""Independent native F1-02 reference in labelled fresh databases, not product Apply."""
import argparse
from dataclasses import dataclass
from pathlib import Path
import hashlib
import json
import os
import shutil
import subprocess
import tempfile

from schema_composition_variable_native import Lab, OWNER, ROOT, inventory

SELECTOR='BLUEGATE_F1_TABLE_VARIABLE_NATIVE_ONLY'

@dataclass(frozen=True)
class Case:
    name:str; typ:str; start:int; step:int
    mode:str=''; minimum:int=0; maximum:int=0; cache:int=1; cycle:bool=False
    default:int=7; check:int=0; extra:bool=False; unique:bool=False; exhaust:bool=False

SQL_CASES=(
 Case('bg_id_tiny0','tinyint',0,1),
 Case('bg_id_tinymax','tinyint',255,1,exhaust=True),
 Case('bg_id_smallneg','smallint',-7,-2),
 Case('bg_id_smallmin','smallint',-32768,-1,exhaust=True),
 Case('bg_id_intzero','int',0,-1),
 Case('bg_id_intmax','int',2147483647,1,exhaust=True),
 Case('bg_id_bigmin','bigint',-9223372036854775808,1),
 Case('bg_id_bigmax','bigint',9223372036854775807,-1),
 Case('bg_id_bigstep','bigint',0,2147483648),
 Case('bg_id_ord','int',11,3,extra=True,unique=True),
)
PG_CASES=(
 Case('bg_id_pgsmall','smallint',-11,3,'ALWAYS',-30,45,4,True),
 Case('bg_id_pgint','integer',50,-7,'BY DEFAULT',-100,100,3,False,5,2),
 Case('bg_id_pgbigneg','bigint',-2147483649,-3,'ALWAYS',-9223372036854775808,9223372036854775807,2),
 Case('bg_id_pgbigpos','bigint',2147483648,11,'BY DEFAULT',1,9223372036854775807,5,True,5,2),
 Case('bg_id_pgmin','smallint',-32768,-1,'ALWAYS',-32768,32767,1,False,exhaust=True),
 Case('bg_id_pgmax','integer',2147483647,1,'BY DEFAULT',1,2147483647,1,False,5,2,exhaust=True),
 Case('bg_id_pgcycle','smallint',3,1,'ALWAYS',1,3,1,True),
 Case('bg_id_ord','integer',11,3,'ALWAYS',1,999,1,False,extra=True,unique=True),
)

class TableLab(Lab):
    def __init__(self,h,engine):
        super().__init__(h,engine);self.schema='bg_id_scope' if self.pg else 'dbo';self.cases=PG_CASES if self.pg else SQL_CASES
        self.scopes=('public','bg_id_scope') if self.pg else ('dbo',)
    def initialize(self,node,source):
        super().initialize(node,source)
        if self.pg:
            self.admin(node,"CREATE SCHEMA bg_id_scope AUTHORIZATION dbcmp_writer; GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;",False)
        else:
            # Solely fresh synthetic native-reference account. This is not
            # proof that this profile satisfies a particular product gate.
            self.admin(node,'GRANT ALTER ON SCHEMA::dbo TO dbcmp_writer; GRANT SELECT,INSERT,VIEW DEFINITION TO dbcmp_writer;',False)
            self.admin(node,'GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;',False,'master')
    def name(self,c):
        assert c in self.cases
        return self.schema+'.'+c.name
    def sequence(self,c):
        assert self.pg and c in self.cases
        return self.name(c)+'_allocator'
    def create(self,c):
        n=self.name(c)
        if self.pg:
            i=f'id {c.typ} GENERATED {c.mode} AS IDENTITY (SEQUENCE NAME {self.sequence(c)} START WITH {c.start} INCREMENT BY {c.step} MINVALUE {c.minimum} MAXVALUE {c.maximum} CACHE {c.cache} {"CYCLE" if c.cycle else "NO CYCLE"})'
            d=f'n integer NOT NULL DEFAULT {c.default}'
        else:
            i=f'id {c.typ} IDENTITY({c.start},{c.step}) NOT NULL'
            d=f'n int NOT NULL CONSTRAINT df_{c.name} DEFAULT ({c.default})'
        columns=[i,d] if not c.extra else ['before_id int NULL',i,'code int NOT NULL',d,'after_n int NULL']
        check_name='ck_'+c.name+('_n' if self.pg else '')
        constraints=[f'CONSTRAINT {check_name} CHECK (n >= {c.check})']
        if c.unique:constraints.append(f'CONSTRAINT uq_{c.name} UNIQUE (code)')
        return f'CREATE TABLE {n} ('+', '.join(columns+constraints)+');'+('' if self.pg else '\nGO\n')
    def insert(self,c,code=17):
        n=self.name(c);cols='(code)' if c.extra else '';vals=f' VALUES ({code})' if c.extra else ' DEFAULT VALUES'
        if self.pg:return f'INSERT INTO {n} {cols}{vals} RETURNING id,n;'
        return f'INSERT INTO {n} {cols} OUTPUT inserted.id,inserted.n{vals};\nGO\n'
    def omitted(self,node,c,code=17):
        return self.login(node,self.insert(c,code)).strip().replace('|',' ').split()
    def count(self,node,c):
        return int(self.admin(node,f'SELECT COUNT(*) FROM {self.name(c)};'))
    def allocator(self,node,c):
        if self.pg:
            return self.admin(node,f'SELECT last_value::text||\'|\'||is_called::text FROM {self.sequence(c)};')
        return self.admin(node,f"SELECT COALESCE(CONVERT(varchar(40),last_value),'NULL') FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'{self.name(c)}');")
    def declaration(self,node,c):
        n=self.name(c)
        if self.pg:
            return self.admin(node,f"""SELECT a.attnum,a.attname,format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity,a.attgenerated,COALESCE(pg_get_expr(d.adbin,d.adrelid),'') FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;
SELECT p.seqtypid::regtype,p.seqstart,p.seqincrement,p.seqmin,p.seqmax,p.seqcache,p.seqcycle,s.relname,pg_get_userbyid(s.relowner),s.relacl FROM pg_sequence p JOIN pg_class s ON s.oid=p.seqrelid WHERE s.oid='{self.sequence(c)}'::regclass;
SELECT d.refobjsubid,d.deptype FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid='{self.sequence(c)}'::regclass AND d.refclassid='pg_class'::regclass AND d.refobjid='{n}'::regclass AND d.deptype='i';
SELECT conname,contype,pg_get_constraintdef(oid),convalidated FROM pg_constraint WHERE conrelid='{n}'::regclass ORDER BY conname;""")
        return self.admin(node,f"""SELECT column_id,name,TYPE_NAME(system_type_id),is_nullable,is_identity,max_length,precision,scale FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') ORDER BY column_id;
SELECT column_id,TYPE_NAME(system_type_id),CONVERT(varchar(40),seed_value),CONVERT(varchar(40),increment_value),is_not_for_replication FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'{n}');
SELECT name,parent_column_id,definition,is_system_named FROM sys.default_constraints WHERE parent_object_id=OBJECT_ID(N'{n}') ORDER BY name;
SELECT name,definition,is_disabled,is_not_trusted FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'{n}') ORDER BY name;
SELECT name,type,unique_index_id FROM sys.key_constraints WHERE parent_object_id=OBJECT_ID(N'{n}') ORDER BY name;""")
    def state(self,node,created=(),db='dbcmp'):
        # Backup and before-image use own raw catalog snapshots, not cross-DB IDs.
        scope=tuple(self.raw(node,s,db) for s in self.scopes)
        keep=self.admin(node,f'SELECT n FROM {self.scopes[0]}.bg_keep ORDER BY n;',db=db)
        live=tuple((self.allocator(node,c),self.admin(node,f'SELECT * FROM {self.name(c)} ORDER BY id;')) for c in created)
        return scope,self.security(node,db),keep,live
    def reject(self,node,cmd,user,needle):
        super().reject(node,cmd,user,needle)
    def check_negative(self,node,c):
        n=self.name(c);h=self.h;extra=',code' if c.extra else '';value=',888' if c.extra else ''
        self.reject(node,f'INSERT INTO {n}(n{extra}) VALUES ({c.check-1}{value});'+('' if self.pg else '\nGO\n'),OWNER,'check constraint')
        h.check(self.count(node,c)==1,'CHECK rejected incompatible omitted-id row without inserting')
        if c.unique:
            self.reject(node,self.insert(c,17),OWNER,'unique')
            h.check(self.count(node,c)==1,'UNIQUE rejected duplicate explicit code')
    def native(self,selected,out):
        h=self.h;src,dst=self.names
        for i,node in enumerate(self.names):
            actual,_=h.launch(self.engine,('src','dst')[i]);assert actual==node;self.initialize(node,i==0)
        backup,backup_db,_=self.backup(dst) if self.pg else self.backup_sql_cluster(dst)
        backup_before=self.state(backup,db=backup_db);created=[]
        # Seed source once; live allocator must differ from fresh target.
        for c in selected:
            self.tx(src,self.create(c),'COMMIT')
            h.check(self.omitted(src,c)==[str(c.start),str(c.default)],c.name+' native source first omitted ID and DEFAULT')
        source_before=self.state(src,selected)
        for c in selected:
            before=self.state(dst,created)
            prior_declarations=tuple(self.declaration(dst,x) for x in created)
            self.reject(dst,self.create(c),'dbcmp_reader','permission')
            h.check(self.state(dst,created)==before,c.name+' insufficient reader rejected without mutation')
            self.tx(dst,self.create(c),'ROLLBACK')
            h.check(self.state(dst,created)==before,c.name+' rollback of composed table exact')
            self.reject(dst,self.create(c)+f'ALTER TABLE {self.name(c)} ADD CONSTRAINT bad_fk FOREIGN KEY(n) REFERENCES {self.schema}.absent_table(n);'+('' if self.pg else '\nGO\n'),OWNER,'absent_table')
            h.check(self.state(dst,created)==before,c.name+' late native failure rolled back full table')
            # Sequence name collision for PG; named constraint collision for SQL.
            if self.pg:
                collision=f'CREATE SEQUENCE {self.sequence(c)};'
            else:
                collision=f'CREATE TABLE dbo.bg_constraint_collision(x int CONSTRAINT df_{c.name} DEFAULT 1);\nGO\n'
            if not c.extra:
                self.tx(dst,collision,'COMMIT');state=self.state(dst,created)
                self.reject(dst,self.create(c),OWNER,'already')
                h.check(self.state(dst,created)==state,c.name+' named component collision rejected, object untouched')
                self.tx(dst,(f'DROP SEQUENCE {self.sequence(c)};' if self.pg else 'DROP TABLE dbo.bg_constraint_collision;\nGO\n'),'COMMIT')
            self.tx(dst,self.create(c),'COMMIT')
            h.check(self.declaration(src,c)==self.declaration(dst,c),c.name+' exact ordered columns, identity declaration, owned/constraint graph match')
            h.check(self.count(dst,c)==0 and self.allocator(dst,c)==(str(c.start)+'|false' if self.pg else 'NULL'),c.name+' empty new target and initial allocator, not source live state')
            h.check(self.omitted(dst,c)==[str(c.start),str(c.default)],c.name+' target first omitted ID/DEFAULT exact')
            if c.exhaust:
                self.reject(dst,self.insert(c),OWNER,'maximum' if self.pg and c.step>0 else 'minimum' if self.pg else 'overflow')
                h.check(self.count(dst,c)==1,c.name+' native type/sequence exhaustion rejects second generated ID')
            else:
                self.check_negative(dst,c)
            if self.pg and c.name=='bg_id_pgcycle':
                h.check(self.omitted(dst,c)==['2',str(c.default)],'bounded cycle wraps and advances after rejected CHECK burns value')
            if self.pg and not c.exhaust and not c.extra:
                stmt=f'INSERT INTO {self.name(c)}(id,n) VALUES ({c.start},{c.default});'
                if c.mode=='ALWAYS':self.reject(dst,stmt,OWNER,'cannot insert a non-default value')
                else:self.tx(dst,stmt,'COMMIT');h.check(self.count(dst,c)==2,'BY DEFAULT accepts explicit ID without implicit override')
            h.check(self.state(dst,created)[3]==before[3] and tuple(self.declaration(dst,x) for x in created)==prior_declarations,c.name+' pre-existing target live counters, rows and ordered declarations remain exact')
            created.append(c)
            h.check(self.state(src,selected)==source_before,c.name+' source catalog, data and live allocators exact')
            h.check(self.state(backup,db=backup_db)==backup_before,c.name+' independent restored backup exact')
            h.check(self.security(dst)==before[1] and self.admin(dst,f'SELECT n FROM {self.scopes[0]}.bg_keep ORDER BY n;')==before[2],c.name+' unrelated security and sentinel values exact')
        return h.N

def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated synthetic native reference selector required')
    p=argparse.ArgumentParser();p.add_argument('--engine',required=True,choices=('SqlServer','PostgreSql'));p.add_argument('--case',action='append');a=p.parse_args()
    assert shutil.disk_usage(ROOT).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h);lab=TableLab(h,a.engine)
    cases=tuple(c for c in lab.cases if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    out=Path(tempfile.mkdtemp(prefix='f1-table-native-evidence.',dir=ROOT.parent));print('Evidence:',out,flush=True);made=False;passed=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        lab.native(cases,out);passed=True
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact Docker inventory restored')
        receipt={'engine':a.engine,'cases':[c.name for c in cases],'checks':h.N,'passed':passed and clean,'inventoryUnchanged':clean,'fixtureSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),'scope':'Independent native reference only, not product Apply'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert passed and clean

if __name__=='__main__':main()
