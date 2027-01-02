#!/usr/bin/env python3
"""Independent disposable SQL MAX fill+ALTER physical reference only.

No product driver, Web route, or native admission. Actual engine metadata and
complete bytes observed in one native writer transaction, then rollback.
Optional second independently checked transaction commits only on disposable
fixture after exact rollback and a narrow physical classification pass.
"""
import argparse
from collections import Counter,defaultdict
import hashlib,json,os,re,secrets,shutil,subprocess,tempfile
from pathlib import Path
from sql_additional_existing_default_fill_typed_native import FillLab,CASES as FILL_CASES,GUARD
from sql_additional_literal_default_typed_native import certificate
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import OWNER,inventory

SELECTOR='BLUEGATE_SQL_ADDITIONAL_MAX_LAYOUT_REFERENCE_ONLY'
CASES=tuple(c for c in FILL_CASES if c.full1 is not None and not c.reject)
STAGES=('B','U','A','R','C')
HEX=r'(?:[0-9A-Fa-f]{2})*'

def digest(value):return hashlib.sha256(json.dumps(value,ensure_ascii=True,sort_keys=True,separators=(',',':')).encode()).hexdigest()
def literal_bytes(c):
    # Exact fixed synthetic values, independent of the product literal codec.
    if c.typ=='varchar(max)':return c.literal.removeprefix("'").removesuffix("'").replace("''","'").encode('ascii')
    if c.typ=='nvarchar(max)':return c.literal.removeprefix("N'").removesuffix("'").replace("''","'").encode('utf-16-le')
    if c.typ=='varbinary(max)':return bytes.fromhex(c.literal.removeprefix('0x'))
    raise AssertionError('not a pinned MAX reference family')
def expected_values(c,filled):
    return { -7:(literal_bytes(c) if filled else None,2),9:(c.full1,2),10:(c.full2,1)}
def positions(c):
    longest=max(len(c.full1),len(c.full2),len(literal_bytes(c)));assert 8000<longest<=10000
    return tuple(range(1,longest+1,100))

# Catalog observations are SQL-native hashes of canonical ordered complete
# JSON, not user data. Physical IDs and class/shape rows are captured exactly.
def hashed(stage,label,sql):
    return f"SELECT '{stage}|H|{label}|'+CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),ISNULL(({sql} FOR JSON PATH,INCLUDE_NULL_VALUES),N'[]'))),2);"

