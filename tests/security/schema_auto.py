"""Empty schema auto-apply gate; only invocable in disposable SQL fixture."""
import hashlib, urllib.parse, urllib.request

SOURCE = """
CREATE SCHEMA p0_schema_one AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_ui AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_keep AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_stale AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_collision AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_trigger AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_nonempty AUTHORIZATION dbcmp_writer;
GO
CREATE TABLE p0_schema_nonempty.t(n int NULL);
GO
CREATE SCHEMA p0_schema_type AUTHORIZATION dbcmp_writer;
GO
CREATE TYPE p0_schema_type.code FROM int;
GO
CREATE SCHEMA p0_schema_xml AUTHORIZATION dbcmp_writer;
GO
CREATE XML SCHEMA COLLECTION p0_schema_xml.doc AS N'<xsd:schema xmlns:xsd="http://www.w3.org/2001/XMLSchema"><xsd:element name="v" type="xsd:int"/></xsd:schema>';
GO
CREATE SCHEMA p0_schema_default AUTHORIZATION dbcmp_writer;
GO
CREATE USER p0_schema_default_user WITHOUT LOGIN WITH DEFAULT_SCHEMA=p0_schema_default;
GO
CREATE SCHEMA p0_schema_acl AUTHORIZATION dbcmp_writer;
GO
GRANT SELECT ON SCHEMA::p0_schema_acl TO dbcmp_reader;
GO
CREATE SCHEMA p0_schema_dbo AUTHORIZATION dbo;
GO
CREATE SCHEMA p0_schema_reserved AUTHORIZATION dbcmp_writer;
GO
CREATE SCHEMA p0_schema_ext AUTHORIZATION dbcmp_writer;
GO
EXEC sys.sp_addextendedproperty @name=N'fixture',@value=N'keep',@level0type=N'SCHEMA',@level0name=N'p0_schema_ext';
GO
"""

