"""Fixed composed-schema rollback qualification on fresh labelled SQL Server pairs."""
import os,sys,subprocess,secrets,hashlib,json,pathlib,shutil,tempfile
selector='BLUEGATE_SQL_COMPOSITION_WRITER_ROLLBACK_ONLY'
if os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}!={selector}:
    raise SystemExit('Explicit isolated rollback-only selector and laboratory terms required')
root=pathlib.Path(__file__).resolve().parents[2];lab=root.parent
assert shutil.disk_usage(lab).free>=120*2**30 and shutil.disk_usage('/').free>=35*2**30
assert next(int(x.split()[1]) for x in pathlib.Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
assert not subprocess.check_output(['docker','ps','-q'],text=True).strip()
import run as h
h.cmd(['docker','image','inspect',h.SQL_IMAGE])
def inventory():
    return {k:sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}
before=inventory();out=pathlib.Path(tempfile.mkdtemp(prefix='schema-writer-rollback-evidence.',dir=lab));print('Evidence:',out,flush=True)
engine='SqlServer';h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias'];names=[h.LAB+'-'+engine.lower()+'-'+x for x in ('src','dst')];made=False
result=None;unchanged=False

def snapshot(n,source):
    sql="""SET NOCOUNT ON;
SELECT s.name,s.schema_id,s.principal_id,o.name,o.object_id,o.type,o.parent_object_id FROM sys.schemas s LEFT JOIN sys.objects o ON o.schema_id=s.schema_id WHERE s.name IN ('dbo','bg_compose') ORDER BY s.schema_id,o.object_id;
SELECT t.object_id,c.name,c.column_id,c.is_nullable,c.system_type_id FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id WHERE s.name IN ('dbo','bg_compose') ORDER BY t.object_id,c.column_id;
SELECT t.object_id,i.index_id,i.name,i.is_unique,i.is_primary_key,i.is_unique_constraint FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.indexes i ON i.object_id=t.object_id WHERE s.name IN ('dbo','bg_compose') ORDER BY t.object_id,i.index_id;
SELECT name,type,principal_id,CONVERT(varchar(170),sid,2) FROM sys.database_principals ORDER BY principal_id;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;
SELECT CONVERT(varchar(170),owner_sid,2) FROM sys.databases WHERE database_id=DB_ID();
SELECT n FROM dbo.bg_keep ORDER BY n;
"""
    if source:sql+='SELECT id,code FROM bg_compose.parent ORDER BY id; SELECT id,parent_id FROM bg_compose.child ORDER BY id;'
    return h.dbcmd(engine,n,sql,query=True)
try:
    h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
    for n,is_source in zip(names,(True,False)):
        actual,_=h.launch(engine,'src' if is_source else 'dst');assert actual==n
        h.dbcmd(engine,n,f"""CREATE DATABASE dbcmp;
GO
CREATE LOGIN dbcmp_reader WITH PASSWORD='{h.READ}',CHECK_POLICY=OFF;
GRANT VIEW ANY DEFINITION TO dbcmp_reader;
GO
USE dbcmp;
CREATE USER dbcmp_reader FOR LOGIN dbcmp_reader;
GRANT SELECT,VIEW DEFINITION TO dbcmp_reader;
CREATE TABLE dbo.bg_keep(n int NOT NULL);
INSERT dbo.bg_keep VALUES(17),(29);
GO
""",database='master')
        if is_source:
            h.dbcmd(engine,n,"""CREATE SCHEMA [bg_compose] AUTHORIZATION [dbo];
GO
CREATE TABLE [bg_compose].[parent] ([id] int NOT NULL, [code] int NOT NULL);
CREATE TABLE [bg_compose].[child] ([id] int NOT NULL, [parent_id] int NULL);
ALTER TABLE [bg_compose].[parent] ADD CONSTRAINT [PK_bg_compose_parent] PRIMARY KEY NONCLUSTERED ([id] ASC);
ALTER TABLE [bg_compose].[parent] ADD CONSTRAINT [UQ_bg_compose_parent] UNIQUE NONCLUSTERED ([code] ASC);
CREATE NONCLUSTERED INDEX [IX_bg_compose_child_parent] ON [bg_compose].[child] ([parent_id] ASC);
ALTER TABLE [bg_compose].[child] WITH CHECK ADD CONSTRAINT [FK_bg_compose_child_parent] FOREIGN KEY ([parent_id]) REFERENCES [bg_compose].[parent] ([id]) ON DELETE NO ACTION ON UPDATE NO ACTION;
INSERT bg_compose.parent VALUES(1,10),(2,20);
INSERT bg_compose.child VALUES(7,1),(8,NULL);
GO
""")
        else:
            # Initial lab provisioning only; never grant or change a pre-existing endpoint.
            h.dbcmd(engine,n,f"CREATE LOGIN dbcmp_dbo_writer WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF; GRANT VIEW ANY DEFINITION TO dbcmp_dbo_writer; ALTER AUTHORIZATION ON DATABASE::dbcmp TO dbcmp_dbo_writer;",database='master')
    raw=[snapshot(n,i==0) for i,n in enumerate(names)]
    with h.relay_endpoint(engine,names[0],h.NETS[0]) as a,h.relay_endpoint(engine,names[1],h.NETS[0]) as b:
        left=h.connection(engine,a,'dbcmp_reader',h.READ);right=h.connection(engine,b,'dbcmp_reader',h.READ);writer=h.connection(engine,b,'dbcmp_dbo_writer',h.WRITE)
        env={**os.environ,'BLUEGATE_CONFIRM_DISPOSABLE_SYNTHETIC':'1'}
        cmd=[str(h.DOTNET),str(root/'tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll'),'--schema-composition-writer-rollback-lab']
        result=subprocess.run(cmd,input=left+'\n'+right+'\n'+writer+'\n',env=env,cwd=root,text=True,capture_output=True,timeout=185)
    unchanged=raw==[snapshot(n,i==0) for i,n in enumerate(names)]
    safe=(result.stdout+'\n'+result.stderr).replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]')
    (out/'trial.log').write_text(safe);print(safe,flush=True);print('Independent raw catalog, rows and ACL unchanged:',unchanged,flush=True)
finally:
    for n in names:h.cleanup_container(n)
    if made:
        assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
        h.cmd(['docker','network','rm',h.NETS[0]])
    assert not h.cmd(['docker','ps','-a','--filter','label='+h.LABEL,'--format','{{.Names}}'])
    assert not h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}'])
after=inventory();checks=sum(x.startswith('PASS composition:') for x in result.stdout.splitlines()) if result else 0
receipt={'head':subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip(),'src':subprocess.check_output(['git','rev-parse','HEAD:src'],cwd=root,text=True).strip(),'exit':result.returncode if result else -1,'checks':checks,'rawSnapshotUnchanged':unchanged,'inventoryUnchanged':before==after,'scope':'Fixed native rollback-only, no product Apply.'}
p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n');print('Receipt SHA256',hashlib.sha256(p.read_bytes()).hexdigest(),json.dumps(receipt),flush=True)
assert result and result.returncode==0 and checks==7 and unchanged and before==after
