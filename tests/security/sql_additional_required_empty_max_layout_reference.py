#!/usr/bin/env python3
"""Independent MAX NOT NULL ADD on an empty SQL heap; physical reference only.

Observes the exact original native fixture in a writer transaction under
TABLOCKX/HOLDLOCK. No product executor, no admission or normalization.
"""
import argparse,json,os,re,secrets,shutil,subprocess,tempfile
from collections import defaultdict
from pathlib import Path
from sql_additional_required_empty_native import RequiredLab,CASES,MAX
from sql_additional_max_fill_layout_reference import hashed,digest
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_REQUIRED_EMPTY_MAX_LAYOUT_REFERENCE_ONLY'
CASE=next(c for c in CASES if c.name=='bg_extra_req_max')
STAGES={'B','A','R','C','S'}
LABELS={'table_properties','old_columns','selected_indexes','selected_children','selected_statistics','other_objects','other_columns','other_partitions','other_allocations','other_statistics','permissions','principals','roles','allocators','sequences','keep_rows','marker'}

def stage_query(lab,stage):
    assert stage in STAGES
    t=lab.qname(CASE.name);oid=f"OBJECT_ID(N'{t}')"
    sql=[
        f"SELECT CONCAT('{stage}|T|',t.object_id,'|',t.schema_id,'|',CONVERT(varchar(30),t.create_date,126),'|',t.max_column_id_used,'|',t.lob_data_space_id,'|',h.data_space_id) FROM sys.tables t JOIN sys.indexes h ON h.object_id=t.object_id AND h.index_id=0 WHERE t.object_id={oid};",
        f"SELECT CONCAT('{stage}|P|',index_id,'|',partition_number,'|',partition_id,'|',hobt_id,'|',data_compression) FROM sys.partitions WHERE object_id={oid} ORDER BY index_id,partition_number;",
        f"SELECT CONCAT('{stage}|U|',u.allocation_unit_id,'|',u.type,'|',u.container_id,'|',u.data_space_id,'|',u.total_pages,'|',u.used_pages,'|',u.data_pages) FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id={oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id;",
        f"SELECT CONCAT('{stage}|N|',COUNT_BIG(*)) FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id={oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id)));",
        f"SELECT CONCAT('{stage}|C|',c.column_id,'|',c.name,'|',c.system_type_id,'|',c.user_type_id,'|',c.max_length,'|',c.precision,'|',c.scale,'|',CONVERT(int,c.is_nullable),'|',CONVERT(int,c.is_ansi_padded),'|',c.default_object_id,'|',c.rule_object_id,'|',CONVERT(int,c.is_identity),'|',CONVERT(int,c.is_computed),'|',COALESCE(c.collation_name,'N'),'|',COALESCE(CONVERT(varchar(20),CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage'))),'N')) FROM sys.columns c WHERE c.object_id={oid} ORDER BY c.column_id;",
        f"SELECT CONCAT('{stage}|R|',COUNT_BIG(*)) FROM {t};",
        f"SELECT CONCAT('{stage}|D|',COUNT_BIG(*)) FROM sys.default_constraints WHERE parent_object_id={oid};",
        f"SELECT CONCAT('{stage}|I|',COUNT_BIG(*)) FROM sys.indexes WHERE object_id={oid} AND index_id>0;",
        f"SELECT CONCAT('{stage}|X|',COUNT_BIG(*)) FROM sys.objects WHERE parent_object_id={oid};",
        f"SELECT CONCAT('{stage}|S|',COUNT_BIG(*)) FROM sys.stats WHERE object_id={oid};",
        hashed(stage,'table_properties',f"SELECT object_id,schema_id,principal_id,name,create_date,filestream_data_space_id,uses_ansi_nulls,large_value_types_out_of_row,text_in_row_limit,lock_escalation,temporal_type,is_memory_optimized,is_filetable,is_external,is_node,is_edge FROM sys.tables WHERE object_id={oid}"),
        hashed(stage,'old_columns',f"SELECT c.* FROM sys.columns c WHERE c.object_id={oid} AND c.column_id<=2 ORDER BY c.column_id"),
        hashed(stage,'selected_indexes',f"SELECT * FROM sys.indexes WHERE object_id={oid} ORDER BY index_id"),
        hashed(stage,'selected_children',f"SELECT object_id,parent_object_id,name,type,create_date,modify_date FROM sys.objects WHERE parent_object_id={oid} ORDER BY object_id"),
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
    sql.extend([hashed(stage,'keep_rows',"SELECT n FROM dbo.bg_keep ORDER BY n"),
        hashed(stage,'marker',"SELECT marker FROM dbo.bg_identity_lab_marker")])
    return lab.batch('\n'.join(sql))

def parse_stages(raw,stages,locked=False):
    data={s:defaultdict(list) for s in stages};lock=False
    for line in raw.splitlines():
        if not line:continue
        stage,kind,payload=line.split('|',2);assert stage in data
        if kind=='LOCK':assert stage=='B' and not lock and payload=='0';lock=True;continue
        assert kind in ('T','P','U','N','C','R','D','I','X','S','H');data[stage][kind].append(payload)
    assert lock==locked
    result={}
    for stage,g in data.items():
        full=stage in ('A','C','S')
        assert all(len(g[k])==1 for k in ('T','P','N','R','D','I','X','S'))
        table=tuple(g['T'][0].split('|'));assert len(table)==6 and all(int(x)>0 for x in table[:2]) and re.fullmatch(r'[0-9T:.-]+',table[2])
        assert int(table[3])==(5 if full else 2) and int(table[4])>=0 and int(table[5])>0
        partition=tuple(map(int,g['P'][0].split('|')));assert len(partition)==5 and partition[:2]==(0,1) and partition[2]>0 and partition[3]>0
        units=tuple(sorted(tuple(map(int,x.split('|'))) for x in g['U']))
        assert len(units)==int(g['N'][0]) and len({x[0] for x in units})==len(units)
        assert all(len(x)==7 and x[0]>0 and x[1] in (1,2,3) and x[2]>0 and x[3]>0 and all(p>=0 for p in x[4:]) for x in units)
        cols=tuple(tuple(x.split('|')) for x in g['C'])
        assert len(cols)==(5 if full else 2) and [int(x[0]) for x in cols]==list(range(1,len(cols)+1)) and all(len(x)==15 for x in cols)
        hashes=dict(x.split('|',1) for x in g['H']);assert len(g['H'])==len(hashes)==len(LABELS) and set(hashes)==LABELS and all(re.fullmatch('[0-9A-F]{64}',v) for v in hashes.values())
        result[stage]={'table':table,'partition':partition,'allocations':tuple(x[:4] for x in units),'pageCounters':units,
            'columns':cols,'count':int(g['R'][0]),'componentCounts':tuple(int(g[k][0]) for k in ('D','I','X','S')),'hashes':hashes}
    return result

def classify(before,after,rollback,source):
    a=before['allocations'];b=after['allocations'];removed=sorted(set(a)-set(b));added=sorted(set(b)-set(a))
    t=before['table'];q=after['table'];heap=before['partition'];fg=int(t[5]);new_types={x[1] for x in added}
    stable=(t[:3]==q[:3] and t[5]==q[5] and heap==after['partition'] and rollback==before)
    old_exact=(len(a)==1 and a[0][1:]==(1,heap[3],fg))
    containers_exact=all(x[2]==heap[2 if x[1]==2 else 3] and x[3]==fg for x in b)
    retained=stable and old_exact and not removed and containers_exact and len({x[1] for x in b})==len(b)
    typed=(before['columns']==after['columns'][:2] and after['columns']==source['columns'] and
        all(x[7]=='0' and x[9:13]==('0','0','0','0') and x[4]=='-1' for x in after['columns'][2:]))
    return {'tableIdentityUnchanged':t[:3]==q[:3],'heapPartitionUnchanged':heap==after['partition'],
        'filegroupUnchanged':t[5]==q[5],'oldLobFilegroup':int(t[4]),'observedLobFilegroup':int(q[4]),
        'sourceLobFilegroup':int(source['table'][4]),'rollbackExactlyRestored':rollback==before,
        'oldUnitsRetained':not removed,'newUnitTypes':sorted(new_types),'added':added,'removed':removed,
        'allocationContainersExact':containers_exact,'expectedOldSingleInRowUnit':old_exact,
        'exactOneNewLobUnit':retained and len(added)==1 and new_types=={2} and int(t[4])==0 and int(q[4])==fg,
        'exactNewLobAndRowOverflowUnits':retained and len(added)==2 and new_types=={2,3} and int(t[4])==0 and int(q[4])==fg,
        'exactSameAllocationIds':retained and not added,
        'exactNativeRequiredSuffix':typed,'allUnrelatedAndOldNativeCatalogExact':before['hashes']==after['hashes'],
        'targetEmptyThroughout':before['count']==after['count']==rollback['count']==0,
        'noComponentsOrStatistics':before['componentCounts']==after['componentCounts']==rollback['componentCounts']==source['componentCounts']==(0,0,0,0)}

def common_ok(x):
    return all(x[k] for k in ('tableIdentityUnchanged','heapPartitionUnchanged','filegroupUnchanged','rollbackExactlyRestored',
        'oldUnitsRetained','allocationContainersExact','expectedOldSingleInRowUnit','exactNativeRequiredSuffix',
        'allUnrelatedAndOldNativeCatalogExact','targetEmptyThroughout','noComponentsOrStatistics'))

def can_repeat_commit(x):
    return common_ok(x) and (x['exactOneNewLobUnit'] or x['exactNewLobAndRowOverflowUnits'])

# A SQL rollback can retain allocated/reserved pages after a later test
# INSERT. Those mutable counters are not allocation-unit identity. The
# DDL transaction itself still requires exact before/rollback and A/C
# snapshots, including page counters. Record later future-DML page
# counters separately, never erase an identity, row or catalog mismatch.
def compare_future_snapshot(before,after):
    keys=set(before)|set(after)
    return {'nativeIdentityAndCatalogExact':set(before)==set(after) and all(before[k]==after[k] for k in keys-{'pageCounters'}),
        'pageCountersUnchanged':before.get('pageCounters')==after.get('pageCounters'),
        'pageCountersBefore':before.get('pageCounters'),'pageCountersAfter':after.get('pageCounters'),
        'changedFields':sorted(k for k in keys if before.get(k)!=after.get(k))}

def future_certificate(lab,node,probe=False):
    names=('id','keep',*(name for name,_,_ in MAX));t=lab.qname(CASE.name)
    fields=[f"CONVERT(varchar(20),DATALENGTH([{name}]))+':'+CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),[{name}])),2)" for name in names]
    # One row, complete per-cell native byte length and digest. The combined
    # native row hash also binds original id/keep and column association.
    concat="+';'+".join(fields)+"+';'"
    query=lab.batch("SELECT "+concat+"+'|'+CONVERT(varchar(64),HASHBYTES('SHA2_256',"+concat+"),2) FROM "+t+";")
    if probe:
        insert=lab.batch("INSERT INTO "+t+"("+','.join(names)+") VALUES(99,8,"+','.join(value for _,_,value in MAX)+");")
        return lab.tx(node,insert+query,'ROLLBACK')
    return lab.admin(node,query)

def parse_future_certificate(raw):
    assert isinstance(raw,str)
    per_cell,sep,whole=raw.partition('|')
    assert sep and re.fullmatch('[0-9A-Fa-f]{64}',whole) and per_cell.endswith(';')
    cells=[]
    for segment in per_cell[:-1].split(';'):
        length,sep,h=segment.partition(':');assert sep and length.isascii() and length.isdigit() and re.fullmatch('[0-9A-Fa-f]{64}',h)
        cells.append((int(length),h.upper()))
    assert [n for n,_ in cells]==[4,4,9001,9006,9001]
    return {'cells':cells,'tupleHash':whole.upper()}

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--verify-commit-reference',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated SQL MAX empty required ADD reference-only selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);inventory_before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=RequiredLab(h);src,dst=lab.names;names=(CASE.name,);made=False;result={};failure=None
    out=Path(tempfile.mkdtemp(prefix='f103-sql-required-empty-max-layout-reference.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0);lab.seed(node,CASE,i==0)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        initial=lab.state_columns(dst,names);source_state=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        source=parse_stages(lab.login(src,stage_query(lab,'S')),('S',))['S']
        independent=parse_stages(lab.login(dst,stage_query(lab,'B')),('B',))['B']
        restore=parse_stages(lab.login(backup,stage_query(lab,'B')),('B',))['B']
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.catalog(dst,CASE.name)==lab.catalog(backup,CASE.name) and lab.all_rows(dst,CASE.name)==lab.all_rows(backup,CASE.name)==() and source['count']==1 and independent['count']==restore['count']==0,
            'actual independent restored empty target and distinct nonempty source')
        t=lab.qname(CASE.name)
        lock=lab.batch(f"SELECT 'B|LOCK|'+CONVERT(varchar(30),COUNT_BIG(*)) FROM {t} WITH(TABLOCKX,HOLDLOCK);")
        alter=lab.batch(f'ALTER TABLE {t} ADD '+', '.join(f'[{name}] {typ} NOT NULL' for name,typ,_ in MAX)+';')
        transaction=lock+stage_query(lab,'B')+alter+stage_query(lab,'A')
        raw=lab.tx(dst,transaction,'ROLLBACK')
        (out/'rollback-native.log').write_text(raw+'\n')
        observed=parse_stages(raw,('B','A'),locked=True)
        observed.update(parse_stages(lab.login(dst,stage_query(lab,'R')),('R',)))
        result={'case':CASE.name,'qualificationPassed':False,'sourceNative':source,'restoreNative':restore,'observations':observed,'transition':classify(observed['B'],observed['A'],observed['R'],source),'commitReference':None}
        h.check(independent==observed['B'],'locked zero-row precondition equals independent exact native inventory')
        h.check(observed['B']==observed['R'] and lab.state_columns(dst,names)==initial and lab.all_rows(dst,CASE.name)==(),'actual rollback restores all target native facts')
        h.check(source==parse_stages(lab.login(src,stage_query(lab,'S')),('S',))['S'] and restore==parse_stages(lab.login(backup,stage_query(lab,'B')),('B',))['B'] and lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored,'actual source and independent restored native inventory unchanged')
        print('MAX REQUIRED EMPTY REFERENCE '+json.dumps(result['transition'],sort_keys=True),flush=True)
        if a.verify_commit_reference and can_repeat_commit(result['transition']):
            raw=lab.tx(dst,transaction,'COMMIT');(out/'commit-native.log').write_text(raw+'\n')
            trial=parse_stages(raw,('B','A'),locked=True);trial.update(parse_stages(lab.login(dst,stage_query(lab,'C')),('C',)))
            transition=classify(trial['B'],trial['A'],observed['R'],source)
            result['commitReference']={'observations':trial,'transition':transition,'verified':False}
            h.check(trial['B']==observed['R'] and trial['A']==trial['C'] and can_repeat_commit(transition) and transition['newUnitTypes']==result['transition']['newUnitTypes'],'actual second transaction commits independently witnessed same physical class and exact committed IDs')
            h.check(lab.catalog(dst,CASE.name)==lab.catalog(src,CASE.name) and lab.no_defaults(dst,CASE.name) and lab.all_rows(dst,CASE.name)==(),'native exact required suffix, empty target, source rows not copied')
            post=lab.state_columns(dst,names)
            future={}
            result['commitReference']['futureProbe']=future
            lab.reject(dst,lab.batch(f'INSERT INTO {t}(id,keep) VALUES(17,NULL);'),OWNER,'515')
            omission=parse_stages(lab.login(dst,stage_query(lab,'C')),('C',))['C']
            future['omission']={'native515':True,'targetStateExact':lab.state_columns(dst,names)==post,**compare_future_snapshot(trial['C'],omission)}
            print('MAX REQUIRED EMPTY OMISSION '+json.dumps(future['omission'],sort_keys=True),flush=True)
            h.check(future['omission']['targetStateExact'] and future['omission']['nativeIdentityAndCatalogExact'],'native future omission rejected with 515; exact committed native identities/catalogue/zero rows')
            expected_raw=future_certificate(lab,src);actual_raw=future_certificate(lab,dst,True)
            # Retain exact synthetic oracle output before parsing or assertions.
            future['expectedCertificate']=expected_raw;future['actualCertificate']=actual_raw
            inserted=parse_stages(lab.login(dst,stage_query(lab,'C')),('C',))['C']
            future['insertRollback']={'targetStateExact':lab.state_columns(dst,names)==post,**compare_future_snapshot(trial['C'],inserted)}
            try:
                expected=parse_future_certificate(expected_raw);actual=parse_future_certificate(actual_raw)
                future['payload']={'exact':actual==expected,'perCellExact':[a==b for a,b in zip(actual['cells'],expected['cells'])],'tupleHashExact':actual['tupleHash']==expected['tupleHash']}
            except AssertionError:future['payload']={'exact':False,'certificateMalformed':True}
            print('MAX REQUIRED EMPTY FUTURE '+json.dumps(future,sort_keys=True),flush=True)
            h.check(future['payload']['exact'],'native complete typed explicit tuple including >8000 bytes per MAX equals independent source lengths, per-cell hashes and combined hash')
            h.check(future['insertRollback']['targetStateExact'] and future['insertRollback']['nativeIdentityAndCatalogExact'],'future insert rollback retains exact empty native target catalog/ACL/heap and allocation unit identities; mutable page counts observed separately')
            h.check(lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored and source==parse_stages(lab.login(src,stage_query(lab,'S')),('S',))['S'] and restore==parse_stages(lab.login(backup,stage_query(lab,'B')),('B',))['B'],'source/restore remain independently unchanged after optional actual commit probe')
            result['commitReference']['verified']=True
        result['referenceComplete']=True
    except Exception as e:failure=type(e).__name__;raise
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==inventory_before,'exact owned Docker inventory restored')
        finally:
            receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),
                'scope':'Independent MAX required empty append reference only, no product driver or admission','result':result,'failure':failure,'checks':h.N,
                'inventoryUnchanged':inventory(h)==inventory_before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,
                'completedReference':failure is None and result.get('referenceComplete') is True}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedReference'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
