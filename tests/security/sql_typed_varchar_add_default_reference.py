#!/usr/bin/env python3
"""Independent disposable finite VARCHAR ADD DEFAULT reference only.

Pinned synthetic literal includes a trailing ASCII space. Observe actual
native stored bytes, named DEFAULT definition bytes, column identity and
codepage before/after the exact ADD under the native writer transaction.
No product driver, Web admission or reconstruction.
"""
import argparse,json,os,re,secrets,shutil,subprocess,tempfile
from collections import defaultdict,Counter
from pathlib import Path
from sql_typed_default_native import TypedLab,CASES as ALL,GUARD
from sql_typed_default_normal_web import expected_sql
from sql_additional_max_fill_layout_reference import hashed,digest
from table_compound_variable_writer_native import exact_candidate,sha
from schema_composition_variable_native import inventory

SELECTOR='BLUEGATE_SQL_TYPED_VARCHAR_ADD_REFERENCE_ONLY'
CASES=tuple(c for c in ALL if c.name in ('bg_td_vc_req','bg_td_utf8_req'))
STAGES={'B','A','R','C','S'}
LABELS={'table_properties','other_objects','other_columns','other_partitions','other_allocations','permissions','principals','roles','allocators','sequences','other_statistics','selected_statistics','other_rows','keep_rows','marker'}

