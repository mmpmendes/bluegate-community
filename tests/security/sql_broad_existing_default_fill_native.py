#!/usr/bin/env python3
"""Independent broad SQL existing typed DEFAULT fill + NOT NULL qualification."""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
from sql_direct_nullability_typed_native import NullLab
from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import exact_candidate, sha

SELECTOR='BLUEGATE_SQL_TYPED_NULL_FILL_ONLY'
DRIVER='--typed-existing-default-fill-lab'

COLLATION='Latin1_General_100_CI_AS_SC'
GUARD='bg_tf_counter_guard'
@dataclass(frozen=True)
class Case:
    name:str
    typ:str
    literal:str
    explicit:str
    collation:str|None=None
    acl:bool=False
    reject:str|None=None

CASES=(
 Case('bg_tf_bit','bit','1','0'),
 Case('bg_tf_guid','uniqueidentifier',"'ffffffff-ffff-ffff-ffff-ffffffffffff'","'00000000-0000-0000-0000-000000000000'"),
 Case('bg_tf_nv','nvarchar(8)',"N'Å漢𝄞 '","N'other'",COLLATION,True),
 Case('bg_tf_bin','varbinary(8)','0x00AF','0xFF00'),
 Case('bg_tf_dec','decimal(38,4)','-9999999999999999999999999999999999.9999','1.2500'),
 Case('bg_tf_time','time(7)',"'23:59:59.9999999'","'00:00:00.0000000'"),
 Case('bg_tf_date','date',"'20240229'","'20000101'"),
 Case('bg_tf_dt','datetime2(3)',"'2024-02-29T12:30:41.123'","'2000-01-02T00:00:00.000'"),
 Case('bg_tf_dto','datetimeoffset(6)',"'2024-02-29T12:30:41.123456+05:30'","'2024-02-29T07:00:41.123456+00:00'"),
 Case('bg_tf_tiny','tinyint','255','0'),Case('bg_tf_small','smallint','-32768','13'),
 Case('bg_tf_missing','bit','1','0',reject='missing'),
 Case('bg_tf_expr','bit','ABS(-1)','0',reject='expression'),
 Case('bg_tf_no_null','bit','1','0',reject='no_null'),
 Case('bg_tf_changed','bit','1','0',reject='changed'),
)

UTF8='Latin1_General_100_CI_AS_SC_UTF8'
# This exact separately selected cohort is not covered by the original broad
# Web gate. Fixed-width DEFAULTs must already fill their declared width;
# historical explicit short values may have actual native padding.
REMAINING_CASES=(
 Case('bg_tf_vc','varchar(8)',"'ASCII '","N'é '",COLLATION),
 Case('bg_tf_vc_utf8','varchar(8)',"'ASCII '","N'é '",UTF8),
 Case('bg_tf_char','char(4)',"'A''B '","N'é'",COLLATION),
 Case('bg_tf_char_utf8','char(4)',"'A''B '","N'é'",UTF8),
 Case('bg_tf_nchar','nchar(6)',"N'Å漢𝄞  '","N'X'",COLLATION),
 Case('bg_tf_fixedbin','binary(4)','0x00AF00FF','0xAB'),
 Case('bg_tf_numeric','numeric(12,3)','-123.450','1.250'),
 Case('bg_tf_pad_char','char(4)',"'A'","'ABCD'",COLLATION,reject='padding'),
 Case('bg_tf_pad_nchar','nchar(6)',"N'X'","N'other '",COLLATION,reject='padding'),
 Case('bg_tf_pad_bin','binary(4)','0xAB','0xFF000011',reject='padding'),
 Case('bg_tf_round_num','numeric(6,2)','1.234','2.50',reject='rounding'),
 Case('bg_tf_nonascii','varchar(8)',"'é'","N'other'",COLLATION,reject='encoding'),
)
ALL_CASES=CASES+REMAINING_CASES

