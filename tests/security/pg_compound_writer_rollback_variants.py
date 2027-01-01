"""Exact normal compound review, rollback and separately admitted Web fixture.

Requires an already built Release test driver and pinned local PG image.
Closed/rollback modes never use product Apply. Admitted mode is separately
gated and invokes only the ordinary reviewed fixture API. No arbitrary SQL
input, mutation outside the fixture, or
permission changes after initial synthetic setup. Run separately from other
Docker labs so the exact inventory comparison is meaningful.
"""
import hashlib
import json
import os
from pathlib import Path
import secrets
import re
import urllib.request
from types import SimpleNamespace
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
SELECTOR = "BLUEGATE_PG_COMPOUND_WRITER_ROLLBACK_ONLY"
WEB_SELECTOR = "BLUEGATE_PG_COMPOUND_WEB_CLOSED_ONLY"
APPLY_SELECTOR = "BLUEGATE_PG_COMPOUND_WEB_APPLY_ONLY"
CASES = {
    "always10": ("ALWAYS", 10, 2, 100, 7, 0),
    "bydefault9": ("BY DEFAULT", 9, -2, 99, 5, 2),
}
EXPECTED_DRIVER = [
    "exact normal review is bound; copied plan refused",
    "independent source/target committed catalog, identity and absence",
    "ordinary owner and serializable writer catalog and physical namespace absence",
    "expected whole catalog, complete native graph, empty rows and initial uncalled allocator",
    "independent committed source and target still unchanged before rollback",
    "rollback restored catalog and namespace absence",
]
EXPECTED_WEB = [
    "normal comparison selects the independent compound table",
    "normal preview accepts only that exact table",
    "normal ordinary preview completes",
    "exact commented review remains ineligible without execution spec",
    "fresh Web evidence bound to both actual physical identities",
    "repeated preview revalidates identical plan and evidence",
]
EXPECTED_APPLY_WEB = [
    EXPECTED_WEB[0],EXPECTED_WEB[1],EXPECTED_WEB[2],
    "exact independent reviewed SQL and typed execution spec",
    "fresh Web evidence bound to both actual physical identities",
    EXPECTED_WEB[5],
    "ordinary separate owner Apply committed exactly one selected operation",
    "consumed review rejected",
    "normal recompare shows equal selected table and supported children",
]

