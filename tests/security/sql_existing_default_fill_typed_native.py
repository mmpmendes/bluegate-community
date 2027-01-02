#!/usr/bin/env python3
"""Independent actual SQL typed existing DEFAULT fill + NOT NULL qualification."""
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

SELECTOR='BLUEGATE_SQL_NATIVE_NULL_FILL_ONLY'
DRIVER='--native-existing-default-fill-lab'

@dataclass(frozen=True)
class Case:
    name:str
    typ:str
    literal:int
    single:bool=False
    acl:bool=False

CASES=(Case('bg_sql_fill_int_negative','int',-2147483648),Case('bg_sql_fill_int_zero','int',0,True),
       Case('bg_sql_fill_bigint_min','bigint',-9223372036854775808,acl=True),
       Case('bg_sql_fill_bigint_max','bigint',9223372036854775807),Case('bg_sql_fill_bigint_zero','bigint',0))

class FillLab(NullLab):
    def __init__(self,h):
        super().__init__(h);self.cases=CASES
    def case(self,name):
        return next(c for c in self.cases if c.name==name)
    def seed(self,node,c,source):
        name=self.qname(c.name)
        payload=f'payload {c.typ} '+('NOT NULL' if source else 'NULL')+f' CONSTRAINT df_{c.name} DEFAULT(({c.literal}))'
        fields=[payload] if c.single else ['id int NOT NULL',payload,f'keep int NULL CONSTRAINT ck_{c.name} CHECK(keep >= (0))']
        self.tx(node,self.batch(f'CREATE TABLE {name}('+','.join(fields)+');'),'COMMIT')
        if not c.single:self.tx(node,self.batch(f'CREATE NONCLUSTERED INDEX ix_{c.name} ON {name}(keep);'),'COMMIT')
        if c.single: vals='(7)' if source else '(NULL),(NULL),(-7),(0),(2147483647)'
        else:vals='(99,17,1)' if source else '(1,NULL,9),(1,NULL,9),(2,-7,NULL),(3,0,4),(4,7,4)'
        cols='payload' if c.single else 'id,payload,keep'
        self.tx(node,self.batch(f'INSERT INTO {name}({cols}) VALUES '+vals+';'),'COMMIT')
        if c.acl:self.admin(node,f"GRANT SELECT ON OBJECT::{name}(payload) TO dbcmp_acl_probe; DENY SELECT ON OBJECT::{name}(keep) TO dbcmp_acl_probe; GRANT UPDATE ON OBJECT::{name} TO dbcmp_writer;",False)
    def rows(self,node,name,filled=False):
        c=self.case(name);n=self.qname(name)
        cols=['payload'] if c.single else ['id','payload','keep']
        expr=f'ISNULL(payload,CONVERT({c.typ},{c.literal}))' if filled else 'payload'
        def token(col):
            col=expr if col=='payload' else col
            return f"CASE WHEN {col} IS NULL THEN 'N' ELSE 'V'+CONVERT(varchar(max),CONVERT(varbinary(max),{col}),2) END"
        sql="SELECT "+("+':'+".join("("+token(col)+")" for col in cols))+f" FROM {n};"
        rows=self.admin(node,sql).splitlines();pat=r'(?:N|V(?:[0-9a-fA-F]{2})*)'
        assert len(rows)<=10000 and all(re.fullmatch(':'.join([pat]*len(cols)),row) for row in rows)
        return tuple(sorted(rows))
    def all_rows(self,node,name):return self.rows(node,name)
    def num_null(self,node,c):
        return int(self.admin(node,f'SELECT COUNT(*) FROM {self.qname(c.name)} WHERE payload IS NULL;'))

