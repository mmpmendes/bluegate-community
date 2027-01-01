#!/usr/bin/env python3
"""Closed SQL mixed multi-column default append driver with independent oracles."""
import argparse,json,os,re,secrets,shutil,subprocess,tempfile
from contextlib import ExitStack
from dataclasses import dataclass
from pathlib import Path
from column_family_native_reference import ColumnLab
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_MULTI_DEFAULT_APPEND_NATIVE_ONLY'

@dataclass(frozen=True)
class Col:
    name:str
    typ:str
    literal:str|None=None
    required:bool=False
    collation:str|None=None
    source_value:str='NULL'

@dataclass(frozen=True)
class Case:
    name:str
    prefix:tuple
    source_cols:tuple
    selected:tuple
    negative:bool=False
    identity:bool=False
    @property
    def added(self):return tuple(c for c in self.source_cols if c.name in self.selected)
    @property
    def required_cells(self):return 3*sum(c.required for c in self.added)

MIXED=(
    Col('tail_default','int','-7',source_value='42'),
    Col('tail_required_unicode','nvarchar(12)',"N'Å漢 '",True,'Latin1_General_100_CI_AS_SC',"N'other'"),
    Col('tail_required_big','bigint','-9223372036854775808',True,source_value='13'),
    Col('tail_plain','varbinary(8)',source_value='0xAABB'),
    Col('tail_later','bit','1',source_value='0'),
)
NULLABLE=(
    Col('tail_bytes','varbinary(8)','0x00ff',source_value='0xAB'),
    Col('tail_date','date',"'20240229'",source_value="'20000101'"),
    Col('tail_bit','bit','1',source_value='0'),
)
REQUIRED=(
    Col('tail_decimal','decimal(38,6)','-99999999999999999999999999999999.999999',True,source_value='12.345678'),
    Col('tail_offset','datetimeoffset(7)',"'2024-02-29T12:34:56.1234567+03:00'",True,source_value="'2020-01-01T01:02:03.0000000+00:00'"),
    Col('tail_guid','uniqueidentifier',"'ffffffff-ffff-ffff-ffff-ffffffffffff'",True,source_value="'00000000-0000-0000-0000-000000000000'"),
)
GAP=(Col('tail_a','int','7',True,source_value='8'),Col('tail_b','int','1',source_value='2'),Col('tail_c','int',source_value='3'))
EXPR=(Col('tail_a','int','ABS(7)',source_value='12'),Col('tail_b','int','1',source_value='2'))
CASES=(
    Case('bg_multi_default_mixed',('id','n'),MIXED,tuple(c.name for c in MIXED[:4]),identity=True),
    Case('bg_multi_default_nullable',('id',),NULLABLE,tuple(c.name for c in NULLABLE)),
    Case('bg_multi_default_required',('id','n'),REQUIRED,tuple(c.name for c in REQUIRED)),
    Case('bg_multi_default_gap',('id',),GAP,('tail_b','tail_c'),True),
    Case('bg_multi_default_expression',('id',),EXPR,('tail_a','tail_b'),True),
)

def tokens(output,arity):
    lines=output.splitlines()
    assert all(len(x.split('|'))==arity and all(re.fullmatch(r'N|V(?:[0-9A-Fa-f]{2})*',p) for p in x.split('|')) for x in lines)
    return tuple(sorted(x.upper() for x in lines))

