"""Disposable PostgreSQL new empty schema automatic Apply."""
import hashlib, urllib.parse, urllib.request
COMMON="""
CREATE ROLE schema_attr_owner LOGIN;
CREATE TABLE public.p0_schema_spy(id int);
"""
SOURCE=COMMON+"""
CREATE SCHEMA p0_pg_schema_one AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_ui AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_keep AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_collision AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_search AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_trigger AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_default_global AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_table AUTHORIZATION dbcmp_writer;
CREATE TABLE p0_pg_schema_table.t(id int);
CREATE SCHEMA p0_pg_schema_function AUTHORIZATION dbcmp_writer;
CREATE FUNCTION p0_pg_schema_function.f() RETURNS int LANGUAGE SQL AS $$ SELECT 1 $$;
CREATE SCHEMA p0_pg_schema_type AUTHORIZATION dbcmp_writer;
CREATE TYPE p0_pg_schema_type.test AS ENUM ('a');
CREATE SCHEMA p0_pg_schema_acl AUTHORIZATION dbcmp_writer;
GRANT USAGE ON SCHEMA p0_pg_schema_acl TO dbcmp_reader;
CREATE SCHEMA p0_pg_schema_comment AUTHORIZATION dbcmp_writer;
COMMENT ON SCHEMA p0_pg_schema_comment IS 'fixture note';
CREATE SCHEMA p0_pg_schema_default AUTHORIZATION dbcmp_writer;
ALTER DEFAULT PRIVILEGES IN SCHEMA p0_pg_schema_default GRANT SELECT ON TABLES TO dbcmp_reader;
CREATE SCHEMA dbcmp_writer AUTHORIZATION dbcmp_writer;
CREATE SCHEMA p0_pg_schema_attr AUTHORIZATION schema_attr_owner;
"""
DEST=COMMON+"""
ALTER ROLE schema_attr_owner CREATEDB;
"""