def native_statistics_reference(lab,node,c):
    # Disposable fixture only. Observe the actual engine effect of UPDATE +
    # ALTER under the approved ordinary writer, then roll back; not a product
    # executor or evidence of any real database. No manual DROP or SET options.
    n=lab.qname(c.name);ordinal=1 if c.single else 2
    def query(stage):
        return lab.batch(f"""SELECT CONCAT('{stage}|',s.stats_id,'|',s.name,'|',CONVERT(int,s.auto_created),'|',CONVERT(int,s.user_created),'|',CONVERT(int,s.no_recompute),'|',CONVERT(int,s.has_filter),'|',c.stats_column_id,'|',c.column_id,'|',CASE WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=s.object_id AND i.index_id=s.stats_id) THEN 1 ELSE 0 END) FROM sys.stats s JOIN sys.stats_columns c ON c.object_id=s.object_id AND c.stats_id=s.stats_id WHERE s.object_id=OBJECT_ID(N'{n}') ORDER BY s.stats_id,c.stats_column_id;""")
    initial=lab.state_columns(node,(c.name,));before=lab.login(node,query('B')).splitlines()
    raw=lab.tx(node,query('B')+lab.batch(f'UPDATE {n} SET payload = DEFAULT WHERE payload IS NULL;')+query('U')+lab.batch(f'ALTER TABLE {n} ALTER COLUMN payload {c.typ} NOT NULL;')+query('A'),'ROLLBACK').splitlines()
    rows={k:tuple(x[2:] for x in raw if x.startswith(k+'|')) for k in ('B','U','A')}
    lab.h.check(tuple(x[2:] for x in before)==rows['B'],'native statistics reference captures initial stats exactly')
    def selected_auto(r):
        v=r.split('|');return v[2:4]==['1','0'] and v[5:]==['0','1',str(ordinal),'0']
    created=set(rows['U'])-set(rows['B']);deleted=set(rows['U'])-set(rows['A']);added=set(rows['A'])-set(rows['U'])
    lab.h.check(set(rows['B'])<=set(rows['U']) and all(selected_auto(r) for r in created),'UPDATE may create only automatic single selected-column statistics')
    print('STATISTICS REFERENCE',json.dumps({'before':len(rows['B']),'updated':len(rows['U']),'after':len(rows['A']),'created':[x.split('|')[2:] for x in sorted(created)],'deleted':[x.split('|')[2:] for x in sorted(deleted)],'added':[x.split('|')[2:] for x in sorted(added)]}),flush=True)
    lab.h.check(not added and all(selected_auto(r) for r in deleted) and not (set(rows['A'])-set(rows['B'])),'only engine automatic single selected-column statistics may disappear; user/index/other statistics unchanged')
    rollback=tuple(x[2:] for x in lab.login(node,query('B')).splitlines())
    exact_data=lab.state_columns(node,(c.name,))==initial
    rollback_new=set(rollback)-set(rows['B']);rollback_lost=set(rows['B'])-set(rollback)
    print('STATISTICS ROLLBACK REFERENCE',json.dumps({'exactDataCatalog':exact_data,'new':[x.split('|')[2:] for x in sorted(rollback_new)],'lost':[x.split('|')[2:] for x in sorted(rollback_lost)]}),flush=True)
    lab.h.check(exact_data and not rollback_lost and rollback_new<=created and all(selected_auto(r) for r in rollback_new),'native rollback preserves complete data, DDL, ACL and unrelated statistics; only observed automatic selected-column statistic may persist')


