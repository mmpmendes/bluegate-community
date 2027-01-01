"""Native positive typed compound CREATE contract; never run mixed defensive suite.

This observes the separate closed typed contract only in disposable labs.
It does not qualify the product Apply route or change its gates.
"""
from pathlib import Path
import os
import shutil
import secrets
import subprocess

ROOT = Path(__file__).resolve().parents[2]
SELECTOR = "BLUEGATE_PG_COMPOUND_TYPED_NATIVE_ONLY"
SCHEMA = "bg_id_scope"
TABLE = "things"
SEQUENCE = "things_allocator"
BODY = ('CREATE TABLE "bg_id_scope"."things" ("id" integer GENERATED ALWAYS AS IDENTITY '
        '(SEQUENCE NAME "bg_id_scope"."things_allocator" START WITH 1 INCREMENT BY 1 '
        'MINVALUE 1 MAXVALUE 2147483647 CACHE 1 NO CYCLE), "n" integer NOT NULL DEFAULT 7, CONSTRAINT "ck_things_n" CHECK ("n">=0));')


def main():
    assert __debug__
    assert os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED") == "1"
    assert {k for k, v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v == "1"} == {SELECTOR}
    assert "IdentityCreateNativeGatePassed=>true;" in (ROOT / "src/DbCompare.PostgreSql/PostgreSqlCreateIdentityReview.cs").read_text()
    driver = ROOT / 'tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll'
    assert driver.is_file()
    app = (ROOT / "src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll").resolve()
    assert Path(os.environ.get("DB_SECURITY_APP", str(app))).resolve() == app
    tmp = Path(os.environ["DB_SECURITY_TMP"]).resolve()
    assert tmp.is_dir() and tmp != ROOT and ROOT not in tmp.parents
    assert shutil.disk_usage(tmp).free >= 120 * 1024**3
    assert shutil.disk_usage("/").free >= 35 * 1024**3
    available = next(int(line.split()[1]) for line in Path("/proc/meminfo").read_text().splitlines() if line.startswith("MemAvailable:"))
    assert available >= 12 * 1024**2
    # Import only the established labelled local lab lifecycle;
    # do not call run.main() or any mixed fixture or concurrent control.
    import run as h
    assert h.APP == app
    h.cmd(["docker", "image", "inspect", h.PG_IMAGE])
    names = [h.LAB + "-postgresql-" + side for side in ("src", "dst")]
    made = False

    def sql(node, statement, query=False, database="dbcmp"):
        h.assert_own(node)
        return h.dbcmd("PostgreSql", node, statement, database=database, query=query)

    def sentinel(node, database="dbcmp", physical=True):
        prefix = "'public.bg_identity_witness'::regclass::oid::text||'|'||" if physical else ""
        return sql(node, "SELECT " + prefix + "array_agg(n ORDER BY n)::text FROM public.bg_identity_witness;", True, database)

    def absent(node, database="dbcmp"):
        return sql(node, """SELECT NOT EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname='bg_id_scope' AND c.relname IN ('things','_things','things_allocator'))
 AND NOT EXISTS(SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace
 WHERE n.nspname='bg_id_scope' AND t.typname IN ('things','_things','things_allocator'));""", True, database) == "t"

    def scope_schema(node, database="dbcmp"):
        return sql(node, "SELECT json_build_array(pg_get_userbyid(nspowner),nspacl) FROM pg_namespace WHERE nspname='bg_id_scope';", True, database)

    def protected(node):
        return sql(node, """SELECT json_build_array(
 (SELECT json_agg(json_build_array(oid,rolname,rolsuper,rolinherit,rolcreaterole,rolcreatedb,rolreplication,rolbypassrls) ORDER BY oid) FROM pg_roles WHERE rolname IN ('dbcmp_reader','dbcmp_writer')),
 (SELECT json_agg(json_build_array(n.oid,n.nspname,n.nspowner,n.nspacl) ORDER BY n.oid) FROM pg_namespace n WHERE n.nspname IN ('public','bg_id_scope')),
 (SELECT json_agg(json_build_array(c.oid,c.relowner,c.relacl,c.relfilenode) ORDER BY c.oid) FROM pg_class c WHERE c.oid='public.bg_identity_witness'::regclass),
 (SELECT json_agg(json_build_array(d.defaclrole,d.defaclnamespace,d.defaclobjtype,d.defaclacl) ORDER BY d.oid) FROM pg_default_acl d),
 (SELECT json_agg(json_build_array(roleid,member,grantor,admin_option,inherit_option,set_option) ORDER BY roleid,member,grantor) FROM pg_auth_members)
);""",True)

    def identities(node):
        return sql(node, """SELECT json_build_array(c.oid,c.relfilenode,c.reltype,a.attnum,a.attoptions,s.oid,s.relfilenode)
 FROM pg_namespace n JOIN pg_class c ON c.relnamespace=n.oid AND c.relname='things'
 JOIN pg_attribute a ON a.attrelid=c.oid AND a.attname='id'
 JOIN pg_class s ON s.relnamespace=n.oid AND s.relname='things_allocator' WHERE n.nspname='bg_id_scope';""", True)

    def allocator(node):
        return sql(node, "SELECT COALESCE((SELECT array_agg(id::text||':'||n::text ORDER BY id)::text FROM bg_id_scope.things),'{}')||'|'||last_value::text||'|'||is_called::text FROM bg_id_scope.things_allocator;", True)

    def native(node):
        return sql(node, """SELECT c.relkind='r' AND c.relpersistence='p' AND NOT c.relispartition
 AND pg_get_userbyid(c.relowner)='dbcmp_writer' AND pg_get_userbyid(s.relowner)='dbcmp_writer'
 AND c.relacl IS NULL AND s.relacl IS NULL AND a.attacl IS NULL
 AND a.attnum=1 AND a.atttypid='pg_catalog.int4'::regtype AND a.attnotnull AND a.attidentity='a' AND a.attgenerated=''
 AND s.relkind='S' AND p.seqtypid='pg_catalog.int4'::regtype AND p.seqstart=1 AND p.seqincrement=1 AND p.seqmin=1 AND p.seqmax=2147483647 AND p.seqcache=1 AND NOT p.seqcycle
 AND EXISTS(SELECT 1 FROM pg_depend d WHERE d.classid='pg_class'::regclass AND d.objid=s.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=c.oid AND d.refobjsubid=a.attnum AND d.deptype='i')
 AND (SELECT count(*) FROM pg_attribute x WHERE x.attrelid=c.oid AND x.attnum>0)=2
 AND EXISTS(SELECT 1 FROM pg_attribute x JOIN pg_attrdef d ON d.adrelid=x.attrelid AND d.adnum=x.attnum WHERE x.attrelid=c.oid AND x.attnum=2 AND x.attname='n' AND x.atttypid='pg_catalog.int4'::regtype AND x.attnotnull AND x.attidentity='' AND x.attgenerated='' AND x.attacl IS NULL AND pg_get_expr(d.adbin,d.adrelid)='7')
 AND (SELECT count(*) FROM pg_attrdef d WHERE d.adrelid=c.oid)=1
 AND (SELECT count(*) FROM pg_constraint x WHERE x.conrelid=c.oid)=1
 AND EXISTS(SELECT 1 FROM pg_constraint x WHERE x.conrelid=c.oid AND x.conname='ck_things_n' AND x.contype='c' AND x.convalidated AND x.conkey=ARRAY[2]::smallint[] AND regexp_replace(pg_get_expr(x.conbin,c.oid),'[ ()]','','g')='n>=0')
 FROM pg_namespace n JOIN pg_class c ON c.relnamespace=n.oid AND c.relname='things'
 JOIN pg_attribute a ON a.attrelid=c.oid AND a.attname='id'
 JOIN pg_class s ON s.relnamespace=n.oid AND s.relname='things_allocator'
 JOIN pg_sequence p ON p.seqrelid=s.oid WHERE n.nspname='bg_id_scope';""", True) == "t"

    try:
        h.cmd(["docker", "network", "create", "--label", h.LABEL, h.NETS[0]])
        made = True
        src, _ = h.launch("PostgreSql", "src")
        dst, _ = h.launch("PostgreSql", "dst")
        assert [src, dst] == names and src != dst
        nonce=secrets.token_hex(24)
        for node, source in ((src, True), (dst, False)):
            sql(node, f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}';
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}';
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
CREATE TABLE public.bg_compound_marker(marker text NOT NULL);
INSERT INTO public.bg_compound_marker VALUES ('{nonce + (':source' if source else ':target')}');
GRANT SELECT ON public.bg_compound_marker TO dbcmp_reader,dbcmp_writer;
CREATE SCHEMA bg_id_scope AUTHORIZATION dbcmp_writer;
CREATE TABLE public.bg_identity_witness(n integer);
INSERT INTO public.bg_identity_witness VALUES (17),(29);
{"SET ROLE dbcmp_writer; " + BODY + " INSERT INTO bg_id_scope.things DEFAULT VALUES; INSERT INTO bg_id_scope.things DEFAULT VALUES; RESET ROLE;" if source else ""}
""")
        h.check(all(sql(n, "SHOW server_version_num;", True) == "170012" for n in names), "exact ordinary PostgreSQL 17.12 labs")
        h.check(all(sql(n, "SELECT count(*) FROM pg_roles WHERE rolname IN ('dbcmp_reader','dbcmp_writer') AND rolcanlogin AND NOT rolsuper AND NOT rolcreaterole AND NOT rolcreatedb AND NOT rolreplication AND NOT rolbypassrls;", True) == "2" for n in names), "ordinary distinct reader and writer roles")
        h.check(native(src) and allocator(src) == "{1:7,2:7}|2|true" and absent(dst), "native source identity and used allocator, target absent")
        initial = (identities(src), allocator(src), sentinel(src), sentinel(dst), scope_schema(src), scope_schema(dst))
        protected_before = (protected(src), protected(dst))
        h.check(initial[2].endswith("|{17,29}") and initial[3].endswith("|{17,29}"), "unselected source and target witness")

        # Create and restore a real logical backup in a separate owned lab DB.
        h.assert_own(dst)
        backup = h.cmd(["docker", "exec", dst, "pg_dump", "-U", "postgres", "--no-password", "dbcmp"])
        assert "CREATE SCHEMA bg_id_scope" in backup and "CREATE TABLE public.bg_identity_witness" in backup
        sql(dst, "CREATE DATABASE bg_verify TEMPLATE template0;", database="postgres")
        sql(dst, backup + "\n", database="bg_verify")
        backup_state = (scope_schema(dst, "bg_verify"), sentinel(dst, "bg_verify", physical=False), absent(dst, "bg_verify"))
        h.check(backup_state == (initial[5], "{17,29}", True), "restored actual target backup verified")

        # Verify the native authenticated ordinary schema owner.
        owner = h.cmd(["docker", "exec", "-i", "-e", "PGPASSWORD", dst, "psql", "-X", "-Atq", "-v", "ON_ERROR_STOP=1", "-h", "127.0.0.1", "-U", "dbcmp_writer", "-d", "dbcmp"],
            input="SELECT session_user=current_user AND current_user=pg_get_userbyid(nspowner) AND NOT r.rolsuper AND has_schema_privilege(n.oid,'CREATE') AND has_schema_privilege(n.oid,'USAGE') FROM pg_namespace n JOIN pg_roles r ON r.rolname=current_user WHERE n.nspname='bg_id_scope';\n",
            env={**os.environ, "PGPASSWORD": h.WRITE})
        h.check(owner == "t", "actual authenticated ordinary owner, existing native rights")

        # Closed typed contract native test, never product Apply.
        with h.relay_endpoint("PostgreSql", src, h.NETS[0]) as sr, h.relay_endpoint("PostgreSql", dst, h.NETS[0]) as dr:
            env={**os.environ,"DB_SECURITY_SOURCE":h.connection("PostgreSql",sr,"dbcmp_reader",h.READ),
                 "DB_SECURITY_TARGET":h.connection("PostgreSql",dr,"dbcmp_reader",h.READ),
                 "DB_SECURITY_WRITER":h.connection("PostgreSql",dr,"dbcmp_writer",h.WRITE),
                 "DB_SECURITY_COMPOUND_NONCE":nonce}
            result=subprocess.run([str(h.DOTNET),str(driver),"--compound-identity-native-lab"],env=env,cwd=ROOT,capture_output=True,text=True,timeout=150)
            if result.returncode!=0:
                safe=(result.stderr or "").replace(h.READ,"[redacted]").replace(h.WRITE,"[redacted]").replace(h.PASSWORD,"[redacted]")
                raise RuntimeError("closed typed native lab stopped: "+safe[:300])
            expected=["complete native graph and exact absence typed draft","rollback candidate postconditions","independent native rollback absence","commit candidate postconditions","independent native committed graph"]
            h.check(result.stdout.splitlines()==["PASS compound identity: "+x for x in expected], "exact ordered native driver proof")
            for label in expected:
                h.check(True,label)
        h.check(native(src) and allocator(src) == "{1:7,2:7}|2|true", "independent source table shape and allocator unchanged")
        h.check((protected(src), protected(dst)) == protected_before, "existing observed ACL and role memberships unchanged")
        h.check(native(dst) and allocator(dst) == "{}|1|false", "new empty compound table, exact named CHECK/literal DEFAULT and uncalled owned allocator")
        h.check((identities(src), allocator(src), sentinel(src), sentinel(dst), scope_schema(src), scope_schema(dst)) == initial, "source identity/rows/allocator, unselected rows, and schema ACL preserved")
        h.check((scope_schema(dst, "bg_verify"), sentinel(dst, "bg_verify", physical=False), absent(dst, "bg_verify")) == backup_state, "restored backup unchanged")
    finally:
        for name in names:
            h.cleanup_container(name)
        if made:
            assert h.cmd(["docker", "network", "inspect", h.NETS[0], "--format", '{{index .Labels "bluegate.security"}}']) == h.LAB
            h.cmd(["docker", "network", "rm", h.NETS[0]])
    h.check(not h.cmd(["docker", "ps", "-a", "--filter", "label=" + h.LABEL, "--format", "{{.Names}}"]), "ordinary fixture containers removed")
    h.check(not h.cmd(["docker", "network", "ls", "--filter", "label=" + h.LABEL, "--format", "{{.Name}}"]), "ordinary fixture network removed")
    print(f"PostgreSQL ordinary compound CREATE typed native contract checks: {h.N}", flush=True)


if __name__ == "__main__":
    main()
