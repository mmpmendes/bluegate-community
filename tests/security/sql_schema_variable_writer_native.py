#!/usr/bin/env python3
"""Independent native driver qualification of variable ordinary SQL schema writer.
Not a normal Web Apply witness or gate admission. Only disposable labelled labs.
"""
import argparse
from contextlib import ExitStack
from datetime import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from schema_composition_variable_native import CASES, EXISTING_CASES, OWNER, TABLES, Lab, graph, inventory

SELECTOR='BLUEGATE_SQL_ORDINARY_SCHEMA_NATIVE_ONLY'

def existing_parent_statement(schema):
    assert schema in {x[0] for x in EXISTING_CASES}
    return f"""SELECT s.schema_id,s.principal_id,t.object_id,t.name,CONVERT(varchar(33),t.create_date,126),CONVERT(varchar(33),t.modify_date,126) FROM sys.schemas s JOIN sys.tables t ON t.schema_id=s.schema_id WHERE s.name=N'{schema}' AND t.name=N'parent';
SELECT c.column_id,c.name,c.system_type_id,c.user_type_id,c.is_nullable,c.max_length,c.precision,c.scale FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'{schema}.parent') ORDER BY c.column_id;
SELECT i.name,i.index_id,i.is_unique,i.is_primary_key,i.is_unique_constraint,p.partition_id,p.hobt_id FROM sys.indexes i JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id WHERE i.object_id=OBJECT_ID(N'{schema}.parent') ORDER BY i.index_id,p.partition_number;
SELECT object_id,name,type,unique_index_id FROM sys.key_constraints WHERE parent_object_id=OBJECT_ID(N'{schema}.parent') ORDER BY name;
SELECT major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions WHERE class=1 AND major_id=OBJECT_ID(N'{schema}.parent') ORDER BY minor_id,grantee_principal_id,type;
SELECT id,code FROM {schema}.parent ORDER BY id;"""

def existing_parent_raw(lab,node,schema,db='dbcmp'):
    return lab.admin(node,existing_parent_statement(schema),db=db)


def parent_parts(raw):
    first,*rest=raw.splitlines();fields=first.split()
    assert len(fields)==6 and fields[3]=='parent'
    return fields[:-1],datetime.fromisoformat(fields[-1]),rest


def parent_only_fk_date_advanced(before,after):
    """Only the known native sys.tables.modify_date may advance."""
    try:
        a,b=parent_parts(before),parent_parts(after)
        return (a[0],a[2])==(b[0],b[2]) and b[1]>a[1]
    except (AssertionError,ValueError,TypeError):
        return False


def parent_fk_commit_matches(lab,node,schema,before):
    assert schema in {x[0] for x in EXISTING_CASES}
    # Do not admit the date exception for an absent, disabled or untrusted FK.
    fk=lab.admin(node,f"SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'{schema}.child') AND referenced_object_id=OBJECT_ID(N'{schema}.parent') AND name=N'fk_child_prev' AND is_disabled=0 AND is_not_trusted=0) THEN 1 ELSE 0 END;")
    return fk=='1' and parent_only_fk_date_advanced(before,existing_parent_raw(lab,node,schema))


