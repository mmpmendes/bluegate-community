#!/usr/bin/env python3
"""F1-03 ordinary native column reference. Test-only; no product Apply/gate.

The manifests are fixed synthetic SQL fragments, not user-supplied input.
Whole source, unrelated target and physically independent restored backup are
observed. Never substitute this reference for the actual typed writer or Web.
"""
import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from schema_composition_variable_native import OWNER, ROOT, inventory
from table_compound_variable_writer_native import ProductTableLab

SELECTORS={'SqlServer':'BLUEGATE_SQL_COLUMN_APPEND_NATIVE_ONLY','PostgreSql':'BLUEGATE_PG_COLUMN_APPEND_NATIVE_ONLY'}

@dataclass(frozen=True)
class Column:
    name:str
    typ:str
    lower:str
    upper:str
    family:str

@dataclass(frozen=True)
class Case:
    name:str
    columns:tuple
    prefix:str='plain'

SQL_INTS=(
    Column('tail_small','smallint','-32768','32767','integer'),
    Column('tail_int','int','-2147483648','2147483647','integer'),
    Column('tail_big','bigint','-9223372036854775808','9223372036854775807','integer'),
)
SQL_MANY=(
    Column('tail_unicode','nvarchar(17)',"N'Å漢𝄞 '","N'界é'","unicode"),
    Column('tail_bytes','varbinary(12)','0x00','0xFF00FF','binary'),
    Column('tail_decimal','decimal(18,4)','-99999999999999.9999','99999999999999.9999','numeric'),
    Column('tail_offset','datetimeoffset(3)',"'0001-01-01T00:00:00.000+00:00'","'9999-12-31T23:59:59.999+00:00'",'temporal'),
    Column('tail_guid','uniqueidentifier',"'00000000-0000-0000-0000-000000000000'","'ffffffff-ffff-ffff-ffff-ffffffffffff'",'uuid'),
    Column('tail_bit','bit','0','1','boolean'),
)
SQL_EXTRA=(
    Column('tail_tiny','tinyint','0','255','integer'),
    Column('tail_char','char(4)',"'a '","'ABCD'",'character'),
    Column('tail_varchar','varchar(12)',"'a '","'123456789012'",'character'),
    Column('tail_nchar','nchar(4)',"N'Å '","N'漢字'",'unicode'),
    Column('tail_binary','binary(4)','0x00','0xFFFFFFFF','binary'),
    Column('tail_date','date',"'0001-01-01'","'9999-12-31'",'temporal'),
    Column('tail_time','time(7)',"'00:00:00.0000000'","'23:59:59.9999999'",'temporal'),
    Column('tail_datetime','datetime2(7)',"'0001-01-01T00:00:00.0000000'","'9999-12-31T23:59:59.9999999'",'temporal'),
)
PG_INTS=(
    Column('tail_small','smallint','-32768','32767','integer'),
    Column('tail_int','integer','-2147483648','2147483647','integer'),
    Column('tail_big','bigint','-9223372036854775808','9223372036854775807','integer'),
)
PG_EXTRA=(
    Column('tail_numeric','numeric(18,4)','-99999999999999.9999','99999999999999.9999','numeric'),
    Column('tail_char','character(4)',"'Å '","'漢𝄞'",'character'),
    Column('tail_varchar','character varying(12)',"'Å漢𝄞 '","'界é'",'character'),
    Column('tail_bytes','bytea',"decode('00','hex')","decode('ff00ff','hex')",'binary'),
    Column('tail_date','date',"'0001-01-01'","'9999-12-31'",'temporal'),
    Column('tail_time','time(6) without time zone',"'00:00:00.000000'","'23:59:59.999999'",'temporal'),
    Column('tail_stamp','timestamp(6) without time zone',"'0001-01-01 00:00:00.000000'","'9999-12-31 23:59:59.999999'",'temporal'),
    Column('tail_tz','timestamp(3) with time zone',"'2026-01-01 00:00:00.123+03'","'2026-01-02 00:00:00.999-05'",'temporal'),
    Column('tail_uuid','uuid',"'00000000-0000-0000-0000-000000000000'","'ffffffff-ffff-ffff-ffff-ffffffffffff'",'uuid'),
    Column('tail_bool','boolean','false','true','boolean'),
)
SQL_CASES=(Case('bg_append_one',(SQL_INTS[1],)),Case('bg_append_many',SQL_MANY,'identity'),
           Case('bg_col_append_ints',SQL_INTS),Case('bg_col_append_other',SQL_EXTRA))
