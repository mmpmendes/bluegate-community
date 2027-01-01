#!/usr/bin/env python3
"""Dedicated, labelled disposable PG17 product observer trial; no mutation by product.
Fixture is created from synthetic data and independently checked before/after.
"""
import json,os,sys,secrets,tempfile,subprocess,urllib.request,re,hashlib
SELECTOR='BLUEGATE_PG_CLUSTER_OBSERVER_ONLY'
if not __debug__ or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}!={SELECTOR}:
    raise SystemExit('dedicated disposable observer fixture only')
import run as h

def inventory():
    return {k:sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}

def sql(node,stmt,query=False):
    return h.dbcmd('PostgreSql',node,'SET search_path TO pg_catalog; '+stmt,query=query)

def snapshot(node):
    return sql(node,"""SELECT jsonb_build_object(
     'relations',(SELECT jsonb_agg(row_to_json(r) ORDER BY oid) FROM (SELECT c.oid,relname,relfilenode,relacl,relowner,relreplident FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='bg_cluster_review')r),
     'keys',(SELECT jsonb_agg(row_to_json(r) ORDER BY oid) FROM (SELECT k.oid,conname,conrelid,conindid,contype,pg_get_constraintdef(k.oid) AS definition,i.indisclustered FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_index i ON i.indexrelid=k.conindid WHERE n.nspname='bg_cluster_review')r),
     'rows1',(SELECT jsonb_agg(jsonb_build_array(id,ctid::text) ORDER BY ctid) FROM bg_cluster_review.pk_items),
     'rows2',(SELECT jsonb_agg(jsonb_build_array(id,ctid::text) ORDER BY ctid) FROM bg_cluster_review.uq_items),
     'marker',(SELECT value FROM bg_cluster_review.marker))::text;""",True)

