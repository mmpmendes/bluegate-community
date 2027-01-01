"""Ordinary positive normal Web application: clustered named PK, two int NOT NULL ASC/DESC.
Only two freshly provisioned labelled synthetic SQL2022 labs. Normal exact reviewed
typed product Apply, no native target ALTER after provisioning. This is a physical
heap-to-clustered change, not an assertion of a metadata-only operation.
"""
from pathlib import Path
import os
import secrets
import shutil
import hashlib
import subprocess
import tempfile
import urllib.request

ROOT=Path(__file__).resolve().parents[2]
SELECTOR="BLUEGATE_SQL_CLUSTERED_COMPOSITE_PK_WEB_ORDINARY_ONLY"
DDL="ALTER TABLE [dbo].[bg_cluster_pk_pair] ADD CONSTRAINT [PK_bg_cluster_pk_pair] PRIMARY KEY CLUSTERED ([n] ASC, [m] DESC) WITH (PAD_INDEX=OFF, IGNORE_DUP_KEY=OFF, STATISTICS_NORECOMPUTE=OFF, ALLOW_ROW_LOCKS=ON, ALLOW_PAGE_LOCKS=ON, OPTIMIZE_FOR_SEQUENTIAL_KEY=OFF) ON [PRIMARY];"
ROWS="SELECT n,m FROM dbo.bg_cluster_pk_pair"
EXPECTED=sorted(["-2147483648|0","-7|3","-7|5","19|3","2147483647|2147483647"])
COL="""SELECT CONCAT(c.column_id,'|',c.name,'|',c.system_type_id,'|',c.user_type_id,'|',c.max_length,'|',c.precision,'|',c.scale,'|',c.is_nullable,'|',c.is_identity,'|',c.is_computed,'|',c.is_sparse,'|',c.default_object_id,'|',c.rule_object_id) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.bg_cluster_pk_pair') ORDER BY c.column_id;"""
IDENTITY="""SELECT CONCAT(t.object_id,'|',CONVERT(varchar(30),t.create_date,126),'|',t.schema_id) FROM sys.tables t WHERE t.object_id=OBJECT_ID(N'dbo.bg_cluster_pk_pair',N'U');"""
SHAPE="""SELECT CONCAT(i.index_id,'|',i.type,'|',COALESCE(i.name COLLATE DATABASE_DEFAULT,N'-'),'|',i.is_primary_key,'|',i.is_unique_constraint,'|',i.is_unique,'|',COALESCE(k.type COLLATE DATABASE_DEFAULT,N'-'),'|',COALESCE(CONVERT(varchar(4),k.is_system_named),'-'),'|',f.name COLLATE DATABASE_DEFAULT,'|',COALESCE(CONVERT(varchar(4),ic.key_ordinal),'-'),'|',COALESCE(CONVERT(varchar(4),ic.column_id),'-'),'|',COALESCE(CONVERT(varchar(4),ic.is_descending_key),'-'),'|',COALESCE(CONVERT(varchar(4),ic.is_included_column),'-'),'|',i.is_padded,'|',i.ignore_dup_key,'|',i.allow_row_locks,'|',i.allow_page_locks,'|',i.optimize_for_sequential_key,'|',i.fill_factor,'|',i.is_disabled,'|',i.has_filter)
FROM sys.indexes i JOIN sys.filegroups f ON f.data_space_id=i.data_space_id LEFT JOIN sys.key_constraints k ON k.parent_object_id=i.object_id AND k.unique_index_id=i.index_id LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id AND i.index_id>0 WHERE i.object_id=OBJECT_ID(N'dbo.bg_cluster_pk_pair',N'U') ORDER BY ic.key_ordinal;"""
STATS="""SELECT COALESCE(STRING_AGG(CONVERT(nvarchar(max),CONCAT(st.stats_id,':',st.name COLLATE DATABASE_DEFAULT,':',st.auto_created,':',st.user_created,':',st.no_recompute,':',sc.stats_column_id,':',sc.column_id,':',c.name COLLATE DATABASE_DEFAULT)),N'|') WITHIN GROUP (ORDER BY st.stats_id,sc.stats_column_id),N'none') FROM sys.stats st LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id LEFT JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id WHERE st.object_id=OBJECT_ID(N'dbo.bg_cluster_pk_pair');"""
LAYOUT="""SELECT CONCAT(p.index_id,'|',p.partition_id,'|',p.hobt_id,'|',p.data_compression) FROM sys.partitions p WHERE p.object_id=OBJECT_ID(N'dbo.bg_cluster_pk_pair');"""
HEAP="0|0|-|0|0|0|-|-|PRIMARY|-|-|-|-"
CLUSTERED="1|1|PK_bg_cluster_pk_pair|1|0|1|PK|0|PRIMARY|1|1|0|0|0|0|1|1|0|0|0|0\n1|1|PK_bg_cluster_pk_pair|1|0|1|PK|0|PRIMARY|2|2|1|0|0|0|1|1|0|0|0|0"
PK_STATS="1:PK_bg_cluster_pk_pair:0:0:0:1:1:n|1:PK_bg_cluster_pk_pair:0:0:0:2:2:m"