PG_CASES=(Case('bg_col_append_ints',PG_INTS),Case('bg_col_append_other',PG_EXTRA))
NEGATIVE=('bg_col_append_middle','bg_col_append_gap','bg_append_gap')
# Higher-level operation plan, not executed by the append selector. The
# manifest gives test boundaries and explicit negative classes; provider
# qualification will bind each admitted typed literal/transition independently.
DEFAULT_PLAN={'SqlServer':(('int','-2147483648','0','2147483647'),('bigint','-9223372036854775808','0','9223372036854775807'),('decimal(18,4)','-0.0001','0','1.2345'),('nvarchar(17)',"N'Å漢𝄞 '", "N''"),('varbinary(12)','0x00','0x'),('date',"'2024-02-29'"),('bit','0','1'),('uniqueidentifier',"'00000000-0000-0000-0000-000000000000'")),
 'PostgreSql':(('integer','-2147483648','0','2147483647'),('bigint','-9223372036854775808','0','9223372036854775807'),('numeric(18,4)','-0.0001','0','1.2345'),('character varying(17)',"'Å漢𝄞 '","''"),('bytea',"decode('00','hex')","decode('','hex')"),('date',"'2024-02-29'"),('boolean','false','true'),('uuid',"'00000000-0000-0000-0000-000000000000'"))}
WIDEN_PLAN={'SqlServer':(('varchar(8)','varchar(32)'),('nvarchar(8)','nvarchar(32)'),('varbinary(8)','varbinary(32)'),('smallint','int'),('int','bigint'),('decimal(10,2)','decimal(14,4)'),('time(3)','time(7)'),('datetime2(3)','datetime2(7)')),
 'PostgreSql':(('character varying(8)','character varying(32)'),('smallint','integer'),('integer','bigint'),('numeric(10,2)','numeric(14,4)'),('time(3) without time zone','time(6) without time zone'),('timestamp(3) without time zone','timestamp(6) without time zone'))}