def main():
    missing=os.environ.get('BLUEGATE_CLUSTER_MISSING_OBSERVER')=='1';before=inventory();h.check(not h.cmd(['docker','ps','-q']),'no concurrent Docker workloads');h.cmd(['docker','image','inspect',h.PG_IMAGE]);nonce=secrets.token_hex(24)
    names=[h.LAB+'-postgresql-'+x for x in ('src','dst')]
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]])
        for key,name,is_src in zip(('src','dst'),names,(True,False)):
            node,_=h.launch('PostgreSql',key);assert node==name
            marker=nonce+(':source' if is_src else ':target');rows='(9),(1),(5)' if is_src else '(8),(2),(6)'
            sql(node,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
CREATE SCHEMA bg_cluster_review AUTHORIZATION dbcmp_writer;
CREATE TABLE bg_cluster_review.marker(value text NOT NULL);
INSERT INTO bg_cluster_review.marker VALUES ('{marker}');
GRANT USAGE ON SCHEMA bg_cluster_review TO dbcmp_reader;
GRANT SELECT ON bg_cluster_review.marker TO dbcmp_reader;
SET ROLE dbcmp_writer;
CREATE TABLE bg_cluster_review.pk_items(id int NOT NULL{' CONSTRAINT pk_items_key PRIMARY KEY' if is_src or not missing else ''});
CREATE TABLE bg_cluster_review.uq_items(id int NOT NULL{' CONSTRAINT uq_items_key UNIQUE' if is_src or not missing else ''});
INSERT INTO bg_cluster_review.pk_items VALUES {rows}; INSERT INTO bg_cluster_review.uq_items VALUES {rows};
GRANT SELECT ON bg_cluster_review.pk_items,bg_cluster_review.uq_items TO dbcmp_reader;
{('ALTER TABLE bg_cluster_review.pk_items CLUSTER ON pk_items_key; ALTER TABLE bg_cluster_review.uq_items CLUSTER ON uq_items_key;') if is_src else ''}
RESET ROLE;""")
            h.check(sql(node,"SHOW server_version_num;",True)=='170012','pinned native PG17.12 fixture')
        snapshots=[snapshot(n) for n in names]
        with h.relay_endpoint('PostgreSql',names[0],h.NETS[0]) as sp,h.relay_endpoint('PostgreSql',names[1],h.NETS[0]) as tp:
            payload=json.dumps({'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'nonce':nonce,'missing':missing})
            response=h.cmd([str(h.DOTNET),str(h.PG_CHECK_OBSERVER_HARNESS),'--cluster-product-readonly-lab'],input=payload+'\n',timeout=100)
            results=response.splitlines();h.check(len(results)==6 and all(x.startswith('PASS CLUSTER observer: ') for x in results),'six exact actual read-only witness checks')
            for x in results:print(x,flush=True)
            with tempfile.TemporaryDirectory(prefix='cluster-review-web-',dir=h.ROOT.parent) as folder:
                port=h.freeport();url=f'http://127.0.0.1:{port}'
                env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':folder}
                with open(os.path.join(folder,'web.log'),'w') as log:
                    proc=subprocess.Popen([str(h.DOTNET),str(h.APP)],cwd=h.ROOT/'src/DbCompare.Web',env=env,stdout=log,stderr=log)
                    try:
                        h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20);api=h.Api(url)
                        cap=api.req('ddl/postgresql-cluster/capability')[1]
                        h.check(cap['canPreview'] and cap['nativeValidated'] and cap['canApply']==cap['canPreviewExecution'] and not cap['canExport'],'authorized capability: qualified separate reader; no executable export')
                        if missing and not cap['canPreviewLogicalKey']:
                            # Native typed reader qualification occurs before the
                            # separately admitted normal-Web preview. Still prove
                            # that the route refuses before a live connection.
                            h.check(api.req('ddl/postgresql-cluster/preview-key',{'catalogId':'unqualified'})[0]==409,'missing logical review remains closed before qualification')
                            api.req('close',{})
                            return_after_observer=True
                        else:
                            return_after_observer=False
                        if return_after_observer:
                            h.check([snapshot(n) for n in names]==snapshots,'native physical rows and observed metadata unchanged both endpoints')
                            return

                        api.connect('PostgreSql',h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),h.connection('PostgreSql',tp,'dbcmp_reader',h.READ));api.compare('ddl')
                        status,page=api.req('ddl/page?filter=All&offset=0&limit=100&search=bg_cluster_review&objectKind=Constraint')
                        keys={x['row']['key']['name']:x['row'] for x in page['rows']};h.check(status==200 and set(keys)=={'pk_items_key','uq_items_key'},'two exact catalog object IDs visible in normal report')
                        for name,kind,table in (('pk_items_key','PrimaryKey','pk_items'),('uq_items_key','UniqueConstraint','uq_items')):
                            row=keys[name]
                            if missing:
                                h.check(row['state']=='SourceOnly' and row['source']['catalogSupported'] and row['target'] is None,'source-only native logical key selection')
                                h.check(api.req('ddl/postgresql-cluster/preview-key',{'catalogId':row['id']})[0]==202,'separate logical preview accepted '+kind)
                                job=api.wait();h.check(job['state']=='complete' and not job['hasPreview'],'logical preview completed without generic eligibility')
                                code,res=api.req('ddl/postgresql-cluster/preview');p=res['preview']
                                sql_type='PRIMARY KEY' if kind=='PrimaryKey' else 'UNIQUE'
                                expected=f"SET LOCAL default_tablespace = '';\nALTER TABLE ONLY \"bg_cluster_review\".\"{table}\" ADD CONSTRAINT \"{name}\" {sql_type} (\"id\");"
                                h.check(code==200 and p['action']=='CreateLogicalKey' and p['keyKind']==kind and p['command']==expected and p['sourceRows']==p['targetRows']==3 and not p['canApply'] and not p['canExport'],'exact logical-only review, no physical command')
                                h.check(api.req('review')[0]!=200 and api.req('export/sql?hash='+p['reviewSha256'])[0]!=200,'generic apply review and export unavailable')
                                continue
                            h.check(row['state']=='Equal' and row['source']['catalogSupported'] and row['target']['catalogSupported'],'logical constraint equal, physical review separate')
                            hashes=[]
                            for mode,sql_text in (('MarkPreference',f'ALTER TABLE "bg_cluster_review"."{table}" CLUSTER ON "{name}";'),('RewriteHeapOnce',f'CLUSTER "bg_cluster_review"."{table}" USING "{name}";')):
                                h.check(api.req('ddl/postgresql-cluster/preview',{'catalogId':row['id'],'action':mode})[0]==202,'explicit typed preview accepted '+kind+' '+mode)
                                job=api.wait();h.check(job['state']=='complete' and not job['hasPreview'],'separate preview complete, generic review absent')
                                code,res=api.req('ddl/postgresql-cluster/preview');p=res['preview'];hashes.append(p['reviewSha256'])
                                h.check(code==200 and p['action']==mode and p['keyKind']==kind and p['command']==sql_text and p['sourceRows']==p['targetRows']==3 and not p['canApply'] and not p['canExport'] and re.fullmatch('[a-f0-9]{64}',p['reviewSha256']) and 'expiresUtc' in res,'exact typed command and bounded redacted review')
                                h.check(api.req('review')[0]!=200 and api.req('export/sql?hash='+p['reviewSha256'])[0]!=200,'generic apply review and export unavailable')
                            h.check(hashes[0]!=hashes[1],'mode-specific review digests')
                        h.check(api.req('ddl/postgresql-cluster/preview-key' if missing else 'ddl/postgresql-cluster/preview',{'catalogId':'CLUSTER arbitrary'} if missing else {'catalogId':'CLUSTER arbitrary','action':'MarkPreference'})[0]==202 and api.wait()['state']=='blocked','arbitrary id rejected without native command')
                        h.check(api.req('ddl/postgresql-cluster/preview')[0]==404,'failed review never leaves earlier approval state')
                        api.req('invalidate',{});h.check(api.req('ddl/postgresql-cluster/preview')[0]==404,'preview invalidated')
                        api.req('close',{})
                    finally:
                        proc.terminate();proc.wait(timeout=20)
        h.check([snapshot(n) for n in names]==snapshots,'native physical rows and observed metadata unchanged both endpoints')
    finally:
        for name in names:h.cleanup_container(name)
        if h.cmd(['docker','network','ls','--filter','label='+h.LABEL,'--format','{{.Name}}'])==h.NETS[0]:h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory()==before,'Docker inventory exact after cleanup')
if __name__=='__main__':main()