def web_probe(h, source, target, case, output, writer=None, backup_verified=False):
    """Normal HTTP preview; Apply only in separately admitted disposable mode."""
    admitted=writer is not None
    messages_expected=EXPECTED_APPLY_WEB if admitted else EXPECTED_WEB
    assert not admitted or backup_verified

    mode,start,increment,maximum,default,minimum=CASES[case]
    fixed=(f'CREATE TABLE "bg_id_scope"."things" ("id" integer GENERATED {mode} AS IDENTITY '
           f'(SEQUENCE NAME "bg_id_scope"."things_allocator" START WITH {start} INCREMENT BY {increment} '
           f'MINVALUE 1 MAXVALUE {maximum} CACHE 1 NO CYCLE), "n" integer NOT NULL DEFAULT {default}, '
           f'CONSTRAINT "ck_things_n" CHECK ("n">={minimum}));')
    messages=[]
    def check(ok,index):
        assert ok,messages_expected[index]
        messages.append("PASS compound identity: "+messages_expected[index])
    def review(api,chosen,offset=0):
        code,_=api.req("preview",{"mode":"ddl","selected":chosen,"includeDependencies":False,"allowDestructive":False})
        if offset==0:check(code==202,1)
        else:assert code==202
        result=api.wait()
        if offset==0:check(result["state"]=="complete",2)
        else:assert result["state"]=="complete"
        code,plan=api.req("preview");rc,rev=api.req("review")
        assert code==rc==200
        exact=(plan["requested"]==plan["included"]==chosen and not plan["addedDependencies"] and
               plan["dependenciesAllowed"] is False and plan["destructiveAllowed"] is False and
               rev["planHash"]==plan["planSha256"] and
               plan["script"]=="-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- "+fixed+"\n")
        if admitted:
            ddl=rev.get("ddl") or {}
            exact=exact and rev.get("eligible") is True and not rev.get("destructive") and ddl.get("sql")==fixed and ddl.get("tables")==[] and ddl.get("requiredDatabasePrincipal")=="dbcmp_writer"
            if not rev.get("eligible"):print("Ordinary compound review ineligible",flush=True)
        else:exact=exact and rev.get("eligible") is False and rev.get("ddl") is None
        if offset==0:check(exact,3)
        else:assert exact
        digest=(rev.get("ddl") or {}).get("pgCompoundEvidenceSha256") if admitted else rev.get("closedCompoundEvidenceSha256")
        physical=rev.get("source"),rev.get("target")
        evidence=isinstance(digest,str) and re.fullmatch("[0-9a-f]{64}",digest) is not None and all(physical) and physical[0]!=physical[1]
        if offset==0:check(evidence,4)
        else:assert evidence
        return (rev["planHash"],digest,physical),rev
    port=h.freeport()
    proc=None
    app=ROOT/"src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll"
    with tempfile.TemporaryDirectory(prefix="compound-web-",dir=output) as work, tempfile.TemporaryFile(mode="w+t") as log:
        try:
            env={**os.environ,"DBCOMPARE_WEB_PORT":str(port),"DBCOMPARE_WEB_CONTAINER":"0","DBCOMPARE_WEB_LOCAL_LAB":"1",
                 "DBCOMPARE_REVIEW_SECONDS":"120","DBCOMPARE_WEB_WORK":work}
            proc=subprocess.Popen([str(h.DOTNET),str(app)],cwd=ROOT/"src/DbCompare.Web",env=env,stdout=log,stderr=log)
            url=f"http://127.0.0.1:{port}"
            h.waitfor(lambda:urllib.request.urlopen(url,timeout=2).status==200,20)
            api=h.Api(url)
            try:
                api.connect("PostgreSql",source,target)
                api.compare("ddl")
                code,page=api.req("ddl/page?filter=All&offset=0&limit=100&search=things")
                assert code==200
                rows=[x["row"] for x in page["rows"] if x["row"]["key"]["kind"]=="Table" and
                      x["row"]["key"]["schema"]=="bg_id_scope" and x["row"]["key"]["name"]=="things"]
                check(len(rows)==1 and rows[0]["selectable"] and rows[0]["differenceId"],0)
                chosen=[rows[0]["differenceId"]]
                first,_=review(api,chosen)
                second,approved=review(api,chosen,1)
                check(first==second,5)
                if admitted:
                    outcome=api.apply(approved,writer,"committed")
                    check(outcome["changes"]==1,6)
                    api.assert_consumed(approved,writer)
                    check(True,7)
                    api.compare("ddl")
                    code,page=api.req("ddl/page?filter=All&offset=0&limit=100&search=things")
                    assert code==200
                    table_rows=[x["row"] for x in page["rows"] if x["row"]["key"]["kind"]=="Table" and
                        x["row"]["key"]["schema"]=="bg_id_scope" and x["row"]["key"]["name"]=="things"]
                    supported_children=[x["row"] for x in page["rows"] if x["row"]["key"]["schema"]=="bg_id_scope" and
                        x["row"]["key"].get("parent")=="things" and x["row"]["key"]["name"] in ("n","ck_things_n")]
                    check(len(table_rows)==1 and table_rows[0]["state"]=="Equal" and len(supported_children)==2 and
                        all(row["state"]=="Equal" and not row["selectable"] for row in supported_children),8)
            finally:api.close()
            return SimpleNamespace(returncode=0,stdout="\n".join(messages)+"\n",stderr="")
        except Exception as e:
            # Never dump connection credentials or request payloads.
            detail=str(e) if isinstance(e,AssertionError) and str(e) in messages_expected else type(e).__name__
            return SimpleNamespace(returncode=1,stdout="\n".join(messages)+"\n",stderr=detail)
        finally:
            if proc is not None:
                proc.terminate()
                try:proc.wait(timeout=10)
                except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)