def stage_query(lab,c,stage,names):
    assert stage in STAGES and c in CASES and all(re.fullmatch(r'[a-z0-9_]+',n) for n in names)
    t=lab.qname(c.name);pos=','.join(f'({i})' for i in positions(c));oid=f"OBJECT_ID(N'{t}')"
    # Exact table and heap partition identity; allocation unit IDs by type,
    # owning container and filegroup. Never assume a native physical effect.
    sql=[f"SELECT CONCAT('{stage}|T|',object_id,'|',schema_id,'|',CONVERT(varchar(30),create_date,126)) FROM sys.tables WHERE object_id={oid};",
         f"SELECT CONCAT('{stage}|P|',index_id,'|',partition_number,'|',partition_id,'|',hobt_id,'|',data_compression) FROM sys.partitions WHERE object_id={oid} ORDER BY index_id,partition_number;",
         f"SELECT CONCAT('{stage}|A|',u.allocation_unit_id,'|',u.type,'|',u.container_id,'|',u.data_space_id) FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id={oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id;",
         f"SELECT CONCAT('{stage}|N|',CONVERT(int,is_nullable)) FROM sys.columns WHERE object_id={oid} AND column_id=2;",
         f"SELECT '{stage}|V|'+CONVERT(varchar(30),seed)+'|'+({lab.cert_expr('n')}) FROM {t} ORDER BY seed,({lab.cert_expr('n')});",
         # Complete value bytes in fixed chunks on every row; no data WHERE
         # predicate or conversion/prefix that could create unrelated stats.
         f"SELECT '{stage}|D|'+CONVERT(varchar(30),t.seed)+'|'+CONVERT(varchar(20),v.pos)+'|'+COALESCE(CONVERT(varchar(200),SUBSTRING(CONVERT(varbinary(max),t.n),v.pos,100),2),'N') FROM {t} t CROSS JOIN (VALUES {pos}) v(pos) ORDER BY t.seed,v.pos;"]
    # Selected column's only allowed metadata change is independently
    # observed nullability. Capture all other relevant native flags/type
    # and unchanged named literal DEFAULT and its physical association.
    sql.extend([hashed(stage,'selected_columns',f"SELECT c.column_id,c.name,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.collation_name,CASE WHEN c.column_id=2 THEN CONVERT(bit,0) ELSE c.is_nullable END AS is_nullable,c.is_ansi_padded,c.is_identity,c.is_computed,c.is_sparse,c.is_column_set,c.default_object_id,c.rule_object_id,c.is_rowguidcol,c.is_filestream,c.generated_always_type,c.is_hidden,c.encryption_type,c.is_masked,c.xml_collection_id,c.is_xml_document,c.graph_type FROM sys.columns c WHERE c.object_id={oid} ORDER BY c.column_id"),
        hashed(stage,'selected_default',f"SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,d.is_system_named,o.create_date,o.modify_date FROM sys.default_constraints d JOIN sys.objects o ON o.object_id=d.object_id WHERE d.parent_object_id={oid} ORDER BY d.object_id"),
        hashed(stage,'selected_children',f"SELECT object_id,parent_object_id,name,type,create_date,modify_date FROM sys.objects WHERE parent_object_id={oid} ORDER BY object_id"),
        hashed(stage,'selected_indexes',f"SELECT * FROM sys.indexes WHERE object_id={oid} ORDER BY index_id"),
        hashed(stage,'selected_table_properties',f"SELECT object_id,schema_id,principal_id,name,create_date,max_column_id_used,lob_data_space_id,filestream_data_space_id,uses_ansi_nulls,large_value_types_out_of_row,text_in_row_limit,lock_escalation,temporal_type,is_memory_optimized,is_filetable,is_external,is_node,is_edge FROM sys.tables WHERE object_id={oid}"),
        hashed(stage,'other_objects',f"SELECT object_id,parent_object_id,schema_id,principal_id,name,type,create_date,modify_date FROM sys.objects WHERE is_ms_shipped=0 AND object_id<>{oid} ORDER BY object_id"),
        hashed(stage,'other_columns',f"SELECT c.* FROM sys.columns c JOIN sys.objects o ON o.object_id=c.object_id WHERE o.is_ms_shipped=0 AND c.object_id<>{oid} ORDER BY c.object_id,c.column_id"),
        hashed(stage,'other_partitions',f"SELECT p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression,p.object_id FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>{oid} ORDER BY p.object_id,p.index_id,p.partition_number"),
        hashed(stage,'other_allocations',f"SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>{oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id"),
        hashed(stage,'permissions',"SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state"),
        hashed(stage,'principals',"SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id"),
        hashed(stage,'roles',"SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id"),
        hashed(stage,'allocators',"SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id"),
        hashed(stage,'sequences',"SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted FROM sys.sequences ORDER BY object_id"),
        hashed(stage,'other_statistics',f"SELECT st.object_id,st.stats_id,st.name,st.auto_created,st.user_created,st.no_recompute,st.has_filter,sc.stats_column_id,sc.column_id FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id WHERE t.is_ms_shipped=0 AND t.object_id<>{oid} ORDER BY st.object_id,st.stats_id,sc.stats_column_id")])
    # Full selected statistic identity, flags, name, column and index association.
    # An explicit empty row distinguishes no statistic from missing evidence.
    sql.append(f"""SELECT CONCAT('{stage}|S|',t.object_id,'|',COALESCE(CONVERT(varchar(20),st.stats_id),'N'),'|',COALESCE(CONVERT(varchar(512),CONVERT(varbinary(256),st.name),2),'N'),'|',COALESCE(CONVERT(varchar(1),st.auto_created),'N'),'|',COALESCE(CONVERT(varchar(1),st.user_created),'N'),'|',COALESCE(CONVERT(varchar(1),st.no_recompute),'N'),'|',COALESCE(CONVERT(varchar(1),st.has_filter),'N'),'|',COALESCE(CONVERT(varchar(20),sc.stats_column_id),'N'),'|',COALESCE(CONVERT(varchar(20),sc.column_id),'N'),'|',COALESCE(CONVERT(varchar(512),CONVERT(varbinary(256),c.name),2),'N'),'|',CASE WHEN st.stats_id IS NULL THEN 'N' WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=st.object_id AND i.index_id=st.stats_id) THEN '1' ELSE '0' END)
FROM sys.tables t LEFT JOIN sys.stats st ON st.object_id=t.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id LEFT JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id WHERE t.object_id={oid} ORDER BY st.stats_id,sc.stats_column_id;""")
    sql.extend(f"SELECT '{stage}|O|{n}|'+CONVERT(varchar(30),seed)+'|'+({lab.cert_expr('n')}) FROM {lab.qname(n)} ORDER BY seed,({lab.cert_expr('n')});" for n in names if n not in (c.name,GUARD))
    sql.extend([f"SELECT '{stage}|O|{GUARD}|'+CONVERT(varchar(30),id) FROM dbo.{GUARD} ORDER BY id;",
        f"SELECT '{stage}|O|bg_keep|'+COALESCE(CONVERT(varchar(30),n),'N') FROM dbo.bg_keep ORDER BY n;",
        f"SELECT '{stage}|O|marker|'+CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varbinary(max),marker)),2) FROM dbo.bg_identity_lab_marker;"])
    return lab.batch('\n'.join(sql))

