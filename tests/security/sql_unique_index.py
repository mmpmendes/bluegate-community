"""Disposable SQL Server 2022 standalone UNIQUE index, duplicate and identity rollback proof."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES=('one','other','ui','denied','duplicate','stale','source_stale','late','event','locked','identity','nullable','multi','desc','included','filtered','fillfactor','ignoredup','stats','indexed','checked','fkref','incoming','viewdep','synonym','colacl','owner','wrongtype','otherbig','existing','late_acl','late_view')
COMMON="""
SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;
"""
for t in TABLES:
    typ='bigint' if t=='wrongtype' else 'int'
    code_type='bigint' if t=='otherbig' else 'int'
    nullability='NULL' if t=='nullable' else 'NOT NULL'
    COMMON+=f"CREATE TABLE dbo.uq_ix_{t}(id {typ} {nullability},code {code_type} NULL); INSERT dbo.uq_ix_{t} VALUES(1,10),(2,NULL);\n"
COMMON+="""
CREATE NONCLUSTERED INDEX IX_uq_extra ON dbo.uq_ix_indexed(code ASC);
ALTER TABLE dbo.uq_ix_checked ADD CONSTRAINT CK_uq_index_base CHECK(id>=0);
CREATE TABLE dbo.uq_ix_parent(id int NOT NULL PRIMARY KEY NONCLUSTERED);
INSERT dbo.uq_ix_parent VALUES(1),(2);
ALTER TABLE dbo.uq_ix_fkref ADD CONSTRAINT FK_uq_index_base FOREIGN KEY(id) REFERENCES dbo.uq_ix_parent(id);
CREATE TABLE dbo.uq_ix_child(id int NOT NULL);
INSERT dbo.uq_ix_child VALUES(1);
GO
CREATE VIEW dbo.uq_ix_view AS SELECT id FROM dbo.uq_ix_viewdep;
GO
CREATE SYNONYM dbo.uq_ix_syn FOR dbo.uq_ix_synonym;
GRANT SELECT ON dbo.uq_ix_colacl(id) TO dbcmp_reader;
ALTER AUTHORIZATION ON OBJECT::dbo.uq_ix_owner TO dbcmp_writer;
GO
CREATE SCHEMA uq_owned AUTHORIZATION dbcmp_writer;
GO
CREATE TABLE uq_owned.heap(id int NOT NULL);
INSERT uq_owned.heap VALUES(1),(2);
GO
"""
SOURCE=""
for t in TABLES:
    key={'multi':'id ASC,code ASC','desc':'id DESC'}.get(t,'id ASC')
    extra={'included':' INCLUDE(code)','filtered':' WHERE code IS NOT NULL','fillfactor':' WITH(FILLFACTOR=90)','ignoredup':' WITH(IGNORE_DUP_KEY=ON)','stats':' WITH(STATISTICS_NORECOMPUTE=ON)'}.get(t,'')
    SOURCE+=f"CREATE UNIQUE NONCLUSTERED INDEX IX_uq_{t} ON dbo.uq_ix_{t}({key}){extra};\n"
SOURCE+="""
ALTER TABLE dbo.uq_ix_child ADD CONSTRAINT FK_uq_incoming FOREIGN KEY(id) REFERENCES dbo.uq_ix_incoming(id);
CREATE UNIQUE NONCLUSTERED INDEX IX_uq_owned ON uq_owned.heap(id ASC);
GO
"""
DEST="""
INSERT dbo.uq_ix_duplicate VALUES(1,30);
CREATE NONCLUSTERED INDEX IX_uq_existing ON dbo.uq_ix_existing(id);
GO
"""
DEST+="\n".join(f"GRANT ALTER ON dbo.uq_ix_{t} TO dbcmp_writer;" for t in TABLES if t!='denied')+"\nGO\n"
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,source_writer_connection,low_writer_connection,dbcmd,check,browser):
    engine="SqlServer"
    def sql(name,text,query=False,database="dbcmp"):return dbcmd(engine,name,text,query=query,database=database)
    def count(t,target=dst,database="dbcmp"):
        return sql(target,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.indexes WHERE name=N'IX_uq_"+t+"';",query=True,database=database)
    def rows(t,target=dst,database="dbcmp"):
        return sql(target,"SET NOCOUNT ON; SELECT CONCAT(id,':',COALESCE(CONVERT(varchar(20),code),'NULL')) FROM dbo.uq_ix_"+t+" ORDER BY id,code;",query=True,database=database)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(t):
        name='IX_uq_'+t
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search="+urllib.parse.quote(name));assert status==200
        rs=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rs)==1,t
        return rs[0]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x["selectable"] for x in rs),"SQL UNIQUE source-only index selected")
        r=api.review("ddl",[x["differenceId"] for x in rs]);check(r["eligible"]==auto,"SQL UNIQUE exact eligibility: "+",".join(names))
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"SQL UNIQUE exact reviewed/download SQL")
        if auto:
            check(len(p["requested"])==len(p["included"])==1 and not p["addedDependencies"],"SQL UNIQUE logical selection only")
            check("IGNORE_DUP_KEY=OFF" in p["script"] and "IGNORE_DUP_KEY=OFF" in r["ddl"]["sql"],"SQL UNIQUE duplicate handling explicit OFF")
            check(r["ddl"]["tables"]==[{"schema":"dbo","table":"uq_ix_"+names[0]}],"SQL UNIQUE exact locked table")
        return r,p
    compare()
    for t in ("nullable","multi","desc","included","filtered","indexed","checked","fkref","incoming","viewdep","synonym","colacl","wrongtype","otherbig","owned"):
        r,_=review(t,auto=False);api.apply(r,writer_connection,"export-only")
    for t in ("fillfactor","ignoredup","stats","owner","existing"):
        check(not lookup(t)["selectable"],"SQL UNIQUE special options/owner/replacement blocked")
    r,_=review("one","other",auto=False);api.apply(r,writer_connection,"export-only")
    r,p=review("one")
    check("CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_one] ON [dbo].[uq_ix_one] ([id] ASC)" in p["script"] and "IX_uq_other" not in p["script"] and "ALTER COLUMN" not in p["script"],"SQL UNIQUE exact selective command without nullability change")
    # Configured source endpoint is refused before opening a writing connection.
    status,problem=api.req("apply",{"revisionId":r["revisionId"],"reviewHash":r["reviewHash"],"planHash":r["planHash"],"confirmation":r["confirmation"],"reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":True,"writer":source_writer_connection})
    check(status==409 and count("one")=="0" and count("one",src)=="1","SQL UNIQUE configured source writer rejected")
    compare();r,_=review("one");low=api.apply(r,low_writer_connection,"rejected");check("ddl_trigger_visibility" in low["code"] and count("one")=="0","SQL UNIQUE writer missing complete server metadata blocked before mutation")
    before=rows("one");check(before=="1:10\n2:NULL" and rows("one",src)==before,"SQL UNIQUE source/target existing rows before apply")
    compare();r,_=review("one");api.apply(r,writer_connection,"committed");compare()
    check(lookup("one")["state"]=="Equal" and lookup("other")["state"]=="SourceOnly","SQL UNIQUE selected equal/unselected preserved")
    check(count("one")=="1" and count("other")=="0" and count("one",src)=="1" and rows("one")==before and rows("one",src)==before,"SQL UNIQUE source and existing data intact")
    native=sql(dst,"SET NOCOUNT ON; SELECT CONCAT(i.type_desc,'|',i.is_unique,'|',i.is_primary_key,'|',i.is_unique_constraint,'|',i.has_filter,'|',i.ignore_dup_key,'|',ic.is_descending_key,'|',c.is_nullable,'|',USER_NAME(s.principal_id),'|',COUNT(*) OVER()) FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.name=N'IX_uq_one';",query=True)
    check(native=="NONCLUSTERED|1|0|0|0|0|0|0|dbo|1","SQL UNIQUE exact independent index flags, inherited dbo owner and NOT NULL")
    future=sql(dst,"SET NOCOUNT ON; BEGIN TRY INSERT dbo.uq_ix_one VALUES(1,99); SELECT 'unexpected'; END TRY BEGIN CATCH SELECT ERROR_NUMBER(); END CATCH;",query=True)
    check(future in ("2601","2627") and rows("one")==before,"SQL UNIQUE later duplicate INSERT also rejected; original rows unchanged")
    compare();r,_=review("denied");result=api.apply(r,writer_connection,"rolled_back");check(count("denied")=="0" and "ddl_body" in result["code"],"SQL UNIQUE writer without ALTER actual rollback")
    duplicate=rows("duplicate");compare();r,_=review("duplicate");result=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:sql_1505" in result["code"] and count("duplicate")=="0" and rows("duplicate")==duplicate,"SQL UNIQUE real duplicate violation rollback without row changes")
    sql(dst,"DELETE dbo.uq_ix_duplicate WHERE id=1 AND code=30;")
    compare();r,_=review("duplicate");api.apply(r,writer_connection,"committed");compare()
    check(count("duplicate")=="1" and lookup("duplicate")["state"]=="Equal","SQL UNIQUE only fresh reviewed retry after explicit fixture data repair")
    compare();r,_=review("stale");sql(dst,"ALTER TABLE dbo.uq_ix_stale ADD late int NULL;")
    api.apply(r,writer_connection,"rejected");check(count("stale")=="0","SQL UNIQUE stale destination rejected")
    compare();r,_=review("source_stale");sql(src,"DROP INDEX IX_uq_source_stale ON dbo.uq_ix_source_stale; CREATE UNIQUE NONCLUSTERED INDEX IX_uq_source_stale ON dbo.uq_ix_source_stale(id DESC);")
    api.apply(r,writer_connection,"rejected");check(count("source_stale")=="0","SQL UNIQUE stale source rejected")
    compare();r,_=review("late");sql(dst,"CREATE NONCLUSTERED INDEX IX_uq_late ON dbo.uq_ix_late(id ASC);")
    api.apply(r,writer_connection,"rejected");check(sql(dst,"SET NOCOUNT ON; SELECT is_unique FROM sys.indexes WHERE name=N'IX_uq_late';",query=True)=="0","SQL UNIQUE late index name collision preserved")
    compare();r,_=review("late_acl");sql(dst,"GRANT SELECT ON dbo.uq_ix_late_acl(id) TO dbcmp_reader;")
    api.apply(r,writer_connection,"rejected");check(count("late_acl")=="0","SQL UNIQUE late column ACL rejected")
    compare();r,_=review("late_acl",auto=False);api.apply(r,writer_connection,"export-only")
    compare();r,_=review("late_view");sql(dst,"CREATE VIEW dbo.uq_ix_late_dep AS SELECT id FROM dbo.uq_ix_late_view;\nGO")
    api.apply(r,writer_connection,"rejected");check(count("late_view")=="0","SQL UNIQUE late static view dependency rejected")
    compare();r,_=review("late_view",auto=False);api.apply(r,writer_connection,"export-only")
    compare();r,_=review("locked");errors=[]
    def holder():
        try:sql(dst,"BEGIN TRAN; SELECT COUNT(*) FROM dbo.uq_ix_locked WITH(TABLOCKX,HOLDLOCK); WAITFOR DELAY '00:00:15'; ROLLBACK;")
        except Exception as e:errors.append(str(e))
    thread=threading.Thread(target=holder);thread.start()
    try:
        until=time.monotonic()+8
        while time.monotonic()<until:
            if sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_associated_entity_id=OBJECT_ID(N'dbo.uq_ix_locked') AND request_mode='X' AND request_status='GRANT';",query=True)!="0":break
            time.sleep(.1)
        else:raise RuntimeError("disposable SQL table lock not established")
        result=api.apply(r,writer_connection,"rejected")
        check("locks" in result["code"] and count("locked")=="0","SQL UNIQUE concurrent table lock rejected")
    finally:thread.join(timeout=25)
    check(not thread.is_alive() and not errors,"SQL UNIQUE disposable lock released")
    compare();r,_=review("event")
    sql(dst,"CREATE TRIGGER uq_index_spy ON ALL SERVER FOR CREATE_INDEX AS BEGIN INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO",database="master")
    try:
        api.apply(r,writer_connection,"rejected");check(count("event")=="0" and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","SQL UNIQUE late server DDL trigger blocked")
    finally:sql(dst,"DROP TRIGGER uq_index_spy ON ALL SERVER;",database="master")
    api.close();browser()
    check(count("ui")=="1" and rows("ui")==rows("ui",src)=="1:10\n2:NULL","SQL UNIQUE Chrome commit and unchanged rows")
    # Last: replace only the disposable target database with an exact backup
    # clone on the same SQL Server endpoint, retaining original database id.
    # The configured endpoint and logical catalog match the approved plan,
    # but the observed physical database id changes. No real data is involved.
    api=api_type(api_url);api.connect(engine,source_connection,target_connection);compare();r,_=review("identity")
    oldid=sql(dst,"SET NOCOUNT ON; SELECT DB_ID(N'dbcmp');",query=True,database="master")
    names=sql(dst,"SET NOCOUNT ON; SELECT name FROM sys.database_files ORDER BY file_id;",query=True).splitlines()
    check(names==["dbcmp","dbcmp_log"],"SQL UNIQUE disposable backup logical names verified")
    sql(dst,"BACKUP DATABASE [dbcmp] TO DISK=N'/var/opt/mssql/data/bluegate-uq-fixture.bak' WITH COPY_ONLY, INIT, CHECKSUM;",database="master")
    sql(dst,"ALTER DATABASE [dbcmp] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; ALTER DATABASE [dbcmp] MODIFY NAME=[dbcmp_original]; ALTER DATABASE [dbcmp_original] SET MULTI_USER;\nGO\nRESTORE DATABASE [dbcmp] FROM DISK=N'/var/opt/mssql/data/bluegate-uq-fixture.bak' WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bluegate-uq-replacement.mdf', MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bluegate-uq-replacement.ldf', RECOVERY;\nGO",database="master")
    newid=sql(dst,"SET NOCOUNT ON; SELECT DB_ID(N'dbcmp');",query=True,database="master")
    check(newid!=oldid,"SQL UNIQUE actual destination database id replaced in disposable lab")
    result=api.apply(r,writer_connection,"rejected")
    check(result["code"]=="endpoint_changed" and count("identity")==count("identity",database="dbcmp_original")=="0" and rows("identity")==rows("identity",database="dbcmp_original"),"SQL UNIQUE physical identity changed under same logical catalog: reject both destinations")
    api.close()
