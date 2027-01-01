"""Ordinary independent native reference only: varchar(10) NULL -> varchar(40) NULL.
Only two newly created labelled synthetic SQL Server 2022 containers; no Web
Apply, no product activation, no existing account changes, no boundary insert.
"""
from pathlib import Path
import os
import secrets
import shutil

ROOT=Path(__file__).resolve().parents[2]
SELECTOR="BLUEGATE_SQL_NULLABLE_VARCHAR_WIDTHS_NATIVE_ONLY"
from sql_nullable_varchar_width_cases import CASE,NARROW,WIDE,DDL,ROWS,EXPECTED,VALUES
COL="""SELECT CONCAT(c.max_length,'|',c.name,'|',t.name,'|',c.column_id,'|',c.system_type_id,'|',c.user_type_id,'|',c.precision,'|',c.scale,'|',c.collation_name,'|',c.is_nullable,'|',c.is_ansi_padded,'|',c.is_identity,'|',c.is_computed,'|',c.is_sparse,'|',c.is_hidden,'|',c.is_rowguidcol,'|',c.is_filestream,'|',c.is_column_set,'|',c.generated_always_type,'|',c.xml_collection_id,'|',COALESCE(CONVERT(varchar(10),c.encryption_type),'NULL'),'|',c.default_object_id,'|',c.rule_object_id)
FROM sys.columns c JOIN sys.types t ON t.user_type_id=c.user_type_id WHERE c.object_id=OBJECT_ID(N'dbo.bg_widen_nullable') AND c.name=N'n';"""
STATS="SELECT COUNT(*) FROM sys.stats WHERE object_id=OBJECT_ID(N'dbo.bg_widen_nullable');"
IDS="""SELECT CONCAT(t.object_id,'|',CONVERT(varchar(30),t.create_date,126),'|',p.partition_id,'|',p.hobt_id,'|',p.index_id)
FROM sys.tables t JOIN sys.partitions p ON p.object_id=t.object_id WHERE t.object_id=OBJECT_ID(N'dbo.bg_widen_nullable');"""
ALLOC="""SELECT CONCAT(a.allocation_unit_id,'|',a.type,'|',a.data_space_id,'|',a.data_pages,'|',a.used_pages,'|',a.total_pages)
FROM sys.partitions p JOIN sys.allocation_units a ON a.container_id=p.hobt_id WHERE p.object_id=OBJECT_ID(N'dbo.bg_widen_nullable') AND a.type=1 ORDER BY a.allocation_unit_id;"""