LABELS={'selected_columns','selected_default','selected_children','selected_indexes','selected_table_properties','other_objects','other_columns','other_partitions','other_allocations','permissions','principals','roles','allocators','sequences','other_statistics'}
def parse_stages(raw,c,stages,names,counts=False):
    groups={stage:defaultdict(list) for stage in stages};seen_count=None;seen_lock=None
    for line in raw.splitlines():
        if not line:continue
        stage,typ,payload=line.split('|',2);assert stage in groups
        if typ=='COUNT':assert stage=='U' and seen_count is None and payload=='2';seen_count=int(payload);continue
        if typ=='LOCK':assert stage=='B' and seen_lock is None and payload=='5';seen_lock=int(payload);continue
        assert typ in ('T','P','A','N','V','D','H','O','S');groups[stage][typ].append(payload)
    assert (seen_count==2 and seen_lock==5) if counts else (seen_count is None and seen_lock is None)
    result={}
    for stage,grp in groups.items():
        assert len(grp['T'])==len(grp['P'])==len(grp['N'])==1 and grp['N'][0] in ('0','1')
        tab=grp['T'][0].split('|');assert len(tab)==3 and all(int(x)>0 for x in tab[:2]) and re.fullmatch(r'[0-9T:.-]+',tab[2])
        partition=tuple(map(int,grp['P'][0].split('|')));assert len(partition)==5 and partition[:2]==(0,1) and partition[2]>0 and partition[3]>0
        alloc=tuple(sorted(tuple(map(int,x.split('|'))) for x in grp['A']));assert alloc and len({x[0] for x in alloc})==len(alloc) and all(len(x)==4 and x[0]>0 and x[1] in (1,2,3) and x[2]>0 and x[3]>0 for x in alloc)
        hashes=dict(x.split('|',1) for x in grp['H']);assert len(grp['H'])==len(hashes)==len(LABELS) and set(hashes)==LABELS and all(re.fullmatch(r'[0-9A-F]{64}',v) for v in hashes.values())
        assert len(grp['S'])==1
        statistic=tuple(grp['S'][0].split('|'));assert len(statistic)==11 and statistic[0]==tab[0]
        if statistic[1:]!=('N',)*10:
            assert int(statistic[1])>0 and re.fullmatch(HEX,statistic[2]) and statistic[2]
            assert statistic[3:]==('1','0','0','0','1','2','6E00','0')
        expect=expected_values(c,stage in ('U','A','C'));assert Counter(grp['V'])==Counter({f'{seed}|'+('N' if val is None else certificate(val)):mult for seed,(val,mult) in expect.items()})
        chunks=defaultdict(Counter)
        for entry in grp['D']:
            seed,offset,value=entry.split('|',2);seed=int(seed);offset=int(offset);assert seed in expect and offset in positions(c) and (value=='N' or re.fullmatch(HEX,value));chunks[(seed,offset)][value]+=1
        assert set(chunks)=={(seed,offset) for seed in expect for offset in positions(c)}
        for seed,(val,mult) in expect.items():
            for offset in positions(c):
                wanted='N' if val is None else val[offset-1:offset+99].hex().upper();assert chunks[(seed,offset)]==Counter({wanted:mult})
        assert {x.split('|',1)[0] for x in grp['O']}==((set(names)-{c.name})|{'bg_keep','marker'})
        result[stage]={'table':tab,'partition':partition,'allocations':alloc,'nullable':int(grp['N'][0]),'rowsSha256':digest(sorted(grp['V'])),'completeRowBytesSha256':digest(sorted(grp['D'])),'rowCount':len(grp['V']),'otherRowsSha256':digest(sorted(grp['O'])),'nativeHashes':hashes,'selectedStatistics':statistic}
    return result