# Independent administrator observes only its own synthetic fixture snapshots.
# Volatile statistics, transaction IDs and password material are not included.
RAW = """
SELECT jsonb_build_object(
 'namespace',(SELECT jsonb_agg(jsonb_build_array(n.oid,n.nspname,n.nspowner,n.nspacl)
  ORDER BY n.oid) FROM pg_namespace n WHERE n.nspname IN ('public','bg_id_scope')),
 'relations',(SELECT jsonb_agg(jsonb_build_array(c.oid,c.relname,c.relnamespace,c.relowner,c.relacl,c.relfilenode,c.reltype,
  c.relkind,c.relpersistence,c.reloptions,c.relrowsecurity,c.relforcerowsecurity,c.relhastriggers,c.relhasindex,c.relhasrules)
  ORDER BY c.oid) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('public','bg_id_scope')),
 'types',(SELECT jsonb_agg(jsonb_build_array(t.oid,t.typname,t.typnamespace,t.typowner,t.typacl,t.typtype,t.typrelid,t.typarray,t.typelem)
  ORDER BY t.oid) FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname IN ('public','bg_id_scope')),
 'columns',(SELECT jsonb_agg(jsonb_build_array(a.attrelid,a.attnum,a.attname,a.atttypid,a.atttypmod,a.attnotnull,a.attidentity,
  a.attgenerated,a.attacl,a.atthasdef,a.atthasmissing,a.attmissingval::text,a.attisdropped,a.attoptions)
  ORDER BY a.attrelid,a.attnum) FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace
  WHERE n.nspname IN ('public','bg_id_scope') AND a.attnum>0),
 'defaults',(SELECT jsonb_agg(jsonb_build_array(d.oid,d.adrelid,d.adnum,d.adbin::text) ORDER BY d.oid)
  FROM pg_attrdef d JOIN pg_class c ON c.oid=d.adrelid JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('public','bg_id_scope')),
 'constraints',(SELECT jsonb_agg(jsonb_build_array(k.oid,k.conname,k.conrelid,k.contype,k.conkey,k.conbin::text,k.convalidated)
  ORDER BY k.oid) FROM pg_constraint k JOIN pg_namespace n ON n.oid=k.connamespace WHERE n.nspname IN ('public','bg_id_scope')),
 'sequence',(SELECT jsonb_agg(jsonb_build_array(p.seqrelid,p.seqtypid,p.seqstart,p.seqincrement,p.seqmin,p.seqmax,p.seqcache,p.seqcycle)
  ORDER BY p.seqrelid) FROM pg_sequence p JOIN pg_class c ON c.oid=p.seqrelid JOIN pg_namespace n ON n.oid=c.relnamespace
  WHERE n.nspname IN ('public','bg_id_scope')),
 'depends',(SELECT jsonb_agg(jsonb_build_array(d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype)
  ORDER BY d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype) FROM pg_depend d
  WHERE (d.classid='pg_class'::regclass AND d.objid IN (SELECT c.oid FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('public','bg_id_scope')))
    OR (d.refclassid='pg_class'::regclass AND d.refobjid IN (SELECT c.oid FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname IN ('public','bg_id_scope')))
    OR (d.classid='pg_type'::regclass AND d.objid IN (SELECT t.oid FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname IN ('public','bg_id_scope')))
    OR (d.refclassid='pg_type'::regclass AND d.refobjid IN (SELECT t.oid FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname IN ('public','bg_id_scope')))),
 'shared_dependencies',(SELECT jsonb_agg(jsonb_build_array(d.dbid,d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.deptype)
  ORDER BY d.dbid,d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.deptype) FROM pg_shdepend d
  WHERE d.dbid=(SELECT oid FROM pg_database WHERE datname=current_database())),
 'roles',(SELECT jsonb_agg(jsonb_build_array(oid,rolname,rolsuper,rolinherit,rolcreaterole,rolcreatedb,rolcanlogin,rolreplication,rolbypassrls,rolconfig)
  ORDER BY oid) FROM pg_roles),
 'memberships',(SELECT jsonb_agg(jsonb_build_array(roleid,member,grantor,admin_option,inherit_option,set_option)
  ORDER BY roleid,member,grantor) FROM pg_auth_members),
 'default_acl',(SELECT jsonb_agg(jsonb_build_array(oid,defaclrole,defaclnamespace,defaclobjtype,defaclacl)
  ORDER BY oid) FROM pg_default_acl),
 'marker',(SELECT jsonb_agg(marker ORDER BY marker) FROM public.bg_compound_marker),
 'unselected',(SELECT jsonb_agg(n ORDER BY n) FROM public.bg_compound_keep));
"""
ABSENT = """SELECT NOT EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
 WHERE n.nspname='bg_id_scope' AND c.relname IN ('things','_things','things_allocator'))
 AND NOT EXISTS(SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace
 WHERE n.nspname='bg_id_scope' AND t.typname IN ('things','_things','things_allocator'));"""
