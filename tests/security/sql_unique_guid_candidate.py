"""Gate-off native GUID UNIQUE evidence on the existing owned disposable lab only."""
import hashlib
import urllib.parse
import urllib.request

COMMON = """
SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;
CREATE TABLE dbo.uq_guid_one(id uniqueidentifier NOT NULL,code int NULL);
CREATE TABLE dbo.uq_guid_dup(id uniqueidentifier NOT NULL,code int NULL);
CREATE TABLE dbo.uq_guid_other(id uniqueidentifier NOT NULL,code int NULL);
INSERT dbo.uq_guid_one VALUES('00000000-0000-0000-0000-000000000001',10),('00000000-0000-0000-0000-000000000002',NULL);
INSERT dbo.uq_guid_dup SELECT * FROM dbo.uq_guid_one;
INSERT dbo.uq_guid_other SELECT * FROM dbo.uq_guid_one;
"""

def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,dbcmd,check):
    def sql(name,text,query=False): return dbcmd('SqlServer',name,text,query=query,database='dbcmp')
    def statement(t):
        assert t in ('one','dup','other')
        return f'CREATE UNIQUE NONCLUSTERED INDEX IX_uq_guid_{t} ON dbo.uq_guid_{t}(id ASC) WITH(IGNORE_DUP_KEY=OFF);'
    def indexes(n,t):
        assert t in ('one','dup','other')
        return sql(n,f"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.uq_guid_{t}') AND name=N'IX_uq_guid_{t}';",True)
    def rows(n,t):
        assert t in ('one','dup','other')
        return sql(n,f"SET NOCOUNT ON; SELECT CONCAT(CONVERT(varchar(36),id),':',COALESCE(CONVERT(varchar(20),code),'NULL')) FROM dbo.uq_guid_{t} ORDER BY id,code;",True)
    def shape(n,t):
        assert t in ('one','dup','other')
        return sql(n,f"SET NOCOUNT ON; SELECT CONCAT(t.object_id,'|',c.column_id,'|',SCHEMA_NAME(ty.schema_id),'|',ty.name,'|',c.max_length,'|',c.precision,'|',c.scale,'|',c.is_nullable,'|',c.is_rowguidcol,'|',COALESCE(c.collation_name,'NULL'),'|',USER_NAME(s.principal_id),'|',(SELECT COUNT(*) FROM sys.indexes i WHERE i.object_id=t.object_id AND i.index_id=0)) FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id AND c.name=N'id' JOIN sys.types ty ON ty.user_type_id=c.user_type_id WHERE t.object_id=OBJECT_ID(N'dbo.uq_guid_{t}');",True)
    sql(src,COMMON+'\n'.join(statement(t) for t in ('one','dup','other')))
    sql(dst,COMMON+"INSERT dbo.uq_guid_dup VALUES('00000000-0000-0000-0000-000000000001',30); GRANT ALTER ON dbo.uq_guid_one TO dbcmp_writer;")
    initial={(n,t):(rows(n,t),shape(n,t),indexes(n,t)) for n in (src,dst) for t in ('one','dup','other')}
    check(all(v[1].split('|',2)[2]=='sys|uniqueidentifier|16|0|0|0|0|NULL|dbo|1' for v in initial.values()),'SQL GUID native ordinary heap shape both endpoints')
    check(all(initial[(src,t)][2]=='1' and initial[(dst,t)][2]=='0' for t in ('one','dup','other')),'SQL GUID source only exact index inventory')
    check(initial[(src,'one')][0]==initial[(dst,'one')][0],'SQL GUID original rows equivalent')
    api=api_type(api_url);api.connect('SqlServer',source_connection,target_connection);api.compare('ddl')
    name='IX_uq_guid_one'
    status,result=api.req('ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search='+urllib.parse.quote(name));assert status==200
    matching=[x['row'] for x in result['rows'] if x['row']['key']['name']==name];assert len(matching)==1
    check(matching[0]['selectable'],'SQL GUID source-only manual export remains selectable')
    r=api.review('ddl',[matching[0]['differenceId']]);check(r['eligible'] is False,'SQL GUID product automatic apply gate remains off')
    status,p=api.req('preview');assert status==200
    req=urllib.request.Request(api.url+'/api/export/sql?hash='+p['planSha256'],headers={'X-DbCompare-Client':'web-v1','X-DbCompare-Token':api.token})
    with api.op.open(req,timeout=10) as response: exact=response.read()
    check(exact==p['script'].encode() and hashlib.sha256(exact).hexdigest()==p['scriptSha256'],'SQL GUID preview/download exact bytes')
    check('CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_guid_one] ON [dbo].[uq_guid_one] ([id] ASC)' in p['script'] and 'ALTER COLUMN' not in p['script'],'SQL GUID reviewed manual SQL exact scope')
    api.apply(r,writer_connection,'export-only')
    check(all((rows(n,t),shape(n,t),indexes(n,t))==v for (n,t),v in initial.items()),'SQL GUID refused product mutation leaves both endpoints intact')
    # The following native operations are an independent administrative semantics oracle,
    # not a product writer or a claim that the application can execute this class.
    sql(dst,statement('one'))
    check(indexes(dst,'one')=='1' and rows(dst,'one')==initial[(dst,'one')][0] and shape(dst,'one')==initial[(dst,'one')][1],'SQL GUID native creation preserves heap and original rows')
    flags=sql(dst,"SET NOCOUNT ON; SELECT CONCAT(i.type_desc,'|',i.is_unique,'|',i.is_primary_key,'|',i.is_unique_constraint,'|',i.has_filter,'|',i.ignore_dup_key,'|',i.is_disabled,'|',ic.is_descending_key,'|',ic.key_ordinal,'|',ic.is_included_column,'|',ic.partition_ordinal,'|',COUNT(*) OVER()) FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id WHERE i.object_id=OBJECT_ID(N'dbo.uq_guid_one') AND i.name=N'IX_uq_guid_one';",True)
    check(flags=='NONCLUSTERED|1|0|0|0|0|0|0|1|0|0|1','SQL GUID native independent UNIQUE ASC index flags')
    err=sql(dst,"SET NOCOUNT ON; BEGIN TRY INSERT dbo.uq_guid_one VALUES('00000000-0000-0000-0000-000000000001',99); SELECT 'unexpected'; END TRY BEGIN CATCH SELECT ERROR_NUMBER(); END CATCH;",True)
    check(err in ('2601','2627') and rows(dst,'one')==initial[(dst,'one')][0],'SQL GUID future duplicate refused without row change')
    err=sql(dst,'SET NOCOUNT ON; BEGIN TRY BEGIN TRAN; '+statement('dup')+" COMMIT; SELECT 'unexpected'; END TRY BEGIN CATCH IF @@TRANCOUNT>0 ROLLBACK; SELECT ERROR_NUMBER(); END CATCH;",True)
    check(err=='1505' and (rows(dst,'dup'),shape(dst,'dup'),indexes(dst,'dup'))==initial[(dst,'dup')],'SQL GUID native duplicate creation rolled back')
    check(all((rows(src,t),shape(src,t),indexes(src,t))==initial[(src,t)] for t in ('one','dup','other')),'SQL GUID source unchanged after native operations')
    check((rows(dst,'other'),shape(dst,'other'),indexes(dst,'other'))==initial[(dst,'other')],'SQL GUID unselected target unchanged')