def expected_text_or_binary(c,expression):
    if c.collation:
        national=c.typ.startswith('n');fixed=c.typ.startswith(('char(', 'nchar('))
        value=expression.removeprefix('N')[1:-1].replace("''","'")
        codec='utf-16-le' if national else 'utf-8' if c.collation==UTF8 else 'cp1252'
        result=value.encode(codec)
        width=int(c.typ.split('(')[1][:-1])*(2 if national else 1)
        if fixed:result+=(' '.encode(codec))*((width-len(result))//(2 if national else 1))
        assert len(result)<=width
        return result.hex().upper()
    if c.typ.startswith(('binary(', 'varbinary(')):
        raw=bytes.fromhex(expression[2:]);width=int(c.typ.split('(')[1][:-1])
        if c.typ.startswith('binary('):raw=raw.ljust(width,b'\0')
        return raw.hex().upper()
    return None

def exact_stats_effect(before,after,selected):
    # All unrelated rows/identities/flags remain exact. For the selected
    # table only, the existing reviewed UPDATE/ALTER witness may create one
    # single-column native automatic statistic. Actual rollback identity is
    # enforced by the native driver in its separate witnessed transaction.
    old=tuple(x for x in before if x[0]==selected);new=tuple(x for x in after if x[0]==selected)
    if tuple(x for x in before if x[0]!=selected)!=tuple(x for x in after if x[0]!=selected):return False
    if old==new:return True
    if old or len(new)!=1:return False
    row=new[0]
    return len(row)==13 and int(row[1])>0 and int(row[2])>0 and bool(row[3]) and row[4:]==('1','0','0','0','0','1','2','payload','1')

class FillLab(NullLab):
    def __init__(self,h):
        super().__init__(h);self.cases=CASES
    def case(self,name):
        return next(c for c in self.cases if c.name==name)
    def qname(self,name):
        assert name in {c.name for c in ALL_CASES}|{GUARD}
        return 'dbo.'+name
    def initialize(self,node,source):
        super().initialize(node,source)
        self.tx(node,self.batch(f'CREATE TABLE dbo.{GUARD}(id bigint IDENTITY(10,2) NOT NULL); INSERT dbo.{GUARD} DEFAULT VALUES; INSERT dbo.{GUARD} DEFAULT VALUES;'),'COMMIT')
    def counter(self,node):
        return self.admin(node,f"SELECT CONVERT(varchar(100),last_value) FROM sys.identity_columns WHERE object_id=OBJECT_ID(N'dbo.{GUARD}');")
    def seed(self,node,c,source):
        assert c in ALL_CASES
        name=self.qname(c.name)
        payload=f'payload {c.typ}'+(f' COLLATE {c.collation}' if c.collation else '')+(' NOT NULL' if source else ' NULL')
        if c.reject!='missing':
            expr='0' if c.reject=='changed' and not source else c.literal
            payload+=f' CONSTRAINT df_{c.name} DEFAULT({expr})'
        fields=['id bigint NOT NULL',payload,f'keep int NULL CONSTRAINT ck_{c.name} CHECK(keep >= (0))']
        self.tx(node,self.batch(f'CREATE TABLE {name}('+','.join(fields)+');'),'COMMIT')
        # No selected key/index; unaffected CHECK remains exact.
        if source: vals=f'(99,{c.explicit},1)'
        elif c.reject=='no_null':vals=f'(1,{c.explicit},9),(1,{c.explicit},9),(2,{c.literal},NULL)'
        else:vals=f'(1,NULL,9),(1,NULL,9),(2,{c.explicit},NULL),(3,{c.explicit},4),(4,{c.explicit},4)'
        self.tx(node,self.batch(f'INSERT INTO {name}(id,payload,keep) VALUES '+vals+';'),'COMMIT')
        if c.acl:self.admin(node,f"GRANT SELECT ON OBJECT::{name}(payload) TO dbcmp_acl_probe; DENY SELECT ON OBJECT::{name}(keep) TO dbcmp_acl_probe; GRANT UPDATE ON OBJECT::{name} TO dbcmp_writer;",False)
    def rows(self,node,name,filled=False):
        if name==GUARD:return tuple(self.admin(node,f'SELECT id FROM dbo.{GUARD} ORDER BY id;').splitlines())
        c=self.case(name);n=self.qname(name);cols=['id','payload','keep']
        if filled:
            literal='V'+self.native_hex(node,c,c.literal)
            return tuple(sorted(':'.join((row.split(':')[0],literal,row.split(':')[2])) if row.split(':')[1]=='N' else row for row in self.rows(node,name)))
        expr='payload'
        def token(col):
            col=expr if col=='payload' else col
            return f"CASE WHEN {col} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),{col}),2) END"
        sql="SELECT "+("+':'+".join("("+token(col)+")" for col in cols))+f" FROM {n};"
        rows=self.admin(node,sql).splitlines();pat=r'(?:N|V(?:[0-9a-fA-F]{2})*)'
        assert len(rows)<=10000 and all(re.fullmatch(':'.join([pat]*len(cols)),row) for row in rows)
        return tuple(sorted(rows))
    def all_rows(self,node,name):return self.rows(node,name)
    def catalog(self,node,name):
        return super().catalog(node,name)+'\n'+self.admin(node,f"""SELECT d.name,d.parent_column_id,d.is_system_named,d.definition FROM sys.default_constraints d
WHERE d.parent_object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY d.name;
SELECT column_id,collation_name,CONVERT(int,COLLATIONPROPERTY(collation_name,'CodePage')) FROM sys.columns
WHERE object_id=OBJECT_ID(N'{self.qname(name)}') ORDER BY column_id;""")
    def native_hex(self,node,c,expr):
        assert expr in (c.literal,c.explicit)
        typed=f'CONVERT({c.typ},{expr}'+(f' COLLATE {c.collation}' if c.collation else '')+')'
        actual=self.admin(node,f'SELECT CONVERT(varchar(max),CONVERT(varbinary(max),{typed}),2);')
        expected=expected_text_or_binary(c,expr)
        if expected is not None:assert actual==expected
        return actual
    def validate_history(self,node,c,rows):
        # The independent native cast agrees with the exact native storage
        # bytes of each historical non-NULL cell, including padding/UTF8.
        value='V'+self.native_hex(node,c,c.explicit)
        return all(row.split(':')[1] in ('N',value) for row in rows) and sum(row.split(':')[1]==value for row in rows)==3
    def components(self,node,name):
        n=self.qname(name)
        return super().components(node,name)+'\n'+self.admin(node,f"""SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,d.is_system_named,c.default_object_id,c.collation_name,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage'))
FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
WHERE d.parent_object_id=OBJECT_ID(N'{n}') ORDER BY d.object_id;
SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=OBJECT_ID(N'{n}')
AND ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR(u.type=2 AND u.container_id=p.partition_id))) ORDER BY u.allocation_unit_id;""")
    def state_columns(self,node,names):
        base=super().state_columns(node,names)
        return (*base,tuple((n,self.components(node,n)) for n in names)) if self.cases is REMAINING_CASES else base
    def statistics_inventory(self,node):
        result=self.admin(node,"""SELECT t.name+'|'+CONVERT(varchar(20),t.object_id)+'|'+CONVERT(varchar(20),st.stats_id)+'|'+st.name+'|'+CONVERT(varchar(1),st.auto_created)+'|'+CONVERT(varchar(1),st.user_created)+'|'+CONVERT(varchar(1),st.no_recompute)+'|'+CONVERT(varchar(1),st.has_filter)+'|'+CONVERT(varchar(1),CASE WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=st.object_id AND i.index_id=st.stats_id) THEN 1 ELSE 0 END)+'|'+COALESCE(CONVERT(varchar(20),sc.stats_column_id),'N')+'|'+COALESCE(CONVERT(varchar(20),sc.column_id),'N')+'|'+COALESCE(c.name,'N')+'|'+CONVERT(varchar(20),t.schema_id)
FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id LEFT JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id
WHERE t.is_ms_shipped=0 ORDER BY t.object_id,st.stats_id,sc.stats_column_id;""")
        rows=tuple(tuple(line.split('|')) for line in result.splitlines())
        assert all(len(row)==13 for row in rows)
        return rows
    def num_null(self,node,c):
        return sum(row.split(':')[1]=='N' for row in self.rows(node,c.name))  # exact tuple count, no optimizer stats predicate
    def future(self,node,c):
        n=self.qname(c.name);before=self.all_rows(node,c.name)
        output='CONVERT(varchar(max),CONVERT(varbinary(max),inserted.payload),2)'
        for mode,expr in (('omitted',c.literal),('default',c.literal),('explicit',c.explicit)):
            statement=f'INSERT {n}(id,keep) OUTPUT {output} VALUES (111,3);' if mode=='omitted' else f'INSERT {n}(id,payload,keep) OUTPUT {output} VALUES (111,{"DEFAULT" if mode=="default" else expr},3);'
            actual=self.tx(node,self.batch(statement),'ROLLBACK')
            self.h.check(actual==self.native_hex(node,c,expr) and self.all_rows(node,c.name)==before,c.name+' future '+mode+' exact typed value with historical tuples unchanged')
        self.reject(node,self.batch(f'INSERT {n}(id,payload,keep) VALUES (111,NULL,3);'),OWNER,'515')
        self.h.check(self.all_rows(node,c.name)==before,c.name+' native NOT NULL enforcement, historical rows exact')

def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--scope',choices=('broad','remaining'),default='broad');p.add_argument('--batch-snapshots',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable existing DEFAULT fill selector required')
    cases=tuple(c for c in (REMAINING_CASES if a.scope=="remaining" else CASES) if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-broad-null-fill-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FillLab(h);lab.cases=REMAINING_CASES if a.scope=="remaining" else CASES;src,dst=lab.names;names=tuple(c.name for c in cases)+(GUARD,);results=[];made=False;batcher=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        h.check(lab.counter(src)==lab.counter(dst)=='12','unrelated live identity counter')
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        if a.batch_snapshots:
            from native_snapshot_batch import SnapshotBatcher
            batcher=SnapshotBatcher(lab);lab.state_columns=batcher
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        source_stats=lab.statistics_inventory(src);restored_stats=lab.statistics_inventory(backup)
        if a.scope=="remaining":h.check(all(row[0] not in names for inv in (source_stats,restored_stats,lab.statistics_inventory(dst)) for row in inv),'initial selected fixture stats-free; observe complete native inventory')
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and lab.counter(backup)=='12' and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
            'actual independent restored target exact declarations and complete historical tuple values')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n0=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);desired=lab.rows(dst,c.name,True) if not c.reject else old;missing=lab.num_null(dst,c)
                unselected=lab.unrelated(dst,c.name,names);physical=lab.physical(dst,c.name);components=lab.components(dst,c.name);stats_before=lab.statistics_inventory(dst)
                if a.scope=="remaining" and not c.reject:h.check(lab.validate_history(dst,c,old),"independent exact native storage bytes including historical fixed padding/codepage")
                h.check(missing==(0 if c.reject=='no_null' else 2) and len(old)==len(desired) and len(set(old))<len(old),c.name+' historical exact duplicate NULL tuple count and independently computed expected native typed values')
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                    'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'owner':h.connection('SqlServer',tp,'dbcmp_owner',lab.owner_password),
                    'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectedNulls':missing,'expectRejected':bool(c.reject)}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.owner_password,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                expected=3 if c.reject else 7
                if result.returncode or count!=expected:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' failed closed trial preserves complete target state and rows')
                    raise AssertionError(c.name+' actual closed broad typed fill failed')
                h.check(count==expected,c.name+' exact driver effect confirmation/rollback/commit or rejection')
                if c.reject:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' negative fill scope refused without native mutation')
                else:
                    h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==desired and lab.num_null(dst,c)==0,
                        c.name+' exactly historical NULLs filled, complete nonnull tuples and native declared type/DEFAULT unchanged')
                    h.check(lab.physical(dst,c.name)==physical and lab.components(dst,c.name)==components,c.name+' original table/default/check/allocation identities preserved')
                    committed=lab.state_columns(dst,names);lab.future(dst,c)
                    h.check(lab.state_columns(dst,names)==committed and lab.components(dst,c.name)==components,"future probes retain exact committed graph, rows and DEFAULT association")
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1] and lab.counter(dst)=='12',
                    c.name+' unrelated metadata/data/ACL/role/marker/allocator unchanged')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored and lab.counter(src)==lab.counter(backup)=='12',c.name+' source and actual independent restored target unchanged')
                if a.scope=='remaining':
                    stats_after=lab.statistics_inventory(dst)
                    actual_components=dict(lab.state_columns(dst,names)[2])
                    h.check(all(actual_components[n]==v for n,v in initial[2] if n!=c.name),"all independently observed unrelated native DEFAULT/allocation identities exact")
                    h.check((stats_after==stats_before if c.reject else exact_stats_effect(stats_before,stats_after,c.name)) and lab.statistics_inventory(src)==source_stats and lab.statistics_inventory(backup)==restored_stats,'only exact selected native auto-stat scope allowed; complete unrelated/source/restore statistic identities exact')
                results.append({'case':c.name,'affectedNulls':missing,'expectedRejected':bool(c.reject),'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
    finally:
        try:
            for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
                h.cmd(['docker','network','rm',h.NETS[0]])
            h.check(inventory(h)==before,'exact owned Docker inventory restored')
        finally:
            receipt={'engine':'SqlServer','candidateCommit':frozen[0],'src':a.src,'driverSha256':frozen[2],'providerSha256':frozen[3],
                'fixtureSha256':sha(Path(__file__)),'results':results,'harnessChecks':h.N,'inventoryUnchanged':inventory(h)==before,
                'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed broad confirmed historical NULL fill from existing native named typed DEFAULT, not direct change or Web admission'}
            receipt['cohort']=a.scope
            if batcher is not None:receipt['snapshotBatching']=batcher.receipt()
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
