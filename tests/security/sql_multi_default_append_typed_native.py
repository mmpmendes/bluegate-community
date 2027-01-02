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
PASS_POS=(
    'PASS distinct actual native fixture identities and marker',
    'PASS one exact affected historical tuple/cell review and per-column default effect confirmation',
    'PASS exact source/target native identity, shape, high-water, named DEFAULT association and deterministic typed suffix review, gate closed',
    'PASS actual typed ordered mixed DEFAULT ADD then complete independently verified rollback including old row multiset',
    'PASS fresh independent native review after rollback',
    'PASS actual typed ADD committed; independent exact native projection and exact old rows and each new historical literal/NULL checked',
    'PASS fresh actual comparison reproduces exact target projection')
PASS_NEG=(PASS_POS[0],'PASS skipped ordinal or unmodeled default expression refused without dispatch',
    'PASS independent source and destination native catalogs unchanged')
def safe_driver_log(stdout,stderr):
    known=set(PASS_POS+PASS_NEG);lines=[]
    for line in (stdout+'\n'+stderr).splitlines():
        if line in known or re.fullmatch(r'multi_default_native_(?:sql|blocked|failed):[A-Za-z0-9_:-]{1,128}',line):lines.append(line)
        elif line:lines.append('UNRECOGNIZED_OUTPUT_OMITTED')
    return '\n'.join(lines)+'\n'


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
FINITE1=(
    Col('tail_tiny','tinyint','255',True,source_value='0'),
    Col('tail_small','smallint','-32768',source_value='32767'),
    Col('tail_char','char(4)',"'A''B '",False,'Latin1_General_100_CI_AS_SC',"'ABCD'"),
    Col('tail_binary','binary(4)','0x00AF00FF',True,source_value='0xFF000011'),
    Col('tail_later','numeric(12,3)','1.250',source_value='2.500'),
)
FINITE2=(
    Col('tail_numeric','numeric(12,3)','-123.450',True,source_value='1.250'),
    Col('tail_nchar','nchar(6)',"N'Å漢𝄞  '",True,'Latin1_General_100_CI_AS_SC',"N'other '"),
    Col('tail_varchar','varchar(8)',"'ASCII '",False,'Latin1_General_100_CI_AS_SC_UTF8',"'other'"),
    Col('tail_time','time(0)',"'23:59:59'",source_value="'00:00:00'"),
    Col('tail_dt','datetime2(7)',"'2024-02-29T12:30:41.1234567'",source_value="'2000-01-02T00:00:00.0000000'"),
    Col('tail_offset','datetimeoffset(7)',"'2024-02-29T12:30:41.1234567-04:00'",source_value="'2000-01-02T00:00:00.0000000+05:30'"),
    Col('tail_null','bit','NULL',source_value='1'),
)
GAP=(Col('tail_a','int','7',True,source_value='8'),Col('tail_b','int','1',source_value='2'),Col('tail_c','int',source_value='3'))
EXPR=(Col('tail_a','int','ABS(7)',source_value='12'),Col('tail_b','int','1',source_value='2'))
TRAILING=(Col('tail_varchar','varchar(8)',"'ASCII '",True,'Latin1_General_100_CI_AS_SC',"'other'"),Col('tail_bit','bit','1',source_value='0'))
CASES=(
    Case('bg_multi_default_mixed',('id','n'),MIXED,tuple(c.name for c in MIXED[:4]),identity=True),
    Case('bg_multi_default_nullable',('id',),NULLABLE,tuple(c.name for c in NULLABLE)),
    Case('bg_multi_default_required',('id','n'),REQUIRED,tuple(c.name for c in REQUIRED)),
    Case('bg_multi_default_gap',('id',),GAP,('tail_b','tail_c'),True),
    Case('bg_multi_default_expression',('id',),EXPR,('tail_a','tail_b'),True),
    Case('bg_multi_default_varchar_trailing',('id',),TRAILING,('tail_varchar','tail_bit'),True),
    Case('bg_multi_default_finite1',('id',),FINITE1,tuple(c.name for c in FINITE1[:4])),
    Case('bg_multi_default_finite2',('id','n'),FINITE2,tuple(c.name for c in FINITE2)),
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
    def physical(self,node,name):
        n=self.qname(name)
        return super().physical(node,name)+'\n'+self.admin(node,f"""SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id
FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=OBJECT_ID(N'{n}') AND
 ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id)))
ORDER BY u.allocation_unit_id;""")
    def native_associations(self,node,name):
        n=self.qname(name)
        return self.admin(node,f"""SELECT c.column_id,c.default_object_id,d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,d.is_system_named
FROM sys.columns c JOIN sys.default_constraints d ON d.object_id=c.default_object_id AND d.parent_object_id=c.object_id
WHERE c.object_id=OBJECT_ID(N'{n}') ORDER BY c.column_id;""")
    def state_columns(self,node,names):
        return (*super().state_columns(node,names),tuple((n,self.native_associations(node,n)) for n in names))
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
    def expected_future(self,node,c,mode):
        # The native literal is independently cast by the engine, not copied
        # from source values or dynamically retrieved executable SQL.
        assert mode in ('omitted','default','explicit','nullable_null')
        expr=[f'CONVERT({x.typ},{x.source_value if mode=="explicit" or mode=="nullable_null" and x.required else "NULL" if mode=="nullable_null" else x.literal if x.literal is not None else "NULL"})' for x in c.added]
        values=[f"CASE WHEN ({e}) IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),({e})),2) END" for e in expr]
        return tokens(self.admin(node,'SELECT '+"+'|'+".join(values)+';'),len(expr))
    def expected_omitted(self,node,c):return self.expected_future(node,c,"omitted")
    def check_associations(self,node,c):
        n=self.qname(c.name)
        result=self.admin(node,f"""SELECT c.name+'|'+CONVERT(varchar(1),CASE WHEN c.default_object_id=0 AND d.object_id IS NULL OR d.object_id=c.default_object_id AND d.parent_column_id=c.column_id AND d.is_system_named=0 THEN 1 ELSE 0 END)+'|'+COALESCE(d.name,'-')
 FROM sys.columns c LEFT JOIN sys.default_constraints d ON d.parent_object_id=c.object_id AND d.parent_column_id=c.column_id WHERE c.object_id=OBJECT_ID(N'{n}') AND c.column_id>{len(c.prefix)} ORDER BY c.column_id;""").splitlines()
        return result==[x.name+'|1|'+(f'DF_{c.name}_{x.name}' if x.literal is not None else '-') for x in c.added]
    def probe_statement(self,c,mode):
        n=self.qname(c.name)
        fields='n' if c.identity else ','.join(c.prefix)
        values='123' if c.identity else '111,NULL' if 'n' in c.prefix else '111'
        assert mode in ('omitted','default','explicit','nullable_null','required_null')
        if mode!='omitted':
            fields+=','+','.join(x.name for x in c.added)
            vals=['DEFAULT' if mode=='default' else x.source_value if mode=='explicit' or mode=='nullable_null' and x.required or mode=='required_null' and not x.required else 'NULL' for x in c.added]
            values+=','+','.join(vals)
        parts=[f"CASE WHEN inserted.{x.name} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),inserted.{x.name}),2) END" for x in c.added]
        return self.batch(f'INSERT INTO {n}({fields}) OUTPUT '+"+'|'+".join(parts)+f' VALUES ({values});')
    def omit_statement(self,c):return self.probe_statement(c,"omitted")
    def future_probe(self,node,c):
        h=self.h;old=self.all_rows(node,c.name);original=self.physical(node,c.name)
        modes=('omitted','default','explicit','nullable_null')
        expected={mode:self.expected_future(node,c,mode) for mode in modes}
        if not c.identity:
            for mode in modes:
                actual=tokens(self.tx(node,self.probe_statement(c,mode),'ROLLBACK'),len(c.added))
                h.check(actual==expected[mode] and self.all_rows(node,c.name)==old and self.physical(node,c.name)==original,'native future '+mode+' exact typed bytes, rollback historical tuples and identities unchanged')
            if c.required_cells:self.reject(node,self.probe_statement(c,'required_null'),OWNER,'515')
            return self.all_rows(node,c.name)==old and self.physical(node,c.name)==original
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
            def probe(mode):
                statement='SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\nGO\n'+self.probe_statement(c,mode)+'ROLLBACK;\nGO\n'
                return h.cmd(args,input=statement,env={**os.environ,'SQLCMDPASSWORD':h.WRITE})
            for mode in modes:
                actual=tokens(probe(mode),len(c.added))
                h.check(actual==expected[mode] and tokens(self.admin(node,query,db=db),len(expr))==clone_before,'actual restored committed clone '+mode+' exact native bytes and rolled-back probe rows')
            if c.required_cells:
                try:probe('required_null')
                except RuntimeError as ex:assert '515' in str(ex)
                else:raise AssertionError('required explicit NULL unexpectedly accepted')
                h.check(tokens(self.admin(node,query,db=db),len(expr))==clone_before,'clone refuses required NULL, all historical rows exact')
        finally:
            if made:self.admin(node,f'DROP DATABASE {db};',False,'master')
        return self.all_rows(node,c.name)==old and self.physical(node,c.name)==original

def run(h,cases,root,driver,out,results,batch_snapshots=False):
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=MultiLab(h);src,dst=lab.names;names=tuple(c.name for c in cases);before=inventory(h);made=False;batcher=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,source in ((src,True),(dst,False)):
                lab.tx(node,lab.create(c,source),'COMMIT');lab.insert(node,c,source)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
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
                safe=safe_driver_log(result.stdout,result.stderr)
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                passes=tuple(x for x in safe.splitlines() if x.startswith('PASS '));count=len(passes)
                expected_passes=PASS_NEG if c.negative else PASS_POS
                if result.returncode or passes!=expected_passes:
                    unchanged={'target':lab.state_columns(dst,names)==initial,'source':lab.state_columns(src,names)==source,
                        'restored':lab.state_columns(backup,names)==restored}
                    results.append({'case':c.name,'state':'failed','driverPassLines':count,'driverLogSha256':sha(log),'independentRollbackState':unchanged})
                    h.check(all(unchanged.values()),c.name+' failed trial original complete target/source/restore native state unchanged')
                    raise AssertionError(c.name+' exact closed native proof failed')
                h.check(result.returncode==0 and passes==expected_passes,c.name+' exact closed native driver proof sequence')
                if c.negative:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' skipped ordinal/expression no target mutation')
                else:
                    cutoff=len(c.prefix)+len(c.selected)
                    h.check(lab.ordered_columns(dst,c)==list(c.prefix)+list(c.selected) and lab.typed_catalog(dst,c,cutoff)==lab.typed_catalog(src,c,cutoff) and lab.check_associations(dst,c),c.name+' exact native selected ordinal/types/collation and named DEFAULT associations; unselected suffix absent')
                    h.check(lab.all_rows(dst,c.name)==expected and lab.physical(dst,c.name)==original,c.name+' complete old tuple multiplicity and each historical required literal/new nullable NULL exact; original physical objects/counter retained')
                    committed=lab.state_columns(dst,names)
                    h.check(lab.future_probe(dst,c),c.name+' independent omitted values match all typed DEFAULTs and plain NULL; actual old allocator/rows untouched')
                    h.check(lab.state_columns(dst,names)==committed,'all native physical allocations and named DEFAULT association identities preserved by future probes')
                    h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],c.name+' unrelated metadata/ACL/rows preserved')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,c.name+' original source and physically independent backup unchanged')
                results.append({'case':c.name,'rejected':c.negative,'requiredHistoricalCells':c.required_cells,'driverPassLines':count,'harnessChecks':h.N-start,'driverLogSha256':sha(log)})
    finally:
        if batcher is not None:(out/"snapshot-batching.json").write_text(json.dumps(batcher.receipt(),indent=2)+"\n")
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact owned Docker inventory restored')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated closed mixed DEFAULT native selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h);out=Path(tempfile.mkdtemp(prefix='f103-sql-multi-default-typed-evidence.',dir=root.parent));print('Evidence:',out,flush=True);results=[]
    try:run(h,cases,root,frozen[1],out,results,a.batch_snapshots)
    finally:
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed typed native mixed DEFAULT append, not Web admission'}
        if (out/'snapshot-batching.json').exists():receipt['snapshotBatching']=json.loads((out/'snapshot-batching.json').read_text())
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and all(x.get('state')!='failed' for x in results) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
