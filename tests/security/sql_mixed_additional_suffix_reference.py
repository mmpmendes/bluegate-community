#!/usr/bin/env python3
"""Independent mixed finite/extra SQL ADD suffix native reference; no product writer/gate."""
import argparse,json,os,re,secrets,shutil,subprocess,tempfile
from collections import defaultdict,Counter
from pathlib import Path
from sql_multi_default_append_typed_native import MultiLab,Case,Col
from sql_additional_max_fill_layout_reference import hashed
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import inventory

SELECTOR='BLUEGATE_SQL_MIXED_ADDITIONAL_SUFFIX_REFERENCE_ONLY'
NONMAX=(Col('tail_i','int','-7',True,source_value='42'),Col('tail_real','real','-1.25',True,source_value='2.5'),
    Col('tail_money','money','12.3456',source_value='-2.1250'),Col('tail_plain','datetime',source_value="'2024-02-29T12:30:00'"),
    Col('tail_vc','varchar(8)',"'A SCI'",True,'Latin1_General_100_CI_AS_SC_UTF8',"'other'"),
    Col('tail_float','float(53)','2.125',source_value='-0.5'),Col('tail_smallmoney','smallmoney','-1.1250',True,source_value='2.1250'),
    Col('tail_smdate','smalldatetime',"'2024-02-29T12:30:00'",True,source_value="'2000-01-01T00:00:00'"))
MAX=(Col('tail_n','smallint','-7',True,source_value='42'),Col('tail_vmax','varchar(max)',"'A SCI'",False,'Latin1_General_100_CI_AS_SC_UTF8',"'other'"),
     Col('tail_nvmax','nvarchar(max)',collation='Latin1_General_100_CI_AS_SC',source_value="N'Å漢𝄞 '"),
     Col('tail_bmax','varbinary(max)','0x00AF00FF',True,source_value='0xFF0000AA'),Col('tail_bit','bit',source_value='1'))
PLAIN=(Col('tail_plain','smallint',source_value='42'),Col('tail_real','real',source_value='2.5'),Col('tail_vc','varchar(8)',collation='Latin1_General_100_CI_AS_SC_UTF8',source_value="'other'"))
CASES=tuple(Case(name,('id','n'),cols,tuple(x.name for x in cols)) for name,cols in (('bg_mixed_extra_scalar',NONMAX),('bg_mixed_extra_max',MAX),('bg_mixed_extra_plain',PLAIN)))
STAGES={'B','A','R','C','S'}
LABELS={'table_properties','other_objects','other_columns','other_partitions','other_allocations','permissions','principals','roles','allocators','sequences','other_statistics','selected_statistics','other_rows','keep_rows','marker'}

class MixedLab(MultiLab):
    def __init__(self,h):super().__init__(h);self.cases=CASES
    def initialize(self,node,source):
        super().initialize(node,source)
        self.admin(node,"CREATE TABLE dbo.bg_mixed_guard(id bigint IDENTITY(10,1) NOT NULL); INSERT dbo.bg_mixed_guard DEFAULT VALUES; INSERT dbo.bg_mixed_guard DEFAULT VALUES; INSERT dbo.bg_mixed_guard DEFAULT VALUES;",False)
    def counter(self,node):
        return self.admin(node,"SELECT CONVERT(varchar(40),last_value) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.bg_mixed_guard');")
    def qname(self,name):assert name in {c.name for c in CASES};return 'dbo.'+name
    def create(self,c,source):
        assert c in CASES
        return self.batch(f'CREATE TABLE {self.qname(c.name)} (id int NOT NULL,n int NULL'+(', '+', '.join(self.definition(c,x) for x in c.added) if source else '')+');')
    def all_rows(self,node,name):
        from sql_multi_default_append_typed_native import tokens
        c=next(x for x in CASES if x.name==name);cols=self.ordered_columns(node,c)
        return tokens(self.admin(node,self.query_tokens(self.qname(name),cols)),len(cols))
    def append(self,c):
        assert c in CASES
        return self.batch(f'ALTER TABLE {self.qname(c.name)} ADD '+', '.join(self.definition(c,x) for x in c.added)+';')

