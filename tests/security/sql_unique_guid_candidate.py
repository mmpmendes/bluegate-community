"""Reviewed SQL Server GUID UNIQUE application; existing owned disposable lab only."""
import hashlib
import urllib.parse
import urllib.request

TABLES=('one','dup','other','ui','denied','stale','nullable','desc','rowguid','compound','otherguid','filtered')
GUID1='00000000-0000-0000-0000-000000000001'
GUID2='00000000-0000-0000-0000-000000000002'
SETTINGS='SET ANSI_NULLS ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;'

def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,source_writer_connection,low_writer_connection,dbcmd,check,browser):
    def suffix(t):
        assert t in TABLES
        return t
    def sql(name,text,query=False): return dbcmd('SqlServer',name,text,query=query,database='dbcmp')
    def statement(t):
        suffix(t)
        key={'desc':'id DESC','compound':'id ASC,code ASC'}.get(t,'id ASC')
        where=' WHERE code IS NOT NULL' if t=='filtered' else ''
        return f'CREATE UNIQUE NONCLUSTERED INDEX IX_uq_guid_{t} ON dbo.uq_guid_{t}({key}){where} WITH(IGNORE_DUP_KEY=OFF);'
    def indexes(n,t):
        return sql(n,f"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.uq_guid_{suffix(t)}') AND name=N'IX_uq_guid_{t}';",True)
    def rows(n,t):
        extra=",':',CONVERT(varchar(36),extra)" if t=='otherguid' else ''
        return sql(n,f"SET NOCOUNT ON; SELECT CONCAT(CONVERT(varchar(36),id),':',COALESCE(CONVERT(varchar(20),code),'NULL'){extra}) FROM dbo.uq_guid_{suffix(t)} ORDER BY id,code;",True)
    def shape(n,t):
        return sql(n,f"SET NOCOUNT ON; SELECT CONCAT(t.object_id,'|',c.column_id,'|',SCHEMA_NAME(ty.schema_id),'|',ty.name,'|',c.max_length,'|',c.precision,'|',c.scale,'|',c.is_nullable,'|',c.is_rowguidcol,'|',COALESCE(c.collation_name,'NULL'),'|',USER_NAME(s.principal_id),'|',(SELECT COUNT(*) FROM sys.indexes i WHERE i.object_id=t.object_id AND i.index_id=0)) FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id AND c.name=N'id' JOIN sys.types ty ON ty.user_type_id=c.user_type_id WHERE t.object_id=OBJECT_ID(N'dbo.uq_guid_{suffix(t)}');",True)
    def index_state(n,t):
        return sql(n,f"SET NOCOUNT ON; SELECT CONCAT(i.object_id,'|',i.index_id,'|',i.type_desc,'|',i.is_unique,'|',i.is_primary_key,'|',i.is_unique_constraint,'|',i.has_filter,'|',i.ignore_dup_key,'|',i.is_disabled,'|',ic.is_descending_key,'|',ic.key_ordinal,'|',ic.is_included_column,'|',ic.partition_ordinal,'|',COUNT(*) OVER()) FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id=ic.object_id AND i.index_id=ic.index_id WHERE i.object_id=OBJECT_ID(N'dbo.uq_guid_{suffix(t)}') AND i.name=N'IX_uq_guid_{t}' ORDER BY ic.key_ordinal;",True)
    def columns(n,t):
        return sql(n,f"SET NOCOUNT ON; SELECT CONCAT(c.column_id,'|',c.name,'|',SCHEMA_NAME(ty.schema_id),'|',ty.name,'|',c.max_length,'|',c.precision,'|',c.scale,'|',c.is_nullable,'|',c.is_rowguidcol,'|',c.is_identity,'|',c.is_computed,'|',COALESCE(c.collation_name,'NULL'),'|',c.default_object_id,'|',c.rule_object_id) FROM sys.columns c JOIN sys.types ty ON ty.user_type_id=c.user_type_id WHERE c.object_id=OBJECT_ID(N'dbo.uq_guid_{suffix(t)}') ORDER BY c.column_id;",True)
    def state(n,t):return (rows(n,t),shape(n,t),indexes(n,t),index_state(n,t),columns(n,t))
    common=[SETTINGS]
    for t in TABLES:
        nullability='NULL' if t=='nullable' else 'NOT NULL'
        rowguid=' ROWGUIDCOL' if t=='rowguid' else ''
        code='int NOT NULL' if t=='compound' else 'int NULL'
        extra=',extra uniqueidentifier NOT NULL' if t=='otherguid' else ''
        common.append(f'CREATE TABLE dbo.uq_guid_{t}(id uniqueidentifier {nullability}{rowguid},code {code}{extra});')
        values=f"('{GUID1}',10"+(f",'{GUID2}'" if t=='otherguid' else '')+f"),('{GUID2}',"+('20' if t=='compound' else 'NULL')+(f",'{GUID1}'" if t=='otherguid' else '')+");"
        common.append(f'INSERT dbo.uq_guid_{t} VALUES'+values)
    sql(src,'\n'.join(common+[statement(t) for t in TABLES]))
    sql(dst,'\n'.join(common+[f"INSERT dbo.uq_guid_dup VALUES('{GUID1}',30);"]+[f'GRANT ALTER ON dbo.uq_guid_{t} TO dbcmp_writer;' for t in TABLES if t!='denied']))
    initial={(n,t):state(n,t) for n in (src,dst) for t in TABLES}
    check(all(initial[(n,t)][1].split('|',2)[2]=='sys|uniqueidentifier|16|0|0|0|0|NULL|dbo|1' for n in (src,dst) for t in ('one','dup','other','ui','denied','stale')),'SQL GUID native ordinary heap shape both endpoints')
    check(all(initial[(src,t)][2]=='1' and initial[(dst,t)][2]=='0' for t in TABLES),'SQL GUID source-only exact index inventory')
    check(initial[(src,'one')][0]==initial[(dst,'one')][0],'SQL GUID original rows equivalent')
    api=api_type(api_url);api.connect('SqlServer',source_connection,target_connection)
    def compare():api.compare('ddl')
    def lookup(t):
        name='IX_uq_guid_'+suffix(t)
        status,result=api.req('ddl/page?filter=All&offset=0&limit=100&objectKind=Index&search='+urllib.parse.quote(name));assert status==200
        matching=[x['row'] for x in result['rows'] if x['row']['key']['name']==name];assert len(matching)==1
        return matching[0]
    def review(*names,eligible=True):
        rs=[lookup(t) for t in names];check(all(x['selectable'] for x in rs),'SQL GUID selected only '+','.join(names))
        r=api.review('ddl',[x['differenceId'] for x in rs]);check(r['eligible'] is eligible,'SQL GUID exact reviewed eligibility '+','.join(names))
        status,p=api.req('preview');assert status==200
        req=urllib.request.Request(api.url+'/api/export/sql?hash='+p['planSha256'],headers={'X-DbCompare-Client':'web-v1','X-DbCompare-Token':api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p['script'].encode() and hashlib.sha256(exact).hexdigest()==p['scriptSha256'],'SQL GUID preview/download exact bytes')
        if eligible:
            t=names[0]
            check(len(names)==len(p['requested'])==len(p['included'])==1 and not p['addedDependencies'],'SQL GUID review requires one isolated selection')
            check('native uniqueidentifier UNIQUE' in p['script'] and f'CREATE UNIQUE NONCLUSTERED INDEX [IX_uq_guid_{t}] ON [dbo].[uq_guid_{t}] ([id] ASC)' in p['script'] and 'IGNORE_DUP_KEY=OFF' in p['script'] and 'IGNORE_DUP_KEY=OFF' in r['ddl']['sql'] and 'ALTER COLUMN' not in p['script'],'SQL GUID exact native SQL and metadata warning before approval')
            check(r['ddl']['tables']==[{'schema':'dbo','table':'uq_guid_'+t}],'SQL GUID exact reviewed lock table')
        return r,p
    def approval(r,writer,**changes):
        body={'revisionId':r['revisionId'],'reviewHash':r['reviewHash'],'planHash':r['planHash'],'confirmation':r['confirmation'],'reviewed':True,'backupConfirmed':True,'maintenanceConfirmed':True,'writer':writer};body.update(changes);return api.req('apply',body)
    compare()
    for t in ('nullable','desc','rowguid','compound','otherguid','filtered'):
        r,_=review(t,eligible=False);api.apply(r,writer_connection,'export-only')
    r,_=review('one','other',eligible=False);api.apply(r,writer_connection,'export-only')
    check(all(state(n,t)==v for (n,t),v in initial.items()),'SQL GUID unsupported and mixed selections do not mutate either endpoint')
    r,p=review('one')
    for key in ('reviewed','backupConfirmed','maintenanceConfirmed'):
        status,_=approval(r,writer_connection,**{key:False});check(status==409 and indexes(dst,'one')=='0','SQL GUID missing '+key+' confirmation refused')
    status,_=approval(r,source_writer_connection);check(status==409 and indexes(dst,'one')=='0','SQL GUID source writer refused')
    compare();r,_=review('one');result=api.apply(r,low_writer_connection,'rejected');check('ddl_trigger_visibility' in result['code'] and indexes(dst,'one')=='0','SQL GUID incomplete server metadata refused')
    compare();r,_=review('one');api.apply(r,writer_connection,'committed');compare()
    check(lookup('one')['state']=='Equal' and lookup('other')['state']=='SourceOnly','SQL GUID selected equal and other source-only')
    expected='NONCLUSTERED|1|0|0|0|0|0|0|1|0|0|1'
    check(index_state(dst,'one').split('|',2)[2]==index_state(src,'one').split('|',2)[2]==expected,'SQL GUID real writer exact native index flags')
    check(rows(dst,'one')==initial[(dst,'one')][0] and shape(dst,'one')==initial[(dst,'one')][1] and columns(dst,'one')==initial[(dst,'one')][4] and state(src,'one')==initial[(src,'one')],'SQL GUID real apply preserves both heaps/rows and source index')
    err=sql(dst,f"SET NOCOUNT ON; BEGIN TRY INSERT dbo.uq_guid_one VALUES('{GUID1}',99); SELECT 'unexpected'; END TRY BEGIN CATCH SELECT ERROR_NUMBER(); END CATCH;",True)
    check(err in ('2601','2627') and rows(dst,'one')==initial[(dst,'one')][0],'SQL GUID future duplicate rejected without row change')
    compare();r,_=review('dup');result=api.apply(r,writer_connection,'rolled_back')
    check('ddl_body:sql_1505' in result['code'] and state(dst,'dup')==initial[(dst,'dup')] and state(src,'dup')==initial[(src,'dup')],'SQL GUID actual duplicate creation rollback preserves rows and physical heap')
    api.assert_consumed(r,writer_connection)
    compare();r,_=review('denied');result=api.apply(r,writer_connection,'rolled_back')
    check('ddl_body' in result['code'] and state(dst,'denied')==initial[(dst,'denied')],'SQL GUID writer without ALTER rolls back')
    compare();r,_=review('stale');sql(dst,'ALTER TABLE dbo.uq_guid_stale ADD late int NULL;')
    stale_after=state(dst,'stale');check(stale_after[:4]==initial[(dst,'stale')][:4] and stale_after[4]!=initial[(dst,'stale')][4],'SQL GUID intentional fixture-only catalogue change observed')
    api.apply(r,writer_connection,'rejected');check(state(dst,'stale')==stale_after,'SQL GUID stale review refusal preserves intentional late fixture change and selected index/rows')
    # The existing lab is deliberately single-session. Release the API workspace
    # through its ordinary authenticated close endpoint before opening a browser.
    api.close();browser()
    check(indexes(dst,'ui')=='1' and rows(dst,'ui')==initial[(dst,'ui')][0] and shape(dst,'ui')==initial[(dst,'ui')][1] and columns(dst,'ui')==initial[(dst,'ui')][4] and index_state(dst,'ui').split('|',2)[2]==expected,'SQL GUID actual UI approved commit and preservation')
    check(all(state(src,t)==initial[(src,t)] for t in TABLES),'SQL GUID all source data and physical index states unchanged')
    check(all(state(dst,t)==initial[(dst,t)] for t in TABLES if t not in ('one','ui','stale')) and state(dst,'stale')==stale_after,'SQL GUID all unselected target rows and observed physical index states unchanged')