def native_parent_fk_reference(lab,case,out):
    schema=case[0];dst=lab.names[1];h=lab.h
    assert case in EXISTING_CASES and not lab.pg
    baseline=lab.snapshot(dst,[(schema,1,True)]);raw=existing_parent_raw(lab,dst,schema)
    query=existing_parent_statement(schema)
    def observe(label):return f"SELECT N'BG_PARENT_{label}';\n{query}\nGO\n"
    # One authenticated owner session. Observe after creating child, then after
    # only the inbound FK; no product hooks or permanent native mutations.
    script=(observe('BASELINE')+f'CREATE TABLE {schema}.child (id int NOT NULL, code int NOT NULL, prev_id int NULL);\nGO\n'+
            observe('AFTER_CHILD')+"WAITFOR DELAY '00:00:00.100';\nGO\n"+
            f'ALTER TABLE {schema}.child WITH CHECK ADD CONSTRAINT fk_child_prev FOREIGN KEY (prev_id) REFERENCES {schema}.parent (id) ON DELETE NO ACTION ON UPDATE NO ACTION;\nGO\n'+
            observe('AFTER_FK')+
            f"SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'{schema}.child') AND referenced_object_id=OBJECT_ID(N'{schema}.parent') AND name=N'fk_child_prev' AND is_disabled=0 AND is_not_trusted=0) THEN 1 ELSE 0 END;\nGO\n"+
            "SELECT N'BG_PARENT_END';\nGO\n")
    observed=lab.tx(dst,script,'ROLLBACK')
    markers=re.split(r'(?m)^\s*BG_PARENT_(BASELINE|AFTER_CHILD|AFTER_FK|END)\s*$',observed)
    assert len(markers)==9 and markers[1::2]==['BASELINE','AFTER_CHILD','AFTER_FK','END']
    a,b,c=(markers[i].strip() for i in (2,4,6));fk=c.splitlines()[-1].strip();assert fk=='1'
    c='\n'.join(c.splitlines()[:-1]).strip()
    assert a and b and c and all(len(x.splitlines()[0].split())==6 for x in (a,b,c))
    def parts(raw):
        first,*rest=raw.splitlines();*identity,modified=first.split()
        return identity,modified,rest
    identities=[parts(x) for x in (a,b,c)]
    # Record any deviation literally; never reinterpret physical identity,
    # columns, indexes, constraints, explicit ACL or existing rows as benign.
    h.check(a==raw,'native FK reference initial owner and independent admin physical parent observations identical')
    h.check(b==a and parent_only_fk_date_advanced(b,c),'native FK reference only trusted inbound FK advances parent modify_date; creation alone leaves all parent metadata unchanged')
    h.check(lab.snapshot(dst,[(schema,1,True)])==baseline and existing_parent_raw(lab,dst,schema)==raw,'native FK reference complete rollback restores exact original catalogue and rows')
    reference={'schema':schema,'foreignKeyTrusted':True,'parentBefore':a,'parentAfterChild':b,'parentAfterForeignKey':c,
               'modifyDateBeforeChild':identities[0][1],'modifyDateBeforeForeignKey':identities[1][1],'modifyDateAfterForeignKey':identities[2][1],
               'parentNonModifyDateMetadataEqual':all((x[0],x[2])==(identities[0][0],identities[0][2]) for x in identities),
               'rollbackExact':True}
    f=out/(schema+'-native-parent-fk-reference.json');f.write_text(json.dumps(reference,indent=2)+'\n');print('Native FK reference:',json.dumps({k:v for k,v in reference.items() if not k.startswith('parent') or k=='parentNonModifyDateMetadataEqual'}),flush=True);print('Native FK reference SHA256:',sha(f),flush=True)
    return sha(f)



def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()


def verify_candidate(path,expected):
    def git(*args):return subprocess.check_output(['git','-C',str(path),*args],text=True).strip()
    assert re.fullmatch('[0-9a-f]{40}',expected) and git('rev-parse','HEAD:src')==expected
    assert not git('status','--porcelain','--','src','tests/DbCompare.SqlServer.Tests')
    provider=path/'src/DbCompare.SqlServer/bin/Release/net10.0/DbCompare.SqlServer.dll'
    dll=path/'tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll'
    assert provider.is_file() and dll.is_file()
    # Verify copy used by the driver is exactly the separately built provider.
    copied=dll.parent/provider.name
    assert copied.is_file() and sha(copied)==sha(provider)
    return git('rev-parse','HEAD'),provider,dll,sha(provider),sha(dll)