class MultiLab(ColumnLab):
    def __init__(self,h):super().__init__(h,'SqlServer');self.cases=CASES
    def qname(self,name):
        assert name in {c.name for c in CASES}
        return 'dbo.'+name
    def initialize(self,node,source):
        super().initialize(node,source)
        self.admin(node,'GRANT UPDATE TO dbcmp_writer;',False)
    def definition(self,case,col):
        result=f'{col.name} {col.typ}'+(' COLLATE '+col.collation if col.collation else '')+(' NOT NULL' if col.required else ' NULL')
        if col.literal is not None:result+=f' CONSTRAINT DF_{case.name}_{col.name} DEFAULT ({col.literal})'
        return result
    def create(self,c,source):
        assert c in CASES
        prefix=['id bigint IDENTITY(10,1) NOT NULL','n int NULL'] if c.identity else ['id '+('bigint' if c.negative else 'int')+' NOT NULL']+(['n int NULL'] if 'n' in c.prefix else [])
        n=self.qname(c.name);columns=prefix+([self.definition(c,x) for x in c.source_cols] if source else [])
        if c.identity:columns.append(f'CONSTRAINT PK_{c.name} PRIMARY KEY NONCLUSTERED(id)')
        sql=f'CREATE TABLE {n} ('+', '.join(columns)+');'
        if c.identity:sql+=f' CREATE NONCLUSTERED INDEX IX_{c.name}_n ON {n}(n);'
        return self.batch(sql)
    def insert(self,node,c,source):
        n=self.qname(c.name)
        cols=[x for x in c.prefix if not(c.identity and x=='id')]
        rows=([-8,9] if source else [4,None,4]) if c.identity else ([91,92] if source else [1,1,2])
        vals=[]
        for i,value in enumerate(rows):
            old=['NULL' if value is None else str(value)]
            if not c.identity and 'n' in c.prefix:old+=['NULL' if i!=2 else '9']
            vals.append('('+','.join(old+([x.source_value for x in c.source_cols] if source else []))+')')
        if source:cols.extend(x.name for x in c.source_cols)
        self.tx(node,self.batch(f'INSERT INTO {n}({",".join(cols)}) VALUES '+','.join(vals)+';'),'COMMIT')
    def ordered_columns(self,node,c):
        return [x.split(':',1)[1] for x in self.ordinal(node,c.name)]
    def query_tokens(self,n,expressions):
        values=[f"CASE WHEN ({e}) IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),({e})),2) END" for e in expressions]
        return 'SELECT '+"+'|'+".join(values)+f' FROM {n};'
    def all_rows(self,node,name):
        c=next(x for x in CASES if x.name==name);cols=self.ordered_columns(node,c)
        return tokens(self.admin(node,self.query_tokens(self.qname(name),cols)),len(cols))
    def expected_history(self,node,c):
        expr=list(c.prefix)+[f'CONVERT({x.typ},{x.literal if x.required else "NULL"})' for x in c.added]
        return tokens(self.admin(node,self.query_tokens(self.qname(c.name),expr)),len(expr))
    def typed_catalog(self,node,c,cutoff):
        n=self.qname(c.name)
        return self.admin(node,f"""SELECT c.column_id,c.name,TYPE_NAME(c.system_type_id),TYPE_NAME(c.user_type_id),c.max_length,c.precision,c.scale,c.is_nullable,c.is_identity,c.is_computed,COALESCE(c.collation_name,''),COALESCE(d.name,''),COALESCE(d.definition,''),COALESCE(d.is_system_named,0),CASE WHEN c.default_object_id=0 AND d.object_id IS NULL OR d.object_id=c.default_object_id AND d.parent_column_id=c.column_id THEN 1 ELSE 0 END
FROM sys.columns c LEFT JOIN sys.default_constraints d ON d.parent_object_id=c.object_id AND d.parent_column_id=c.column_id WHERE c.object_id=OBJECT_ID(N'{n}') AND c.column_id<={cutoff} ORDER BY c.column_id;""")
    def expected_omitted(self,node,c):
        # The native literal is independently cast by the engine, not copied
        # from source values or dynamically retrieved executable SQL.
        expr=[f'CONVERT({x.typ},{x.literal if x.literal is not None else "NULL"})' for x in c.added]
        values=[f"CASE WHEN ({e}) IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),({e})),2) END" for e in expr]
        return tokens(self.admin(node,'SELECT '+"+'|'+".join(values)+';'),len(expr))
    def check_associations(self,node,c):
        n=self.qname(c.name)
        result=self.admin(node,f"""SELECT c.name+'|'+CONVERT(varchar(1),CASE WHEN c.default_object_id=0 AND d.object_id IS NULL OR d.object_id=c.default_object_id AND d.parent_column_id=c.column_id AND d.is_system_named=0 THEN 1 ELSE 0 END)+'|'+COALESCE(d.name,'-')
 FROM sys.columns c LEFT JOIN sys.default_constraints d ON d.parent_object_id=c.object_id AND d.parent_column_id=c.column_id WHERE c.object_id=OBJECT_ID(N'{n}') AND c.column_id>{len(c.prefix)} ORDER BY c.column_id;""").splitlines()
        return result==[x.name+'|1|'+(f'DF_{c.name}_{x.name}' if x.literal is not None else '-') for x in c.added]
    def omit_statement(self,c):
        n=self.qname(c.name)
        fields='n' if c.identity else ','.join(c.prefix)
        values='123' if c.identity else '111,NULL' if 'n' in c.prefix else '111'
        parts=[f"CASE WHEN inserted.{x.name} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),inserted.{x.name}),2) END" for x in c.added]
        return self.batch(f'INSERT INTO {n}({fields}) OUTPUT '+"+'|'+".join(parts)+f' VALUES ({values});')
    def future_probe(self,node,c):
        h=self.h;old=self.all_rows(node,c.name);original=self.physical(node,c.name)
        expected=self.expected_omitted(node,c)
        if not c.identity:
            actual=tokens(self.tx(node,self.omit_statement(c),'ROLLBACK'),len(c.added))
            return actual==expected and self.all_rows(node,c.name)==old and self.physical(node,c.name)==original
        # Preserve actual target IDENTITY counter: real native clone of the
        # committed disposable DB on the same owned SQL instance, not a product
        # endpoint. Original independent pre-change restored cluster unchanged.
        path='/var/opt/mssql/data/bg_multi_default_probe.bak';db='bg_multi_default_probe';made=False
        try:
            self.admin(node,f"BACKUP DATABASE dbcmp TO DISK=N'{path}' WITH INIT,CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'{path}' WITH CHECKSUM; RESTORE DATABASE {db} FROM DISK=N'{path}' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bg_multi_default_probe.mdf', MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bg_multi_default_probe_log.ldf',CHECKSUM;",False,'master');made=True
            expr=[*c.prefix,*(x.name for x in c.added)]
            query=self.query_tokens(self.qname(c.name),expr)
            clone_before=tokens(self.admin(node,query,db=db),len(expr));assert clone_before==old
            h.assert_own(node)
            args=['docker','exec','-i','-e','SQLCMDPASSWORD',node,'/opt/mssql-tools18/bin/sqlcmd','-S','127.0.0.1,1433','-U',OWNER,'-C','-b','-d',db,'-h','-1','-W']
            statement='SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\nGO\n'+self.omit_statement(c)+'ROLLBACK;\nGO\n'
            actual=tokens(h.cmd(args,input=statement,env={**os.environ,'SQLCMDPASSWORD':h.WRITE}),len(c.added))
            h.check(actual==expected and tokens(self.admin(node,query,db=db),len(expr))==clone_before,'actual restored committed clone native omission/default and rolled-back probe rows exact')
        finally:
            if made:self.admin(node,f'DROP DATABASE {db};',False,'master')
        return self.all_rows(node,c.name)==old and self.physical(node,c.name)==original

