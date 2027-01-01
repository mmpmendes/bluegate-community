"""Independent fixed native multi-heap schema qualification in owned disposable labs."""
from pathlib import Path
import os, secrets, subprocess, json
from pg_cluster_missing_key_native import inventory
ROOT=Path(__file__).resolve().parents[2]
SELECTOR='BLUEGATE_PG_POPULATED_RELATED_SCHEMA_NATIVE_ONLY'
SCHEMA='bg_compose_populated'

def main():
    assert __debug__ and os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')=='1'
    assert {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}=={SELECTOR}
    import run as h
    assert not h.cmd(['docker','ps','-q']), 'exclusive disposable Docker slot required'
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    driver=ROOT/'tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll'
    assert driver.is_file()
    for count in (2,4):
        nonce=secrets.token_hex(24);names=[h.LAB+'-postgresql-'+side for side in ('src','dst','restore')];made=False
        def sql(node,text,query=False):h.assert_own(node);return h.dbcmd('PostgreSql',node,text,query=query)
        def writer(node,text):
            h.assert_own(node);return h.cmd(['docker','exec','-i','-e','PGPASSWORD',node,'psql','-X','-Atq','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-U','dbcmp_writer','-d','dbcmp'],input=text,env={**os.environ,'PGPASSWORD':h.WRITE})
        def absent(node):return sql(node,f"SELECT NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname='{SCHEMA}');",True)=='t'
        def sentinel(node,physical=True):
            return sql(node,"SELECT "+("'public.bg_schema_keep'::regclass::oid::text||'|'||" if physical else "")+"array_agg(n ORDER BY n)::text FROM public.bg_schema_keep;",True)
        def snapshot(node):
            return sql(node,f"""SELECT jsonb_build_object(
'roles',(SELECT jsonb_agg(to_jsonb(r)-'rolpassword' ORDER BY r.oid) FROM pg_roles r),
'membership',(SELECT jsonb_agg(to_jsonb(m) ORDER BY roleid,member,grantor) FROM pg_auth_members m),
'namespace',(SELECT jsonb_agg(to_jsonb(n) ORDER BY n.oid) FROM pg_namespace n WHERE n.nspname IN ('public','{SCHEMA}')),
'relations',(SELECT jsonb_agg(to_jsonb(c) ORDER BY c.oid) FROM pg_class c JOIN pg_namespace n on n.oid=c.relnamespace WHERE n.nspname IN ('public','{SCHEMA}')),
'attrs',(SELECT jsonb_agg(to_jsonb(a) ORDER BY a.attrelid,a.attnum) FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('public','{SCHEMA}')),
'owner',(SELECT jsonb_agg(to_jsonb(d) ORDER BY classid,objid,objsubid,refclassid,refobjid,deptype) FROM pg_shdepend d WHERE d.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())),
'defacl',(SELECT jsonb_agg(to_jsonb(d) ORDER BY oid) FROM pg_default_acl d))::text;""",True)
        def raw_public(node):
            return sql(node,"""SELECT jsonb_agg(to_jsonb(c) ORDER BY c.oid)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public';""",True)
        def source_rows(node):
            return sql(node,'SELECT '+"||'|'||".join(f'(SELECT json_agg(row_to_json(x) ORDER BY id)::text FROM {SCHEMA}.table_{i:02d} x)' for i in range(count))+';',True)
        def roles(node):
            sql(node,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
""")
        try:
            h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
            src,dst,backup=names
            for side,node in zip(('src','dst','restore'),names):
                actual,_=h.launch('PostgreSql',side);assert node==actual;roles(node)
            for node,tag in ((src,'source'),(dst,'target')):
                sql(node,f"CREATE TABLE public.bg_schema_marker(marker text NOT NULL); INSERT INTO public.bg_schema_marker VALUES('{nonce}:{tag}'); GRANT SELECT ON public.bg_schema_marker TO dbcmp_reader,dbcmp_writer; CREATE TABLE public.bg_schema_keep(n integer); INSERT INTO public.bg_schema_keep VALUES (17),(29),(29),(NULL);")
            sql(src,'GRANT CREATE ON DATABASE dbcmp TO dbcmp_writer;')
            sql(dst,f'CREATE SCHEMA {SCHEMA} AUTHORIZATION dbcmp_writer;')
            writer(dst,f'CREATE TABLE {SCHEMA}.table_00(id integer NOT NULL,code integer NOT NULL) USING heap TABLESPACE pg_default; ALTER TABLE {SCHEMA}.table_00 ADD CONSTRAINT pk_00 PRIMARY KEY(id); ALTER TABLE {SCHEMA}.table_00 ADD CONSTRAINT uq_00 UNIQUE(code); INSERT INTO {SCHEMA}.table_00 VALUES(37,101),(99,202);')
            setup=f'CREATE SCHEMA {SCHEMA};'
            for i in range(count):
                table=f'{SCHEMA}.table_{i:02d}';related=i>0 and not (count==4 and i==3);unique_ref=count==4 and i==1
                setup+=f'CREATE TABLE {table}(id integer NOT NULL, code integer NOT NULL'+(', parent_id integer' if related else '')+') USING heap TABLESPACE pg_default;'
                setup+=f'ALTER TABLE {table} ADD CONSTRAINT pk_{i:02d} PRIMARY KEY(id); ALTER TABLE {table} ADD CONSTRAINT uq_{i:02d} UNIQUE(code);'
                if related:
                    ref='code' if unique_ref else 'id';value=10 if unique_ref else 1
                    setup+=f'CREATE INDEX ix_{i:02d} ON {table}(parent_id); ALTER TABLE {table} ADD CONSTRAINT fk_{i:02d} FOREIGN KEY(parent_id) REFERENCES {SCHEMA}.table_{i-1:02d}({ref}) ON UPDATE NO ACTION ON DELETE NO ACTION; INSERT INTO {table} VALUES(1,10,{value}),(2,20,NULL);'
                else:setup+=f'INSERT INTO {table} VALUES(1,10),(2,20);'
            writer(src,setup)
            h.check(all(sql(n,'SHOW server_version_num;',True)=='170012' for n in names),'pinned PostgreSQL 17.12')
            h.check(writer(dst,"SELECT (session_user=current_user AND NOT has_database_privilege(current_database(),'CREATE') AND has_schema_privilege('"+SCHEMA+"','CREATE') AND NOT (SELECT rolsuper FROM pg_roles WHERE rolname=current_user))::text;")=='true','direct ordinary owner without database CREATE authenticated')
            h.check(not absent(dst) and absent(backup) and sql(dst,f"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND c.relkind='r';",True)=='1','target existing parent; restored namespace initially absent')
            def parent(node):
                return sql(node,f"SELECT jsonb_build_object('namespace',(SELECT to_jsonb(n) FROM pg_namespace n WHERE n.nspname='{SCHEMA}'),'parent',(SELECT to_jsonb(t)-'relhastriggers' FROM pg_class t WHERE t.oid='{SCHEMA}.table_00'::regclass),'indexes',(SELECT jsonb_agg(to_jsonb(t) ORDER BY t.oid) FROM pg_class t JOIN pg_index i ON i.indexrelid=t.oid WHERE i.indrelid='{SCHEMA}.table_00'::regclass),'constraints',(SELECT jsonb_agg(to_jsonb(k) ORDER BY k.oid) FROM pg_constraint k WHERE k.conrelid='{SCHEMA}.table_00'::regclass),'rows',(SELECT json_agg(row_to_json(x) ORDER BY id) FROM {SCHEMA}.table_00 x))::text;",True)
            dump=h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','--format=p','dbcmp']);assert 'CREATE TABLE public.bg_schema_keep' in dump
            h.dbcmd('PostgreSql',backup,dump+'\n');h.check(len({sql(n,'SELECT system_identifier::text FROM pg_control_system();',True) for n in names})==3 and sentinel(dst,False)==sentinel(backup,False) and json.loads(parent(dst))['rows']==json.loads(parent(backup))['rows'],'actual backup restored to third independent cluster with exact parent rows')
            base=(source_rows(src),snapshot(src),raw_public(dst),sentinel(dst),snapshot(backup),sentinel(backup),parent(dst),parent(backup))
            with h.relay_endpoint('PostgreSql',src,h.NETS[0]) as sp,h.relay_endpoint('PostgreSql',dst,h.NETS[0]) as tp,h.relay_endpoint('PostgreSql',backup,h.NETS[0]) as bp:
                request={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',bp,'dbcmp_writer',h.WRITE),'owner':h.connection('PostgreSql',tp,'dbcmp_writer',h.WRITE),'nonce':nonce,'schema':SCHEMA,'count':count}
                # Deliberately change only one owned disposable restore value.
                # The driver must refuse during review, before any writer dispatch.
                writer(backup,f'UPDATE {SCHEMA}.table_00 SET code=303 WHERE id=37;')
                negative=subprocess.run([str(h.DOTNET),str(driver),'--populated-related-schema-native-lab'],env=os.environ,input=json.dumps({**request,'expectMismatch':True})+'\n',cwd=ROOT,capture_output=True,text=True,timeout=250)
                if negative.returncode!=0 or negative.stdout.splitlines()!=['PASS structurally matching restore with divergent parent rows rejected before dispatch']:raise RuntimeError('divergent restore control did not reject safely')
                h.check(True,'structurally matching restore with divergent parent rows rejected before dispatch')
                writer(backup,f'UPDATE {SCHEMA}.table_00 SET code=101 WHERE id=37;')
                result=subprocess.run([str(h.DOTNET),str(driver),'--populated-related-schema-native-lab'],env=os.environ,input=json.dumps(request)+'\n',cwd=ROOT,capture_output=True,text=True,timeout=250)
                if result.returncode!=0:raise RuntimeError('typed composed schema lab stopped: '+('\n'.join(x for x in result.stdout.splitlines() if x.startswith('FAIL')) or 'driver error'))
                lines=result.stdout.splitlines();assert len(lines)==8 and all(x.startswith('PASS ') for x in lines)
                for line in lines:h.check(True,line[5:])
            h.check((source_rows(src),snapshot(src),raw_public(dst),sentinel(dst),snapshot(backup),sentinel(backup),parent(dst),parent(backup))==base,'source, unselected target, existing parent physical identities and exact rows, and restored raw state unchanged')
            def logical_graph(node):
                return sql(node,f"""SELECT jsonb_build_object(
 'tables',(SELECT jsonb_agg(jsonb_build_array(c.relname,pg_get_userbyid(c.relowner),c.relacl) ORDER BY c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND c.relkind='r'),
 'columns',(SELECT jsonb_agg(jsonb_build_array(c.relname,a.attnum,a.attname,a.attnotnull,format_type(a.atttypid,a.atttypmod)) ORDER BY c.relname,a.attnum) FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND c.relkind='r' AND a.attnum>0),
 'keys',(SELECT jsonb_agg(jsonb_build_array(c.relname,k.conname,k.contype,pg_get_constraintdef(k.oid,true),k.convalidated,k.condeferrable) ORDER BY c.relname,k.conname) FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}'),
 'indexes',(SELECT jsonb_agg(jsonb_build_array(c.relname,pg_get_indexdef(c.oid),i.indisunique,i.indisprimary,i.indisvalid) ORDER BY c.relname) FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}'),
 'internal_ri',(SELECT count(*) FROM pg_trigger g JOIN pg_class c ON c.oid=g.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND g.tgisinternal AND g.tgenabled='O'))::text;""",True)
            graph=json.loads(logical_graph(dst));h.check(logical_graph(src)==logical_graph(dst) and len(graph['tables'])==count and len(graph['keys'])==2*count+(count-1 if count==2 else count-2) and len(graph['indexes'])==2*count+(count-1 if count==2 else count-2) and graph['internal_ri']==4*(count-1 if count==2 else count-2),'independent exact PK/UNIQUE/IX/FK graph, owners, ACL, simple columns and RI')
            h.check(all(sql(dst,f'SELECT count(*) FROM {SCHEMA}.table_{i:02d};',True)=='0' for i in range(1,count)),'all new child tables empty; source rows not copied')
        finally:
            for n in names:h.cleanup_container(n)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB;h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact Docker inventory restored')
    print(f'PostgreSQL related schema native checks: {h.N}',flush=True)
if __name__=='__main__':main()