def main():
    active={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or active!={SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1':raise SystemExit('Explicit dedicated disposable writer selector required')
    p=argparse.ArgumentParser();p.add_argument('--candidate',type=Path,required=True);p.add_argument('--src',required=True);p.add_argument('--schema',choices=[x[0] for x in (*CASES,*EXISTING_CASES)]);p.add_argument('--native-parent-fk-reference',action='store_true',help='Observe native inbound FK effect inside a rollback on existing parent.');p.add_argument('--restore-bound',action='store_true',help='Qualify opaque provider wrapper on one new schema using independent restored dbcmp.');a=p.parse_args();root=a.candidate.resolve()
    if a.restore_bound and a.schema not in ('bg_compose_n3','bg_compose_c4'):p.error('--restore-bound requires one new schema: bg_compose_n3 or bg_compose_c4')
    if a.native_parent_fk_reference and a.schema not in {x[0] for x in EXISTING_CASES}:p.error('--native-parent-fk-reference requires one existing schema')
    head,provider,dll,provider_hash,dll_hash=verify_candidate(root,a.src)
    assert shutil.disk_usage(root).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
    import run as h
    h.cmd(['docker','image','inspect',h.SQL_IMAGE]);before_inventory=inventory(h)
    out=Path(tempfile.mkdtemp(prefix='schema-variable-writer-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    lab=Lab(h,'SqlServer');src,dst=lab.names;existing=a.schema in {x[0] for x in EXISTING_CASES};cases=tuple(x for x in (EXISTING_CASES if existing else CASES) if a.schema is None or x[0]==a.schema)
    restore_bound=existing or a.restore_bound
    results=[];made=False;failure=None;native_parent_reference=None
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for i,node in enumerate(lab.names):
            actual,_=h.launch('SqlServer',('src','dst')[i]);assert actual==node;lab.initialize(node,i==0)
            # Fresh identities only; grant catalogue visibility and read access
            # before taking any observations; no runtime privilege adjustment.
            lab.admin(node,'GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;',False,'master')
            lab.admin(node,'GRANT SELECT,VIEW DEFINITION TO dbcmp_writer;',False)
        partial=[]
        if existing:
            assert len(cases)==1;s=cases[0][0];partial=[(s,1,True)]
            lab.tx(dst,f'CREATE SCHEMA {s} AUTHORIZATION {OWNER};\nGO\nCREATE TABLE {s}.parent (id int NOT NULL, code int NOT NULL);\nALTER TABLE {s}.parent ADD CONSTRAINT pk_parent PRIMARY KEY NONCLUSTERED (id);\nALTER TABLE {s}.parent ADD CONSTRAINT uq_parent UNIQUE NONCLUSTERED (code);\nGO\nINSERT {s}.parent VALUES(3,30),(4,40);\nGO\n','COMMIT')
        if existing:native_parent_reference=native_parent_fk_reference(lab,cases[0],out)
        backup,backup_db,backup_before=lab.backup_sql_cluster(dst) if restore_bound else lab.backup(dst)
        if existing:
            h.check(lab.logical(dst,s)==lab.logical(backup,s,backup_db) and lab.rows(dst,partial[0])==lab.rows(backup,partial[0],backup_db),'actual restored existing parent schema and rows equal before review')
            backup_before=lab.snapshot(backup,partial,db=backup_db)
        for case in cases:
            schema,n,chain=case;lab.tx(src,graph('SqlServer',case),'COMMIT')
            for i,t in enumerate(TABLES[:n]):
                values='(1,10),(2,20)' if chain and i==0 else '(1,10,1),(2,20,NULL)' if chain else '(1),(2)'
                lab.login(src,f'INSERT INTO {schema}.{t} VALUES {values};\nGO\n')
        source_before=lab.snapshot(src,cases);created=list(partial)
        with ExitStack() as stack:
            sp=stack.enter_context(h.relay_endpoint('SqlServer',src,h.NETS[0]));tp=stack.enter_context(h.relay_endpoint('SqlServer',dst,h.NETS[0]))
            rp=stack.enter_context(h.relay_endpoint('SqlServer',backup,h.NETS[0])) if restore_bound else tp
            assert sp!=tp and (not restore_bound or rp not in (sp,tp) and backup_db=='dbcmp')
            for case in cases:
                schema,n,chain=case;target_before=lab.snapshot(dst,created)
                if existing:parent_before=existing_parent_raw(lab,dst,schema);existing_rows=lab.rows(dst,partial[0]);assert existing_rows[0]
                else:assert not lab.raw(dst,schema).strip()
                payload={'source':h.connection('SqlServer',sp,'dbcmp_reader',h.READ),'target':h.connection('SqlServer',tp,'dbcmp_reader',h.READ),'writer':h.connection('SqlServer',tp,OWNER,h.WRITE),'schema':schema,'owner':OWNER,'commit':True}
                if restore_bound:payload.update(existingNamespace=existing,restored=h.connection('SqlServer',rp,'dbcmp_reader',h.READ))
                result=subprocess.run([str(h.DOTNET),str(dll),'--ordinary-schema-composition-native-lab'],input=json.dumps(payload)+'\n',cwd=root,text=True,capture_output=True,timeout=240)
                safe=(result.stdout+'\n'+result.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]');log=out/(schema+'.log');log.write_text(safe);print(safe,flush=True)
                checks=sum(x.startswith('PASS ') for x in safe.splitlines())
                assert result.returncode==0 and checks==(10 if restore_bound else 7) and 'Native ordinary SQL schema rollback terminal: rolled_back ordinary_schema_rollback_verified' in safe and 'Native ordinary SQL schema commit terminal: committed ordinary_schema_commit_verified' in safe,'native typed rollback/commit driver not fully qualified'
                created=[case] if existing else created+[case];after=lab.snapshot(dst,created);idx=lab.scopes.index(schema)
                h.check(lab.logical(src,schema)==lab.logical(dst,schema),schema+' independent native normalized graph equals source')
                h.check(lab.rows(dst,case)==(existing_rows+('',)*(n-1) if existing else ('',)*n),schema+' new tables empty; existing target rows preserved, no source data copied')
                if existing:h.check(native_parent_reference is not None and parent_fk_commit_matches(lab,dst,schema,parent_before),schema+' trusted selected FK only advances parent modify_date; exact parent identity, columns, keys, ACL and rows intact')
                h.check(after[0][:idx]+after[0][idx+1:]==target_before[0][:idx]+target_before[0][idx+1:] and after[1:3]==target_before[1:3] and (existing or after[3][:-1]==target_before[3]),schema+' unrelated raw objects/ACL/roles/rows unchanged')
                h.check(lab.snapshot(src,cases)==source_before,schema+' source exact native snapshot preserved')
                h.check(lab.snapshot(backup,partial,db=backup_db)==backup_before,schema+' actual restored backup raw snapshot preserved')
                results.append({'schema':schema,'driverChecks':checks,'independentChecks':6 if existing else 5,'driverLogSha256':sha(log),'state':'passed'})
    except Exception as e:
        failure=str(e).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]')[:500] or type(e).__name__;print('Native driver qualification failed:',failure,flush=True)
    finally:
        for node in (*lab.names,lab.restore_name):h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
    immutable=verify_candidate(root,a.src)==(head,provider,dll,provider_hash,dll_hash);unchanged=inventory(h)==before_inventory
    receipt={'candidateCommit':head,'src':a.src,'restoreBound':restore_bound,'nativeParentFkReferenceSha256':native_parent_reference,'providerSha256':provider_hash,'driverSha256':dll_hash,'inventoryUnchanged':unchanged,'sourceAndBuildUnchanged':immutable,'results':results,'failure':failure,'scope':'Native typed SQL ordinary schema writer, not normal Web Apply; independent restored target backup oracle.'}
    f=out/'receipt.json';f.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256:',sha(f),flush=True)
    assert unchanged and immutable and failure is None and len(results)==len(cases)

if __name__=='__main__':main()