def classify(before,updated,after,rollback):
    a,b,c,d=(x['allocations'] for x in (before,updated,after,rollback))
    old=set(b);new=set(c);removed=sorted(old-new);added=sorted(new-old)
    untouched_inrow={x for x in b if x[1]!=2}=={x for x in c if x[1]!=2}
    # Conservative candidate shape: same partition, heap and all non-LOB
    # allocations; one LOB unit replaced in its original container/filegroup.
    # A classification reports native facts only, never product approval.
    lob_only=(before['partition']==updated['partition']==after['partition']==rollback['partition'] and before['table']==updated['table']==after['table']==rollback['table'] and
              a==b==d and untouched_inrow and len(removed)==len(added)==1 and removed[0][1]==added[0][1]==2 and removed[0][2:]==added[0][2:] and removed[0][0]!=added[0][0] and
              removed[0][2]==before['partition'][2] and all(x[0]!=added[0][0] for x in b))
    stable=(before['partition']==updated['partition']==after['partition']==rollback['partition'] and before['table']==updated['table']==after['table']==rollback['table'] and a==b==d)
    overflow_only=(stable and not removed and len(added)==1 and len(b)==2 and
        {x[1] for x in b}=={1,2} and added[0][1]==3 and
        added[0][2]==before['partition'][3] and
        all(x[2]==before['partition'][3 if x[1]==1 else 2] and x[3]==added[0][3] for x in b) and
        all(x[0]!=added[0][0] for x in b))
    return {'tableIdentityUnchanged':before['table']==updated['table']==after['table']==rollback['table'],
        'heapPartitionUnchanged':before['partition']==updated['partition']==after['partition']==rollback['partition'],
        'updateAllocationUnchanged':a==b,'rollbackAllocationUnchanged':a==d,'nonLobAllocationsUnchanged':untouched_inrow,
        'alterRemoved':removed,'alterAdded':added,'exactOneLobUnitReplacement':lob_only,'exactOneRowOverflowUnitAddition':overflow_only,'allocationUnchangedAtAlter':b==c}

def can_repeat_commit(transition):
    return transition['exactOneLobUnitReplacement'] or transition['exactOneRowOverflowUnitAddition'] or all(transition[k] for k in (
        'tableIdentityUnchanged','heapPartitionUnchanged','updateAllocationUnchanged','rollbackAllocationUnchanged','nonLobAllocationsUnchanged','allocationUnchangedAtAlter'))

