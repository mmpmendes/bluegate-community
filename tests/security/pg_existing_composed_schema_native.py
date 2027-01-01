"""Independent fixed native multi-heap schema qualification in owned disposable labs."""
from pathlib import Path
import os, secrets, subprocess, json
from pg_cluster_missing_key_native import inventory
ROOT=Path(__file__).resolve().parents[2]
SELECTOR='BLUEGATE_PG_EXISTING_COMPOSED_SCHEMA_NATIVE_ONLY'
SCHEMA='bg_compose_existing'

def main():
    assert __debug__ and os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED')=='1'
    assert {k for k,v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v=='1'}=={SELECTOR}
    import run as h
    assert not h.cmd(['docker','ps','-q']), 'exclusive disposable Docker slot required'
    h.cmd(['docker','image','inspect',h.PG_IMAGE]);before=inventory(h)
    driver=ROOT/'tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll'
    assert driver.is_file()
    for count in (2,3):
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
            return sql(node,'SELECT '+"||'|'||".join(f'(SELECT array_agg(n ORDER BY n)::text FROM {SCHEMA}.table_{i:02d})' for i in range(count))+';',True)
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
            writer(src,f'CREATE SCHEMA {SCHEMA}; '+''.join(f'CREATE TABLE {SCHEMA}.table_{i:02d}(n integer{" NOT NULL" if i%2 else ""}) USING heap TABLESPACE pg_default; INSERT INTO {SCHEMA}.table_{i:02d} VALUES ({i+1}),({i+2});' for i in range(count)))
            h.check(all(sql(n,'SHOW server_version_num;',True)=='170012' for n in names),'pinned PostgreSQL 17.12')
            h.check(writer(dst,"SELECT (session_user=current_user AND NOT has_database_privilege(current_database(),'CREATE') AND has_schema_privilege('"+SCHEMA+"','CREATE') AND NOT (SELECT rolsuper FROM pg_roles WHERE rolname=current_user))::text;")=='true','direct ordinary owner without CREATE on database authenticated')
            def namespace(node):
                return sql(node,f"SELECT to_jsonb(n)::text FROM pg_namespace n WHERE n.nspname='{SCHEMA}';",True)
            h.check(not absent(dst) and absent(backup) and sql(dst,f"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='{SCHEMA}';",True)=='0','target schema exists empty; restored namespace initially absent')
            dump=h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','--format=p','dbcmp']);assert 'CREATE TABLE public.bg_schema_keep' in dump
            h.dbcmd('PostgreSql',backup,dump+'\n');h.check(len({sql(n,'SELECT system_identifier::text FROM pg_control_system();',True) for n in names})==3 and sentinel(dst,False)==sentinel(backup,False),'actual backup restored to third independent cluster')
            base=(source_rows(src),snapshot(src),raw_public(dst),sentinel(dst),snapshot(backup),sentinel(backup),namespace(dst))
            with h.relay_endpoint('PostgreSql',src,h.NETS[0]) as sp,h.relay_endpoint('PostgreSql',dst,h.NETS[0]) as tp,h.relay_endpoint('PostgreSql',backup,h.NETS[0]) as bp:
                request={'source':h.connection('PostgreSql',sp,'dbcmp_reader',h.READ),'target':h.connection('PostgreSql',tp,'dbcmp_reader',h.READ),'restore':h.connection('PostgreSql',bp,'dbcmp_reader',h.READ),'owner':h.connection('PostgreSql',tp,'dbcmp_writer',h.WRITE),'nonce':nonce,'schema':SCHEMA,'count':count}
                result=subprocess.run([str(h.DOTNET),str(driver),'--existing-composed-schema-native-lab'],env=os.environ,input=json.dumps(request)+'\n',cwd=ROOT,capture_output=True,text=True,timeout=250)
                if result.returncode!=0:raise RuntimeError('typed composed schema lab stopped: '+('\n'.join(x for x in result.stdout.splitlines() if x.startswith('FAIL')) or 'driver error'))
                lines=result.stdout.splitlines();assert len(lines)==8 and all(x.startswith('PASS ') for x in lines)
                for line in lines:h.check(True,line[5:])
            h.check((source_rows(src),snapshot(src),raw_public(dst),sentinel(dst),snapshot(backup),sentinel(backup),namespace(dst))==base,'source, unselected target catalog/data, existing schema OID/owner/ACL and restored raw state unchanged')
            proof=sql(dst,f"SELECT count(*)::text||'|'||count(*) FILTER (WHERE a.attnotnull)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum=1 WHERE n.nspname='{SCHEMA}' AND c.relkind='r' AND c.relowner=n.nspowner AND c.relacl IS NULL;",True)
            h.check(proof==f'{count}|{count//2}' and all(sql(dst,f'SELECT count(*) FROM {SCHEMA}.table_{i:02d};',True)=='0' for i in range(count)),'independent selected owner, nullability, exact heap count and empty data')
        finally:
            for n in names:h.cleanup_container(n)
            if made:
                assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB;h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'exact Docker inventory restored')
    print(f'PostgreSQL composed schema native checks: {h.N}',flush=True)
if __name__=='__main__':main()
