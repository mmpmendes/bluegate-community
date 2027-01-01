"""Positive ordinary existing PostgreSQL date DEFAULT creation, distinct fixed valid leap date."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import shutil
import secrets
import tempfile
import urllib.request

SELECTOR="BLUEGATE_PG_DATE_MAKE_DATE_ORDINARY_WEB_ONLY"
EXPECTED=24
SQL='ALTER TABLE "lab_date"."ordinary" ALTER COLUMN "label" SET DEFAULT pg_catalog.make_date(2032, 2, 29);'
HEADER=("-- PostgreSQL reviewed DDL export (not executed by export; separate approval required for Apply)\n"
        "BEGIN;\nSET LOCAL search_path TO pg_catalog;\nSET LOCAL lock_timeout='3s';\n")

def preflight(env, root):
    active={k for k,v in env.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}
    if active!={SELECTOR} or env.get("BLUEGATE_DML_IDENTITY_ENGINE") or env.get("BLUEGATE_LAB_TERMS_ACCEPTED")!="1" or not __debug__:
        raise SystemExit("Select only the ordinary new date DEFAULT trial")
    app=(root/"src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll").resolve()
    if Path(env.get("DB_SECURITY_APP",str(app))).resolve()!=app or not app.is_file():
        raise SystemExit("Exact local Release Web build required")
    if "DateFunctionDefaultValidated=>true;" not in (root/"src/DbCompare.PostgreSql/PostgreSqlDateFunctionDefaultApply.cs").read_text():
        raise SystemExit("Date DEFAULT not enabled in the authorized isolated feature candidate")
    return app

def main():
    root=Path(__file__).resolve().parents[2]
    app=preflight(os.environ,root)
    tmp=Path(os.environ["DB_SECURITY_TMP"]).resolve()
    assert tmp.is_dir() and tmp!=root and root not in tmp.parents
    assert shutil.disk_usage(tmp).free>=120*1024**3 and shutil.disk_usage("/").free>=35*1024**3
    available=next(int(l.split()[1]) for l in Path("/proc/meminfo").read_text().splitlines() if l.startswith("MemAvailable:"))
    assert available>=12*1024**2
    nonce=secrets.token_hex(24)
    import run as h
    assert h.APP==app
    h.cmd(["docker","image","inspect",h.PG_IMAGE])
    names=[h.LAB+"-postgresql-"+side for side in ("src","dst")]
    made=False;proc=None
    try:
        h.cmd(["docker","network","create","--label",h.LABEL,h.NETS[0]]);made=True
        src,_=h.launch("PostgreSql","src");dst,_=h.launch("PostgreSql","dst")
        assert [src,dst]==names and src!=dst
        for node,side in ((src,True),(dst,False)):
            h.assert_own(node)
            default=" DEFAULT pg_catalog.make_date(2032, 2, 29)" if side else ""
            h.dbcmd("PostgreSql",node,f"""
CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}';
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}';
REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
CREATE SCHEMA lab_date AUTHORIZATION dbcmp_writer;
SET ROLE dbcmp_writer;
CREATE TABLE lab_date.ordinary(label date{default});
CREATE TABLE lab_date.keep(n int NOT NULL); INSERT INTO lab_date.keep VALUES(17),(29);
CREATE TABLE lab_date.marker(marker text NOT NULL); INSERT INTO lab_date.marker VALUES('{nonce+("source" if side else "target")}');
INSERT INTO lab_date.ordinary VALUES (NULL),('2020-02-29'),('2020-02-29'),('2030-01-01');
RESET ROLE;
""")
        profile="""SELECT current_database()='dbcmp' AND current_setting('server_version_num')='170012'
 AND (SELECT datlocprovider='c' FROM pg_catalog.pg_database WHERE datname=current_database())
 AND (SELECT count(*)=2 AND bool_and(rolcanlogin AND NOT rolsuper AND NOT rolcreaterole
 AND NOT rolcreatedb AND NOT rolreplication AND NOT rolbypassrls)
 FROM pg_catalog.pg_roles WHERE rolname IN ('dbcmp_reader','dbcmp_writer'))
 AND has_function_privilege('dbcmp_reader','pg_catalog.pg_control_system()','EXECUTE')
 AND has_function_privilege('dbcmp_writer','pg_catalog.pg_control_system()','EXECUTE')
 AND (SELECT pg_get_userbyid(c.relowner)='dbcmp_writer' AND c.relacl IS NULL AND n.nspacl IS NULL
 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE c.oid='lab_date.ordinary'::regclass);"""
        h.check(all(h.dbcmd("PostgreSql",n,profile,query=True)=="t" for n in names),"two ordinary disposable profiles and existing test owner")
        ids=[h.dbcmd("PostgreSql",n,"SELECT system_identifier::text FROM pg_catalog.pg_control_system();",query=True) for n in names]
        h.check(all(x.isdecimal() for x in ids) and ids[0]!=ids[1],"distinct physical databases")
        def snap(node,database="dbcmp"):
            return json.loads(h.dbcmd("PostgreSql",node,"""SET ROLE dbcmp_writer; BEGIN READ ONLY;
