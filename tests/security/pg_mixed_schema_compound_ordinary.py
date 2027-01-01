"""Mixed report regression: existing bound one-schema proof precedes compound promotion.

Run explicitly against the actual fixed Release candidate using a fresh labelled
local PostgreSQL 17.12 pair. Only the first selected schema/heap is applied via
normal reviewed Web API, after an actual restored backup; the compound table is
previewed only. No externally supplied database names, SQL, or credentials.
"""
import hashlib, json, os, re, secrets, shutil, subprocess, sys, tempfile, urllib.request
from pathlib import Path

SELECTOR='BLUEGATE_PG_MIXED_SCHEMA_COMPOUND_ONLY'
BODY='CREATE SCHEMA "ord_schema" AUTHORIZATION "dbcmp_writer";\nCREATE TABLE "ord_schema"."heap_one" ("code" integer) USING heap TABLESPACE pg_default;\n'
SCRIPT="-- PostgreSQL reviewed DDL export (not executed by export; separate approval required for Apply)\nBEGIN;\nSET LOCAL search_path TO pg_catalog;\nSET LOCAL lock_timeout='3s';\n"+BODY+"COMMIT;\n"
MEMBERS={('Schema','ord_schema',None),('Table','heap_one',None),('Column','code','heap_one')}
COMPOUND_SQL='CREATE TABLE "bg_id_scope"."things" ("id" integer GENERATED ALWAYS AS IDENTITY (SEQUENCE NAME "bg_id_scope"."things_allocator" START WITH 10 INCREMENT BY 2 MINVALUE 1 MAXVALUE 100 CACHE 1 NO CYCLE), "n" integer NOT NULL DEFAULT 7, CONSTRAINT "ck_things_n" CHECK ("n">=0));'
COMPOUND_ARTIFACT='-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- '+COMPOUND_SQL+'\n'
PRESENT='''SELECT json_build_object('namespace',n.oid::bigint,'table',c.oid::bigint,'file',pg_relation_filenode(c.oid)::bigint,
 'schema_owner',pg_get_userbyid(n.nspowner),'table_owner',pg_get_userbyid(c.relowner),'row_type',t.oid::bigint,'array_type',ar.oid::bigint,
 'row_name',t.typname,'array_name',ar.typname,'type',a.atttypid::bigint,'required',a.attnotnull,'column',a.attname,
 'row_owner',pg_get_userbyid(t.typowner),'array_owner',pg_get_userbyid(ar.typowner),
 'values',(SELECT COALESCE(json_agg(code ORDER BY code NULLS FIRST),'[]'::json) FROM ONLY ord_schema.heap_one),
 'relations',(SELECT count(*) FROM pg_class x WHERE x.relnamespace=n.oid),
 'types',(SELECT count(*) FROM pg_type x WHERE x.typnamespace=n.oid),
 'columns',(SELECT count(*) FROM pg_attribute x WHERE x.attrelid=c.oid AND x.attnum>0),
 'namespace_edges',(SELECT count(*) FROM pg_depend x WHERE x.refclassid='pg_namespace'::regclass AND x.refobjid=n.oid),
 'expected_edge',(SELECT count(*) FROM pg_depend x WHERE x.refclassid='pg_namespace'::regclass AND x.refobjid=n.oid
 AND x.classid='pg_class'::regclass AND x.objid=c.oid AND x.objsubid=0 AND x.refobjsubid=0 AND x.deptype='n'))
FROM pg_namespace n JOIN pg_class c ON c.relnamespace=n.oid JOIN pg_attribute a ON a.attrelid=c.oid
JOIN pg_type t ON t.oid=c.reltype JOIN pg_type ar ON ar.oid=t.typarray JOIN pg_am m ON m.oid=c.relam
WHERE n.nspname='ord_schema' AND c.relname='heap_one' AND a.attname='code' AND a.attnum=1
 AND n.nspacl IS NULL AND c.relacl IS NULL AND a.attacl IS NULL AND t.typacl IS NULL AND ar.typacl IS NULL
 AND n.nspowner=c.relowner AND c.relkind='r' AND c.relpersistence='p' AND m.amname='heap' AND c.reltablespace=0
 AND c.reltoastrelid=0 AND NOT c.relhasindex AND NOT c.relhasrules AND NOT c.relhastriggers AND NOT c.relispartition AND NOT c.relrowsecurity
 AND a.atttypid=23 AND a.atttypmod=-1 AND NOT a.attnotnull AND NOT a.atthasdef AND NOT a.attisdropped
 AND NOT EXISTS(SELECT FROM pg_constraint WHERE conrelid=c.oid OR confrelid=c.oid);'''