DATA_ALLOCATOR = """SELECT jsonb_build_object(
 'rows',(SELECT jsonb_agg(jsonb_build_array(id,n) ORDER BY id,n) FROM bg_id_scope.things),
 'last_value',last_value,'is_called',is_called) FROM bg_id_scope.things_allocator;"""


def sha(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def main():
    assert __debug__
    assert os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED") == "1"
    selected={k for k,v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v=="1"}
    assert selected in ({SELECTOR},{WEB_SELECTOR},{APPLY_SELECTOR})
    admitted=selected=={APPLY_SELECTOR}
    web=selected in ({WEB_SELECTOR},{APPLY_SELECTOR})
    expected_checks=EXPECTED_APPLY_WEB if admitted else EXPECTED_WEB if web else EXPECTED_DRIVER
    if web:
        gate="CompoundWriterWebGatePassed=>"+("true" if admitted else "false")+";"
        assert gate in (ROOT/"src/DbCompare.PostgreSql/PostgreSqlCompoundIdentityWriterVerification.cs").read_text()
        assert (ROOT/"src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll").is_file()

    assert "CompoundIdentityCreateNativeGatePassed => false;" in (ROOT/"src/DbCompare.PostgreSql/PostgreSqlCompoundIdentityCreateDraft.cs").read_text()
    driver = ROOT/"tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll"
    assert driver.is_file()
    assert shutil.disk_usage(ROOT.parent).free >= 120*1024**3 and shutil.disk_usage("/").free >= 35*1024**3
    assert next(int(x.split()[1]) for x in Path("/proc/meminfo").read_text().splitlines() if x.startswith("MemAvailable:")) >= 12*1024**2
    import run as h
    assert not h.cmd(["docker","ps","-q"]), "run this lab separately from other containers"
    h.cmd(["docker","image","inspect",h.PG_IMAGE])
    output=Path(tempfile.mkdtemp(prefix="compound-web-apply-evidence." if admitted else "compound-web-closed-evidence." if web else "compound-writer-rollback-evidence.",dir=ROOT.parent))
    print("Evidence:", output, flush=True)

    def inventory():
        return {key: sorted(h.cmd(["docker",*args]).splitlines()) for key,args in {
            "containers":["ps","-aq","--no-trunc"],"networks":["network","ls","-q","--no-trunc"],
            "volumes":["volume","ls","-q"],"images":["image","ls","-aq","--no-trunc"]}.items()}

    def sql(node, statement, query=False,database="dbcmp"):
        h.assert_own(node)
        return h.dbcmd("PostgreSql", node, statement, query=query,database=database)

    def snapshot(node, source,database="dbcmp"):
        raw=json.loads(sql(node, RAW, True,database))
        raw["selected"]=json.loads(sql(node, DATA_ALLOCATOR, True,database)) if source else {"absent":sql(node, ABSENT, True,database)=="t"}
        return raw

    def logical_backup(node,database="dbcmp"):
        # Restore changes physical OIDs, not observed ownership, ACL, data and
        # selected absence. This independently verifies the pre-Apply backup.
        return json.loads(sql(node,"""SELECT jsonb_build_object(
            'schemas',(SELECT jsonb_agg(jsonb_build_array(nspname,pg_get_userbyid(nspowner),nspacl) ORDER BY nspname)
                FROM pg_namespace WHERE nspname IN ('public','bg_id_scope')),
            'tables',(SELECT jsonb_agg(jsonb_build_array(c.relname,pg_get_userbyid(c.relowner),c.relacl) ORDER BY c.relname)
                FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='public' AND c.relkind='r'),
            'columns',(SELECT jsonb_agg(jsonb_build_array(c.relname,a.attname,a.attnotnull,a.attacl,a.atttypid::regtype::text) ORDER BY c.relname,a.attnum)
                FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace JOIN pg_attribute a ON a.attrelid=c.oid
                WHERE n.nspname='public' AND c.relkind='r' AND a.attnum>0),
            'marker',(SELECT jsonb_agg(marker ORDER BY marker) FROM public.bg_compound_marker),
            'unselected',(SELECT jsonb_agg(n ORDER BY n) FROM public.bg_compound_keep));""",True,database))

    def committed_native(node,case):
        mode,start,increment,maximum,default,minimum=CASES[case]
        letter="a" if mode=="ALWAYS" else "d"
        return sql(node,f"""SELECT t.relkind='r' AND t.relpersistence='p' AND NOT t.relispartition
            AND pg_get_userbyid(t.relowner)='dbcmp_writer' AND s.relowner=t.relowner
            AND t.relacl IS NULL AND s.relacl IS NULL AND a.attacl IS NULL AND v.attacl IS NULL
            AND a.attnum=1 AND a.atttypid='pg_catalog.int4'::regtype AND a.attnotnull AND a.attidentity='{letter}'
            AND v.attnum=2 AND v.atttypid='pg_catalog.int4'::regtype AND v.attnotnull AND v.attidentity=''
            AND s.relkind='S' AND p.seqtypid='pg_catalog.int4'::regtype AND p.seqstart={start} AND p.seqincrement={increment}
            AND p.seqmin=1 AND p.seqmax={maximum} AND p.seqcache=1 AND NOT p.seqcycle
            AND pg_get_expr(d.adbin,d.adrelid)='{default}' AND k.conname='ck_things_n' AND k.contype='c' AND k.convalidated
            AND k.conkey=ARRAY[2]::smallint[] AND regexp_replace(pg_get_expr(k.conbin,t.oid),'[ ()]','','g')='n>={minimum}'
            AND EXISTS(SELECT 1 FROM pg_depend e WHERE e.classid='pg_class'::regclass AND e.objid=s.oid AND e.objsubid=0
                AND e.refclassid='pg_class'::regclass AND e.refobjid=t.oid AND e.refobjsubid=1 AND e.deptype='i')
            FROM pg_namespace n JOIN pg_class t ON t.relnamespace=n.oid AND t.relname='things'
            JOIN pg_class s ON s.relnamespace=n.oid AND s.relname='things_allocator' JOIN pg_sequence p ON p.seqrelid=s.oid
            JOIN pg_attribute a ON a.attrelid=t.oid AND a.attname='id'
            JOIN pg_attribute v ON v.attrelid=t.oid AND v.attname='n'
            JOIN pg_attrdef d ON d.adrelid=t.oid AND d.adnum=v.attnum JOIN pg_constraint k ON k.conrelid=t.oid
            WHERE n.nspname='bg_id_scope';""",True)=="t"

    def without_selected(node,raw):
        """Remove only the independently observed selected new native graph."""
        result=dict(raw)
        rel=[r for r in raw["relations"] or [] if r[1] in ("things","things_allocator")]
        typ=[r for r in raw["types"] or [] if r[1] in ("things","_things")]
        assert sorted(r[1] for r in rel)==["things","things_allocator"] and sorted(r[1] for r in typ)==["_things","things"]
        rids={r[0] for r in rel};tids={r[0] for r in typ}
        default=[r for r in raw["defaults"] or [] if r[1] in rids]
        check=[r for r in raw["constraints"] or [] if r[2] in rids]
        seq=[r for r in raw["sequence"] or [] if r[0] in rids]
        assert len(default)==len(check)==len(seq)==1
        classids=json.loads(sql(node,"SELECT jsonb_build_array('pg_class'::regclass::oid,'pg_type'::regclass::oid,'pg_attrdef'::regclass::oid,'pg_constraint'::regclass::oid);",True))
        selected_ids={(classids[0],x) for x in rids}|{(classids[1],x) for x in tids}|{(classids[2],default[0][0]),(classids[3],check[0][0])}
        def keep(key,pred):
            rows=[row for row in raw[key] or [] if not pred(row)]
            result[key]=rows or None
        keep("relations",lambda r:r[0] in rids);keep("types",lambda r:r[0] in tids)
        keep("columns",lambda r:r[0] in rids);keep("defaults",lambda r:r[1] in rids)
        keep("constraints",lambda r:r[2] in rids);keep("sequence",lambda r:r[0] in rids)
        keep("depends",lambda r:(r[0],r[1]) in selected_ids or (r[3],r[4]) in selected_ids)
        keep("shared_dependencies",lambda r:(r[1],r[2]) in selected_ids)
        result["selected"]={"absent":True}
        return result

    before=inventory()
    results=[]
    try:
        for case, (mode,start,increment,maximum,default,minimum) in CASES.items():
            h.N=0
            h.LAB="bluegate-sec-"+secrets.token_hex(5)
            h.LABEL="bluegate.security="+h.LAB
            h.NETS=[h.LAB+"-net",h.LAB+"-alias"]
            names=[h.LAB+"-postgresql-"+side for side in ("src","dst")]
            nonce=secrets.token_hex(24)
            made=False
            try:
                h.cmd(["docker","network","create","--label",h.LABEL,h.NETS[0]])
                made=True
                for node, side in zip(names, ("source","target")):
                    name,_=h.launch("PostgreSql","src" if side=="source" else "dst")
                    assert name==node
                    assert sql(node,"SHOW server_version_num;",True)=="170012"
                    # Initial ordinary fixture roles only; no SET ROLE, changes
                    # to existing accounts, or subsequent permission grants.
                    sql(node,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;
CREATE TABLE public.bg_compound_marker(marker text NOT NULL);
INSERT INTO public.bg_compound_marker VALUES ('{nonce+":"+side}');
GRANT SELECT ON public.bg_compound_marker TO dbcmp_reader,dbcmp_writer;
CREATE TABLE public.bg_compound_keep(n integer NOT NULL);
INSERT INTO public.bg_compound_keep VALUES (17),(29),(17);
CREATE SCHEMA bg_id_scope AUTHORIZATION dbcmp_writer;""")
                    if side=="source":
                        fixture_sql=f"""CREATE TABLE bg_id_scope.things(id integer GENERATED {mode} AS IDENTITY
 (SEQUENCE NAME bg_id_scope.things_allocator START WITH {start} INCREMENT BY {increment} MINVALUE 1 MAXVALUE {maximum} CACHE 1 NO CYCLE),
 n integer NOT NULL DEFAULT {default}, CONSTRAINT ck_things_n CHECK(n>={minimum}));
INSERT INTO bg_id_scope.things DEFAULT VALUES;
INSERT INTO bg_id_scope.things DEFAULT VALUES;"""
                        h.assert_own(node)
                        h.cmd(["docker","exec","-i","-e","PGPASSWORD",node,"psql","-X","-v","ON_ERROR_STOP=1","-h","127.0.0.1","-U","dbcmp_writer","-d","dbcmp"],
                              input=fixture_sql,env={**os.environ,"PGPASSWORD":h.WRITE})
                src,dst=names
                a,b=snapshot(src,True),snapshot(dst,False)
                expected_rows=sorted([[start,default],[start+increment,default]])
                h.check(a["selected"]=={"rows":expected_rows,"last_value":start+increment,"is_called":True}
                        and b["selected"]=={"absent":True} and a["unselected"]==b["unselected"]==[17,17,29],
                        case+" independently observed source rows, advanced allocator, target absence and sentinel multiset")
                backup=None
                if admitted:
                    # Actual logical backup restored into a separate owned
                    # database before confirmation; not a synthetic assertion.
                    h.assert_own(dst)
                    backup_sql=h.cmd(["docker","exec",dst,"pg_dump","-U","postgres","--no-password","dbcmp"])
                    assert "CREATE SCHEMA bg_id_scope" in backup_sql and "CREATE TABLE public.bg_compound_keep" in backup_sql
                    sql(dst,"CREATE DATABASE bg_verify TEMPLATE template0;",database="postgres")
                    sql(dst,backup_sql+"\n",database="bg_verify")
                    backup=snapshot(dst,False,"bg_verify")
                    h.check(backup["selected"]=={"absent":True} and logical_backup(dst)==logical_backup(dst,"bg_verify") and snapshot(dst,False)==b,
                        case+" actual target backup restored and verified before Apply")
                with h.relay_endpoint("PostgreSql",src,h.NETS[0]) as sr,h.relay_endpoint("PostgreSql",dst,h.NETS[0]) as dr:
                    env={**os.environ,"DB_SECURITY_SOURCE":h.connection("PostgreSql",sr,"dbcmp_reader",h.READ),
                         "DB_SECURITY_TARGET":h.connection("PostgreSql",dr,"dbcmp_reader",h.READ),
                         "DB_SECURITY_WRITER":h.connection("PostgreSql",dr,"dbcmp_writer",h.WRITE),
                         "DB_SECURITY_COMPOUND_NONCE":nonce,"DB_SECURITY_COMPOUND_CASE":case}
                    if web:
                        result=web_probe(h,env["DB_SECURITY_SOURCE"],env["DB_SECURITY_TARGET"],case,output,
                                         env["DB_SECURITY_WRITER"] if admitted else None,backup is not None)
                    else:
                        result=subprocess.run([str(h.DOTNET),str(driver),"--compound-identity-variant-writer-rollback-lab"],
                                              env=env,cwd=ROOT,text=True,capture_output=True,timeout=200)
                safe=(result.stdout+"\n"+result.stderr).replace(h.READ,"[redacted]").replace(h.WRITE,"[redacted]").replace(h.PASSWORD,"[redacted]").replace(nonce,"[redacted]")
                log=output/(case+".log")
                log.write_text(safe)
                print(safe,flush=True)
                # Always independently observe after a returned driver, even on failure.
                after_a=snapshot(src,True)
                after_b=snapshot(dst,admitted and sql(dst,ABSENT,True)!="t")
                if admitted:
                    created=after_b["selected"]=={"rows":None,"last_value":start,"is_called":False} and committed_native(dst,case)
                    unrelated=created and without_selected(dst,after_b)==b
                    backup_preserved=backup is not None and snapshot(dst,False,"bg_verify")==backup
                    unchanged=after_a==a and unrelated and backup_preserved
                else:
                    unchanged=after_a==a and after_b==b
                exact_driver=result.returncode==0 and result.stdout.splitlines()==["PASS compound identity: "+x for x in expected_checks]
                results.append({"case":case,"driverExit":result.returncode,"driverChecks":sum(x.startswith("PASS compound identity:") for x in result.stdout.splitlines()),
                                "driverPassed":exact_driver,"snapshotUnchanged":unchanged,"sourceBeforeSha256":sha(a),"sourceAfterSha256":sha(after_a),
                                "targetBeforeSha256":sha(b),"targetAfterSha256":sha(after_b),"logSha256":hashlib.sha256(log.read_bytes()).hexdigest()})
                if admitted:
                    h.check(after_a==a,case+" source raw catalog, ACL, data, and advanced allocator unchanged")
                    h.check(created,case+" destination empty with exact native identity/default/CHECK and uncalled initial allocator")
                    h.check(unrelated,case+" unrelated raw catalog, roles, ACL, marker and sentinel preserved")
                    h.check(backup_preserved,case+" restored backup unchanged")
                    h.check(exact_driver,case+" exact nine admitted normal Web checks")
                else:
                    h.check(unchanged,case+" independent source and target catalog, ACL, roles, rows, source allocator and complete absence restored")
                    h.check(exact_driver,case+" exact six closed driver checks")
            finally:
                for name in names:h.cleanup_container(name)
                if made:
                    assert h.cmd(["docker","network","inspect",h.NETS[0],"--format",'{{index .Labels "bluegate.security"}}'])==h.LAB
                    h.cmd(["docker","network","rm",h.NETS[0]])
                assert not h.cmd(["docker","ps","-a","--filter","label="+h.LABEL,"--format","{{.Names}}"])
                assert not h.cmd(["docker","network","ls","--filter","label="+h.LABEL,"--format","{{.Name}}"])
    finally:
        after=inventory()
        receipt={"sourceCommit":subprocess.check_output(["git","rev-parse","HEAD"],cwd=ROOT,text=True).strip(),
                 "src":subprocess.check_output(["git","rev-parse","HEAD:src"],cwd=ROOT,text=True).strip(),
                 "cases":results,"inventoryUnchanged":before==after,
                 "scope":"Separately admitted normal Web Apply, fixed disposable variants only." if admitted else "Normal Web closed review digest; read only, no product Apply." if web else "Closed real reviewed compound table writer observations; fixed synthetic DDL rollback only. No product Apply."}
        path=output/"receipt.json"
        path.write_text(json.dumps(receipt,indent=2)+"\n")
        print("Inventory unchanged:", before==after, "receipt SHA256:",hashlib.sha256(path.read_bytes()).hexdigest(),flush=True)
        assert before==after,"Docker inventory changed"
    assert len(results)==len(CASES) and all(x["driverPassed"] and x["snapshotUnchanged"] for x in results)


if __name__=="__main__":
    main()
