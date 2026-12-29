"""Disposable PostgreSQL enum DDL fixture. No external databases or credentials."""
import hashlib
import json
import urllib.parse
import urllib.request

SRC=r"""
CREATE SCHEMA "work""queue";
CREATE TYPE "work""queue"."state""kind" AS ENUM ('queued', 'O''Reilly', E'line\\break', E'x''); DROP TABLE public.pg_enum_victim;--', '');
CREATE TABLE "work""queue".tasks(id integer PRIMARY KEY, state "work""queue"."state""kind");
INSERT INTO "work""queue".tasks VALUES (1, 'queued');
CREATE TABLE public.pg_enum_victim(id integer);
INSERT INTO public.pg_enum_victim VALUES (1);
CREATE TYPE public.pg_enum_priority AS ENUM ('low','high');
CREATE TABLE public.pg_enum_existing(id integer PRIMARY KEY, priority public.pg_enum_priority);
INSERT INTO public.pg_enum_existing VALUES (1,NULL);
CREATE TABLE public.pg_enum_default(id integer PRIMARY KEY, priority public.pg_enum_priority DEFAULT 'low');
CREATE TABLE public.pg_enum_drop_col(id integer PRIMARY KEY);
CREATE TABLE public.pg_enum_change_col(id integer PRIMARY KEY, priority public.pg_enum_priority);
CREATE TYPE public.pg_enum_acl AS ENUM ('a');
GRANT USAGE ON TYPE public.pg_enum_acl TO dbcmp_reader;
CREATE TYPE public.pg_enum_extension AS ENUM ('a');
ALTER EXTENSION plpgsql ADD TYPE public.pg_enum_extension;
CREATE TYPE public.pg_enum_mismatch AS ENUM ('one','two');
CREATE TABLE public.pg_enum_mismatch_table(id integer PRIMARY KEY, state public.pg_enum_mismatch);
CREATE TYPE public.pg_enum_collision AS ENUM ('a');
CREATE TYPE public.pg_enum_future AS ENUM ('a','b');
"""
DST="""
CREATE TABLE public.pg_enum_victim(id integer);
INSERT INTO public.pg_enum_victim VALUES (1);
CREATE TYPE public.pg_enum_priority AS ENUM ('low','high');
CREATE TABLE public.pg_enum_existing(id integer PRIMARY KEY);
INSERT INTO public.pg_enum_existing VALUES (1);
CREATE TABLE public.pg_enum_default(id integer PRIMARY KEY);
CREATE TABLE public.pg_enum_drop_col(id integer PRIMARY KEY, priority public.pg_enum_priority);
CREATE TABLE public.pg_enum_change_col(id integer PRIMARY KEY, priority public.pg_enum_priority NOT NULL);
CREATE TYPE public.pg_enum_mismatch AS ENUM ('one');
CREATE TABLE public.pg_enum_mismatch_table(id integer PRIMARY KEY);
CREATE TYPE public.pg_enum_remove AS ENUM ('a');
CREATE TABLE public.pg_enum_collision(id integer);
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection, dbcmd, check, browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    sql(src,SRC);sql(dst,DST)
    browser()
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def rows(search):
        status,p=api.req("ddl/page?filter=All&offset=0&limit=100&search="+urllib.parse.quote(search))
        assert status==200
        return p["rows"]
    def pick(name,kind=None,parent=None):
        found=[x for x in rows(name) if x["row"]["key"]["name"]==name and (kind is None or x["row"]["key"]["kind"]==kind)
               and (parent is None or x["row"]["key"]["parent"]==parent)]
        assert len(found)==1,(name,kind,parent)
        return found[0]["row"]
    def preview(selected):
        check(all(x["selectable"] for x in selected),"PG enum selected difference(s) eligible for preview")
        review=api.review("ddl",[x["differenceId"] for x in selected])
        check(not review["eligible"],"PG enum reviewed plan export only")
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"PG enum exact reviewed/downloaded SQL hash")
        api.apply(review,writer_connection,"export-only")
        return plan

    compare()
    for name in ("pg_enum_acl","pg_enum_extension","pg_enum_mismatch","pg_enum_remove","pg_enum_collision"):
        check(not pick(name,"Type")["selectable"],"PG unsafe type delta blocked "+name)
    check(not pick("state","Column","pg_enum_mismatch_table")["selectable"],"PG matching enum type required for column")
    check(not pick("priority","Column","pg_enum_default")["selectable"],"PG enum column default on existing table blocked")
    check(not pick("priority","Column","pg_enum_drop_col")["selectable"],"PG enum column removal remains blocked")
    check(not pick("priority","Column","pg_enum_change_col")["selectable"],"PG enum existing column modification remains blocked")
    table=pick("tasks","Table")
    plan=preview([table])
    check(plan["script"].index('CREATE SCHEMA "work""queue"')<plan["script"].index('CREATE TYPE "work""queue"."state""kind"')<plan["script"].index('CREATE TABLE "work""queue"."tasks"'),"PG schema → enum → table dependency order")
    check('E\'O\'\'Reilly\'' in plan["script"] and "DROP TABLE public.pg_enum_victim;--" in plan["script"],"PG source labels retained as escaped literals")
    # Execute only the exact reviewed SQL in this labelled disposable target.
    # This is a manual export test, not a bypass of product Apply eligibility.
    sql(dst,plan["script"]);compare()
    check(pick('state"kind',"Type")["state"]=="Equal" and pick("tasks","Table")["state"]=="Equal" and pick("state","Column","tasks")["state"]=="Equal","PG enum and new table definitions recompare equal")
    for name in (src,dst):
        labels=json.loads(sql(name,"SELECT jsonb_agg(e.enumlabel ORDER BY e.enumsortorder)::text FROM pg_enum e JOIN pg_type t ON t.oid=e.enumtypid JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname='work\"queue' AND t.typname='state\"kind';",query=True))
        check(labels==["queued","O'Reilly","line\\break","x'); DROP TABLE public.pg_enum_victim;--",""],"PG enum labels and order exact including quote/backslash/injection-like data")
        check(sql(name,"SELECT count(*) FROM public.pg_enum_victim WHERE id=1;",query=True)=="1","PG label cannot execute embedded SQL")
    check(sql(src,'SELECT count(*) FROM "work""queue".tasks WHERE id=1 AND state=\'queued\';',query=True)=="1" and sql(dst,'SELECT count(*) FROM "work""queue".tasks;',query=True)=="0","PG source rows unchanged; new DDL table does not copy data")
    plan=preview([pick("priority","Column","pg_enum_existing")])
    check('ADD COLUMN "priority" "public"."pg_enum_priority"' in plan["script"] and "CREATE TYPE" not in plan["script"],"PG direct nullable enum column references existing matching type")
    sql(dst,plan["script"]);compare()
    check(pick("priority","Column","pg_enum_existing")["state"]=="Equal","PG added enum column recompare equal")
    for name in (src,dst):
        check(sql(name,"SELECT count(*) FROM public.pg_enum_existing WHERE id=1 AND priority IS NULL;",query=True)=="1","PG existing rows preserved")
    check(pick("pg_enum_future","Type")["selectable"],"PG later enum initially selectable")
    sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE postgres GRANT USAGE ON TYPES TO dbcmp_reader;")
    compare()
    check(not pick("pg_enum_future","Type")["selectable"],"PG custom destination type defaults fail closed")
    check(sql(dst,"SELECT count(*) FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace WHERE n.nspname='public' AND t.typname='pg_enum_future';",query=True)=="0","PG blocked type remains absent")
    api.close()