def stage_query(lab,c,stage):
    assert c in CASES and stage in STAGES
    present=stage in ('A','C','S');t=lab.qname(c.name);oid=f"OBJECT_ID(N'{t}')"
    columns=list(c.prefix)+([x.name for x in c.added] if present else [])
    row_fields=[f"COALESCE(CONVERT(varchar(20),DATALENGTH({x})),'N')+'|'+COALESCE(CONVERT(varchar(max),CONVERT(varbinary(max),{x}),2),'N')" for x in columns]
    rows=f"SELECT '{stage}|R|'+"+"+'|'+".join(row_fields)+f" FROM {t};"
    sql=[
        f"SELECT CONCAT('{stage}|T|',object_id,'|',schema_id,'|',CONVERT(varchar(30),create_date,126),'|',max_column_id_used,'|',lob_data_space_id) FROM sys.tables WHERE object_id={oid};",
        f"SELECT CONCAT('{stage}|P|',index_id,'|',partition_number,'|',partition_id,'|',hobt_id,'|',data_compression) FROM sys.partitions WHERE object_id={oid} ORDER BY index_id,partition_number;",
        f"SELECT CONCAT('{stage}|L|',u.allocation_unit_id,'|',u.type,'|',u.container_id,'|',u.data_space_id) FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id={oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id;",
        f"SELECT CONCAT('{stage}|C|',c.column_id,'|',c.name,'|',c.system_type_id,'|',c.user_type_id,'|',c.max_length,'|',c.precision,'|',c.scale,'|',CONVERT(int,c.is_nullable),'|',CONVERT(int,c.is_ansi_padded),'|',c.default_object_id,'|',COALESCE(c.collation_name,'N'),'|',COALESCE(CONVERT(varchar(20),CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage'))),'N')) FROM sys.columns c WHERE c.object_id={oid} ORDER BY c.column_id;",
        f"SELECT CONCAT('{stage}|F|',d.object_id,'|',d.parent_object_id,'|',d.parent_column_id,'|',d.name,'|',CONVERT(varchar(max),CONVERT(varbinary(max),d.definition),2),'|',CONVERT(int,d.is_system_named),'|',CONVERT(varchar(30),o.create_date,126),'|',CONVERT(varchar(30),o.modify_date,126)) FROM sys.default_constraints d JOIN sys.objects o ON o.object_id=d.object_id WHERE d.parent_object_id={oid} ORDER BY d.object_id;",
        f"SELECT CONCAT('{stage}|G|',COUNT_BIG(*)) FROM sys.default_constraints WHERE parent_object_id={oid};",
        # Complete native byte values and DATALENGTH without a data predicate.
        rows,
        hashed(stage,'table_properties',f"SELECT object_id,schema_id,principal_id,name,create_date,filestream_data_space_id,uses_ansi_nulls,large_value_types_out_of_row,text_in_row_limit,lock_escalation,temporal_type,is_memory_optimized,is_filetable,is_external,is_node,is_edge FROM sys.tables WHERE object_id={oid}"),
        hashed(stage,'other_objects',f"SELECT object_id,parent_object_id,schema_id,principal_id,name,type,create_date,modify_date FROM sys.objects WHERE is_ms_shipped=0 AND object_id<>{oid} AND parent_object_id<>{oid} ORDER BY object_id"),
        hashed(stage,'other_columns',f"SELECT c.* FROM sys.columns c JOIN sys.objects o ON o.object_id=c.object_id WHERE o.is_ms_shipped=0 AND c.object_id<>{oid} ORDER BY c.object_id,c.column_id"),
        hashed(stage,'other_partitions',f"SELECT p.object_id,p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>{oid} ORDER BY p.object_id,p.index_id,p.partition_number"),
        hashed(stage,'other_allocations',f"SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>{oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id"),
        hashed(stage,'permissions',"SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state"),
        hashed(stage,'principals',"SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id"),
        hashed(stage,'roles',"SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id"),
        hashed(stage,'allocators',"SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id"),
        hashed(stage,'sequences',"SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted FROM sys.sequences ORDER BY object_id")]
    for label,sign in (('selected_statistics','='),('other_statistics','<>')):
        sql.append(hashed(stage,label,f"SELECT st.object_id,st.stats_id,st.name,st.auto_created,st.user_created,st.no_recompute,st.has_filter,sc.stats_column_id,sc.column_id FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id WHERE t.is_ms_shipped=0 AND t.object_id{sign}{oid} ORDER BY st.object_id,st.stats_id,sc.stats_column_id"))
    sql.extend([hashed(stage,'other_rows',"SELECT id FROM dbo.bg_mixed_guard ORDER BY id"),
        hashed(stage,'keep_rows',"SELECT n FROM dbo.bg_keep ORDER BY n"),hashed(stage,'marker',"SELECT marker FROM dbo.bg_identity_lab_marker")])
    # Explicitly capture absent other child/index/stat shapes.
    sql.extend([f"SELECT CONCAT('{stage}|X|',COUNT_BIG(*)) FROM sys.indexes WHERE object_id={oid} AND index_id>0;",
        f"SELECT CONCAT('{stage}|Y|',COUNT_BIG(*)) FROM sys.stats WHERE object_id={oid};",
        f"SELECT CONCAT('{stage}|Z|',COUNT_BIG(*)) FROM sys.objects WHERE parent_object_id={oid} AND type<>'D';"])
    return lab.batch('\n'.join(sql))