class ColumnLab(ProductTableLab):
    def __init__(self,h,engine):
        super().__init__(h,engine);self.cases=PG_CASES if self.pg else SQL_CASES
    def qname(self,name):
        assert name in {c.name for c in self.cases}|set(NEGATIVE)
        return self.schema+'.'+name
    def batch(self,sql):return sql+'\n'+('' if self.pg else 'GO\n')
    def prefix(self,case):
        assert case in self.cases
        if case.prefix=='identity':
            assert not self.pg
            return ['id bigint IDENTITY(10,1) NOT NULL','n int NULL',f'CONSTRAINT pk_{case.name} PRIMARY KEY NONCLUSTERED(id)']
        return ['id int NOT NULL']
    def create_case(self,case,source):
        n=self.qname(case.name);prefix=self.prefix(case)
        # Table constraints must follow column definitions.
        columns=[x for x in prefix if not x.startswith('CONSTRAINT ')]+([f'{c.name} {c.typ} NULL' for c in case.columns] if source else [])
        cols=columns+[x for x in prefix if x.startswith('CONSTRAINT ')]
        sql=f'CREATE TABLE {n} ('+', '.join(cols)+');'
        if case.prefix=='identity':sql+=f' CREATE NONCLUSTERED INDEX ix_{case.name}_n ON {n}(n);'
        return self.batch(sql)
    def append_sql(self,name,columns):
        assert columns and all(isinstance(c,Column) for c in columns)
        n=self.qname(name)
        if self.pg:return self.batch(f'ALTER TABLE {n} '+', '.join(f'ADD COLUMN {c.name} {c.typ} NULL' for c in columns)+';')
        return self.batch(f'ALTER TABLE {n} ADD '+', '.join(f'{c.name} {c.typ} NULL' for c in columns)+';')
    def insert_old(self,node,case,source):
        n=self.qname(case.name)
        if case.prefix=='identity':
            vals='(-8),(9)' if source else '(4),(NULL),(4)'
            cols='n'
        else:
            vals='(7),(7)' if source else '(1),(1),(2)'
            cols='id'
        self.tx(node,self.batch(f'INSERT INTO {n}({cols}) VALUES {vals};'),'COMMIT')
    def witness_insert(self,case):
        n=self.qname(case.name);old='n' if case.prefix=='identity' else 'id'
        names=','.join(c.name for c in case.columns)
        values=[]
        for field in ('lower','upper'):
            values.append('('+','.join(['9191']+[getattr(c,field) for c in case.columns])+')')
        return self.batch(f'INSERT INTO {n}({old},{names}) VALUES '+','.join(values)+';')
    def catalog(self,node,name):
        n=self.qname(name)
        if self.pg:
            return self.admin(node,f"""SELECT a.attnum,a.attname,format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attisdropped,a.attidentity,a.attgenerated,COALESCE(co.collname,''),COALESCE(pg_get_expr(d.adbin,d.adrelid),'') FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum LEFT JOIN pg_collation co ON co.oid=a.attcollation WHERE a.attrelid='{n}'::regclass AND a.attnum>0 ORDER BY a.attnum;
SELECT conname,contype,pg_get_constraintdef(oid),convalidated FROM pg_constraint WHERE conrelid='{n}'::regclass ORDER BY conname;
SELECT pg_get_userbyid(relowner),relacl FROM pg_class WHERE oid='{n}'::regclass;""")
        return self.admin(node,f"""SELECT column_id,name,TYPE_NAME(system_type_id),TYPE_NAME(user_type_id),max_length,precision,scale,is_nullable,is_identity,is_computed,COALESCE(collation_name,'') FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') ORDER BY column_id;
SELECT column_id,seed_value,increment_value,is_not_for_replication FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'{n}');
SELECT name,type,is_system_named FROM sys.key_constraints WHERE parent_object_id=OBJECT_ID(N'{n}') ORDER BY name;
SELECT i.name,i.type,i.is_unique,i.is_primary_key,i.is_unique_constraint,ic.key_ordinal,c.name,ic.is_descending_key FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID(N'{n}') ORDER BY i.name,ic.key_ordinal;
SELECT USER_NAME(COALESCE(t.principal_id,s.principal_id)) FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.object_id=OBJECT_ID(N'{n}');""")
    def ordinal(self,node,name):
        n=self.qname(name)
        query=(f"SELECT attnum::text||':'||attname FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0 AND NOT attisdropped ORDER BY attnum;" if self.pg else f"SELECT CONVERT(varchar(12),column_id)+':'+name FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') ORDER BY column_id;")
        return self.admin(node,query).splitlines()
    def physical(self,node,name):
        n=self.qname(name)
        if self.pg:return self.admin(node,f"SELECT c.oid,c.relfilenode,c.reltype,c.relowner,c.relacl FROM pg_class c WHERE c.oid='{n}'::regclass;")
        return self.admin(node,f"""SELECT t.object_id,CONVERT(varchar(33),t.create_date,126),t.schema_id,t.principal_id FROM sys.tables t WHERE t.object_id=OBJECT_ID(N'{n}');
SELECT i.index_id,p.partition_id,p.hobt_id FROM sys.indexes i JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id WHERE i.object_id=OBJECT_ID(N'{n}') ORDER BY i.index_id,p.partition_number;
SELECT CONVERT(varchar(40),last_value) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'{n}');""")
    def old_rows(self,node,case):
        n=self.qname(case.name);names='id,n' if case.prefix=='identity' else 'id'
        return self.admin(node,f'SELECT {names} FROM {n} ORDER BY id;')
    def all_rows(self,node,name):
        n=self.qname(name)
        if self.pg:return self.admin(node,f"SET TIME ZONE 'UTC'; SELECT to_jsonb(t)::text FROM {n} t ORDER BY to_jsonb(t)::text;")
        return self.admin(node,f'SELECT * FROM {n} ORDER BY id;')
    def witness_query(self,case):
        n=self.qname(case.name);old='n' if case.prefix=='identity' else 'id'
        if self.pg:
            expressions=','.join(c.name for c in case.columns)
            return self.batch(f"SET TIME ZONE 'UTC'; SELECT row({expressions})::text FROM {n} WHERE {old}=9191 ORDER BY row({expressions})::text;")
        expressions=','.join(f"COALESCE(CONVERT(varchar(max),CONVERT(varbinary(max),{c.name}),2),'NULL')" for c in case.columns)
        return self.batch(f'SELECT {expressions} FROM {n} WHERE {old}=9191 ORDER BY {expressions};')
    def state_columns(self,node,names):
        # Same endpoint raw catalogue comparison only; keep rows separately.
        return self.snapshot_exact(node),tuple((name,self.physical(node,name),self.high_water(node,name),self.catalog(node,name),self.all_rows(node,name)) for name in names)
    def high_water(self,node,name):
        n=self.qname(name)
        sql=(f"SELECT max(attnum) FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0;" if self.pg else f"SELECT max_column_id_used FROM sys.tables WHERE object_id=OBJECT_ID(N'{n}');")
        return int(self.admin(node,sql))
    def unrelated_inventory(self,node,selected):
        n=self.qname(selected)
        if self.pg:
            return self.admin(node,f"""SELECT s.nspname,c.relname,c.oid,c.relfilenode,c.reltype,c.relowner,c.relacl FROM pg_class c JOIN pg_namespace s ON s.oid=c.relnamespace WHERE s.nspname IN ('public','bg_id_scope') AND c.oid<>'{n}'::regclass ORDER BY s.nspname,c.relname;
SELECT c.oid,a.attnum,a.attname,a.atttypid,a.atttypmod,a.attnotnull,a.attisdropped,a.attacl FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace s ON s.oid=c.relnamespace WHERE s.nspname IN ('public','bg_id_scope') AND c.oid<>'{n}'::regclass AND a.attnum>0 ORDER BY c.oid,a.attnum;""")
        return self.admin(node,f"""SELECT o.object_id,o.schema_id,o.name,o.type,o.parent_object_id,o.principal_id,CONVERT(varchar(33),o.create_date,126),CONVERT(varchar(33),o.modify_date,126) FROM sys.objects o WHERE o.is_ms_shipped=0 AND o.object_id<>OBJECT_ID(N'{n}') AND o.parent_object_id<>OBJECT_ID(N'{n}') ORDER BY o.object_id;
SELECT c.object_id,c.column_id,c.name,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.is_nullable,c.default_object_id FROM sys.columns c JOIN sys.objects o ON o.object_id=c.object_id WHERE o.is_ms_shipped=0 AND o.object_id<>OBJECT_ID(N'{n}') ORDER BY c.object_id,c.column_id;
SELECT t.object_id,i.index_id,p.partition_id,p.hobt_id FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id WHERE t.is_ms_shipped=0 AND t.object_id<>OBJECT_ID(N'{n}') ORDER BY t.object_id,i.index_id,p.partition_number;""")
    def unrelated(self,node,selected,names):
        # All named pre-existing lab tables not selected; actual identity,
        # logical definitions and exact row multiplicity. Also global security
        # and unselected witness marker/rows via snapshot_exact.
        return self.unrelated_inventory(node,selected),tuple((name,self.physical(node,name),self.high_water(node,name),self.catalog(node,name),self.all_rows(node,name)) for name in names if name!=selected)
    def native(self,cases,negative):
        h=self.h;src,dst=self.names
        for i,node in enumerate(self.names):
            actual,_=h.launch(self.engine,('src','dst')[i]);assert actual==node;self.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                self.tx(node,self.create_case(c,source),'COMMIT');self.insert_old(node,c,source)
            # Native typed boundary rows only on source, distinguish historical data.
            self.tx(src,self.witness_insert(c),'COMMIT')
        for name in negative:
            n=self.qname(name)
            if name==NEGATIVE[0]:
                self.tx(src,self.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_int int NULL, sentinel int NULL);'),'COMMIT')
                self.tx(dst,self.batch(f'CREATE TABLE {n}(id int NOT NULL, sentinel int NULL);'),'COMMIT')
            elif name==NEGATIVE[1]:
                self.tx(src,self.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_small smallint NULL, tail_int int NULL);'),'COMMIT')
                self.tx(dst,self.batch(f'CREATE TABLE {n}(id int NOT NULL);'),'COMMIT')
            else:
                self.tx(src,self.batch(f'CREATE TABLE {n}(id int NOT NULL, tail_int int NULL);'),'COMMIT')
                self.tx(dst,self.batch(f'CREATE TABLE {n}(id int NOT NULL, retired int NULL); ALTER TABLE {n} DROP COLUMN retired;'),'COMMIT')
        names=tuple(c.name for c in cases)+tuple(negative)
        backup,db,_=self.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        restored=self.state_columns(backup,names);source=self.state_columns(src,names)
        def restored_matches(name):
            if self.pg and name==NEGATIVE[2]:
                # A logical pg_dump/restore intentionally compacts dropped
                # physical attributes. Do not mistake this for native history
                # equivalence; compare visible order and rows, record gap.
                return (self.ordinal(dst,name)==self.ordinal(backup,name) and
                        self.high_water(dst,name)>self.high_water(backup,name) and
                        self.all_rows(dst,name)==self.all_rows(backup,name))
            return self.catalog(dst,name)==self.catalog(backup,name) and self.all_rows(dst,name)==self.all_rows(backup,name)
        h.check(self.marker(dst)==self.marker(backup) and self.marker(src)!=self.marker(dst) and all(restored_matches(name) for name in names),'actual restored target matches logical tables, visible ordinal and rows; PG dropped history explicitly not copied')
        for c in cases:
            n=self.qname(c.name);before=self.state_columns(dst,names);unrelated=self.unrelated(dst,c.name,names)
            old=self.old_rows(dst,c);physical=self.physical(dst,c.name);initial_ord=self.ordinal(dst,c.name)
            self.reject(dst,self.append_sql(c.name,c.columns),'dbcmp_reader','permission')
            h.check(self.state_columns(dst,names)==before,c.name+' insufficient reader append refused; exact raw state')
            self.tx(dst,self.append_sql(c.name,c.columns),'ROLLBACK')
            h.check(self.state_columns(dst,names)==before,c.name+' exact full append rollback')
            invalid=self.append_sql(c.name,c.columns[:1])+self.append_sql(c.name,c.columns[:1])
            self.reject(dst,invalid,OWNER,'already' if self.pg else 'specified')
            h.check(self.state_columns(dst,names)==before,c.name+' later duplicate append failure rolls back first command')
            self.tx(dst,self.append_sql(c.name,c.columns),'COMMIT')
            ords=self.ordinal(dst,c.name);h.check(ords[:len(initial_ord)]==initial_ord and ords[len(initial_ord):]==[f'{len(initial_ord)+i+1}:{col.name}' for i,col in enumerate(c.columns)] and ords==self.ordinal(src,c.name),c.name+' exact full ordinal suffix')
            h.check(self.catalog(dst,c.name)==self.catalog(src,c.name),c.name+' independent exact native declared type/length/scale/nullability/collation and key/index equality')
            predicate=' OR '.join(f'{col.name} IS NOT NULL' for col in c.columns)
            h.check(self.admin(dst,f'SELECT COUNT(*) FROM {n} WHERE {predicate};')=='0' and self.old_rows(dst,c)==old and self.physical(dst,c.name)==physical,c.name+' old values, live identity and physical metadata preserved; new values NULL, source not copied')
            # Native boundary roundtrip on selected target in a separate
            # transaction. Identity tables cannot roll back the allocation
            # counter; they use a read-only conversion witness instead.
            ref=self.login(src,self.witness_query(c))
            if c.prefix=='identity':
                # Rollback insertion may consume identity; not allowed in this
                # initial existing allocator preservation proof.
                h.check(bool(ref),c.name+' independent populated source typed value witness')
            else:
                observed=self.tx(dst,self.witness_insert(c)+self.witness_query(c),'ROLLBACK')
                h.check(observed==ref and self.old_rows(dst,c)==old,c.name+' native boundary values/bytes match reference; rolled-back inserts preserve old data')
            h.check(self.unrelated(dst,c.name,names)==unrelated and self.snapshot_exact(dst)[0][1:3]==before[0][0][1:3] and self.marker(dst)==before[0][1],c.name+' unrelated objects, roles/ACL and sentinel untouched')
            h.check(self.state_columns(src,names)==source and self.state_columns(backup,names)==restored,c.name+' source and physically restored backup unchanged')
        for name in negative:
            before=self.state_columns(dst,names);n=self.qname(name)
            if name==NEGATIVE[2]:h.check(self.high_water(dst,name)>len(self.ordinal(dst,name)),name+' dropped trailing column leaves native ordinal high-water gap')
            # SQL's native ADD only appends; selecting a middle or skipped
            # ordinal can be legal SQL while not achieving reviewed equivalence.
            col=(PG_INTS if self.pg else SQL_INTS)[1]
            statement=self.append_sql(name,(col,))
            query=(f"SELECT attnum::text||':'||attname FROM pg_attribute WHERE attrelid='{n}'::regclass AND attnum>0 AND NOT attisdropped ORDER BY attnum;" if self.pg else f"SELECT CONVERT(varchar(12),column_id)+':'+name FROM sys.columns WHERE object_id=OBJECT_ID(N'{n}') ORDER BY column_id;")
            observed=self.tx(dst,statement+self.batch(query),'ROLLBACK').splitlines()
            h.check(observed!=self.ordinal(src,name),name+' native append ordinal differs from source; not a valid equivalence claim')
            h.check(self.state_columns(dst,names)==before and self.state_columns(src,names)==source and self.state_columns(backup,names)==restored,name+' rollback exact; source/restore unchanged')

