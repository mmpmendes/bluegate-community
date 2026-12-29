"""Real disposable PostgreSQL independent enum automatic-Apply gate."""
import hashlib
import json
import urllib.parse
import urllib.request

COMMON="""
CREATE ROLE enum_attr_owner LOGIN;
GRANT CREATE ON SCHEMA public TO dbcmp_writer,dbcmp_otherwriter,enum_attr_owner;
CREATE TABLE public.pg_enum_auto_victim(id int);
INSERT INTO public.pg_enum_auto_victim VALUES(1);
CREATE SCHEMA enum_auto_locked;
GRANT CREATE ON SCHEMA enum_auto_locked TO dbcmp_writer;
"""
SRC=COMMON+r"""
CREATE TYPE public.pg_enum_auto_ui AS ENUM ('ready','done');
ALTER TYPE public.pg_enum_auto_ui OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_selected AS ENUM ('queued','O''Reilly',E'line\\break',E'x''); DROP TABLE public.pg_enum_auto_victim;--','');
ALTER TYPE public.pg_enum_auto_selected OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_unselected AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_unselected OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_wrong_owner AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_wrong_owner OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_stale AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_stale OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_event AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_event OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_collision AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_collision OWNER TO dbcmp_writer;
CREATE TYPE public._pg_enum_auto_hidden AS ENUM ('a');
ALTER TYPE public._pg_enum_auto_hidden OWNER TO dbcmp_writer;
CREATE TYPE public.pg_enum_auto_used AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_used OWNER TO dbcmp_writer;
CREATE TABLE public.pg_enum_auto_used_table(id int,state public.pg_enum_auto_used);
CREATE TYPE public.pg_enum_auto_array_used AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_array_used OWNER TO dbcmp_writer;
CREATE TABLE public.pg_enum_auto_array_consumer(id int,states public.pg_enum_auto_array_used[]);
CREATE TYPE public.pg_enum_auto_fn_used AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_fn_used OWNER TO dbcmp_writer;
CREATE FUNCTION public.pg_enum_auto_fn_consumer(state public.pg_enum_auto_fn_used) RETURNS text LANGUAGE SQL AS $$ SELECT state::text $$;
CREATE TYPE public.pg_enum_auto_attr_mismatch AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_attr_mismatch OWNER TO enum_attr_owner;
CREATE TYPE public.pg_enum_auto_acl AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_acl OWNER TO dbcmp_writer;
GRANT USAGE ON TYPE public.pg_enum_auto_acl TO dbcmp_reader;
CREATE TYPE public.pg_enum_auto_additive AS ENUM ('a','b');
ALTER TYPE public.pg_enum_auto_additive OWNER TO dbcmp_writer;
CREATE TYPE enum_auto_locked.locked_type AS ENUM ('a');
ALTER TYPE enum_auto_locked.locked_type OWNER TO dbcmp_writer;
REVOKE CREATE ON SCHEMA enum_auto_locked FROM dbcmp_writer;
"""
DST=COMMON+"""
ALTER ROLE enum_attr_owner CREATEDB;
CREATE TYPE public._pg_enum_auto_collision AS ENUM ('existing');
CREATE TYPE public.pg_enum_auto_hidden AS ENUM ('existing');
CREATE TYPE public.pg_enum_auto_additive AS ENUM ('a');
ALTER TYPE public.pg_enum_auto_additive OWNER TO dbcmp_writer;
REVOKE CREATE ON SCHEMA enum_auto_locked FROM dbcmp_writer;
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, other_writer_connection, dbcmd, check, browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    sql(src,SRC);sql(dst,DST);browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def pick(name):
        status,p=api.req("ddl/page?filter=All&offset=0&limit=100&search="+urllib.parse.quote(name));assert status==200
        r=[x["row"] for x in p["rows"] if x["row"]["key"]["kind"]=="Type" and x["row"]["key"]["name"]==name]
        assert len(r)==1,name;return r[0]
    def preview(*names,eligible=True,reason=None):
        rows=[pick(n) for n in names];check(all(r["selectable"] for r in rows),"PG enum selected preview eligible")
        r=api.review("ddl",[row["differenceId"] for row in rows]);check(r["eligible"]==eligible,"PG enum automatic eligibility exact")
        if reason:check((r.get("reason") or "").startswith(reason+":"),"PG precise export-only reason "+reason)
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG exact enum export/download/hash")
        if eligible:
            check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG reviewed owner and only typed execution SQL")
        return r,p
    def absent(name,schemaname="public"):
        return sql(dst,f"SELECT count(*) FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname='{schemaname}' AND t.typname IN ('{name}','_{name}');",query=True)=="0"
    def array_owner(side,name):
        return sql(side,f"SELECT pg_get_userbyid(t.typowner)||'|'||a.typname||'|'||pg_get_userbyid(a.typowner)||'|'||(t.typacl IS NULL)::text||'|'||(a.typacl IS NULL)::text FROM pg_type t JOIN pg_type a ON a.oid=t.typarray WHERE t.oid='public.{name}'::regtype;",query=True)
    compare()
    check(pick("pg_enum_auto_ui")["state"]=="Equal","PG real browser automatic enum committed and recomparison equal")
    check(array_owner(dst,"pg_enum_auto_ui")=="dbcmp_writer|_pg_enum_auto_ui|dbcmp_writer|true|true","PG browser-created enum and implicit array owner/ACL exact")
    for name in ("pg_enum_auto_collision","_pg_enum_auto_hidden","pg_enum_auto_acl"):
        if name=="_pg_enum_auto_hidden":
            check(not pick(name)["selectable"],"PG hidden primary array collision blocked")
        else:check(not pick(name)["selectable"],"PG unsafe namespace/ACL collision blocked "+name)
    # Multi-type, dependent direct enum, and additive ALTER remain manual.
    r,_=preview("pg_enum_auto_selected","pg_enum_auto_unselected",eligible=False,reason="pg_enum_scope");api.apply(r,writer_connection,"export-only")
    r,_=preview("pg_enum_auto_used",eligible=False,reason="pg_enum_dependencies");api.apply(r,writer_connection,"export-only")
    for name,reason in (("pg_enum_auto_array_used","pg_enum_inbound"),("pg_enum_auto_fn_used","pg_enum_inbound"),("pg_enum_auto_attr_mismatch","pg_enum_role")):
        r,_=preview(name,eligible=False,reason=reason);api.apply(r,writer_connection,"export-only")
        check(absent(name),"PG hidden inbound or mismatched owner attrs block automatic creation "+name)

    r,_=preview("pg_enum_auto_additive",eligible=False,reason="pg_enum_scope");api.apply(r,writer_connection,"export-only")
    r,p=preview("pg_enum_auto_selected")
    check("CREATE TYPE \"public\".\"pg_enum_auto_selected\"" in r["ddl"]["sql"] and "pg_enum_auto_unselected" not in r["ddl"]["sql"],"PG individual selection no unselected type")
    api.apply(r,writer_connection,"committed");compare()
    check(pick("pg_enum_auto_selected")["state"]=="Equal" and pick("pg_enum_auto_unselected")["state"]=="SourceOnly","PG selected type equal, other difference preserved")
    for side in (src,dst):
        check(array_owner(side,"pg_enum_auto_selected")=="dbcmp_writer|_pg_enum_auto_selected|dbcmp_writer|true|true","PG exact selected type and array owner/permissions")
        labels=json.loads(sql(side,"SELECT jsonb_agg(enumlabel ORDER BY enumsortorder)::text FROM pg_enum WHERE enumtypid='public.pg_enum_auto_selected'::regtype;",query=True))
        check(labels==["queued","O'Reilly","line\\break","x'); DROP TABLE public.pg_enum_auto_victim;--",""],"PG exact enum labels, quote/backslash/injection-like data")
        check(sql(side,"SELECT count(*) FROM public.pg_enum_auto_victim WHERE id=1;",query=True)=="1","PG source/target sentinel unchanged")
    check(absent("pg_enum_auto_unselected"),"PG unselected type and implicit array remain absent")
    r,_=preview("pg_enum_auto_wrong_owner")
    outcome=api.apply(r,other_writer_connection,"rejected");check("enum_owner" in outcome["code"] and absent("pg_enum_auto_wrong_owner"),"PG different actual writer owner rejected before mutation")
    compare();r,_=preview("pg_enum_auto_wrong_owner")
    sql(dst,"ALTER ROLE dbcmp_writer NOINHERIT;")
    try:
        api.apply(r,writer_connection,"rejected")
        check(absent("pg_enum_auto_wrong_owner"),"PG changed writer role metadata rejects stale owner review before mutation")
        compare();r,_=preview("pg_enum_auto_wrong_owner",eligible=False,reason="pg_enum_role");api.apply(r,writer_connection,"export-only")
    finally:sql(dst,"ALTER ROLE dbcmp_writer INHERIT;")
    compare();r,_=preview("locked_type")
    outcome=api.apply(r,writer_connection,"rolled_back");check("42501" in outcome["code"] and absent("locked_type","enum_auto_locked"),"PG insufficient actual writer CREATE permission rolls back type and array")
    compare();r,_=preview("pg_enum_auto_stale")
    sql(dst,"CREATE TABLE public.pg_enum_auto_stale_probe(id int);")
    outcome=api.apply(r,writer_connection,"rejected");check("stale" in outcome["code"] and absent("pg_enum_auto_stale"),"PG changed target namespace rejects stale plan without mutation")
    compare();r,_=preview("pg_enum_auto_event")
    sql(dst,"CREATE TABLE public.pg_enum_auto_event_spy(id int); CREATE FUNCTION public.pg_enum_auto_event_fn() RETURNS event_trigger LANGUAGE plpgsql AS $$BEGIN INSERT INTO public.pg_enum_auto_event_spy VALUES(1); END$$; CREATE EVENT TRIGGER pg_enum_auto_event_trigger ON ddl_command_start WHEN TAG IN ('CREATE TYPE') EXECUTE FUNCTION public.pg_enum_auto_event_fn();")
    try:
        api.apply(r,writer_connection,"rejected")
        check(absent("pg_enum_auto_event") and sql(dst,"SELECT count(*) FROM public.pg_enum_auto_event_spy;",query=True)=="0","PG newly active event trigger rejects enum without firing spy")
        compare();r,_=preview("pg_enum_auto_event",eligible=False,reason="pg_enum_event");api.apply(r,writer_connection,"export-only")
    finally:sql(dst,"DROP EVENT TRIGGER pg_enum_auto_event_trigger; DROP FUNCTION public.pg_enum_auto_event_fn(); DROP TABLE public.pg_enum_auto_event_spy;")
    compare();r,_=preview("pg_enum_auto_event");api.apply(r,writer_connection,"committed");compare()
    check(pick("pg_enum_auto_event")["state"]=="Equal","PG eligible again only after event trigger removed")
    # Independently inspect the target collisions: neither array nor the
    # pre-existing type was silently renamed/replaced by any export/apply.
    check(sql(dst,"SELECT count(*) FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname='public' AND t.typname IN ('_pg_enum_auto_collision','pg_enum_auto_hidden','_pg_enum_auto_hidden');",query=True)=="3","PG hidden namespace collisions remain untouched")
    api.close()