ABSENT_SCHEMA="SELECT count(*) FROM pg_namespace WHERE nspname='ord_schema';"
PROFILE='''SELECT current_database()='dbcmp' AND current_setting('server_version_num')='170012'
 AND (SELECT count(*)=2 AND bool_and(rolcanlogin AND NOT rolsuper AND NOT rolcreaterole AND NOT rolcreatedb AND NOT rolreplication AND NOT rolbypassrls) FROM pg_roles WHERE rolname IN ('dbcmp_reader','dbcmp_writer'))
 AND has_database_privilege('dbcmp_writer','dbcmp','CREATE')
 AND has_function_privilege('dbcmp_reader','pg_catalog.pg_control_system()','EXECUTE')
 AND has_function_privilege('dbcmp_writer','pg_catalog.pg_control_system()','EXECUTE');'''
PROTECTED='''SELECT jsonb_build_object(
 'roles',(SELECT jsonb_agg(row_to_json(r) ORDER BY r.rolname) FROM pg_roles r),
 'members',(SELECT jsonb_agg(row_to_json(m) ORDER BY m.roleid,m.member,m.grantor) FROM pg_auth_members m),
 'database',(SELECT jsonb_build_object('owner',datdba,'acl',datacl) FROM pg_database WHERE datname=current_database()),
 'namespaces',(SELECT jsonb_agg(jsonb_build_object('oid',oid,'name',nspname,'owner',nspowner,'acl',nspacl) ORDER BY oid) FROM pg_namespace WHERE nspname<>'ord_schema' AND nspname !~ '^pg_temp_' AND nspname !~ '^pg_toast_temp_'),
 'sentinel',(SELECT jsonb_build_object('oid',oid,'file',relfilenode,'owner',relowner,'acl',relacl) FROM pg_class WHERE oid='public.bg_compound_keep'::regclass),
 'metadata_function_acl',(SELECT proacl FROM pg_proc WHERE oid='pg_catalog.pg_control_system()'::regprocedure),
 'sentinel_rows',(SELECT jsonb_agg(n ORDER BY n NULLS FIRST) FROM public.bg_compound_keep));'''

def sha(value):return hashlib.sha256(json.dumps(value,sort_keys=True,separators=(',',':')).encode()).hexdigest()

