"""Independent fixed native multi-heap schema qualification in owned disposable labs."""
from pathlib import Path
import os, secrets, subprocess, json
from pg_cluster_missing_key_native import inventory
ROOT=Path(__file__).resolve().parents[2]
SELECTOR='BLUEGATE_PG_RELATED_SCHEMA_NATIVE_ONLY'
SCHEMA='bg_compose_related'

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
GRANT CREATE ON DATABASE dbcmp TO dbcmp_writer;""")
        try:
            h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
            src,dst,backup=names
            for side,node in zip(('src','dst','restore'),names):
                actual,_=h.launch('PostgreSql',side);assert node==actual;roles(node)
            for node,tag in ((src,'source'),(dst,'target')):
                sql(node,f"CREATE TABLE public.bg_schema_marker(marker text NOT NULL); INSERT INTO public.bg_schema_marker VALUES('{nonce}:{tag}'); GRANT SELECT ON public.bg_schema_marker TO dbcmp_reader,dbcmp_writer; CREATE TABLE public.bg_schema_keep(n integer); INSERT INTO public.bg_schema_keep VALUES (17),(29),(29),(NULL);")
            setup=f'CREATE SCHEMA {SCHEMA};'
            for i in range(count):
                table=f'{SCHEMA}.table_{i:02d}';setup+=f'CREATE TABLE {table}(id integer NOT NULL, code integer NOT NULL'+(', parent_id integer' if i else '')+') USING heap TABLESPACE pg_default;'
                setup+=f'ALTER TABLE {table} ADD CONSTRAINT pk_{i:02d} PRIMARY KEY(id); ALTER TABLE {table} ADD CONSTRAINT uq_{i:02d} UNIQUE(code);'
                if i:
                    setup+=f'CREATE INDEX ix_{i:02d} ON {table}(parent_id); ALTER TABLE {table} ADD CONSTRAINT fk_{i:02d} FOREIGN KEY(parent_id) REFERENCES {SCHEMA}.table_{i-1:02d}(id) ON UPDATE NO ACTION ON DELETE NO ACTION; INSERT INTO {table} VALUES(1,10,1),(2,20,NULL);'
                else:setup+=f'INSERT INTO {table} VALUES(1,10),(2,20);'
            writer(src,setup)
            h.check(all(sql(n,'SHOW server_version_num;',True)=='170012' for n in names),'pinned PostgreSQL 17.12')
            h.check(all(writer(n,"SELECT (session_user=current_user AND has_database_privilege(current_database(),'CREATE') AND NOT (SELECT rolsuper FROM pg_roles WHERE rolname=current_user))::text;")=='true' for n in names),'direct ordinary owner authenticated')
            h.check(absent(dst) and absent(backup),'target and restored namespaces initially absent')
            dump=h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','--format=p','dbcmp']);assert 'CREATE TABLE public.bg_schema_keep' in dump
            h.dbcmd('PostgreSql',backup,dump+'\n');h.check(len({sql(n,'SELECT system_identifier::text FROM pg_control_system();',True) for n in names})==3 and sentinel(dst,False)==sentinel(backup,False),'actual backup restored to third independent cluster')
            base=(source_rows(src),snapshot(src),raw_public(dst),sentinel(dst),snapshot(backup),sentinel(backup))
            with h.relay_endpoint('PostgreSql',src,h.NETS[0]) as sp,h.relay_endpoint('PostgreSql',dst,h.NETS[0]) as tp,h.relay_endpoint('PostgreSql',backup,h.NETS[0]) as bp:
                request={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',bp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,'dbcmp_writer',h.WRITE),'nonce':nonce,'schema':SCHEMA,'count':count}
                result=subprocess.run([str(h.DOTNET),str(driver),'--related-schema-native-lab'],env=os.environ,input=json.dumps(request)+'\n',cwd=ROOT,capture_output=True,text=True,timeout=250)
                if result.returncode!=0:raise RuntimeError('typed composed schema lab stopped: '+('\n'.join(x for x in result.stdout.splitlines() if x.startswith('FAIL')) or 'driver error'))
                lines=result.stdout.splitlines();assert len(lines)==8 and all(x.startswith('PASS ') for x in lines)
                for line in lines:h.check(True,line[5:])
            h.check((source_rows(src),snapshot(src),raw_public(dst),sentinel(dst),snapshot(backup),sentinel(backup))==base,'source, unselected target physical catalog/data and restored raw state unchanged')
            def logical_graph(node):
                return sql(node,f"""SELECT jsonb_build_object(
 'tables',(SELECT jsonb_agg(jsonb_build_array(c.relname,pg_get_userbyid(c.relowner),c.relacl) ORDER BY c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND c.relkind='r'),
 'columns',(SELECT jsonb_agg(jsonb_build_array(c.relname,a.attnum,a.attname,a.attnotnull,format_type(a.atttypid,a.atttypmod)) ORDER BY c.relname,a.attnum) FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND c.relkind='r' AND a.attnum>0),
 'keys',(SELECT jsonb_agg(jsonb_build_array(c.relname,k.conname,k.contype,pg_get_constraintdef(k.oid,true),k.convalidated,k.condeferrable) ORDER BY c.relname,k.conname) FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}'),
 'indexes',(SELECT jsonb_agg(jsonb_build_array(c.relname,pg_get_indexdef(c.oid),i.indisunique,i.indisprimary,i.indisvalid) ORDER BY c.relname) FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}'),
 'internal_ri',(SELECT count(*) FROM pg_trigger g JOIN pg_class c ON c.oid=g.tgrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}' AND g.tgisinternal AND g.tgenabled='O'))::text;""",True)
            graph=json.loads(logical_graph(dst));h.check(logical_graph(src)==logical_graph(dst) and len(graph['tables'])==count and len(graph['keys'])==3*count-1 and len(graph['indexes'])==3*count-1 and graph['internal_ri']==4*(count-1),'independent exact PK/UNIQUE/IX/FK graph, owners, ACL, simple columns and RI')
            h.check(all(sql(dst,f'SELECT count(*) FROM {SCHEMA}.table_{i:02d};',True)=='0' for i in range(count)),'all created ordinary tables empty; source rows not copied')
        finally:
            for n in names:h.cleanup_container(n)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB;h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact Docker inventory restored')
    print(f'PostgreSQL related schema native checks: {h.N}',flush=True)
if __name__=='__main__':main()