def parse_stages(c,raw,stages,locked=False):
    assert c in CASES
    groups={stage:defaultdict(list) for stage in stages};lock=False
    for line in raw.splitlines():
        if not line:continue
        stage,kind,payload=line.split('|',2);assert stage in groups
        if kind=='LOCK':assert stage=='B' and not lock and payload=='3';lock=True;continue
        assert kind in ('T','P','L','C','F','G','R','H','X','Y','Z');groups[stage][kind].append(payload)
    assert lock==locked
    result={}
    for stage,g in groups.items():
        full=stage in ('A','C','S');width=len(c.prefix)+(len(c.added) if full else 0)
        assert len(g['T'])==len(g['P'])==len(g['G'])==len(g['X'])==len(g['Y'])==len(g['Z'])==1
        table=tuple(g['T'][0].split('|'));assert len(table)==5 and all(int(x)>0 for x in table[:2]) and int(table[3])==width
        partition=tuple(map(int,g['P'][0].split('|')));assert len(partition)==5 and partition[:2]==(0,1) and partition[2]>0 and partition[3]>0
        allocations=tuple(sorted(tuple(map(int,x.split('|'))) for x in g['L']));assert allocations and all(len(x)==4 and x[0]>0 and x[1] in (1,2,3) and x[2]>0 and x[3]>0 for x in allocations)
        columns=tuple(tuple(x.split('|')) for x in g['C']);assert len(columns)==width and all(len(x)==12 for x in columns) and tuple(int(x[0]) for x in columns)==tuple(range(1,width+1))
        defaults=tuple(tuple(x.split('|')) for x in g['F']);assert all(len(x)==8 and re.fullmatch(r'(?:[0-9A-F]{2})+',x[4]) for x in defaults) and len(defaults)==int(g['G'][0])
        rows=tuple(sorted(tuple(x.split('|')) for x in g['R']));assert len(rows)==(2 if stage=='S' else 3) and all(len(x)==2*width for x in rows)
        for row in rows:
            for length,raw_hex in zip(row[::2],row[1::2]):
                assert (length,raw_hex)==('N','N') or int(length)>=0 and re.fullmatch(r'(?:[0-9A-F]{2})*',raw_hex) and len(raw_hex)==2*int(length)
        hashes=dict(x.split('|',1) for x in g['H']);assert len(g['H'])==len(hashes)==len(LABELS) and set(hashes)==LABELS and all(re.fullmatch(r'[0-9A-F]{64}',v) for v in hashes.values())
        result[stage]={'table':table,'partition':partition,'allocations':allocations,'columns':columns,'defaults':defaults,'rows':rows,
            'componentCounts':(int(g['X'][0]),int(g['Y'][0]),int(g['Z'][0])),'hashes':hashes}
    return result

def tokens_of(observation):
    return tuple(sorted('|'.join('N' if x=='N' else 'V'+x for x in row[1::2]) for row in observation['rows']))