def stage_query(lab,c,stage):
    assert c in CASES and stage in STAGES
    present=stage in ('A','C','S');t=lab.qname(c.name);oid=f"OBJECT_ID(N'{t}')"
    sql=[
        f"SELECT CONCAT('{stage}|T|',object_id,'|',schema_id,'|',CONVERT(varchar(30),create_date,126),'|',max_column_id_used) FROM sys.tables WHERE object_id={oid};",
        f"SELECT CONCAT('{stage}|P|',index_id,'|',partition_number,'|',partition_id,'|',hobt_id,'|',data_compression) FROM sys.partitions WHERE object_id={oid} ORDER BY index_id,partition_number;",
        f"SELECT CONCAT('{stage}|L|',u.allocation_unit_id,'|',u.type,'|',u.container_id,'|',u.data_space_id) FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id={oid} AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id;",
        f"SELECT CONCAT('{stage}|C|',c.column_id,'|',c.name,'|',c.system_type_id,'|',c.user_type_id,'|',c.max_length,'|',c.precision,'|',c.scale,'|',CONVERT(int,c.is_nullable),'|',CONVERT(int,c.is_ansi_padded),'|',c.default_object_id,'|',COALESCE(c.collation_name,'N'),'|',COALESCE(CONVERT(varchar(20),CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage'))),'N')) FROM sys.columns c WHERE c.object_id={oid} ORDER BY c.column_id;",
        f"SELECT CONCAT('{stage}|F|',d.object_id,'|',d.parent_object_id,'|',d.parent_column_id,'|',d.name,'|',CONVERT(varchar(max),CONVERT(varbinary(max),d.definition),2),'|',CONVERT(int,d.is_system_named),'|',CONVERT(varchar(30),o.create_date,126),'|',CONVERT(varchar(30),o.modify_date,126)) FROM sys.default_constraints d JOIN sys.objects o ON o.object_id=d.object_id WHERE d.parent_object_id={oid} ORDER BY d.object_id;",
        f"SELECT CONCAT('{stage}|G|',COUNT_BIG(*)) FROM sys.default_constraints WHERE parent_object_id={oid};",
        # No data predicate; complete length and value bytes for every
        # row including duplicates. S has distinct fixture-owned values.
        f"SELECT CONCAT('{stage}|R|',seed,'|',COALESCE(CONVERT(varchar(20),DATALENGTH(n)),'N'),'|',COALESCE(CONVERT(varchar(max),CONVERT(varbinary(max),n),2),'N')) FROM {t} ORDER BY seed,CONVERT(varbinary(max),n);" if present else
        f"SELECT CONCAT('{stage}|R|',seed,'|ABSENT|ABSENT') FROM {t} ORDER BY seed;",
        hashed(stage,'table_properties',f"SELECT object_id,schema_id,principal_id,name,create_date,lob_data_space_id,filestream_data_space_id,uses_ansi_nulls,large_value_types_out_of_row,text_in_row_limit,lock_escalation,temporal_type,is_memory_optimized,is_filetable,is_external,is_node,is_edge FROM sys.tables WHERE object_id={oid}"),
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
    sql.extend([hashed(stage,'other_rows',f"SELECT id FROM dbo.{GUARD} ORDER BY id"),
        hashed(stage,'keep_rows',"SELECT n FROM dbo.bg_keep ORDER BY n"),hashed(stage,'marker',"SELECT marker FROM dbo.bg_identity_lab_marker")])
    # Explicitly capture absent other child/index/stat shapes.
    sql.extend([f"SELECT CONCAT('{stage}|X|',COUNT_BIG(*)) FROM sys.indexes WHERE object_id={oid} AND index_id>0;",
        f"SELECT CONCAT('{stage}|Y|',COUNT_BIG(*)) FROM sys.stats WHERE object_id={oid};",
        f"SELECT CONCAT('{stage}|Z|',COUNT_BIG(*)) FROM sys.objects WHERE parent_object_id={oid} AND type<>'D';"])
    return lab.batch('\n'.join(sql))

def parse_stages(raw,stages,locked=False):
    groups={stage:defaultdict(list) for stage in stages};lock=False
    for line in raw.splitlines():
        if not line:continue
        stage,kind,payload=line.split('|',2);assert stage in groups
        if kind=='LOCK':assert stage=='B' and not lock and payload=='3';lock=True;continue
        assert kind in ('T','P','L','C','F','G','R','H','X','Y','Z');groups[stage][kind].append(payload)
    assert lock==locked
    result={}
    for stage,g in groups.items():
        assert len(g['T'])==len(g['P'])==len(g['G'])==len(g['X'])==len(g['Y'])==len(g['Z'])==1
        table=tuple(g['T'][0].split('|'));assert len(table)==4 and all(int(x)>0 for x in table[:2])
        partition=tuple(map(int,g['P'][0].split('|')));assert len(partition)==5 and partition[:2]==(0,1) and partition[2]>0 and partition[3]>0
        allocations=tuple(sorted(tuple(map(int,x.split('|'))) for x in g['L']));assert allocations and all(len(x)==4 and x[0]>0 and x[1] in (1,2,3) and x[2]>0 and x[3]>0 for x in allocations)
        columns=tuple(tuple(x.split('|')) for x in g['C']);assert all(len(x)==12 for x in columns)
        defaults=tuple(tuple(x.split('|')) for x in g['F']);assert all(len(x)==8 and re.fullmatch(r'(?:[0-9A-F]{2})+',x[4]) for x in defaults) and len(defaults)==int(g['G'][0])
        rows=tuple(sorted(tuple(x.split('|')) for x in g['R']));assert len(rows)==3 and all(len(x)==3 and re.fullmatch(r'-?[0-9]+',x[0]) for x in rows)
        for _,length,raw_hex in rows:
            assert (length,raw_hex) in (('ABSENT','ABSENT'),('N','N')) or int(length)>=0 and re.fullmatch(r'(?:[0-9A-F]{2})*',raw_hex) and len(raw_hex)==2*int(length)
        hashes=dict(x.split('|',1) for x in g['H']);assert len(g['H'])==len(hashes)==len(LABELS) and set(hashes)==LABELS and all(re.fullmatch(r'[0-9A-F]{64}',v) for v in hashes.values())
        result[stage]={'table':table,'partition':partition,'allocations':allocations,'columns':columns,'defaults':defaults,'rows':rows,
            'componentCounts':(int(g['X'][0]),int(g['Y'][0]),int(g['Z'][0])),'hashes':hashes}
    return result

def expected_row_checks(c,source,before,after):
    # These are the fixed synthetic data bytes, not provider codecs or
    # inferred comparison strings. Do not equate whitespace variants.
    expected=c.literal[1:-1].encode('ascii').hex().upper();explicit=c.explicit[1:-1].encode('ascii').hex().upper()
    target_seeds=Counter(('-7','-7','9'));source_expected=Counter({('91',str(len(explicit)//2),explicit):2,('92',str(len(expected)//2),expected):1})
    source_ok=Counter(source['rows'])==source_expected
    old_exact=Counter(x[0] for x in before['rows'])==Counter(x[0] for x in after['rows'])==target_seeds
    historical_exact=Counter(after['rows'])==Counter({('-7',str(len(expected)//2),expected):2,('9',str(len(expected)//2),expected):1})
    return {'sourceNativeValuesExact':source_ok,'oldSeedMultisetExact':old_exact,'historicalLiteralBytesExact':historical_exact,'expectedLiteralHex':expected}

def metadata_checks(c,source,before,after):
    b=before['columns'];a=after['columns'];s=source['columns']
    def defaults_ok(o):
        if len(o['defaults'])!=1 or len(o['columns'])!=2:return False
        d=o['defaults'][0];col=o['columns'][1]
        return int(d[0])>0 and d[0]==col[9] and d[1]==o['table'][0] and d[2]=='2' and d[3]=='DF_'+c.name and d[5]=='0'
    fields=('2','n','167','167','8','0','0','0','1')
    codepage='65001' if c.coll.endswith('UTF8') else '1252'
    columns_ok=len(b)==1 and len(a)==len(s)==2 and b[0]==a[0]==s[0] and a[1][:9]==s[1][:9]==fields and a[1][10:]==s[1][10:]==(c.coll,codepage)
    named_ok=defaults_ok(source) and defaults_ok(after) and not before['defaults']
    return {'exactNativeColumnShape':columns_ok,'exactNamedDefaultAssociation':named_ok,
        'sameNativeDefaultDefinitionBytes':named_ok and source['defaults'][0][4]==after['defaults'][0][4]}

def verify_common(lab,c,source,observed):
    b,a,r=(observed[k] for k in ('B','A','R'));h=lab.h
    h.check(b==r,'independent rollback restores complete original native inventory, all old rows and identity')
    h.check(b['table'][:3]==a['table'][:3] and b['table'][3]=='1' and a['table'][3]=='2' and b['partition']==a['partition'] and b['allocations']==a['allocations'],'same native table/heap/partition/all allocation IDs and exact ordinal high-water change')
    h.check(b['hashes']==a['hashes'] and b['componentCounts']==a['componentCounts']==(0,0,0),'unchanged native unrelated metadata/ACL/roles/counters/stats and other rows')
    h.check(len(b['columns'])==1 and not b['defaults'] and all(x[1:]==('ABSENT','ABSENT') for x in b['rows']),'original target only exact old seed tuples and no DEFAULT')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',choices=tuple(c.name for c in CASES),default='bg_td_vc_req');p.add_argument('--verify-commit-reference',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated finite VARCHAR ADD reference-only selector required')
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);inventory_before=inventory(h);h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    c=next(x for x in CASES if x.name==a.case);lab=TypedLab(h);src,dst=lab.names;names=(c.name,GUARD);result=None;failure=None;made=False
    out=Path(tempfile.mkdtemp(prefix='f103-sql-typed-varchar-add-reference-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            lab.tx(node,lab.create_case(c,i==0),'COMMIT');lab.insert_case(node,c,i==0)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        initial=lab.state_columns(dst,names);source_state=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(src)==lab.counter(dst)==lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),'actual independent restored native declarations, complete data and allocator')
        t=lab.qname(c.name)
        h.check(lab.login(dst,f"SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND HAS_PERMS_BY_NAME(N'{t}','OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(N'{t}','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME(N'{t}','OBJECT','UPDATE')=1 THEN 1 ELSE 0 END;")=='1','ordinary fixture writer exact required ALTER, SELECT and UPDATE, not elevated')
        independent=parse_stages(lab.login(dst,stage_query(lab,c,'B')),('B',))['B']
        source=parse_stages(lab.login(src,stage_query(lab,c,'S')),('S',))['S']
        lock=lab.batch(f"SELECT 'B|LOCK|'+CONVERT(varchar(30),COUNT_BIG(*)) FROM {t} WITH(TABLOCKX,HOLDLOCK);")
        transaction=lock+stage_query(lab,c,'B')+lab.batch(expected_sql(c))+stage_query(lab,c,'A')
        observed=parse_stages(lab.tx(dst,transaction,'ROLLBACK'),('B','A'),locked=True)
        observed.update(parse_stages(lab.login(dst,stage_query(lab,c,'R')),('R',)))
        checks={**metadata_checks(c,source,observed['B'],observed['A']),**expected_row_checks(c,source,observed['B'],observed['A'])}
        exact=all(v is True for k,v in checks.items() if k!='expectedLiteralHex')
        result={'case':c.name,'qualificationPassed':False,'referenceComplete':False,'sourceObservation':source,'rollbackObservations':observed,'effects':checks,'exactReviewedExpectation':exact,'commitReference':None}
        h.check(independent==observed['B'],'independent pre-transaction facts match locked native writer observation')
        verify_common(lab,c,source,observed)
        h.check(lab.state_columns(dst,names)==initial and lab.state_columns(src,names)==source_state and lab.state_columns(backup,names)==restored,'original target restored and source/independent restore exact')
        print('FINITE VARCHAR ADD REFERENCE '+json.dumps({'case':c.name,**checks},sort_keys=True),flush=True)
        if a.verify_commit_reference and exact:
            trial=parse_stages(lab.tx(dst,transaction,'COMMIT'),('B','A'),locked=True)
            trial.update(parse_stages(lab.login(dst,stage_query(lab,c,'C')),('C',)))
            result['commitReference']={'observations':trial,'verified':False}
            h.check(trial['B']==observed['R'] and trial['A']==trial['C'],'actual committed ID, native DEFAULT definition and full bytes exactly re-observed independently')
            verify_common(lab,c,source,{'B':trial['B'],'A':trial['A'],'R':observed['R']})
            committed_checks={**metadata_checks(c,source,trial['B'],trial['A']),**expected_row_checks(c,source,trial['B'],trial['A'])}
            h.check(committed_checks==checks and lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.association_exact(dst,c) and lab.historical(dst,c,'-7\n-7\n9'),'actual committed declaration and exact native historical literal')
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
        receipt={'candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],'fixtureSha256':sha(Path(__file__)),'scope':'Independent reference-only finite VARCHAR ADD, no product or Web qualification','result':result,'checks':h.N,'failure':failure,'inventoryUnchanged':inventory(h)==inventory_before,'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'completedReference':failure is None and result is not None and result['referenceComplete']}
        (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert receipt['completedReference'] and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']
if __name__=='__main__':main()
