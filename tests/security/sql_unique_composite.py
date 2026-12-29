"""Disposable SQL Server 2022 two-column NOT NULL int standalone UNIQUE proof."""
import hashlib, urllib.parse, urllib.request, threading, time
TABLES=('one','other','ui','duplicate','stale','source_stale','denied','locked','nullable','desc','three','included','filtered','fillfactor','indexed','checked','wrongtype','late_acl','event')
COMMON="SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;\n"
for t in TABLES:
    kind='bigint' if t=='wrongtype' else 'int';nullable='NULL' if t=='nullable' else 'NOT NULL'
    COMMON+=f"CREATE TABLE dbo.cuq_{t}(id int NOT NULL,code {kind} {nullable},payload int NOT NULL); INSERT dbo.cuq_{t} VALUES(1,10,101),(1,11,102),(2,10,103);\n"
COMMON+="CREATE NONCLUSTERED INDEX IX_cuq_extra ON dbo.cuq_indexed(payload ASC); ALTER TABLE dbo.cuq_checked ADD CONSTRAINT CK_cuq CHECK(id>=0);\nGO\n"
SOURCE=''
for t in TABLES:
    keys={'desc':'code DESC,id ASC','three':'code ASC,id ASC,payload ASC'}.get(t,'code ASC,id ASC')
    extra={'included':' INCLUDE(payload)','filtered':' WHERE code>0','fillfactor':' WITH(FILLFACTOR=90)'}.get(t,'')
    SOURCE+=f"CREATE UNIQUE NONCLUSTERED INDEX IX_cuq_{t} ON dbo.cuq_{t}({keys}){extra};\n"
