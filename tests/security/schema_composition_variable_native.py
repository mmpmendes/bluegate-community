#!/usr/bin/env python3
"""Native reference for variable ordinary schema graphs, not product admission.
Fresh labelled, pinned local containers only; no external DB/credentials.
"""
import argparse
import hashlib
import json
import os
import re
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile

SELECTOR = 'BLUEGATE_SCHEMA_VARIABLE_NATIVE_ONLY'
ROOT = Path(__file__).resolve().parents[2]
CASES = (('bg_compose_n1', 1, False), ('bg_compose_n2', 2, False),
         ('bg_compose_n3', 3, False), ('bg_compose_c2', 2, True), ('bg_compose_c4', 4, True))
EXISTING_CASES = (('bg_compose_e2', 2, True), ('bg_compose_e4', 4, True))
OWNER = 'dbcmp_writer'
TABLES = ('parent', 'child', 'leaf', 'branch')


def preflight():
    active = {k for k, v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v == '1'}
    if not __debug__ or active != {SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED') != '1':
        raise SystemExit('Explicit isolated native graph selector and disposable lab terms required')
    assert shutil.disk_usage(ROOT).free >= 120 * 2**30 and shutil.disk_usage('/').free >= 35 * 2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:')) >= 12 * 1024**2
    assert not subprocess.check_output(['docker','ps','-q'], text=True).strip(), 'No concurrent Docker workloads'


def inventory(h):
    return {k: sorted(h.cmd(['docker', *v]).splitlines()) for k,v in {
        'containers':['ps','-aq','--no-trunc'], 'networks':['network','ls','-q','--no-trunc'],
        'volumes':['volume','ls','-q'], 'images':['image','ls','-aq','--no-trunc']}.items()}


def graph(engine, case, invalid=False):
    """Fixed AST fixture; create tables in reverse order, keys before dependent FKs."""
    schema,n,chain = case; names=TABLES[:n]; pg=engine=='PostgreSql'
    assert case in (*CASES,*EXISTING_CASES) and engine in ('PostgreSql','SqlServer')
    sep='\n' if pg else '\nGO\n'
    commands=[f'CREATE SCHEMA {schema} AUTHORIZATION {OWNER};']
    for i,t in reversed(list(enumerate(names))):
        cols='id int NOT NULL' if chain or i%2==0 else 'id int NULL'
        if chain: cols+=', code int NOT NULL'+(', prev_id int NULL' if i else '')
        commands.append(f'CREATE TABLE {schema}.{t} ({cols});')
    if chain:
        for t in reversed(names):
            nc='' if pg else ' NONCLUSTERED'
            commands += [f'ALTER TABLE {schema}.{t} ADD CONSTRAINT pk_{t} PRIMARY KEY{nc} (id);',
                         f'ALTER TABLE {schema}.{t} ADD CONSTRAINT uq_{t} UNIQUE{nc} (code);']
        for i,t in reversed(list(enumerate(names))[1:]):
            index='' if pg else 'NONCLUSTERED '
            check='' if pg else 'WITH CHECK '
            target='absent_table' if invalid and i==1 else names[i-1]
            commands += [f'CREATE {index}INDEX ix_{t}_prev ON {schema}.{t} (prev_id);',
                         f'ALTER TABLE {schema}.{t} {check}ADD CONSTRAINT fk_{t}_prev FOREIGN KEY (prev_id) REFERENCES {schema}.{target} (id) ON DELETE NO ACTION ON UPDATE NO ACTION;']
    elif invalid:
        commands.append(f'ALTER TABLE {schema}.{names[0]} ADD CONSTRAINT impossible FOREIGN KEY (id) REFERENCES {schema}.absent_table (id);')
    return sep.join(commands)+sep

PG_LOGICAL = """
SELECT n.nspname,pg_get_userbyid(n.nspowner),n.nspacl FROM pg_namespace n WHERE n.nspname='{schema}';
SELECT c.relname,c.relkind,c.relpersistence,pg_get_userbyid(c.relowner),c.relacl,c.relreplident,c.relrowsecurity,c.relforcerowsecurity,c.relispartition,c.reloptions
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}' ORDER BY c.relname;
SELECT c.relname,a.attnum,a.attname,format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity,a.attgenerated,a.attacl
FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}' AND a.attnum>0 ORDER BY c.relname,a.attnum;
SELECT c.relname,k.conname,k.contype,pg_get_constraintdef(k.oid),k.convalidated,k.condeferrable,k.condeferred
FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}' ORDER BY c.relname,k.conname;
SELECT t.relname,x.relname,pg_get_indexdef(i.indexrelid),i.indisvalid,i.indisready,i.indislive,i.indisunique,i.indisprimary,i.indnullsnotdistinct,i.indisclustered
FROM pg_index i JOIN pg_class t ON t.oid=i.indrelid JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_namespace n ON n.oid=t.relnamespace WHERE n.nspname='{schema}' ORDER BY t.relname,x.relname;
"""
PG_RAW = """
SELECT to_jsonb(n)::text FROM pg_namespace n WHERE n.nspname='{schema}';
SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}' ORDER BY c.oid;
SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}' ORDER BY c.oid,a.attnum;
SELECT to_jsonb(k)::text FROM pg_constraint k JOIN pg_class t ON t.oid=k.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace WHERE n.nspname='{schema}' ORDER BY k.oid;
SELECT to_jsonb(i)::text FROM pg_index i JOIN pg_class t ON t.oid=i.indrelid JOIN pg_namespace n ON n.oid=t.relnamespace WHERE n.nspname='{schema}' ORDER BY i.indexrelid;
SELECT to_jsonb(t)::text FROM pg_type t JOIN pg_namespace n ON t.typnamespace=n.oid WHERE n.nspname='{schema}' ORDER BY t.oid;
SELECT to_jsonb(t)::text FROM pg_trigger t JOIN pg_class c ON c.oid=t.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}' ORDER BY t.oid;
SELECT to_jsonb(d)::text FROM pg_depend d WHERE (d.classid='pg_namespace'::regclass AND d.objid=(SELECT oid FROM pg_namespace WHERE nspname='{schema}')) OR (d.classid='pg_class'::regclass AND d.objid IN (SELECT c.oid FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{schema}')) OR (d.classid='pg_constraint'::regclass AND d.objid IN (SELECT k.oid FROM pg_constraint k JOIN pg_namespace n ON n.oid=k.connamespace WHERE n.nspname='{schema}')) ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype;
"""
PG_SECURITY = """
SELECT oid,rolname,rolsuper,rolinherit,rolcreaterole,rolcreatedb,rolcanlogin,rolreplication,rolbypassrls FROM pg_roles ORDER BY oid;
SELECT roleid,member,grantor,admin_option,inherit_option,set_option FROM pg_auth_members ORDER BY roleid,member,grantor;
SELECT datname,datdba,datacl FROM pg_database WHERE datname=current_database();
SELECT oid,defaclrole,defaclnamespace,defaclobjtype,defaclacl FROM pg_default_acl ORDER BY oid;
"""


class Lab:
    def __init__(self,h,engine):
        self.h,self.engine=h,engine;self.pg=engine=='PostgreSql'
        self.names=[h.LAB+'-'+engine.lower()+'-'+side for side in ('src','dst')]
        self.restore_name=h.LAB+'-'+engine.lower()+'-restore'
        self.scopes=('public' if self.pg else 'dbo',)+tuple(x[0] for x in (*CASES,*EXISTING_CASES))

    def admin(self,node,statement,query=True,db='dbcmp'):
        h=self.h;h.assert_own(node)
        return h.dbcmd(self.engine,node,('SET search_path TO pg_catalog;\n' if self.pg else 'SET NOCOUNT ON;\n')+statement,query=query,database=db)

    def login(self,node,statement,user=OWNER):
        h=self.h;h.assert_own(node)
        pw=h.WRITE if user==OWNER else h.READ
        if self.pg:
            args=['docker','exec','-i','-e','PGPASSWORD',node,'psql','-h','127.0.0.1','-U',user,'-d','dbcmp','-X','-v','ON_ERROR_STOP=1','-Atq']
            return h.cmd(args,input='SET search_path TO pg_catalog;\n'+statement,env={**os.environ,'PGPASSWORD':pw})
        args=['docker','exec','-i','-e','SQLCMDPASSWORD',node,'/opt/mssql-tools18/bin/sqlcmd','-S','127.0.0.1,1433','-U',user,'-C','-b','-d','dbcmp','-h','-1','-W']
        return h.cmd(args,input='SET NOCOUNT ON; SET XACT_ABORT ON;\n'+statement,env={**os.environ,'SQLCMDPASSWORD':pw})

    def initialize(self,node,source):
        h=self.h
        if self.pg:
            self.admin(node,f"""CREATE ROLE {OWNER} LOGIN PASSWORD '{h.WRITE}'; CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}';
GRANT CREATE ON DATABASE dbcmp TO {OWNER};
CREATE TABLE public.bg_keep(n int); INSERT INTO public.bg_keep VALUES ({17 if source else 29}),(NULL),(17);
GRANT SELECT ON public.bg_keep TO {OWNER},dbcmp_reader;""",False)
            good=f"SELECT current_user='{OWNER}' AND session_user=current_user AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND has_database_privilege(current_database(),'CREATE') FROM pg_roles WHERE rolname=current_user;"
            h.check(self.login(node,good)=='t','actual ordinary PostgreSQL owner with legitimate schema CREATE')
            h.check(self.login(node,"SELECT NOT has_database_privilege(current_database(),'CREATE');",'dbcmp_reader')=='t','distinct insufficient PostgreSQL reader')
        else:
            self.admin(node,f"""CREATE DATABASE dbcmp;
GO
CREATE LOGIN {OWNER} WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_reader WITH PASSWORD='{h.READ}',CHECK_POLICY=OFF;
GO
USE dbcmp;
CREATE USER {OWNER} FOR LOGIN {OWNER}; CREATE USER dbcmp_reader FOR LOGIN dbcmp_reader;
GRANT CREATE SCHEMA,CREATE TABLE,VIEW DEFINITION TO {OWNER}; GRANT SELECT,VIEW DEFINITION TO dbcmp_reader;
CREATE TABLE dbo.bg_keep(n int NULL); INSERT dbo.bg_keep VALUES ({17 if source else 29}),(NULL),(17);
GRANT SELECT ON dbo.bg_keep TO {OWNER};
GO""",False,'master')
            h.check(self.login(node,f"SELECT CASE WHEN USER_NAME()='{OWNER}' AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=1 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 THEN 1 ELSE 0 END;")=='1','actual non-dbo/non-sysadmin SQL owner legitimately granted schema/table creation')
            h.check(self.login(node,"SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA');",'dbcmp_reader')=='0','distinct insufficient SQL reader')
        self.h.check(self.admin(node,'SHOW server_version_num;' if self.pg else "SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'));")==('170012' if self.pg else '16'),'pinned native engine version')

    def raw(self,node,schema,db='dbcmp'):
        if self.pg: return self.admin(node,PG_RAW.format(schema=schema),db=db)
        from sql_schema_composition_normal_web import RAW_DBO
        raw=RAW_DBO.replace("N'dbo'",f"N'{schema}'")
        # Include exact normalized native constraints/index options and FK graph.
        return self.admin(node,raw,db=db)+'\n'+self.logical(node,schema,db)

    def logical(self,node,schema,db='dbcmp'):
        if self.pg: return self.admin(node,PG_LOGICAL.format(schema=schema),db=db)
        from sql_schema_composition_normal_web import LOGICAL
        return self.admin(node,LOGICAL.replace("N'bg_compose'",f"N'{schema}'"),db=db)

    def security(self,node,db='dbcmp'):
        if self.pg: return self.admin(node,PG_SECURITY,db=db)
        from sql_schema_composition_normal_web import SECURITY,OWNER as DB_OWNER,SERVER_SECURITY
        return (self.admin(node,SECURITY+DB_OWNER,db=db),self.admin(node,SERVER_SECURITY.replace("N'dbcmp_dbo_writer',N'dbcmp_wrong_writer'","N'dbcmp_writer'"),db='master'))

    def rows(self,node,case,db='dbcmp'):
        schema,n,_=case
        quote='"' if self.pg else ''
        return tuple(self.admin(node,f'SELECT * FROM {schema}.{t} ORDER BY id;',db=db) for t in TABLES[:n])

    def snapshot(self,node,created=(),db='dbcmp'):
        return (tuple(self.raw(node,s,db) for s in self.scopes),self.security(node,db),self.admin(node,f'SELECT n FROM {self.scopes[0]}.bg_keep ORDER BY n;',db=db),tuple(self.rows(node,c,db) for c in created))

    def backup(self,dst):
        h=self.h
        if self.pg:
            node,_=h.launch(self.engine,'restore');assert node==self.restore_name
            self.admin(node,f"CREATE ROLE {OWNER} LOGIN PASSWORD '{h.WRITE}'; CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}';",False)
            h.assert_own(dst);dump=h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','--format=p','dbcmp'])
            h.assert_own(node);h.dbcmd(self.engine,node,dump+'\n')
            h.check(self.admin(dst,'SELECT system_identifier::text FROM pg_control_system();')!=self.admin(node,'SELECT system_identifier::text FROM pg_control_system();'),'independent restored PostgreSQL cluster')
            db='dbcmp'
        else:
            node=dst;db='bg_composition_verify'
            self.admin(dst,"""BACKUP DATABASE dbcmp TO DISK=N'/var/opt/mssql/data/bg_var_backup.bak' WITH INIT,CHECKSUM;
RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/bg_var_backup.bak' WITH CHECKSUM;
RESTORE DATABASE bg_composition_verify FROM DISK=N'/var/opt/mssql/data/bg_var_backup.bak' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bg_var_verify.mdf',MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bg_var_verify_log.ldf',CHECKSUM;""",False,'master')
        h.check(self.logical(dst,self.scopes[0])==self.logical(node,self.scopes[0],db) and self.admin(dst,f'SELECT n FROM {self.scopes[0]}.bg_keep ORDER BY n;')==self.admin(node,f'SELECT n FROM {self.scopes[0]}.bg_keep ORDER BY n;',db=db),'actual restored target backup matches logical sentinel catalog and rows')
        return node,db,self.snapshot(node,db=db)

    def backup_sql_cluster(self,dst):
        """Real .bak restore into a third owned SQL cluster named dbcmp.
        Do not change the product's restricted loopback lab database policy."""
        assert not self.pg and dst==self.names[1]
        h=self.h;node,_=h.launch(self.engine,'restore');assert node==self.restore_name
        h.assert_own(dst);h.assert_own(node)
        # Preserve the synthetic login SIDs at initial provisioning so the
        # restored database users authenticate without remapping or ownership changes.
        for user,pw in ((OWNER,h.WRITE),('dbcmp_reader',h.READ)):
            sid=self.admin(dst,f"SELECT CONVERT(varchar(256),sid,2) FROM sys.server_principals WHERE name=N'{user}';",db='master')
            assert re.fullmatch(r'[0-9A-Fa-f]{32}',sid)
            self.admin(node,f"CREATE LOGIN {user} WITH PASSWORD='{pw}',SID=0x{sid},CHECK_POLICY=OFF; GRANT VIEW ANY DEFINITION TO {user};",False,'master')
            h.check(self.admin(node,f"SELECT CONVERT(varchar(256),sid,2) FROM sys.server_principals WHERE name=N'{user}';",db='master')==sid,'restored SQL synthetic login SID preserved: '+user)
        source_file='/var/opt/mssql/data/bg_var_backup.bak'
        restore_file='/var/opt/mssql/data/bg_var_restore.bak'
        self.admin(dst,f"BACKUP DATABASE dbcmp TO DISK=N'{source_file}' WITH INIT,CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'{source_file}' WITH CHECKSUM;",False,'master')
        # File exists only in owned lab containers and private temporary
        # directory on the workspace disk; no host Docker volume mutation.
        with tempfile.TemporaryDirectory(prefix='schema-restore-',dir=ROOT.parent) as temp:
            local=Path(temp)/'transfer.bak'
            h.assert_own(dst);h.cmd(['docker','cp',dst+':'+source_file,str(local)])
            assert local.is_file() and local.stat().st_size>0
            local.chmod(0o600)
            h.assert_own(node);h.cmd(['docker','cp',str(local),node+':'+restore_file])
            h.assert_own(node);h.cmd(['docker','exec','-u','0',node,'chown','mssql',restore_file])
            h.assert_own(node);h.cmd(['docker','exec','-u','0',node,'chmod','600',restore_file])
        self.admin(node,f"""RESTORE VERIFYONLY FROM DISK=N'{restore_file}' WITH CHECKSUM;
RESTORE DATABASE dbcmp FROM DISK=N'{restore_file}' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/dbcmp.mdf',MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/dbcmp_log.ldf',CHECKSUM;""",False,'master')
        identity="SELECT CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'));"
        a=self.admin(dst,identity);b=self.admin(node,identity)
        h.check(a and b and a!=b,'restored SQL backup on independent physical server')
        h.check(self.login(node,"SELECT CASE WHEN DB_NAME()='dbcmp' AND USER_NAME()='dbcmp_reader' AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE SCHEMA')=0 THEN 1 ELSE 0 END;",'dbcmp_reader')=='1','restored SQL dbcmp accessible by original nonadmin reader')
        h.check(self.logical(dst,self.scopes[0])==self.logical(node,self.scopes[0]) and self.admin(dst,'SELECT n FROM dbo.bg_keep ORDER BY n;')==self.admin(node,'SELECT n FROM dbo.bg_keep ORDER BY n;'),'actual independently restored SQL backup sentinel catalog and rows match')
        return node,'dbcmp',self.snapshot(node)

    def tx(self,node,cmd,outcome,user=OWNER):
        sep='\n' if self.pg else '\nGO\n'
        begin='BEGIN ISOLATION LEVEL SERIALIZABLE; SET LOCAL lock_timeout=\'3s\'; SET LOCAL statement_timeout=\'15s\';' if self.pg else 'SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; BEGIN TRANSACTION;'
        return self.login(node,begin+sep+cmd+outcome+';'+sep,user)

    def reject(self,node,cmd,user,needle):
        try:self.tx(node,cmd,'COMMIT',user)
        except RuntimeError as ex:
            assert needle.lower() in str(ex).lower(), 'failure must come from expected native semantic cause'
        else:raise AssertionError('unexpected native successful write')

    def run(self):
        h=self.h;src,dst=self.names
        for i,node in enumerate(self.names):
            actual,_=h.launch(self.engine,('src','dst')[i]);assert actual==node;self.initialize(node,i==0)
        backup,db,back_before=self.backup(dst)
        for case in CASES:
            self.tx(src,graph(self.engine,case),'COMMIT')
            schema,n,chain=case
            for i,t in enumerate(TABLES[:n]):
                vals='(1,10),(2,20)' if chain and i==0 else '(1,10,1),(2,20,NULL)' if chain else '(1),(2)'
                self.login(src,f'INSERT INTO {schema}.{t} VALUES {vals};\n'+('' if self.pg else 'GO\n'))
        source=self.snapshot(src,CASES); created=[]
        for case in CASES:
            schema,n,chain=case;before=self.snapshot(dst,created)
            assert not self.raw(dst,schema).strip()
            self.reject(dst,graph(self.engine,case),'dbcmp_reader','permission')
            h.check(self.snapshot(dst,created)==before,f'{schema}: insufficient reader rejected, raw state unchanged')
            self.tx(dst,graph(self.engine,case),'ROLLBACK')
            h.check(self.snapshot(dst,created)==before,f'{schema}: explicit full graph rollback leaves all target metadata/rows unchanged')
            self.reject(dst,graph(self.engine,case,True),OWNER,'absent_table')
            h.check(self.snapshot(dst,created)==before,f'{schema}: real late incompatible dependency rolls back whole graph')
            self.tx(dst,graph(self.engine,case),'COMMIT');created.append(case)
            h.check(self.logical(src,schema)==self.logical(dst,schema),f'{schema}: independent exact native graph equivalent after {n} table commit')
            h.check(self.rows(dst,case)==('',)*n and all(self.rows(src,case)),f'{schema}: new target tables empty; source data not copied')
            after=self.snapshot(dst,created)
            idx=self.scopes.index(schema)
            h.check(after[0][:idx]+after[0][idx+1:]==before[0][:idx]+before[0][idx+1:] and after[1:3]==before[1:3] and after[3][:-1]==before[3],f'{schema}: all unrelated raw catalogue/ACL/roles/rows unchanged')
            self.reject(dst,graph(self.engine,case),OWNER,'already')
            h.check(self.snapshot(dst,created)==after,f'{schema}: existing namespace collision rejects replay, committed graph unchanged')
            h.check(self.snapshot(src,CASES)==source,f'{schema}: independent exact source raw graph and data unchanged')
            h.check(self.snapshot(backup,db=db)==back_before,f'{schema}: actual restored backup remains exactly unchanged')


def main():
    preflight();parser=argparse.ArgumentParser();parser.add_argument('--engine',choices=['PostgreSql','SqlServer'],required=True);args=parser.parse_args()
    os.environ.setdefault('DB_SECURITY_DOTNET','/usr/bin/dotnet');import run as h
    h.cmd(['docker','image','inspect',h.PG_IMAGE if args.engine=='PostgreSql' else h.SQL_IMAGE])
    before=inventory(h);lab=Lab(h,args.engine);made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True;lab.run()
    finally:
        for node in (*lab.names,lab.restore_name): h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact Docker inventory unchanged after native graph lab cleanup')
    print(f'{args.engine} variable native schema graph checks: {h.N}',flush=True)

if __name__=='__main__':main()