def verify_statistics(before,updated,altered,rollback=None):
    def empty(row):return row[1:]==('N',)*10
    # All rows are independently parsed/validated as empty or one specific
    # automatic selected-column statistic. UPDATE may create that one stat,
    # ALTER must preserve the identity or remove it, rollback may retain only
    # the exact observed UPDATE statistic (or restore original).
    return (before[0]==updated[0]==altered[0] and
        (updated==before or empty(before) and not empty(updated)) and
        (altered==updated or not empty(updated) and empty(altered)) and
        (rollback is None or rollback in (before,updated)))

def verify_common(lab,observed):
    b,u,a,r=(observed[k] for k in ('B','U','A','R'));h=lab.h
    h.check(b['table']==u['table']==a['table']==r['table'] and (b['nullable'],u['nullable'],a['nullable'],r['nullable'])==(1,1,0,1),'native original table identity and exact selected nullability sequence')
    h.check(b['rowCount']==u['rowCount']==a['rowCount']==r['rowCount']==5 and u['rowsSha256']==a['rowsSha256'] and u['completeRowBytesSha256']==a['completeRowBytesSha256'] and b['rowsSha256']==r['rowsSha256'] and b['completeRowBytesSha256']==r['completeRowBytesSha256'],'all complete selected native byte chunks and duplicate tuple values match independent oracle; rollback exact')
    h.check(b['nativeHashes']==u['nativeHashes']==a['nativeHashes']==r['nativeHashes'] and b['otherRowsSha256']==u['otherRowsSha256']==a['otherRowsSha256']==r['otherRowsSha256'],'unchanged raw unrelated object/column/allocation inventory, DEFAULT identity and definition, ACL, roles, counters, unrelated stats and complete other rows')
    h.check(verify_statistics(*(x['selectedStatistics'] for x in (b,u,a,r))),'selected native automatic statistic may only be created at UPDATE, removed at ALTER or retained with exact witnessed identity on rollback')
    h.check(b['partition']==r['partition'] and b['allocations']==r['allocations'],'independent native rollback restores original partition and complete allocation identities')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append',choices=tuple(c.name for c in CASES));p.add_argument('--verify-commit-reference',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated SQL MAX layout disposable reference-only selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);inventory_before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FillLab(h);src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);results=[];failure=None;made=False
    out=Path(tempfile.mkdtemp(prefix='f103-sql-max-fill-layout-reference-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:
            for node,is_source in ((src,True),(dst,False)):
                lab.tx(node,lab.create_case(c,is_source),'COMMIT');lab.insert_case(node,c,is_source)
            lab.source_exact(src,c);lab.target_original(dst,c);lab.max_history(dst,c)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        for c in cases:lab.max_history(backup,c)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored native declarations, complete data and allocator')
        h.check(all(lab.statistics_inventory(n,names)=='' for n in (src,dst,backup)),'independent fixture statistics-free inventory')
        for c in cases:
            start=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);unselected=lab.unrelated(dst,c.name,names);t=lab.qname(c.name)
            # Exact writer holds the table exclusive lock before observing B.
            lock=lab.batch(f"SELECT 'B|LOCK|'+CONVERT(varchar(30),COUNT_BIG(*)) FROM {t} WITH(TABLOCKX,HOLDLOCK);")
            change=lab.batch(f"UPDATE {t} SET n = DEFAULT WHERE n IS NULL; SELECT 'U|COUNT|'+CONVERT(varchar(30),@@ROWCOUNT);")
            alter=lab.batch(f"ALTER TABLE {t} ALTER COLUMN n {c.typ}"+(' COLLATE '+c.coll if c.coll else '')+' NOT NULL;')
            independent=parse_stages(lab.login(dst,stage_query(lab,c,'B',names)),c,('B',),names)['B']
            transaction=lock+stage_query(lab,c,'B',names)+change+stage_query(lab,c,'U',names)+alter+stage_query(lab,c,'A',names)
            observed=parse_stages(lab.tx(dst,transaction,'ROLLBACK'),c,('B','U','A'),names,counts=True)
            observed.update(parse_stages(lab.login(dst,stage_query(lab,c,'R',names)),c,('R',),names))
            transition=classify(*(observed[k] for k in ('B','U','A','R')))
            # Keep actual categorized evidence even if another postcondition
            # rejects the reference. Never call it a successful qualification.
            result_record={'case':c.name,'qualificationPassed':False,'referenceComplete':False,'rollbackObservations':observed,'transition':transition,'commitReference':None}
            results.append(result_record)
            h.check(independent==observed['B'],'independent native pre-transaction facts match locked writer observation exactly')
            verify_common(lab,observed)
            h.check(lab.state_columns(dst,names)==initial and lab.all_rows(dst,c.name)==old and lab.unrelated(dst,c.name,names)==unselected and lab.counter(dst)=='12','complete original native target and unrelated data restored after actual rollback')
            h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.statistics_inventory(src,names)==lab.statistics_inventory(backup,names)=='','source and independently restored backup unchanged, including complete fixture statistics inventory')
            print('MAX LAYOUT REFERENCE '+json.dumps({'case':c.name,**transition},sort_keys=True),flush=True)
            commit=None
            if a.verify_commit_reference and can_repeat_commit(transition):
                trial=parse_stages(lab.tx(dst,transaction,'COMMIT'),c,('B','U','A'),names,counts=True)
                trial.update(parse_stages(lab.login(dst,stage_query(lab,c,'C',names)),c,('C',),names))
                h.check(trial['B']==observed['R'] and {k:v for k,v in trial['U'].items() if k!='selectedStatistics'}=={k:v for k,v in observed['U'].items() if k!='selectedStatistics'},'commit reference starts from exact independent rolled-back state and exact non-statistics UPDATE effect')
                h.check(verify_statistics(*(trial[k]['selectedStatistics'] for k in ('B','U','A'))),'commit reference preserves exact selected automatic statistic identity through UPDATE or removes it only at ALTER')
                h.check(trial['A']==trial['C'],'independent native readback matches actual committed allocation identities and complete bytes')
                h.check(all(x['nativeHashes']==trial['B']['nativeHashes'] and x['otherRowsSha256']==trial['B']['otherRowsSha256'] and x['table']==trial['B']['table'] for x in trial.values()),'actual commit retains exact unrelated native properties, ACL and DEFAULT')
                result=classify(trial['B'],trial['U'],trial['A'],observed['R']);h.check(can_repeat_commit(result) and all(result[k]==transition[k] for k in ('exactOneLobUnitReplacement','exactOneRowOverflowUnitAddition','allocationUnchangedAtAlter')),'committed physical transition has identical narrow observed class')
                h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and tuple(sorted(lab.all_rows(dst,c.name).splitlines()))==lab.expected_after(dst,c,old),'actual committed selected native declaration and exact historical tuples')
                lab.max_history(dst,c);h.check(lab.unrelated(dst,c.name,names)==unselected and lab.counter(dst)=='12' and lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.statistics_inventory(src,names)==lab.statistics_inventory(backup,names)=='','committed reference retains unrelated, source and restore state, including full fixture statistics inventory')
                commit={'observations':trial,'transition':result}
            result_record.update({'referenceComplete':True,'checks':h.N-start,'commitReference':commit})
    except Exception as e:failure=type(e).__name__;raise
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==inventory_before,'exact owned Docker inventory restored')
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'scope':'Independent reference-only native MAX layout, no product driver or Web qualification','results':results,'checks':h.N,'failure':failure,'inventoryUnchanged':inventory(h)==inventory_before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'completedReference':failure is None and len(results)==len(cases) and all(x['referenceComplete'] for x in results)}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedReference'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