DEST="INSERT dbo.cuq_duplicate VALUES(1,10,999);\n"+"\n".join(f"GRANT ALTER ON dbo.cuq_{t} TO dbcmp_writer;" for t in TABLES if t!='denied')+'\nGO\n'
def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,source_writer_connection,low_writer_connection,dbcmd,check,browser):
    engine='SqlServer'
    def sql(name,text,query=False,database='dbcmp'):return dbcmd(engine,name,text,query=query,database=database)
    def count(t,target=dst):return sql(target,f"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.cuq_{t}') AND name=N'IX_cuq_{t}';",query=True)
    def rows(t,target=dst):return sql(target,f"SET NOCOUNT ON; SELECT CONCAT(id,':',code,':',payload) FROM dbo.cuq_{t} ORDER BY id,code,payload;",query=True)
    def heap(t,target=dst):return sql(target,f"SET NOCOUNT ON; SELECT CONCAT(t.object_id,'|',t.schema_id,'|',COALESCE(CONVERT(varchar(20),t.principal_id),'NULL'),'|',USER_NAME(s.principal_id),'|',c.column_id,'|',c.name,'|',c.is_nullable,'|',TYPE_NAME(c.user_type_id),'|',(SELECT COUNT(*) FROM sys.key_constraints k WHERE k.parent_object_id=t.object_id),'|',(SELECT COUNT(*) FROM sys.indexes i WHERE i.object_id=t.object_id AND i.index_id=0)) FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id WHERE t.object_id=OBJECT_ID(N'dbo.cuq_{t}') ORDER BY c.column_id;",query=True)
    def index_state(t,target=dst):return sql(target,f"SET NOCOUNT ON; SELECT CONCAT(i.type_desc COLLATE DATABASE_DEFAULT,'|',i.is_unique,'|',i.is_primary_key,'|',i.is_unique_constraint,'|',i.has_filter,'|',i.ignore_dup_key,'|',i.is_disabled,'|',ic.key_ordinal,'|',ic.is_descending_key,'|',ic.is_included_column,'|',ic.partition_ordinal,'|',c.name COLLATE DATABASE_DEFAULT,'|',c.is_nullable,'|',TYPE_NAME(c.user_type_id) COLLATE DATABASE_DEFAULT) FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=OBJECT_ID(N'dbo.cuq_{t}') AND i.name=N'IX_cuq_{t}' ORDER BY ic.key_ordinal;",query=True)
    sql(src,COMMON+SOURCE);sql(dst,COMMON+DEST)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare('ddl')
    def lookup(t):
        name='IX_cuq_'+t
        status,result=api.req('ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search='+urllib.parse.quote(name));assert status==200
        rs=[x['row'] for x in result['rows'] if x['row']['key']['name']==name];assert len(rs)==1,t;return rs[0]
    def review(*names,auto=True):
        rs=[lookup(n) for n in names];check(all(x['selectable'] for x in rs),'SQL composite UNIQUE source-only selection')
        r=api.review('ddl',[x['differenceId'] for x in rs]);check(r['eligible']==auto,'SQL composite UNIQUE eligibility: '+','.join(names))
        status,p=api.req('preview');assert status==200
        req=urllib.request.Request(api.url+'/api/export/sql?hash='+p['planSha256'],headers={'X-DbCompare-Client':'web-v1','X-DbCompare-Token':api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p['script'].encode() and hashlib.sha256(exact).hexdigest()==p['scriptSha256'],'SQL composite UNIQUE exact reviewed/download SQL')
        if auto:
            check(len(p['requested'])==len(p['included'])==1 and not p['addedDependencies'],'SQL composite UNIQUE single selection')
            check('IGNORE_DUP_KEY=OFF' in p['script'] and 'IGNORE_DUP_KEY=OFF' in r['ddl']['sql'],'SQL composite UNIQUE duplicate semantics explicit OFF')
            check(r['ddl']['tables']==[{'schema':'dbo','table':'cuq_'+names[0]}],'SQL composite UNIQUE exact locked table')
        return r,p
    compare()
    for t in ('nullable','desc','three','included','filtered','indexed','checked','wrongtype'):
        r,_=review(t,auto=False);api.apply(r,writer_connection,'export-only');check(count(t)=='0','SQL composite UNIQUE unproven variants untouched')
    check(not lookup('fillfactor')['selectable'] and count('fillfactor')=='0','SQL composite UNIQUE special index option blocked')
    r,_=review('one','other',auto=False);api.apply(r,writer_connection,'export-only')
    r,p=review('one');check('CREATE UNIQUE NONCLUSTERED INDEX [IX_cuq_one] ON [dbo].[cuq_one] ([code] ASC, [id] ASC)' in p['script'] and 'two-column UNIQUE validates the ordered tuple' in p['script'] and 'ALTER COLUMN' not in p['script'],'SQL composite UNIQUE exact ordered keys and native tuple warning')
    status,_=api.req('apply',{'revisionId':r['revisionId'],'reviewHash':r['reviewHash'],'planHash':r['planHash'],'confirmation':r['confirmation'],'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'writer':source_writer_connection})
    check(status==409 and count('one')=='0' and count('one',src)=='1','SQL composite UNIQUE source writer refused')
    compare();r,_=review('one');low=api.apply(r,low_writer_connection,'rejected');check('ddl_trigger_visibility' in low['code'] and count('one')=='0','SQL composite UNIQUE writer metadata incomplete rejected')
    before=rows('one');before_heap=heap('one');source_heap=heap('one',src);source_index=index_state('one',src)
    check(before==rows('one',src)=='1:10:101\n1:11:102\n2:10:103','SQL composite UNIQUE individually repeated keys initially valid')
    compare();r,_=review('one');api.apply(r,writer_connection,'committed');compare()
    check(lookup('one')['state']=='Equal' and lookup('other')['state']=='SourceOnly','SQL composite UNIQUE selected equal, unselected remains absent')
    expected='NONCLUSTERED|1|0|0|0|0|0|1|0|0|0|code|0|int\nNONCLUSTERED|1|0|0|0|0|0|2|0|0|0|id|0|int'
    check(index_state('one')==source_index==expected,'SQL composite UNIQUE native exact key ordinal, ASC, flags and NOT NULL')
    check(rows('one')==rows('one',src)==before and heap('one')==before_heap and heap('one',src)==source_heap and count('other')=='0','SQL composite UNIQUE same rows, original heap identity and unselected')
    future=sql(dst,"SET NOCOUNT ON; BEGIN TRY INSERT dbo.cuq_one VALUES(1,10,999); SELECT 'unexpected'; END TRY BEGIN CATCH SELECT ERROR_NUMBER(); END CATCH;",query=True)
    check(future in ('2601','2627') and rows('one')==before,'SQL composite UNIQUE future full tuple duplicate rejected')
    accepted=sql(dst,"SET NOCOUNT ON; BEGIN TRAN; INSERT dbo.cuq_one VALUES(2,11,999); SELECT COUNT(*) FROM dbo.cuq_one WHERE id=2 AND code=11; ROLLBACK;",query=True)
    check(accepted=='1' and rows('one')==before,'SQL composite UNIQUE individually repeated key members allowed')
    dup=rows('duplicate');dup_heap=heap('duplicate');dup_source=rows('duplicate',src);compare();r,_=review('duplicate');rolled=api.apply(r,writer_connection,'rolled_back')
    check('ddl_body:sql_1505' in rolled['code'] and count('duplicate')=='0' and rows('duplicate')==dup and heap('duplicate')==dup_heap and rows('duplicate',src)==dup_source,'SQL composite UNIQUE duplicate tuple rollback all rows and native metadata intact')
    api.assert_consumed(r,writer_connection);sql(dst,'DELETE dbo.cuq_duplicate WHERE id=1 AND code=10 AND payload=999;');compare();r,_=review('duplicate');api.apply(r,writer_connection,'committed');compare()
    check(lookup('duplicate')['state']=='Equal' and rows('duplicate')==dup_source,'SQL composite UNIQUE explicit fixture repair and fresh review committed')
    compare();r,_=review('denied');result=api.apply(r,writer_connection,'rolled_back');check('ddl_body' in result['code'] and count('denied')=='0','SQL composite UNIQUE writer lacks ALTER, rollback')
    compare();r,_=review('stale');sql(dst,'ALTER TABLE dbo.cuq_stale ALTER COLUMN code int NULL;');api.apply(r,writer_connection,'rejected');check(count('stale')=='0','SQL composite UNIQUE late destination nullability drift rejected')
    compare();r,_=review('source_stale');sql(src,'DROP INDEX IX_cuq_source_stale ON dbo.cuq_source_stale; CREATE UNIQUE NONCLUSTERED INDEX IX_cuq_source_stale ON dbo.cuq_source_stale(id ASC,code ASC);');api.apply(r,writer_connection,'rejected');check(count('source_stale')=='0','SQL composite UNIQUE late source key order drift rejected')
    compare();r,_=review('late_acl');sql(dst,'GRANT SELECT ON dbo.cuq_late_acl(code) TO dbcmp_reader;');api.apply(r,writer_connection,'rejected');check(count('late_acl')=='0','SQL composite UNIQUE late column ACL rejected')
    compare();r,_=review('locked');errors=[];locked_rows=rows('locked')
    def holder():
        try:sql(dst,"BEGIN TRAN; SELECT COUNT(*) FROM dbo.cuq_locked WITH(TABLOCKX,HOLDLOCK); WAITFOR DELAY '00:00:15'; ROLLBACK;")
        except Exception as e:errors.append(str(e))
    thread=threading.Thread(target=holder);thread.start()
    try:
        until=time.monotonic()+8
        while time.monotonic()<until:
            if sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_associated_entity_id=OBJECT_ID(N'dbo.cuq_locked') AND request_mode='X' AND request_status='GRANT';",query=True)!='0':break
            time.sleep(.1)
        else:raise RuntimeError('disposable table lock not established')
        result=api.apply(r,writer_connection,'rejected');check('locks' in result['code'] and count('locked')=='0','SQL composite UNIQUE concurrent table lock rejected')
    finally:thread.join(timeout=25)
    check(not thread.is_alive() and not errors and rows('locked')==locked_rows,'SQL composite UNIQUE disposable lock released and rows intact')
    compare();r,_=review('event')
    sql(dst,"CREATE TRIGGER cuq_test_ddl ON ALL SERVER FOR CREATE_INDEX AS BEGIN SET NOCOUNT ON; END;\nGO",database="master")
    try:
        api.apply(r,writer_connection,'rejected');check(count('event')=='0','SQL composite UNIQUE late server DDL trigger blocked')
    finally:sql(dst,"DROP TRIGGER cuq_test_ddl ON ALL SERVER;",database="master")
    api.close();ui_heap=heap('ui');ui_src_heap=heap('ui',src);browser()
    check(index_state('ui')==index_state('ui',src)==expected and rows('ui')==rows('ui',src)==before and heap('ui')==ui_heap and heap('ui',src)==ui_src_heap and count('other')=='0','SQL composite UNIQUE browser exact commit and metadata preserved')