def run(h,cases,root,driver,out,results):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=MultiLab(h);src,dst=lab.names;names=tuple(c.name for c in cases);before=inventory(h);made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create(c,source),'COMMIT');lab.insert(node,c,source)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent original target backup restores logical definitions and all old native tuple bytes')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                initial=lab.state_columns(dst,names);start=h.N
                if not c.negative:
                    original=lab.physical(dst,c.name);unselected=lab.unrelated(dst,c.name,names)
                    old=lab.all_rows(dst,c.name);assert len(old)==3
                    expected=lab.expected_history(dst,c);assert len(expected)==3
                payload={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'table':c.name,'columns':c.selected,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectedRows':3,'expectedRequiredCells':c.required_cells,'expectRejected':c.negative}
                result=subprocess.run([str(h.DOTNET),str(driver),'--multi-default-append-native-lab'],input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=300)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                h.check(result.returncode==0 and count==(3 if c.negative else 7),c.name+' exact closed native driver proof count')
                if c.negative:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' skipped ordinal/expression no target mutation')
                else:
                    cutoff=len(c.prefix)+len(c.selected)
                    h.check(lab.ordered_columns(dst,c)==list(c.prefix)+list(c.selected) and lab.typed_catalog(dst,c,cutoff)==lab.typed_catalog(src,c,cutoff) and lab.check_associations(dst,c),c.name+' exact native selected ordinal/types/collation and named DEFAULT associations; unselected suffix absent')
                    h.check(lab.all_rows(dst,c.name)==expected and lab.physical(dst,c.name)==original,c.name+' complete old tuple multiplicity and each historical required literal/new nullable NULL exact; original physical objects/counter retained')
                    h.check(lab.future_probe(dst,c),c.name+' independent omitted values match all typed DEFAULTs and plain NULL; actual old allocator/rows untouched')
                    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],c.name+' unrelated metadata/ACL/rows preserved')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,c.name+' original source and physically independent backup unchanged')
                results.append({'case':c.name,'rejected':c.negative,'requiredHistoricalCells':c.required_cells,'driverPassLines':count,'harnessChecks':h.N-start,'driverLogSha256':sha(log)})
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed mixed DEFAULT native selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-sql-multi-default-typed-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:run(h,cases,root,frozen[1],out,results)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed typed native mixed DEFAULT append, not Web admission'}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