def main():
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--case',action='append');p.add_argument('--without-precreated-stats',action='store_true');p.add_argument('--reference-only',action='store_true');a=p.parse_args()
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Dedicated disposable existing DEFAULT fill selector required')
    cases=tuple(c for c in CASES if not a.case or c.name in a.case);assert cases and (not a.case or len(cases)==len(a.case))
    root=a.candidate.resolve();frozen=exact_candidate(root,a.src,'SqlServer')
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='f103-sql-null-fill-driver-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias']
    lab=FillLab(h);src,dst=lab.names;names=tuple(c.name for c in cases);results=[];made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
        for c in cases:lab.seed(src,c,True);lab.seed(dst,c,False)
        backup,db,_=lab.backup(dst);assert db=='dbcmp' and backup not in (src,dst)
        source=lab.state_columns(src,names);restored=lab.state_columns(backup,names)
        h.check(lab.marker(dst)==lab.marker(backup) and lab.marker(src)!=lab.marker(dst) and all(lab.catalog(dst,n)==lab.catalog(backup,n) and lab.all_rows(dst,n)==lab.all_rows(backup,n) for n in names),
            'actual independent restored target exact declarations and complete historical tuple values')
        with ExitStack() as stack:
            sp,tp,rp=(stack.enter_context(h.relay_endpoint('SqlServer',node,h.NETS[0])) for node in (src,dst,backup));assert len({sp,tp,rp})==3
            for c in cases:
                n0=h.N;initial=lab.state_columns(dst,names);old=lab.all_rows(dst,c.name);desired=lab.rows(dst,c.name,True);missing=sum(row.split(':')[0 if c.single else 1]=='N' for row in old) if a.without_precreated_stats else lab.num_null(dst,c)
                unselected=lab.unrelated(dst,c.name,names);physical=lab.physical(dst,c.name);components=lab.components(dst,c.name)
                h.check(missing==2 and len(old)==len(desired) and len(set(old))<len(old),c.name+' historical exact duplicate NULL tuple count and independently computed expected native typed values')
                if a.reference_only or not a.without_precreated_stats:
                    native_statistics_reference(lab,dst,c)
                if a.reference_only:
                    results.append({'case':c.name,'referenceOnly':True,'harnessChecks':h.N-n0});continue
                params={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),
                    'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'owner':h.connection('SqlServer',tp,'dbcmp_owner',lab.owner_password),
                    'table':c.name,'sourceMarker':lab.markers[0],'targetMarker':lab.markers[1],'expectedNulls':missing}
                result=subprocess.run([str(h.DOTNET),str(frozen[1]),DRIVER],input=json.dumps(params)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=result.stdout+'\n'+result.stderr
                for secret in (h.READ,h.WRITE,h.PASSWORD,lab.owner_password,lab.nonce,*lab.markers):safe=safe.replace(secret,'[redacted]')
                log=out/(c.name+'-driver.log');log.write_text(safe);print(safe,flush=True)
                count=sum(x.startswith('PASS ') for x in safe.splitlines())
                if result.returncode or count!=7:
                    h.check(lab.state_columns(dst,names)==initial,c.name+' failed closed trial preserves complete native target state and rows')
                    raise AssertionError(c.name+' actual closed typed fill qualification failed')
                h.check(count==7,c.name+' exact driver effect confirmation, rollback, commit and recompare')
                h.check(lab.catalog(dst,c.name)==lab.catalog(src,c.name) and lab.all_rows(dst,c.name)==desired and lab.num_null(dst,c)==0,
                    c.name+' only the confirmed historical NULL values filled; exact other complete tuple values and target NOT NULL declaration')
                h.check(lab.physical(dst,c.name)==physical and lab.components(dst,c.name)==components,c.name+' original native table/index/constraint/allocation identities and exact DEFAULT/CHECK preserved')
                h.check(lab.unrelated(dst,c.name,names)==unselected and lab.snapshot_exact(dst)[0][1:3]==initial[0][0][1:3] and lab.marker(dst)==initial[0][1],
                    c.name+' unrelated data, metadata, ACL/roles and marker unchanged')
                h.check(lab.state_columns(src,names)==source and lab.state_columns(backup,names)==restored,c.name+' source and actual independent restored target unchanged')
                results.append({'case':c.name,'affectedNulls':missing,'driverPassLines':count,'harnessChecks':h.N-n0,'driverLogSha256':sha(log)})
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
                'sourceAndBuildUnchanged':exact_candidate(root,a.src,'SqlServer')==frozen,'scope':'Closed confirmed historical NULL fill from existing native named DEFAULT, not direct change or Web admission'}
            (out/'receipt.json').write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt:',receipt,flush=True)
    assert len(results)==len(cases) and receipt['inventoryUnchanged'] and receipt['sourceAndBuildUnchanged']

if __name__=='__main__':main()