def main():
    print("CASE",CASE,flush=True)
    assert __debug__ and os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"
    assert {k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}=={SELECTOR}
    tmp=Path(os.environ["DB_SECURITY_TMP"]).resolve()
    assert tmp.is_dir() and tmp!=ROOT and ROOT not in tmp.parents
    assert shutil.disk_usage(tmp).free>=120*1024**3 and shutil.disk_usage("/").free>=35*1024**3
    available=next(int(line.split()[1]) for line in Path("/proc/meminfo").read_text().splitlines() if line.startswith("MemAvailable:"))
    assert available>=12*1024**2
    import run as h
    h.cmd(["docker","image","inspect",h.SQL_IMAGE]);names=[h.LAB+"-sqlserver-"+s for s in ("src","dst")];made=False
    nonce=secrets.token_hex(24)
    def sql(node,statement,query=False,database="dbcmp"):
        h.assert_own(node);return h.dbcmd("SqlServer",node,statement,database=database,query=query)
    def observe(node,database="dbcmp"):
        q=lambda s:sql(node,"SET NOCOUNT ON; "+s,True,database)
        return (q(COL),sorted(q(ROWS+";").splitlines()),q(STATS),q(IDS),q(ALLOC))
    def keep(node,database="dbcmp"):
        return sql(node,"SET NOCOUNT ON; SELECT n FROM dbo.bg_widen_keep ORDER BY n; SELECT marker FROM dbo.bg_widen_lab;",True,database)
    def protected(node):
        return sql(node,"""SET NOCOUNT ON;
SELECT object_id,name,type,create_date,modify_date FROM sys.objects WHERE object_id IN (OBJECT_ID('dbo.bg_widen_keep'),OBJECT_ID('dbo.bg_widen_lab')) ORDER BY object_id;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
SELECT principal_id,name,type,owning_principal_id,default_schema_name,CONVERT(varchar(256),sid,2),authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;""",True)
    def attempt(node,commit):
        h.assert_own(node)
        end="COMMIT" if commit else "ROLLBACK"
        statement=f"""SET NOCOUNT ON; SET XACT_ABORT ON; SET LOCK_TIMEOUT 3000; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;
DECLARE @tableid int=OBJECT_ID(N'dbo.bg_widen_nullable','U');
IF DB_NAME()<>N'dbcmp' OR ORIGINAL_LOGIN()<>N'dbcmp_writer' OR USER_NAME()<>N'dbcmp_writer' OR ISNULL(IS_SRVROLEMEMBER('sysadmin'),-1)<>0 OR ISNULL(IS_MEMBER('db_owner'),-1)<>0
 OR ISNULL(HAS_PERMS_BY_NAME(N'dbo.bg_widen_nullable','OBJECT','ALTER'),0)<>1 OR ISNULL(HAS_PERMS_BY_NAME(N'dbo.bg_widen_nullable','OBJECT','SELECT'),0)<>1
 OR @tableid IS NULL OR (SELECT COUNT_BIG(*) FROM dbo.bg_widen_lab)<>1 OR ISNULL((SELECT MIN(marker) FROM dbo.bg_widen_lab),'')<>'{nonce}:target'
 THROW 50000,'Synthetic ordinary writer/scope not established',1;
{ROWS} WITH(TABLOCKX,HOLDLOCK);
IF EXISTS(SELECT 1 FROM sys.stats WHERE object_id=@tableid) OR EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=@tableid AND index_id>0)
 OR (SELECT COUNT(*) FROM sys.columns WHERE object_id=@tableid)<>1
 OR NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=@tableid AND name='n' AND max_length={NARROW} AND user_type_id=167 AND system_type_id=167 AND is_nullable=1 AND collation_name='SQL_Latin1_General_CP1_CI_AS')
 THROW 50000,'Synthetic ordinary varchar scope not established',1;
{DDL}
GO
{COL}
{ROWS} WITH(TABLOCKX,HOLDLOCK);
{STATS}
{end} TRANSACTION;
"""
        output=h.cmd(["docker","exec","-i","-e","SQLCMDPASSWORD",node,"/opt/mssql-tools18/bin/sqlcmd","-S","127.0.0.1,1433","-U","dbcmp_writer","-C","-b","-d","dbcmp","-h","-1","-W","-s","|"],input=statement,env={**os.environ,"SQLCMDPASSWORD":h.WRITE}).splitlines()
        return sorted(output[:6])==EXPECTED and len(output)==14 and output[6].startswith(f"{WIDE}|") and sorted(output[7:13])==EXPECTED and output[13]=="0"
    try:
        h.cmd(["docker","network","create","--label",h.LABEL,h.NETS[0]]);made=True
        src,_=h.launch("SqlServer","src");dst,_=h.launch("SqlServer","dst");assert [src,dst]==names and src!=dst
        for node,length,side in ((src,WIDE,"source"),(dst,NARROW,"target")):
            sql(node,f"""CREATE DATABASE dbcmp;
GO
ALTER DATABASE dbcmp SET COMPATIBILITY_LEVEL=160;
ALTER DATABASE dbcmp SET AUTO_CREATE_STATISTICS ON;
CREATE LOGIN dbcmp_writer WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;
GRANT VIEW ANY DEFINITION TO dbcmp_writer;
GO
USE dbcmp;
CREATE USER dbcmp_writer FOR LOGIN dbcmp_writer;
GRANT SELECT,VIEW DEFINITION,VIEW SECURITY DEFINITION TO dbcmp_writer;
GRANT SELECT ON OBJECT::sys.stats TO dbcmp_writer;
GRANT ALTER TO dbcmp_writer;
CREATE TABLE dbo.bg_widen_lab(marker varchar(64) NOT NULL); INSERT dbo.bg_widen_lab VALUES ('{nonce}:{side}');
CREATE TABLE dbo.bg_widen_keep(n int NOT NULL); INSERT dbo.bg_widen_keep VALUES (17),(29);
CREATE TABLE dbo.bg_widen_nullable(n varchar({length}) COLLATE SQL_Latin1_General_CP1_CI_AS NULL) ON [PRIMARY];
INSERT dbo.bg_widen_nullable(n) VALUES{VALUES};
GO
""",database="master")
        h.check(all(sql(n,"SET NOCOUNT ON; SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'));",True)=="16" for n in names),"two labelled SQL Server 2022 disposable databases")
        a,b=observe(src),observe(dst)
        h.check(a[0].startswith(f"{WIDE}|n|varchar|1|167|167|") and b[0].startswith(f"{NARROW}|n|varchar|1|167|167|") and a[0].split("|")[1:]==b[0].split("|")[1:],"source and destination catalog differ only in varchar length")
        h.check(a[1]==EXPECTED and b[1]==EXPECTED,"complete exact synthetic byte/null multiset, duplicate and trailing space")
        h.check(a[2]==b[2]=="0","both heaps start without statistics")
        h.check(bool(a[3] and b[3] and a[4] and b[4]),"physical table partition and in-row allocation observations available")
        keep_before=(keep(src),keep(dst));protected_before=(protected(src),protected(dst))
        sql(dst,"BACKUP DATABASE dbcmp TO DISK=N'/var/opt/mssql/data/widen-nullable.bak' WITH INIT,CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/widen-nullable.bak' WITH CHECKSUM; RESTORE DATABASE bg_verify FROM DISK=N'/var/opt/mssql/data/widen-nullable.bak' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bg_verify_widen.mdf',MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bg_verify_widen_log.ldf',CHECKSUM;",database="master")
        backup=(observe(dst,"bg_verify")[:3],keep(dst,"bg_verify"))
        h.check(backup==(b[:3],keep_before[1]),"actual target backup restored and verified")
        h.check(attempt(dst,False),"native ordinary locked widening observed with identical bytes then rollback")
        h.check(observe(src)==a and observe(dst)==b,"rollback independently preserves complete catalog/bytes, statistics, identity and allocation observations")
        h.check((keep(src),keep(dst))==keep_before and (protected(src),protected(dst))==protected_before,"rollback preserves sentinel and observed ACL")
        h.check(attempt(dst,True),"fresh native ordinary locked widening observed then commit")
        final=observe(dst)
        h.check(final[:3]==a[:3] and final[3:]==b[3:],"commit independently confirms exact wide definition/bytes, empty stats and same target identity/allocation observations")
        h.check(observe(src)==a,"source definition, bytes, statistics and physical observation unchanged")
        h.check((keep(src),keep(dst))==keep_before and (protected(src),protected(dst))==protected_before,"commit preserves sentinel and observed ACL")
        h.check((observe(dst,"bg_verify")[:3],keep(dst,"bg_verify"))==backup,"restored backup unchanged")
    finally:
        for name in names:h.cleanup_container(name)
        if made:
            assert h.cmd(["docker","network","inspect",h.NETS[0],"--format",'{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(["docker","network","rm",h.NETS[0]])
    h.check(not h.cmd(["docker","ps","-a","--filter","label="+h.LABEL,"--format","{{.Names}}"]),"ordinary fixture containers removed")
    h.check(not h.cmd(["docker","network","ls","--filter","label="+h.LABEL,"--format","{{.Name}}"]),"ordinary fixture network removed")
    print(f"SQL Server ordinary NULL varchar widening native reference checks: {h.N}",flush=True)

if __name__=="__main__":main()