def main():
    selected={k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}
    if not __debug__ or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')!='1' or selected!={SELECTOR}:
        raise SystemExit('Explicit dedicated selector and local synthetic lab terms required (do not use python -O).')
    root=Path(os.environ.get('DB_SECURITY_MIXED_ROOT',str(Path(__file__).resolve().parents[2]))).resolve(strict=True)
    commit=subprocess.check_output(['git','rev-parse','HEAD'],cwd=root,text=True).strip()
    src_tree=subprocess.check_output(['git','rev-parse','HEAD:src'],cwd=root,text=True).strip()
    assert re.fullmatch('[0-9a-f]{40}',src_tree) and src_tree==os.environ['DB_SECURITY_MIXED_SRC_TREE']
    assert 'SingleTableSchemaValidated=>true;' in (root/'src/DbCompare.PostgreSql/PostgreSqlSingleTableSchemaApply.cs').read_text()
    assert 'CompoundWriterWebGatePassed=>true;' in (root/'src/DbCompare.PostgreSql/PostgreSqlCompoundIdentityWriterVerification.cs').read_text()
    assert 'CompoundIdentityCreateNativeGatePassed => false;' in (root/'src/DbCompare.PostgreSql/PostgreSqlCompoundIdentityCreateDraft.cs').read_text()
    app=root/'src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll'
    assert app.is_file() and Path(os.environ.get('DB_SECURITY_APP',str(app))).resolve()==app.resolve()
    assert shutil.disk_usage(root.parent).free>=120*1024**3 and shutil.disk_usage('/').free>=35*1024**3
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:'))>=12*1024**2
    sys.path.insert(0,str(root/'tests/security'))
    import run as h
    from pg_compound_writer_rollback_variants import RAW,ABSENT,DATA_ALLOCATOR
    assert h.APP==app.resolve() and h.ROOT==root
    assert not h.cmd(['docker','ps','-q']),'Run this fixture only after all other Docker test resources are gone.'
    h.cmd(['docker','image','inspect',h.PG_IMAGE])
    def inventory():
        return {k:sorted(h.cmd(['docker',*v]).splitlines()) for k,v in {'containers':['ps','-aq','--no-trunc'],'networks':['network','ls','-q','--no-trunc'],'volumes':['volume','ls','-q'],'images':['image','ls','-aq','--no-trunc']}.items()}
    def sql(node,stmt,query=False,database='dbcmp'):
        h.assert_own(node);return h.dbcmd('PostgreSql',node,stmt,query=query,database=database)
    def present(node):return json.loads(sql(node,PRESENT,True))
    def ord_absent(node,database='dbcmp'):return sql(node,ABSENT_SCHEMA,True,database)=='0'
    def comp_absent(node,database='dbcmp'):return sql(node,ABSENT,True,database)=='t'
    def protected(node):return json.loads(sql(node,PROTECTED,True))
    def raw(node,database='dbcmp'):return json.loads(sql(node,RAW,True,database))
    def compound_source(node):return json.loads(sql(node,DATA_ALLOCATOR,True))
    def ordinary(x):
        return all(x[k]>0 for k in ('namespace','table','file','row_type','array_type')) and all(x[k]=='dbcmp_writer' for k in ('schema_owner','table_owner','row_owner','array_owner')) and (x['row_name'],x['array_name'],x['type'],x['required'],x['column'],x['values'],x['relations'],x['types'],x['columns'],x['namespace_edges'],x['expected_edge'])==('heap_one','_heap_one',23,False,'code',[],1,2,1,1,1)
    before=inventory();out=Path(tempfile.mkdtemp(prefix='mixed-schema-compound-evidence.',dir=root.parent));print('Evidence:',out,flush=True)
    h.LAB='bluegate-sec-'+secrets.token_hex(5);h.LABEL='bluegate.security='+h.LAB;h.NETS=[h.LAB+'-net',h.LAB+'-alias'];names=[h.LAB+'-postgresql-'+s for s in ('src','dst')];nonce=secrets.token_hex(24);made=False
    success=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        src,_=h.launch('PostgreSql','src');dst,_=h.launch('PostgreSql','dst');assert [src,dst]==names and src!=dst
        for node,side in zip(names,('source','target')):
            sql(node,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
GRANT CREATE ON DATABASE dbcmp TO dbcmp_writer;
CREATE TABLE public.bg_compound_marker(marker text NOT NULL);
INSERT INTO public.bg_compound_marker VALUES ('{nonce}:{side}');
GRANT SELECT ON public.bg_compound_marker TO dbcmp_reader,dbcmp_writer;
CREATE TABLE public.bg_compound_keep(n integer NOT NULL);
INSERT INTO public.bg_compound_keep VALUES (17),(29),(17);
CREATE SCHEMA bg_id_scope AUTHORIZATION dbcmp_writer;""")
        # Two unrelated source-only operations. Existing compound namespace is
        # identical across both endpoints; new ordinary schema absent on target.
        h.assert_own(src)
        fixture=BODY+COMPOUND_SQL+'\nINSERT INTO bg_id_scope.things DEFAULT VALUES;\nINSERT INTO bg_id_scope.things DEFAULT VALUES;\n'
        h.cmd(['docker','exec','-i','-e','PGPASSWORD',src,'psql','-X','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-U','dbcmp_writer','-d','dbcmp'],input=fixture,env={**os.environ,'PGPASSWORD':h.WRITE})
        h.check(all(sql(n,PROFILE,True)=='t' for n in names),'two ordinary synthetic role profiles')
        ids=[sql(n,'SELECT system_identifier::text FROM pg_catalog.pg_control_system();',True) for n in names]
        h.check(all(x.isdecimal() for x in ids) and ids[0]!=ids[1],'distinct actual physical databases')
        a=present(src);auth=(protected(src),protected(dst));ra,rb=raw(src),raw(dst);allocator=compound_source(src)
        h.check(ordinary(a) and ord_absent(dst) and comp_absent(dst) and allocator=={'rows':[[10,7],[12,7]],'last_value':12,'is_called':True},'both independent source scopes exactly observed; destination absent')
        h.check(auth[0]['sentinel_rows']==auth[1]['sentinel_rows']==[17,17,29],'independent old sentinel multiset')
        h.assert_own(dst)
        h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','-Fc','-d','dbcmp','-f','/tmp/bg_mixed_backup.dump'])
        h.cmd(['docker','exec',dst,'createdb','-U','postgres','bg_mixed_backup'])
        h.cmd(['docker','exec',dst,'pg_restore','-U','postgres','--exit-on-error','-d','bg_mixed_backup','/tmp/bg_mixed_backup.dump'])
        backup=raw(dst,'bg_mixed_backup')
        h.check(ord_absent(dst,'bg_mixed_backup') and comp_absent(dst,'bg_mixed_backup') and backup['unselected']==rb['unselected'] and backup['marker']==rb['marker'],'actual restored disposable backup checked before review')
        with h.relay_endpoint('PostgreSql',src,h.NETS[0]) as sr,h.relay_endpoint('PostgreSql',dst,h.NETS[0]) as dr,tempfile.TemporaryDirectory(prefix='mixed-web-',dir=out) as work:
            port=h.freeport();env={**os.environ,'DBCOMPARE_WEB_PORT':str(port),'DBCOMPARE_WEB_CONTAINER':'0','DBCOMPARE_WEB_LOCAL_LAB':'1','DBCOMPARE_REVIEW_SECONDS':'120','DBCOMPARE_WEB_WORK':work}
            log_path=out/'web.log'
            with log_path.open('w+') as log:
                proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/'src/DbCompare.Web',env=env,stdout=log,stderr=log)
                try:
                    url=f'http://127.0.0.1:{port}';h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20);api=h.Api(url)
                    try:
                        api.connect('PostgreSql',h.connection('PostgreSql',sr,'dbcmp_reader',h.READ),h.connection('PostgreSql',dr,'dbcmp_reader',h.READ))
                        def rows(schema,search):
                            status,page=api.req('ddl/page?filter=All&offset=0&limit=100&search='+search);assert status==200
                            return [x['row'] for x in page['rows'] if x['row']['key']['schema']==schema]
                        def existing():
                            result={(r['key']['kind'],r['key']['name'],r['key']['parent']):r for r in rows('ord_schema','ord_schema') if (r['key']['kind'],r['key']['name'],r['key']['parent']) in MEMBERS}
                            assert set(result)==MEMBERS;return result
                        def compound():
                            items=[r for r in rows('bg_id_scope','things') if r['key']['kind']=='Table' and r['key']['name']=='things'];assert len(items)==1;return items[0]
                        api.compare('ddl');r=existing();ordinary_row=r[('Table','heap_one',None)];compound_row=compound()
                        h.check(all(x['state']=='SourceOnly' for x in r.values()) and ordinary_row['selectable'] and ordinary_row.get('differenceId'),'mixed report preserves originally selectable schema/heap')
                        h.check(compound_row['state']=='SourceOnly' and not compound_row['selectable'] and compound_row.get('differenceId'),'compound stays nonselectable instead of replacing original weak-key report')
                        selected=[ordinary_row['differenceId']];review=api.review('ddl',selected);status,plan=api.req('preview')
                        included={x['differenceId'] for x in r.values()};ddl=review.get('ddl') or {};digest=ddl.get('pgSingleTableSchemaEvidenceSha256')
                        h.check(status==200 and review['eligible'] and not review['destructive'] and plan['requested']==selected and set(plan['included'])==included and set(plan['addedDependencies'])==included-set(selected),'original schema/heap exact grouped review remains eligible')
                        h.check(ddl.get('sql')==BODY and plan['script']==SCRIPT and ddl.get('tables')==[] and ddl.get('requiredDatabasePrincipal')=='dbcmp_writer' and isinstance(digest,str) and re.fullmatch('[0-9a-f]{64}',digest) is not None and len(ddl['expectedDefinitions'])==7,'ordinary original weak-map evidence and typed commands intact')
                        h.check(plan['scriptSha256']==hashlib.sha256(SCRIPT.encode()).hexdigest() and review['planHash']==plan['planSha256'],'exact hash binding retained in mixed report')
                        h.check(present(src)==a and ord_absent(dst) and comp_absent(dst) and raw(src)==ra and raw(dst)==rb,'review does not mutate either endpoint')
                        # Attack the nonselectable ID through normal preview API.
                        status,_=api.req('preview',{'mode':'ddl','selected':[compound_row['differenceId']],'includeDependencies':False,'allowDestructive':False})
                        h.check(status==202,'negative generic compound preview accepted for validation only')
                        rejected=api.wait();h.check(rejected['state']=='blocked' and not rejected['hasPreview'] and api.req('review')[0]==404,'unsupported compound scope cannot generate a generic execution review')
                        h.check(raw(src)==ra and raw(dst)==rb and ord_absent(dst) and comp_absent(dst),'negative preview has no writes')
                        # Reissue exact legitimate review after negative preview.
                        approval=api.review('ddl',selected);h.check(approval['eligible'] and approval['planHash']==review['planHash'] and (approval.get('ddl') or {}).get('pgSingleTableSchemaEvidenceSha256')==digest,'same original proof revalidated before legitimate Apply')
                        writer=h.connection('PostgreSql',dr,'dbcmp_writer',h.WRITE)
                        outcome=api.apply(approval,writer,'committed');h.check(outcome.get('changes')==3,'ordinary existing route commits only schema, heap and column');api.assert_consumed(approval,writer)
                        h.check(ordinary(present(dst)) and present(src)==a and comp_absent(dst) and compound_source(src)==allocator,'independent native schema created; untouched compound source and absence')
                        # Remove only the independently observed selected native
                        # graph from the global shared-dependency witness; all
                        # other rows must remain byte-for-byte equal.
                        after_raw=raw(dst);final_graph=present(dst)
                        ids_now=json.loads(sql(dst,"SELECT jsonb_build_array('pg_namespace'::regclass::oid,'pg_class'::regclass::oid,'pg_type'::regclass::oid);",True))
                        selected_native={(str(ids_now[0]),str(final_graph['namespace'])),(str(ids_now[1]),str(final_graph['table'])),(str(ids_now[2]),str(final_graph['row_type'])),(str(ids_now[2]),str(final_graph['array_type']))}
                        after_unrelated=dict(after_raw)
                        selected_edges=[row for row in after_raw['shared_dependencies'] or [] if (str(row[1]),str(row[2])) in selected_native]
                        writer_oid=str(next(role['oid'] for role in auth[1]['roles'] if role['rolname']=='dbcmp_writer'))
                        assert len(selected_edges)==2 and {(str(row[1]),str(row[2])) for row in selected_edges}=={(str(ids_now[0]),str(final_graph['namespace'])),(str(ids_now[1]),str(final_graph['table']))} and all(row[3]==0 and str(row[4])=='1260' and str(row[5])==writer_oid and row[6]=='o' for row in selected_edges),'Only newly created schema and table owner edges may differ'
                        after_unrelated['shared_dependencies']=[row for row in after_raw['shared_dependencies'] or [] if (str(row[1]),str(row[2])) not in selected_native] or None
                        src_post=raw(src);auth_post=(protected(src),protected(dst))
                        # Independent exact diagnostics: never weaken the
                        # postcondition nor print a connection string/secret.
                        if src_post!=ra or after_unrelated!=rb or auth_post!=auth:
                            from collections import Counter
                            def safe(value):
                                text=json.dumps(value,sort_keys=True,ensure_ascii=False,separators=(',',':'))
                                for secret in (h.READ,h.WRITE,h.PASSWORD,nonce):text=text.replace(secret,'[redacted]')
                                return text
                            def diagnose(label,expected,observed):
                                for key in sorted(set(expected)|set(observed)):
                                    a0,b0=expected.get(key),observed.get(key)
                                    if a0==b0:continue
                                    if isinstance(a0,list) or isinstance(b0,list):
                                        aa=Counter(safe(row) for row in (a0 or []));bb=Counter(safe(row) for row in (b0 or []))
                                        removed=list((aa-bb).elements());added=list((bb-aa).elements())
                                        first_order_mismatch=next((i for i,(aa0,bb0) in enumerate(zip(a0 or [],b0 or [])) if aa0!=bb0),None)
                                        print(f'DIAGNOSTIC {label}/{key} before_n={sum(aa.values())} after_n={sum(bb.values())} removed_n={len(removed)} added_n={len(added)} first_order_mismatch={first_order_mismatch} before_sha={sha(a0)} after_sha={sha(b0)}',flush=True)
                                        # Fixed synthetic metadata/row deltas only, bounded,
                                        # with fixture secrets and marker nonce redacted.
                                        if removed or added:
                                            print('DIAGNOSTIC removed_first='+safe(removed[:6])+' added_first='+safe(added[:6]),flush=True)
                                    else:
                                        print(f'DIAGNOSTIC {label}/{key} before_sha={sha(a0)} after_sha={sha(b0)} before={safe(a0)} after={safe(b0)}',flush=True)
                            print('DIAGNOSTIC selected native graph class+object IDs: '+safe(sorted(selected_native)),flush=True)
                            print('DIAGNOSTIC selected shared dependencies removed: '+safe([row for row in after_raw['shared_dependencies'] or [] if (str(row[1]),str(row[2])) in selected_native]),flush=True)
                            diagnose('source_raw',ra,src_post)
                            diagnose('target_unrelated',rb,after_unrelated)
                            diagnose('source_protected',auth[0],auth_post[0])
                            diagnose('target_protected',auth[1],auth_post[1])
                        h.check(src_post==ra and after_unrelated==rb and auth_post==auth,'native outside-scope data, object identities, ACL, roles and shared dependencies preserved')
                        api.compare('ddl');h.check(all(x['state']=='Equal' for x in existing().values()),'fresh comparison makes first group equal')
                        now=compound();h.check(now['state']=='SourceOnly' and now['selectable'] and now.get('differenceId'),'new compound now independently selectable after original group resolved')
                        chosen=[now['differenceId']]
                        h.check(api.req('preview',{'mode':'ddl','selected':chosen,'includeDependencies':False,'allowDestructive':False})[0]==202 and api.wait()['state']=='complete','normal compound preview after fresh comparison')
                        pc,p=api.req('preview');rc,v=api.req('review');d=v.get('ddl') or {};e=d.get('pgCompoundEvidenceSha256')
                        h.check(pc==rc==200 and p['requested']==p['included']==chosen and not p['addedDependencies'] and not p['dependenciesAllowed'] and not p['destructiveAllowed'] and p['script']==COMPOUND_ARTIFACT and v['eligible'] and not v['destructive'] and v['planHash']==p['planSha256'] and d.get('sql')==COMPOUND_SQL and d.get('tables')==[] and d.get('requiredDatabasePrincipal')=='dbcmp_writer' and isinstance(e,str) and re.fullmatch('[0-9a-f]{64}',e) is not None,'qualified compound exact typed preview and independent evidence recovered; no second Apply')
                        h.check(comp_absent(dst) and raw(dst)==after_raw and raw(src)==ra and present(src)==a and compound_source(src)==allocator,'compound preview remains read-only; original source rows and advanced allocator preserved')
                    finally:api.close()
                finally:
                    if proc.poll() is None:proc.terminate()
                    try:proc.wait(timeout=10)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
        h.check(ord_absent(dst,'bg_mixed_backup') and comp_absent(dst,'bg_mixed_backup') and raw(dst,'bg_mixed_backup')==backup,'restored backup untouched')
        success=True
    finally:
        # Never retain unredacted logs even when an assertion failed.
        log_path=out/'web.log'
        if log_path.exists():
            l=log_path.read_text(errors='replace').replace(h.READ,'[redacted]').replace(h.WRITE,'[redacted]').replace(h.PASSWORD,'[redacted]').replace(nonce,'[redacted]');log_path.write_text(l)
        for name in names:h.cleanup_container(name)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        after=inventory();receipt={'sourceCommit':commit,'src':src_tree,'passed':success and before==after,'checks':h.N,'inventoryUnchanged':before==after,'scope':'mixed ordinary single-table-schema normal Apply then independent compound read-only preview'}
        p=out/'receipt.json';p.write_text(json.dumps(receipt,indent=2)+'\n');print('Mixed ordinary receipt SHA256:',hashlib.sha256(p.read_bytes()).hexdigest(),flush=True)
        assert before==after,'Docker inventory changed'
    assert success
    print(f'PostgreSQL mixed bound report ordinary checks: {h.N}',flush=True)

if __name__=='__main__':main()
