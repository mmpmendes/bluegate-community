"""Disposable PostgreSQL17 SQL-standard function fixture, manual export only."""
import hashlib
import urllib.parse
import urllib.request

COMMON="""
CREATE TABLE public.pg_routine_victim(id integer);
INSERT INTO public.pg_routine_victim VALUES(1);
CREATE FUNCTION public.pg_routine_equal(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 5;
"""
SRC=COMMON+"""
CREATE FUNCTION public.pg_routine_one(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 1;
CREATE FUNCTION public.pg_routine_dep(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN public.pg_routine_one(a) * 2;
CREATE FUNCTION public.pg_routine_stale(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN public.pg_routine_equal(a) + 2;
CREATE FUNCTION public.pg_routine_late(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 3;
CREATE FUNCTION public.pg_routine_untouched(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 4;
CREATE FUNCTION public.pg_routine_changed(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 1;
CREATE FUNCTION public.pg_routine_changed_caller(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN public.pg_routine_changed(a);
CREATE FUNCTION public.pg_routine_collision(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 1;
CREATE FUNCTION public.pg_routine_text(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE AS $$SELECT a+1$$;
CREATE FUNCTION public.pg_routine_definer(a integer) RETURNS integer LANGUAGE SQL SECURITY DEFINER RETURN a;
CREATE FUNCTION public.pg_routine_custom_acl(a integer) RETURNS integer LANGUAGE SQL RETURN a;
REVOKE EXECUTE ON FUNCTION public.pg_routine_custom_acl(integer) FROM PUBLIC;
CREATE FUNCTION public.pg_routine_default(a integer DEFAULT 1) RETURNS integer LANGUAGE SQL RETURN a;
CREATE FUNCTION public.pg_routine_block(a integer) RETURNS integer LANGUAGE SQL BEGIN ATOMIC SELECT a; END;
CREATE FUNCTION public.pg_routine_relation() RETURNS integer LANGUAGE SQL RETURN (SELECT count(*)::integer FROM public.pg_routine_victim);
CREATE PROCEDURE public.pg_routine_proc(a integer) LANGUAGE SQL BEGIN ATOMIC SELECT a; END;
CREATE DOMAIN public.pg_routine_domain AS integer;
CREATE FUNCTION public.pg_routine_domain_arg(a public.pg_routine_domain) RETURNS integer LANGUAGE SQL RETURN a::integer;
CREATE FUNCTION public.pg_routine_future(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 8;
"""
DST=COMMON+"""
CREATE FUNCTION public.pg_routine_changed(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 2;
CREATE FUNCTION public.pg_routine_collision(other integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN other + 2;
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, dbcmd, check, browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    sql(src,SRC);sql(dst,DST);browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def rows(search):
        status,p=api.req("ddl/page?filter=All&offset=0&limit=100&search="+urllib.parse.quote(search));assert status==200
        return p["rows"]
    def pick(name,state=None):
        r=[x["row"] for x in rows(name) if x["row"]["key"]["name"]==name and x["row"]["key"]["kind"] in ("Function","Procedure") and (state is None or x["row"]["state"]==state)]
        assert len(r)==1,(name,state);return r[0]
    def preview(name):
        row=pick(name);check(row["selectable"],"PG routine selectable "+name)
        review=api.review("ddl",[row["differenceId"]]);check(not review["eligible"],"PG routine manual-only review")
        status,plan=api.req("preview");assert status==200
        request=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(request,timeout=10) as response:exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"PG exact routine script/download/hash")
        api.apply(review,writer_connection,"export-only");return plan
    def reject(plan,side=dst):
        error=""
        try:sql(side,plan["script"])
        except RuntimeError as exc:error=str(exc)
        check("Reviewed SQL function pre/postcondition not met" in error,"PG stale manual routine script rejected")
    compare()
    for name in ("pg_routine_changed","pg_routine_changed_caller","pg_routine_text","pg_routine_definer","pg_routine_custom_acl","pg_routine_default","pg_routine_block","pg_routine_relation","pg_routine_proc","pg_routine_domain_arg"):
        check(not pick(name)["selectable"],"PG unproven routine blocked "+name)
    check(not pick("pg_routine_collision","SourceOnly")["selectable"],"PG same signature with different argument names blocked")
    p=preview("pg_routine_dep")
    check(len(p["addedDependencies"])==1 and p["script"].index("\nCREATE FUNCTION public.pg_routine_one(")<p["script"].index("\nCREATE FUNCTION public.pg_routine_dep("),"PG exact selected callee before caller")
    check(not any(line.startswith("CREATE OR REPLACE") for line in p["script"].splitlines()),"PG new routines cannot replace existing functions")
    reject(p,src)
    check(sql(src,"SELECT public.pg_routine_dep(3);",query=True)=="8","PG wrong source script leaves existing source routine unchanged")
    sql(dst,p["script"]);compare()
    check(pick("pg_routine_one")["state"]=="Equal" and pick("pg_routine_dep")["state"]=="Equal","PG routine and dependency recompare equal")
    for side in (src,dst):check(sql(side,"SELECT public.pg_routine_dep(3);",query=True)=="8","PG independently verified function result")
    check(sql(dst,"SELECT to_regprocedure('public.pg_routine_untouched(integer)') IS NULL;",query=True)=="t","PG unselected function absent")
    p=preview("pg_routine_stale")
    sql(dst,"CREATE OR REPLACE FUNCTION public.pg_routine_equal(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 6;")
    reject(p)
    check(sql(dst,"SELECT to_regprocedure('public.pg_routine_stale(integer)') IS NULL;",query=True)=="t","PG changed equal callee prevents partial creation")
    sql(dst,"CREATE OR REPLACE FUNCTION public.pg_routine_equal(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 5;")
    compare();p=preview("pg_routine_stale");sql(dst,p["script"]);compare()
    check(pick("pg_routine_stale")["state"]=="Equal" and sql(dst,"SELECT public.pg_routine_stale(3);",query=True)=="10","PG exact existing callee closure restored and verified")
    p=preview("pg_routine_late")
    sql(dst,"CREATE FUNCTION public.pg_routine_late(a integer) RETURNS integer LANGUAGE SQL IMMUTABLE RETURN a + 99;")
    reject(p)
    check(sql(dst,"SELECT public.pg_routine_late(1);",query=True)=="100","PG late collision does not replace routine")
    compare();p=preview("pg_routine_future")
    sql(dst,"CREATE TABLE public.pg_routine_event_spy(id int); CREATE FUNCTION public.pg_routine_event_fn() RETURNS event_trigger LANGUAGE plpgsql AS $$BEGIN INSERT INTO public.pg_routine_event_spy VALUES(1); END$$; CREATE EVENT TRIGGER pg_routine_late_event ON ddl_command_start WHEN TAG IN ('CREATE FUNCTION') EXECUTE FUNCTION public.pg_routine_event_fn();")
    try:
        reject(p)
        check(sql(dst,"SELECT count(*) FROM public.pg_routine_event_spy;",query=True)=="0","PG late event trigger never fires for rejected routine")
        compare();check(not pick("pg_routine_future")["selectable"],"PG active event trigger blocks new routine export")
    finally:sql(dst,"DROP EVENT TRIGGER pg_routine_late_event; DROP FUNCTION public.pg_routine_event_fn(); DROP TABLE public.pg_routine_event_spy;")
    compare();p=preview("pg_routine_future")
    sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE postgres REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;")
    reject(p);compare()
    check(not pick("pg_routine_future")["selectable"],"PG custom default function ACL blocks creation")
    check(sql(dst,"SELECT to_regprocedure('public.pg_routine_future(integer)') IS NULL;",query=True)=="t","PG no blocked function created")
    for side in (src,dst):check(sql(side,"SELECT count(*) FROM public.pg_routine_victim WHERE id=1;",query=True)=="1","PG unaffected source and target row preserved")
    api.close()