def assess(c,source,before,after,expected):
    b,a,s=before['columns'],after['columns'],source['columns'];n=len(c.prefix)
    def association(o):
        cols=o['columns'];defs=o['defaults'];result=[]
        for col,entry in zip(cols[n:],c.added):
            hits=[d for d in defs if d[2]==col[0]]
            if entry.literal is None:
                if hits or col[9]!='0':return None
                result.append(None);continue
            if len(hits)!=1:return None
            d=hits[0]
            if d[0]!=col[9] or int(d[0])<=0 or d[1]!=o['table'][0] or d[3]!=f'DF_{c.name}_{entry.name}' or d[5]!='0':return None
            result.append(d[4])
        if len(defs)!=sum(x.literal is not None for x in c.added):return None
        return result
    src_assoc,dst_assoc=association(source),association(after)
    shape=lambda x:x[:9]+x[10:]
    old_count=2*n;old_rows=Counter(tuple(x[:old_count]) for x in after['rows'])==Counter(before['rows'])
    added=sorted(set(after['allocations'])-set(before['allocations']));removed=sorted(set(before['allocations'])-set(after['allocations']))
    return {'oldNativeColumnsExact':b==a[:n] and tuple(map(shape,b))==tuple(map(shape,s[:n])),
        'exactNativeAddedShapeCodepageAndOrdinal':tuple(map(shape,a[n:]))==tuple(map(shape,s[n:])),
        'exactNativeNamedDefaults':src_assoc is not None and src_assoc==dst_assoc and not before['defaults'],
        'oldCompleteTupleMultisetExact':old_rows,'historicalFullNativeBytesExact':tokens_of(after)==expected,
        'sameHeapAndPartition':before['table'][:3]==after['table'][:3] and before['partition']==after['partition'],
        'sameUnrelatedAndSecurityStatistics':before['hashes']==after['hashes'] and before['componentCounts']==after['componentCounts']==(0,0,0),
        'layout':{'originalLobFilegroup':before['table'][4],'resultLobFilegroup':after['table'][4],
                  'added':added,'removed':removed,'unchanged':not added and not removed and before['table'][4]==after['table'][4]}}

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',choices=tuple(c.name for c in CASES),default=CASES[0].name);p.add_argument('--verify-commit-reference',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated mixed SQL suffix reference-only selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);inventory_before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    c=next(x for x in CASES if x.name==a.case);lab=MixedLab(h);src,dst=lab.names;names=(c.name,);result=None;failure=None;made=False
    out=Path(tempfile.mkdtemp(prefix='f103-sql-mixed-extra-suffix-reference-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            lab.tx(node,lab.create(c,i==0),'COMMIT');lab.insert(node,c,i==0)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        initial=lab.state_columns(dst,names);source_state=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual restored original target complete native declarations, rows and allocator')
        t=lab.qname(c.name)
        h.check(lab.login(dst,f"SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND HAS_PERMS_BY_NAME(N'{t}','OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(N'{t}','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME(N'{t}','OBJECT','UPDATE')=1 THEN 1 ELSE 0 END;")=='1','ordinary fixture writer exact ALTER, SELECT, UPDATE and not elevated')
        independent=parse_stages(c,lab.login(dst,stage_query(lab,c,'B')),('B',))['B'];source=parse_stages(c,lab.login(src,stage_query(lab,c,'S')),('S',))['S']
        expected=lab.expected_history(dst,c)
        h.check(tokens_of(source)==lab.all_rows(src,c.name) and tokens_of(independent)==lab.all_rows(dst,c.name),'independent complete source and target native row projection agrees with full scan')
        lock=lab.batch(f"SELECT 'B|LOCK|'+CONVERT(varchar(30),COUNT_BIG(*)) FROM {t} WITH(TABLOCKX,HOLDLOCK);")
        transaction=lock+stage_query(lab,c,'B')+lab.append(c)+stage_query(lab,c,'A')
        observed=parse_stages(c,lab.tx(dst,transaction,'ROLLBACK'),('B','A'),locked=True);observed.update(parse_stages(c,lab.login(dst,stage_query(lab,c,'R')),('R',)))
        b,post,r=(observed[k] for k in ('B','A','R'));effects=assess(c,source,b,post,expected);exact=all(v is True for k,v in effects.items() if k!='layout')
        result={'case':c.name,'qualificationPassed':False,'referenceComplete':False,'sourceObservation':source,'expectedHistoricalRows':expected,'rollbackObservations':observed,'effects':effects,'exactReviewedExpectation':exact,'commitReference':None}
        h.check(independent==b and b==r,'independent before and rollback exact native IDs, all rows, metadata, ACL and counters')
        h.check(lab.state_columns(dst,names)==initial and lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored,'original target/source/restore unchanged')
        print('MIXED SQL SUFFIX REFERENCE '+json.dumps({'case':c.name,**effects},sort_keys=True),flush=True)
        if a.verify_commit_reference and exact:
            trial=parse_stages(c,lab.tx(dst,transaction,'COMMIT'),('B','A'),locked=True);trial.update(parse_stages(c,lab.login(dst,stage_query(lab,c,'C')),('C',)))
            result['commitReference']={'observations':trial,'verified':False}
            h.check(trial['B']==r and trial['A']==trial['C'],'actual committed native IDs and every byte exactly re-observed independently')
            committed=assess(c,source,trial['B'],trial['A'],expected)
            h.check(all(v is True for k,v in committed.items() if k!='layout') and lab.check_associations(dst,c),'actual committed native typed history and exact DEFAULT association')
            h.check(lab.future_probe(dst,c),'native future omitted/DEFAULT/explicit/NULL exact widths, rollback, required NULL refusal')
            h.check(trial['C']==parse_stages(c,lab.login(dst,stage_query(lab,c,'C')),('C',))['C'],'future probes preserve committed native IDs, ACL and all historical bytes')
            h.check(lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored,'original source/restore unchanged after reference commit')
            result['commitReference']['verified']=True
        result['referenceComplete']=True
    except Exception as e:failure=type(e).__name__;raise
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==inventory_before,'exact owned Docker inventory restored')
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'scope':'Independent reference-only mixed SQL ADD suffix, no product/Web qualification','result':result,'checks':h.N,'failure':failure,'inventoryUnchanged':inventory(h)==inventory_before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'completedReference':failure is None and result is not None and result['referenceComplete']}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedReference'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