def run(*,api_url,api_type,src,dst,source_connection,target_connection,writer_connection,other_writer_connection,dbcmd,check,browser):
    engine="PostgreSql"
    def sql(name,text,query=False):return dbcmd(engine,name,text,query=query)
    def count(name,target=dst):return sql(target,"SELECT count(*) FROM pg_namespace WHERE nspname='"+name+"';",query=True)
    sql(src,SOURCE);sql(dst,DEST)
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(name):
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Schema&search="+urllib.parse.quote(name));assert status==200
        rows=[x["row"] for x in result["rows"] if x["row"]["key"]["name"]==name];assert len(rows)==1,name
        return rows[0]
    def review(*names,auto=True):
        rows=[lookup(n) for n in names];check(all(x["selectable"] for x in rows),"PG schema source-only selected")
        r=api.review("ddl",[x["differenceId"] for x in rows]);check(r["eligible"]==auto,"PG schema exact eligibility")
        status,p=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+p["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response:exact=response.read()
        check(exact==p["script"].encode() and hashlib.sha256(exact).hexdigest()==p["scriptSha256"],"PG schema exact reviewed/download SQL")
        if auto:check(r["ddl"]["requiredDatabasePrincipal"]=="dbcmp_writer" and r["ddl"]["sql"] in p["script"],"PG schema exact owner and typed SQL")
        return r,p
    compare()
    for name in ("p0_pg_schema_table","p0_pg_schema_function","p0_pg_schema_type","p0_pg_schema_acl","p0_pg_schema_comment","p0_pg_schema_default","dbcmp_writer","p0_pg_schema_attr"):
        r,_=review(name,auto=False);check(r["reason"].startswith("pg_schema_proof:"),"PG unsafe schema explains manual-only");api.apply(r,writer_connection,"export-only")
        check(count(name)=="0","PG unsafe/unproven schema remains absent")
    r,_=review("p0_pg_schema_one","p0_pg_schema_keep",auto=False);api.apply(r,writer_connection,"export-only")
    r,_=review("p0_pg_schema_one")
    denied=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body:pg_42501" in denied["code"],"PG schema rollback follows denied DDL")
    api.assert_consumed(r,writer_connection)
    check(count("p0_pg_schema_one")=="0","PG schema writer lacks database CREATE: rollback/no namespace")
    sql(dst,"GRANT CREATE ON DATABASE dbcmp TO dbcmp_writer;")
    compare();r,_=review("p0_pg_schema_one")
    bad=api.apply(r,other_writer_connection,"rejected")
    check("schema_owner" in bad["code"] and count("p0_pg_schema_one")=="0","PG schema wrong distinct effective owner rejected")
    compare();r,p=review("p0_pg_schema_one")
    check(r["ddl"]["tables"]==[],"PG schema operation requires no table locks")
    check('CREATE SCHEMA "p0_pg_schema_one" AUTHORIZATION "dbcmp_writer"' in p["script"] and "p0_pg_schema_keep" not in p["script"],"PG schema exact individual selection")
    api.apply(r,writer_connection,"committed");api.assert_consumed(r,writer_connection);compare()
    check(lookup("p0_pg_schema_one")["state"]=="Equal" and lookup("p0_pg_schema_keep")["state"]=="SourceOnly","PG schema selected equal/unselected preserved")
    check(sql(dst,"SELECT pg_get_userbyid(nspowner)||'|'||(nspacl IS NULL)::text FROM pg_namespace WHERE nspname='p0_pg_schema_one';",query=True)=="dbcmp_writer|true","PG schema owner and implicit ACL exact")
    check(sql(dst,"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='p0_pg_schema_one';",query=True)=="0","PG schema namespace empty")
    compare();r,_=review("p0_pg_schema_collision")
    sql(dst,"CREATE SCHEMA p0_pg_schema_collision AUTHORIZATION postgres;")
    api.apply(r,writer_connection,"rejected")
    check(sql(dst,"SELECT pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname='p0_pg_schema_collision';",query=True)=="postgres","PG schema late collision preserves existing namespace")
    compare();r,_=review("p0_pg_schema_search")
    sql(dst,"ALTER ROLE dbcmp_writer SET search_path TO p0_pg_schema_search,public;")
    api.apply(r,writer_connection,"rejected");check(count("p0_pg_schema_search")=="0","PG schema late role search_path drift rejects review")
    compare();r,_=review("p0_pg_schema_search",auto=False);api.apply(r,writer_connection,"export-only")
    sql(dst,"ALTER ROLE dbcmp_writer RESET search_path;")
    compare();r,_=review("p0_pg_schema_search");api.apply(r,writer_connection,"committed")
    check(count("p0_pg_schema_search")=="1","PG schema eligibility restored after removing special config")
    compare();r,_=review("p0_pg_schema_default_global")
    sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE dbcmp_writer GRANT USAGE ON SCHEMAS TO dbcmp_reader;")
    api.apply(r,writer_connection,"rejected");check(count("p0_pg_schema_default_global")=="0","PG schema default ACL drift rejects approval")
    compare();r,_=review("p0_pg_schema_default_global",auto=False);api.apply(r,writer_connection,"export-only")
    sql(dst,"ALTER DEFAULT PRIVILEGES FOR ROLE dbcmp_writer REVOKE USAGE ON SCHEMAS FROM dbcmp_reader;")
    compare();r,_=review("p0_pg_schema_trigger")
    sql(dst,"CREATE FUNCTION public.p0_schema_event() RETURNS event_trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO public.p0_schema_spy VALUES(1); END $$; CREATE EVENT TRIGGER p0_schema_event ON ddl_command_end WHEN TAG IN ('CREATE SCHEMA') EXECUTE FUNCTION public.p0_schema_event();")
    try:
        api.apply(r,writer_connection,"rejected");api.assert_consumed(r,writer_connection)
        check(count("p0_pg_schema_trigger")=="0" and sql(dst,"SELECT count(*) FROM public.p0_schema_spy;",query=True)=="0","PG schema late event trigger prevented before write")
    finally:sql(dst,"DROP EVENT TRIGGER p0_schema_event; DROP FUNCTION public.p0_schema_event();")
    api.close();browser()
    check(count("p0_pg_schema_ui")=="1" and count("p0_pg_schema_one",src)=="1" and count("p0_pg_schema_keep")== "0","PG schema UI, source and unselected verified")
    check(sql(dst,"SELECT rolsuper::text||'|'||rolcreatedb::text||'|'||rolcreaterole::text FROM pg_roles WHERE rolname='dbcmp_writer';",query=True)=="false|false|false","PG schema writer remained ordinary")