def main():
    p=argparse.ArgumentParser();p.add_argument('--engine',choices=tuple(SELECTORS),required=True);p.add_argument('--case',action='append');p.add_argument('--manifest',action='store_true');a=p.parse_args()
    if a.manifest:
        print(json.dumps({'defaults':DEFAULT_PLAN[a.engine],'widening':WIDEN_PLAN[a.engine]},indent=2));return
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTORS[a.engine]} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated synthetic column append selector required')
    assert shutil.disk_usage(ROOT).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if a.engine=='PostgreSql' else h.SQL_IMAGE]);before=inventory(h);lab=ColumnLab(h,a.engine)
    cases=tuple(c for c in lab.cases if not a.case or c.name in a.case);negative=tuple(x for x in NEGATIVE if not a.case or x in a.case)
    assert cases or negative
    assert not a.case or len(cases)+len(negative)==len(a.case)
    out=Path(tempfile.mkdtemp(prefix='f1-column-native-evidence.',dir=ROOT.parent));print('Evidence:',out,flush=True);made=False;passed=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        lab.native(cases,negative);passed=True
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        clean=inventory(h)==before;h.check(clean,'exact owned Docker inventory restored')
        receipt={'engine':a.engine,'cases':[c.name for c in cases]+list(negative),'checks':h.N,'passed':passed and clean,'inventoryUnchanged':clean,'fixtureSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),'scope':'Native reference only; ordinal mismatch cases are not product rejection evidence'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert passed and clean
if __name__=='__main__':main()