def main():
    assert __debug__ and os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"
    assert {k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}=={SELECTOR}
    tmp=Path(os.environ["DB_SECURITY_TMP"]).resolve()
    assert tmp.is_dir() and tmp!=ROOT and ROOT not in tmp.parents
    assert shutil.disk_usage(tmp).free>=120*1024**3 and shutil.disk_usage("/").free>=35*1024**3
    available=next(int(line.split()[1]) for line in Path("/proc/meminfo").read_text().splitlines() if line.startswith("MemAvailable:"))
    assert available>=12*1024**2
    app=(ROOT/"src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll").resolve()
    assert app.is_file() and Path(os.environ.get("DB_SECURITY_APP",str(app))).resolve()==app
    import run as h
    assert h.APP==app
    h.cmd(["docker","image","inspect",h.SQL_IMAGE]);names=[h.LAB+"-sqlserver-"+s for s in ("src","dst")];made=False
    nonce=secrets.token_hex(24)
    def sql(node,statement,query=False,database="dbcmp"):
        h.assert_own(node);return h.dbcmd("SqlServer",node,statement,database=database,query=query)
    def observe(node,database="dbcmp"):
        q=lambda s:sql(node,"SET NOCOUNT ON; "+s,True,database)
        return (q(COL),sorted(q("SELECT CONCAT(n,'|',m) FROM dbo.bg_cluster_pk_pair;").splitlines()),q(SHAPE),q(STATS),q(IDENTITY),q(LAYOUT))
    def keep(node,database="dbcmp"):
        return sql(node,"SET NOCOUNT ON; SELECT n FROM dbo.bg_cluster_keep ORDER BY n; SELECT marker FROM dbo.bg_cluster_lab;",True,database)
    def protected(node):
        return sql(node,"""SET NOCOUNT ON;
SELECT object_id,name,type,create_date,modify_date FROM sys.objects WHERE object_id IN (OBJECT_ID('dbo.bg_cluster_keep'),OBJECT_ID('dbo.bg_cluster_lab')) ORDER BY object_id;
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
SELECT principal_id,name,type,owning_principal_id,default_schema_name,CONVERT(varchar(256),sid,2),authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;""",True)
    try:
        h.cmd(["docker","network","create","--label",h.LABEL,h.NETS[0]]);made=True
        src,_=h.launch("SqlServer","src");dst,_=h.launch("SqlServer","dst");assert [src,dst]==names and src!=dst
        for node,left,side in ((src,True,"source"),(dst,False,"target")):
            # Provision ordinary writer before test, unchanged thereafter.
            sql(node,f"""CREATE DATABASE dbcmp;
GO
ALTER DATABASE dbcmp SET COMPATIBILITY_LEVEL=160;
ALTER DATABASE dbcmp SET AUTO_CREATE_STATISTICS ON;
ALTER DATABASE dbcmp SET ALLOW_SNAPSHOT_ISOLATION ON;
CREATE LOGIN dbcmp_reader WITH PASSWORD='{h.READ}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_writer WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;
GRANT VIEW ANY DEFINITION TO dbcmp_reader,dbcmp_writer;
GO
USE dbcmp;
CREATE USER dbcmp_reader FOR LOGIN dbcmp_reader;
CREATE USER dbcmp_writer FOR LOGIN dbcmp_writer;
GRANT SELECT,VIEW DEFINITION,VIEW SECURITY DEFINITION TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.sql_expression_dependencies TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.synonyms TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.security_predicates TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.stats TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.stats_columns TO dbcmp_reader,dbcmp_writer;
GRANT SELECT ON OBJECT::sys.columns TO dbcmp_reader,dbcmp_writer;
GRANT ALTER TO dbcmp_writer;
CREATE TABLE dbo.bg_cluster_lab(marker varchar(64) NOT NULL); INSERT dbo.bg_cluster_lab VALUES ('{nonce}:{side}');
CREATE TABLE dbo.bg_cluster_keep(n int NOT NULL); INSERT dbo.bg_cluster_keep VALUES (17),(29);
CREATE TABLE dbo.bg_cluster_pk_pair(n int NOT NULL,m int NOT NULL) ON [PRIMARY];
INSERT dbo.bg_cluster_pk_pair(n,m) VALUES(19,3),(-2147483648,0),(-7,5),(2147483647,2147483647),(-7,3);
{DDL if left else ''}
GO
""",database="master")
        h.check(all(sql(n,"SET NOCOUNT ON; SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'));",True)=="16" for n in names),"two labelled SQL Server 2022 disposable databases")
        a,b=observe(src),observe(dst)
        h.check(a[0]==b[0] and a[0].startswith("1|n|56|56|4|10|0|0|") and a[0].splitlines()[1].startswith("2|m|56|56|4|10|0|0|"),"exact equivalent two native int NOT NULL columns")
        h.check(a[1]==b[1]==EXPECTED,"complete exact unique int values including extremes")
        h.check(a[2:4]==(CLUSTERED,PK_STATS),"source exact named clustered composite PK flags and backing index statistics")
        h.check("|".join(b[2].split("|")[:13])==HEAP and len(b[2].split("|"))==21 and b[3]=="none","destination independent ordinary heap with no statistics")
        h.check(a[4] and b[4] and a[5].startswith("1|") and b[5].startswith("0|"),"source clustered and target heap native physical layout observations")
        keep_before=(keep(src),keep(dst));protected_before=(protected(src),protected(dst))
        sql(dst,"BACKUP DATABASE dbcmp TO DISK=N'/var/opt/mssql/data/cluster-pk-pair.bak' WITH INIT,CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/cluster-pk-pair.bak' WITH CHECKSUM; RESTORE DATABASE bg_verify FROM DISK=N'/var/opt/mssql/data/cluster-pk-pair.bak' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bg_verify_cluster.mdf',MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bg_verify_cluster_log.ldf',CHECKSUM;",database="master")
        backup=observe(dst,"bg_verify")
        h.check(backup[:4]==b[:4] and keep(dst,"bg_verify")==keep_before[1],"actual target backup restored and verified")
        with h.relay_endpoint("SqlServer",src,h.NETS[0]) as sr,h.relay_endpoint("SqlServer",dst,h.NETS[0]) as dr,tempfile.TemporaryDirectory(prefix="ordinary-cluster-pk-pair-",dir=tmp) as work:
            port=h.freeport();env={**os.environ,"DBCOMPARE_WEB_PORT":str(port),"DBCOMPARE_WEB_CONTAINER":"0","DBCOMPARE_WEB_LOCAL_LAB":"1","DBCOMPARE_REVIEW_SECONDS":"30","DBCOMPARE_WEB_WORK":work}
            with open(Path(work)/"web.log","w+") as log:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=ROOT/"src/DbCompare.Web",env=env,stdout=log,stderr=log)
                try:
                    url=f"http://127.0.0.1:{port}";h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20);api=h.Api(url)
                    try:
                        api.connect("SqlServer",h.connection("SqlServer",sr,"dbcmp_reader",h.READ),h.connection("SqlServer",dr,"dbcmp_reader",h.READ))
                        def find():
                            status,page=api.req("ddl/page?filter=All&offset=0&limit=100&search=bg_cluster_pk_pair");assert status==200
                            found=[x["row"] for x in page["rows"] if x["row"]["key"]=={"kind":"Constraint","schema":"dbo","name":"PK_bg_cluster_pk_pair","parent":"bg_cluster_pk_pair"}];assert len(found)==1;return found[0]
                        api.compare("ddl");row=find();h.check(row["state"]=="SourceOnly" and row["selectable"],"ordinary clustered DESC named PK selectable")
                        selected=[row["differenceId"]];review=api.review("ddl",selected);status,plan=api.req("preview")
                        h.check(status==200 and review["eligible"] and not review["destructive"] and plan["requested"]==plan["included"]==selected and not plan["addedDependencies"] and len(plan["changes"])==1,"eligible single existing typed clustered PK review")
                        ddl=review["ddl"]
                        h.check(DDL in plan["script"] and DDL in ddl["sql"] and "Reviewed physical destination mismatch" in ddl["sql"] and ddl["tables"]==[{"schema":"dbo","table":"bg_cluster_pk_pair"}] and len(ddl["expectedDefinitions"])==3 and len(ddl["clusteredEvidenceSha256"])==64,"exact DESC clustered constraint/index SQL and bound physical evidence")
                        h.check(any("PRIMARY KEY CLUSTERED (ASC, DESC)" in w and "not a metadata-only change" in w for w in plan["warnings"]),"review explicitly warns about physical heap-to-clustered storage conversion")
                        h.check(review["planHash"]==plan["planSha256"] and plan["scriptSha256"]==hashlib.sha256(plan["script"].encode()).hexdigest(),"exact confirmed plan and script hash")
                        payload={"revisionId":review["revisionId"],"reviewHash":review["reviewHash"],"planHash":review["planHash"],"confirmation":review["confirmation"],"destructiveConfirmation":review.get("destructiveConfirmation"),"reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":True,"writer":h.connection("SqlServer",dr,"dbcmp_writer",h.WRITE)}
                        h.check(api.req("apply",payload)[0]==202,"normal reviewed physical clustered composite PK Apply accepted")
                        result=api.wait()["applyOutcome"];h.check(result["state"]=="committed" and result.get("changes")==1,"one typed clustered PK committed")
                        api.compare("ddl");h.check(find()["state"]=="Equal","fresh read-only product comparison equal")
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
        final=observe(dst)
        h.check(final[:4]==a[:4] and final[4]==b[4] and final[5].startswith("1|") and final[5]!=b[5],"commit exact named clustered composite PK, all original rows, same table identity and changed physical layout")
        h.check(observe(src)==a,"source data, catalog and physical layout unchanged")
        h.check((keep(src),keep(dst))==keep_before and (protected(src),protected(dst))==protected_before,"commit preserves sentinel and observed ACL")
        h.check(observe(dst,"bg_verify")==backup and keep(dst,"bg_verify")==keep_before[1],"restored backup unchanged")
    finally:
        for name in names:h.cleanup_container(name)
        if made:
            assert h.cmd(["docker","network","inspect",h.NETS[0],"--format",'{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(["docker","network","rm",h.NETS[0]])
    h.check(not h.cmd(["docker","ps","-a","--filter","label="+h.LABEL,"--format","{{.Names}}"]),"ordinary fixture containers removed")
    h.check(not h.cmd(["docker","network","ls","--filter","label="+h.LABEL,"--format","{{.Name}}"]),"ordinary fixture network removed")
    print(f"SQL Server ordinary clustered composite PK Web application checks: {h.N}",flush=True)

if __name__=="__main__":main()