SELECT json_build_array(c.oid::bigint,pg_relation_filenode(c.oid)::bigint,
(SELECT json_agg(label ORDER BY label NULLS FIRST) FROM ONLY lab_date.ordinary),
(SELECT pg_get_expr(adbin,adrelid) FROM pg_attrdef WHERE adrelid=c.oid AND adnum=1))
FROM pg_class c WHERE c.oid='lab_date.ordinary'::regclass;
ROLLBACK;""",query=True,database=database))
        def native(node,database="dbcmp"):
            h.assert_own(node)
            return h.dbcmd("PostgreSql",node,"""SET search_path=pg_catalog;
SELECT pg_get_expr(ad.adbin,ad.adrelid,true)||'|'||
 (a.attnum=1 AND a.atttypid='pg_catalog.date'::regtype AND NOT a.attnotnull AND a.attacl IS NULL AND a.attidentity='' AND a.attgenerated=''
 AND p.pronamespace='pg_catalog'::regnamespace AND p.prosrc='make_date' AND p.provolatile='i' AND p.proisstrict AND NOT p.prosecdef AND p.proconfig IS NULL
 AND strpos(ad.adbin::text,'{FUNCEXPR :funcid '||p.oid||' :funcresulttype 1082 :funcretset false :funcvariadic false :funcformat 0 :funccollid 0 :inputcollid 0 ')=1
 AND length(ad.adbin::text)-length(replace(ad.adbin::text,'{',''))=4
 AND (SELECT count(*) FROM pg_depend d WHERE d.classid='pg_attrdef'::regclass AND d.objid=ad.oid AND d.objsubid=0 AND d.refclassid='pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='a')=1
 AND (SELECT count(*) FROM pg_depend d WHERE d.classid='pg_attrdef'::regclass AND d.objid=ad.oid)=1
 AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_attrdef'::regclass AND d.refobjid=ad.oid))::text
FROM pg_attrdef ad JOIN pg_class t ON t.oid=ad.adrelid JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=ad.adnum
JOIN pg_proc p ON p.oid='pg_catalog.make_date(integer,integer,integer)'::regprocedure
WHERE t.oid='lab_date.ordinary'::regclass AND ad.adnum=1;""",query=True,database=database)
        def protected(node,database="dbcmp"):
            return h.dbcmd("PostgreSql",node,"""SELECT json_build_array(
 (SELECT json_agg(s ORDER BY s.oid) FROM (SELECT oid,nspname,nspowner,nspacl FROM pg_namespace WHERE nspname='lab_date') s),
 (SELECT json_agg(t ORDER BY t.oid) FROM (SELECT c.oid,c.relname,c.relfilenode,c.relowner,c.relacl,c.relreplident,c.reloptions,c.relnamespace,c.reltype,rt.typarray,
   (SELECT json_agg(a ORDER BY a.attnum) FROM (SELECT attnum,attname,atttypid,atttypmod,attnotnull,attacl FROM pg_attribute WHERE attrelid=c.oid AND attnum>0) a) attrs
   FROM pg_class c JOIN pg_namespace s ON s.oid=c.relnamespace JOIN pg_type rt ON rt.oid=c.reltype WHERE s.nspname='lab_date' AND c.relkind='r') t),
 (SELECT json_agg(r ORDER BY r.oid) FROM (SELECT oid,rolname,rolsuper,rolinherit,rolcreaterole,rolcreatedb,rolcanlogin,rolreplication,rolbypassrls FROM pg_roles WHERE rolname IN ('dbcmp_reader','dbcmp_writer')) r),
 (SELECT json_agg(a ORDER BY a.roleid,a.member,a.grantor) FROM pg_auth_members a JOIN pg_roles r ON r.oid=a.member WHERE r.rolname IN ('dbcmp_reader','dbcmp_writer')),
 (SELECT json_agg(n ORDER BY n) FROM lab_date.keep),(SELECT json_agg(marker ORDER BY marker) FROM lab_date.marker))::text;""",query=True,database=database)
        def source_def_id(node):
            return h.dbcmd("PostgreSql",node,"SELECT oid::text FROM pg_attrdef WHERE adrelid='lab_date.ordinary'::regclass AND adnum=1;",query=True)
        expected_native="make_date(2032, 2, 29)|true"
        before_src=snap(src);before_dst=snap(dst)
        h.check(before_src[2]==before_dst[2]==[None,"2020-02-29","2020-02-29","2030-01-01"] and
                before_src[3]=="make_date(2032, 2, 29)" and before_dst[3] is None,"ordinary initial values and only missing DEFAULT")
        h.check(native(src)==expected_native and native(dst)=="","exact independent native pinned function/dependency graph and target absence")
        source_id=source_def_id(src)
        protect=(protected(src),protected(dst))
        h.assert_own(dst);backup="/tmp/bg_date_make_date_ordinary.dump"
        h.cmd(["docker","exec",dst,"pg_dump","-U","postgres","-Fc","-f",backup,"dbcmp"])
        h.cmd(["docker","exec",dst,"createdb","-U","postgres","bg_verify"])
        h.cmd(["docker","exec",dst,"pg_restore","-U","postgres","-d","bg_verify",backup])
        backup_snap=snap(dst,"bg_verify")
        h.check(backup_snap[2:]==before_dst[2:] and native(dst,"bg_verify")=="","real target backup restored and verified")
        backup_protect=protected(dst,"bg_verify")
        with h.relay_endpoint("PostgreSql",src,h.NETS[0]) as sr,h.relay_endpoint("PostgreSql",dst,h.NETS[0]) as dr:
            assert sr!=dr
            with tempfile.TemporaryDirectory(prefix="bg-date-make-date-ordinary-",dir=os.environ["DB_SECURITY_TMP"]) as path:
                port=h.freeport()
                env={**os.environ,"DBCOMPARE_WEB_PORT":str(port),"DBCOMPARE_WEB_CONTAINER":"0","DBCOMPARE_WEB_LOCAL_LAB":"1","DBCOMPARE_REVIEW_SECONDS":"60","DBCOMPARE_WEB_WORK":path}
                with open(Path(path)/"web.log","w+") as log:
                    proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=root/"src/DbCompare.Web",env=env,stdout=log,stderr=log)
                    try:
                        url=f"http://127.0.0.1:{port}"
                        h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20)
                        api=h.Api(url)
                        try:
                            api.connect("PostgreSql",h.connection("PostgreSql",sr,"dbcmp_reader",h.READ),h.connection("PostgreSql",dr,"dbcmp_reader",h.READ))
                            def column():
                                api.compare("ddl")
                                status,page=api.req("ddl/page?filter=All&offset=0&limit=100&search=ordinary")
                                assert status==200
                                row,=[x["row"] for x in page["rows"] if x["row"]["key"]=={"kind":"Column","schema":"lab_date","parent":"ordinary","name":"label"}]
                                return row
                            row=column()
                            h.check(row["state"]=="Different" and row["selectable"] and row["differenceId"],"single ordinary date column selectable")
                            selected=[row["differenceId"]]
                            review=api.review("ddl",selected)
                            status,plan=api.req("preview")
                            if not review.get("eligible"):
                                raise RuntimeError("Ordinary date review did not qualify")
                            h.check(status==200 and plan["requested"]==plan["included"]==selected and not plan["addedDependencies"] and
                                    review["planHash"]==plan["planSha256"] and review["ddl"]["sql"]==SQL and
                                    plan["script"]==HEADER+SQL+"\nCOMMIT;\n" and
                                    plan["scriptSha256"]==hashlib.sha256(plan["script"].encode()).hexdigest() and snap(dst)==before_dst,
                                    "exact reviewed selected SQL, no mutation before confirmation")
                            protection=review.get("ddl",{}).get("pgDateProtectionSha256")
                            h.check(isinstance(protection,str) and len(protection)==64 and all(c in "0123456789abcdef" for c in protection),
                                    "mandatory catalog journal bound to the reviewed execution")
                            api.apply(review,h.connection("PostgreSql",dr,"dbcmp_writer",h.WRITE),"committed")
                            h.check(column()["state"]=="Equal" and snap(src)==before_src and snap(dst)==[*before_dst[:3],"make_date(2032, 2, 29)"],
                                    "final comparison equal with physical identity and existing data preserved")
                            h.check(native(src)==native(dst)==expected_native and source_def_id(src)==source_id and (protected(src),protected(dst))==protect,
                                    "independent postcommit pinned graph, source identity, owner/ACL/roles, physical tables and sentinel preserved")
                            after=snap(dst)
                            witness=h.dbcmd("PostgreSql",dst,"""BEGIN; SET LOCAL ROLE dbcmp_writer;
INSERT INTO lab_date.ordinary DEFAULT VALUES RETURNING label::text;
ROLLBACK;""",query=True)
                            h.check(witness=="2032-02-29" and snap(dst)==after and (protected(src),protected(dst))==protect,"future omitted insert yields leap date, witness rolled back")
                            h.check(snap(dst,"bg_verify")==backup_snap and protected(dst,"bg_verify")==backup_protect and native(dst,"bg_verify")=="","restored independent backup untouched")
                        finally:
                            api.close()
                    finally:
                        proc.terminate()
                        try:proc.wait(timeout=10)
                        except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
                        proc=None
    finally:
        if proc is not None and proc.poll() is None:proc.kill();proc.wait(timeout=5)
        for n in names:h.cleanup_container(n)
        if made:
            assert h.cmd(["docker","network","inspect",h.NETS[0],"--format",'{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(["docker","network","rm",h.NETS[0]])
    h.check(not h.cmd(["docker","ps","-a","--filter","label="+h.LABEL,"--format","{{.Names}}"]),"ordinary trial containers removed")
    h.check(not h.cmd(["docker","network","ls","--filter","label="+h.LABEL,"--format","{{.Name}}"]),"ordinary trial network removed")
    assert h.N==EXPECTED,f"Unexpected counted functional checks: {h.N}"
    print(f"PostgreSQL ordinary new date DEFAULT functional checks: {h.N}",flush=True)

if __name__=="__main__":main()