def run(*, api_url, api_type, src, dst, source_connection, target_connection,
        writer_connection, wrong_writer_connection, dbcmd, check, browser):
    engine="SqlServer"
    def sql(name,text,query=False,database="dbcmp"):
        return dbcmd(engine,name,text,query=query,database=database)
    def count(name,target=dst):
        return sql(target,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.schemas WHERE name=N'"+name+"';",query=True)
    sql(src,SOURCE)
    # Writer remains a distinct ordinary database user. Do not grant CONTROL,
    # db_owner, IMPERSONATE dbo or sysadmin. For the wrong-owner negative,
    # permit metadata and CREATE SCHEMA only, so the owner gate is tested.
    sql(dst,"GRANT VIEW ANY DEFINITION TO dbcmp_lowwriter;",database="master")
    sql(dst,"GRANT CREATE SCHEMA TO dbcmp_lowwriter; CREATE USER p0_reserved_user WITHOUT LOGIN WITH DEFAULT_SCHEMA=p0_schema_reserved;")
    api=api_type(api_url);api.connect(engine,source_connection,target_connection)
    def compare():api.compare("ddl")
    def lookup(name):
        status,result=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Schema&search="+urllib.parse.quote(name))
        assert status==200
        rows=[x for x in result["rows"] if x["row"]["key"]["name"]==name]
        assert len(rows)==1,name
        return rows[0]["row"]
    def review(name):
        r=lookup(name);check(r["selectable"],"schema independently selectable "+name)
        rev=api.review("ddl",[r["differenceId"]]);check(rev["eligible"],"schema guarded automatic review "+name)
        status,plan=api.req("preview");assert status==200
        req=urllib.request.Request(api.url+"/api/export/sql?hash="+plan["planSha256"],headers={"X-DbCompare-Client":"web-v1","X-DbCompare-Token":api.token})
        with api.op.open(req,timeout=10) as response: exact=response.read()
        check(exact==plan["script"].encode() and hashlib.sha256(exact).hexdigest()==plan["scriptSha256"],"schema exact reviewed/download SQL")
        check("CREATE SCHEMA ["+name+"] AUTHORIZATION [" in plan["script"] and "DROP SCHEMA" not in plan["script"],"schema CREATE strict only")
        return rev,plan
    compare()
    for name in ("p0_schema_nonempty","p0_schema_type","p0_schema_xml","p0_schema_default","p0_schema_acl","p0_schema_ext","p0_schema_reserved"):
        check(not lookup(name)["selectable"],"schema content/ownership metadata blocks new owner class "+name)
    r,_=review("p0_schema_one")
    # Existing actual writer is the correct owner but lacks CREATE SCHEMA.
    bad=api.apply(r,writer_connection,"rolled_back")
    check("ddl_body" in bad["code"],"schema rollback follows attempted DDL")
    api.assert_consumed(r,writer_connection)
    check(count("p0_schema_one")=="0","schema denied by writer privilege, no object created")
    sql(dst,"GRANT CREATE SCHEMA TO dbcmp_writer;")
    compare();r,_=review("p0_schema_one")
    bad_owner=api.apply(r,wrong_writer_connection,"rejected")
    check("schema_owner" in bad_owner["code"] and count("p0_schema_one")=="0","schema wrong existing effective writer rejected without mutation")
    compare();r,plan=review("p0_schema_one")
    check(r["ddl"]["tables"]==[],"schema operation requires no table locks")
    check("p0_schema_keep" not in plan["script"],"schema individual selection")
    api.apply(r,writer_connection,"committed");api.assert_consumed(r,writer_connection);compare()
    check(lookup("p0_schema_one")["state"]=="Equal" and lookup("p0_schema_keep")["state"]=="SourceOnly","schema selected only recompare, unselected remains")
    check(sql(dst,"SET NOCOUNT ON; SELECT USER_NAME(principal_id) FROM sys.schemas WHERE name=N'p0_schema_one';",query=True)=="dbcmp_writer","schema observed target owner exactly writer")
    check(sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM sys.objects WHERE schema_id=SCHEMA_ID(N'p0_schema_one');",query=True)=="0","schema selected created empty")
    # dbo remains manual for ordinary writers: review uses observed owner and
    # execution rejects owner mismatch, even when CREATE SCHEMA is granted.
    compare();row=lookup("p0_schema_dbo");check(row["selectable"],"schema existing dbo manual export preserved")
    r=api.review("ddl",[row["differenceId"]]);check(not r["eligible"],"schema dbo stays manual; no elevated owner assignment")
    api.apply(r,writer_connection,"export-only")
    check(count("p0_schema_dbo")=="0","schema dbo never assigned automatically")
    compare();r,_=review("p0_schema_stale")
    sql(src,"CREATE TYPE p0_schema_stale.late_code FROM int;")
    rejected=api.apply(r,writer_connection,"rejected")
    check(count("p0_schema_stale")=="0","schema source metadata drift rejects old approval")
    compare();r,_=review("p0_schema_collision")
    sql(dst,"CREATE SCHEMA p0_schema_collision AUTHORIZATION dbo;")
    rejected=api.apply(r,writer_connection,"rejected")
    check(sql(dst,"SET NOCOUNT ON; SELECT USER_NAME(principal_id) FROM sys.schemas WHERE name=N'p0_schema_collision';",query=True)=="dbo","schema late destination collision preserves object")
    compare();r,_=review("p0_schema_trigger")
    sql(dst,"CREATE TRIGGER p0_schema_spy ON ALL SERVER FOR CREATE_SCHEMA AS BEGIN INSERT dbcmp.dbo.audit_probe VALUES(1); END;\nGO",database="master")
    try:
        blocked=api.apply(r,writer_connection,"rejected")
        api.assert_consumed(r,writer_connection)
        check(count("p0_schema_trigger")=="0" and sql(dst,"SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.audit_probe;",query=True)=="0","schema late DDL trigger prevented before write")
    finally:sql(dst,"DROP TRIGGER p0_schema_spy ON ALL SERVER;",database="master")
    api.close()
    browser()
    check(count("p0_schema_ui")=="1","schema UI commits independent target namespace")
    check(count("p0_schema_keep")=="0" and count("p0_schema_one",src)=="1" and count("p0_schema_ui",src)=="1","schema source and other unselected namespace unchanged")
    check(sql(dst,"SET NOCOUNT ON; SELECT IS_ROLEMEMBER(N'db_owner',N'dbcmp_writer');",query=True)=="0","schema fixture writer never db_owner")
