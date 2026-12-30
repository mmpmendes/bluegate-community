"""Genuine Bluegate API review/apply on run.py-owned disposable SQL Server 2022.

No product test hooks. Administrative fixture changes happen only in labelled
synthetic instances; no caller SQL enters the reviewed application.
"""
import hashlib
import urllib.parse
from sql_existing_default import SETUP, TABLE_STATE, DEFAULT_STATE, ROWS, OTHER_CATALOG


def run(*, api_url, api_type, src, dst, source_connection, target_connection, writer_connection,
        low_writer_connection, low_reader_connection, dbcmd, check, actor, browser):
    def sql(node, statement, query=False):
        return dbcmd("SqlServer", node, statement, query=query)

    def snapshot(node):
        return (sql(node, TABLE_STATE, True), sql(node, DEFAULT_STATE, True), sql(node, ROWS, True),
                sql(node, OTHER_CATALOG, True), sql(node,"SET NOCOUNT ON; SELECT n FROM dbo.bg_df_sentinel;",True))

    def replace(node, literal):
        assert literal in (1, 2, 3, 2147483647)
        sql(node, "ALTER TABLE dbo.bg_df_gate DROP CONSTRAINT DF_bg_df_gate; "
                  f"ALTER TABLE dbo.bg_df_gate ADD CONSTRAINT DF_bg_df_gate DEFAULT ({literal}) FOR n;")

    sql(src, SETUP.format(literal=2)); sql(dst, SETUP.format(literal=1))
    sql(dst, "GRANT ALTER TO dbcmp_writer;") # synthetic preprovisioning only
    api=api_type(api_url); api.connect("SqlServer",source_connection,target_connection)

    def row(name="DF_bg_df_gate"):
        status,page=api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search="+urllib.parse.quote(name))
        if status!=200:raise AssertionError("DDL page unavailable")
        found=[x["row"] for x in page["rows"] if x["row"]["key"]["name"]==name]
        if len(found)!=1:raise AssertionError("fixture constraint not unique")
        return found[0]

    def review(literal=2):
        api.compare("ddl");current=row()
        check(current["state"]=="Different" and current["selectable"] and current["differenceId"],"DEFAULT product single typed difference selectable")
        r=api.review("ddl",[current["differenceId"]]); status,p=api.req("preview")
        commands="ALTER TABLE [dbo].[bg_df_gate] DROP CONSTRAINT [DF_bg_df_gate];\n"+f"ALTER TABLE [dbo].[bg_df_gate] ADD CONSTRAINT [DF_bg_df_gate] DEFAULT ({literal}) FOR [n];"
        check(status==200 and r["eligible"] and r["ddl"]["sql"]==commands and
              r["ddl"]["existingDefault"]["sqlSha256"]==hashlib.sha256(commands.encode()).hexdigest() and
              r["ddl"]["existingDefault"]["reviewSha256"] in p["script"] and
              "THROW 50000, 'Application-only review" in p["script"] and commands in p["script"] and
              p["scriptSha256"]==hashlib.sha256(p["script"].encode()).hexdigest() and r["planHash"]==p["planSha256"] and
              len(p["included"])==1 and not p["addedDependencies"], "DEFAULT exact reviewed command pair, hashes and fail-closed standalone artifact")
        return r

    def assert_preview_refused(current):
        check(not current["selectable"], "DEFAULT incomplete scope remains nonselectable")
        status,_=api.req("preview",{"mode":"ddl","selected":[current["differenceId"]],"includeDependencies":False,"allowDestructive":False})
        check(status==202,"DEFAULT refused selection checked by server")
        outcome=api.wait();check(outcome["state"]=="blocked" and not outcome["hasPreview"],"DEFAULT unsupported selection cannot produce approval")

    baseline_src,baseline_dst=snapshot(src),snapshot(dst)
    r=review()
    body={"revisionId":r["revisionId"],"reviewHash":r["reviewHash"],"planHash":r["planHash"],"confirmation":r["confirmation"],
          "destructiveConfirmation":r.get("destructiveConfirmation"),"reviewed":True,"backupConfirmed":True,"maintenanceConfirmed":False,"writer":writer_connection}
    status,error=api.req("apply",body);check(status==409 and error.get("code")=="confirmation_required","DEFAULT missing exclusive maintenance confirmation refused")
    body.update(maintenanceConfirmed=True,backupConfirmed=False)
    status,error=api.req("apply",body);check(status==409 and error.get("code")=="confirmation_required","DEFAULT missing backup confirmation refused")
    check(snapshot(src)==baseline_src and snapshot(dst)==baseline_dst,"DEFAULT no mutation before explicit approvals")
    api.close();browser()
    check(snapshot(src)==baseline_src and snapshot(dst)==baseline_dst,"DEFAULT real UI review and disabled approval did not mutate databases")
    api=api_type(api_url);api.connect("SqlServer",source_connection,target_connection)

    r=review();outcome=api.apply(r,low_writer_connection,"rejected");api.assert_consumed(r,low_writer_connection)
    check(snapshot(src)==baseline_src and snapshot(dst)==baseline_dst and "ddl_trigger_visibility" in outcome["code"],"DEFAULT incomplete actual writer metadata refused without mutation")

    r=review();replace(dst,3);drifted=snapshot(dst)
    outcome=api.apply(r,writer_connection,"rejected");api.assert_consumed(r,writer_connection)
    check(snapshot(dst)==drifted and snapshot(src)==baseline_src and "stale" in outcome["code"],"DEFAULT destination definition drift rejected before mutation")
    replace(dst,1)

    r=review();before_recreate=snapshot(dst);replace(dst,1);recreated=snapshot(dst)
    check(before_recreate[1].split("|")[0]!=recreated[1].split("|")[0] and before_recreate[2:]==recreated[2:],"DEFAULT independent same-definition fixture replacement changed only observed native identity")
    outcome=api.apply(r,writer_connection,"rejected");api.assert_consumed(r,writer_connection)
    check(snapshot(dst)==recreated and snapshot(src)==baseline_src and "stale" in outcome["code"],"DEFAULT same-definition native replacement invalidates approval")

    # Deliberate, ordinary metadata change on own fixture before apply; no
    # concurrent attack or product hook. The fresh plan must fail closed.
    r=review();sql(dst,"GRANT SELECT ON dbo.bg_df_gate TO dbcmp_lowreader;");with_acl=snapshot(dst)
    outcome=api.apply(r,writer_connection,"rejected");api.assert_consumed(r,writer_connection)
    check(snapshot(dst)==with_acl and snapshot(src)==baseline_src and "stale" in outcome["code"],"DEFAULT stale permission metadata rejected without mutation")
    api.compare("ddl");assert_preview_refused(row());sql(dst,"REVOKE SELECT ON dbo.bg_df_gate FROM dbcmp_lowreader;")

    api.connect("SqlServer",source_connection,low_reader_connection);api.compare("ddl");assert_preview_refused(row())
    api.connect("SqlServer",source_connection,target_connection)
    r=review();locked_before=snapshot(dst)
    with actor(dst) as held:
        held.send("SET NOCOUNT ON; BEGIN TRANSACTION; SELECT COUNT_BIG(*) FROM dbo.bg_df_gate WITH (TABLOCKX,HOLDLOCK); SELECT 'bg_default_lock_ready';\nGO\n")
        held.until("bg_default_lock_ready")
        try:outcome=api.apply(r,writer_connection,"rejected");api.assert_consumed(r,writer_connection)
        finally:
            held.send("ROLLBACK TRANSACTION; SELECT 'bg_default_lock_released';\nGO\n");held.until("bg_default_lock_released")
    check(snapshot(dst)==locked_before and snapshot(src)==baseline_src and "locks:sql_1222" in outcome["code"],"DEFAULT competing table lock timed out before mutation")

    for literal in (2,2147483647):
        if literal!=2:replace(src,literal)
        source_before,target_before=snapshot(src),snapshot(dst)
        r=review(literal);outcome=api.apply(r,writer_connection,"committed");api.assert_consumed(r,writer_connection)
        after=snapshot(dst);old,new=target_before[1].split("|"),after[1].split("|")
        check(len(old)==len(new)==7 and new[0]!=old[0] and new[2:4]==["DF_bg_df_gate",f"(({literal}))"] and new[4:]==old[4:] and after[0]==target_before[0],"DEFAULT committed replacement observed new identity, exact definition and preserved table/column")
        check(after[2:]==target_before[2:] and snapshot(src)==source_before,"DEFAULT genuine apply preserves existing rows, source and unselected catalog")
        inserted=sql(dst,f"SET NOCOUNT ON; BEGIN TRANSACTION; INSERT dbo.bg_df_gate DEFAULT VALUES; SELECT COUNT(*) FROM dbo.bg_df_gate WHERE n={literal}; ROLLBACK TRANSACTION;",True)
        check(inserted=="1" and snapshot(dst)==after,"DEFAULT future insert uses reviewed literal, fixture insert reverted")
        api.compare("ddl");equal=row();check(equal["state"]=="Equal" and not equal["selectable"],"DEFAULT independently recomputed equal after commit")

    # One different named DEFAULT on an int column is outside the actual scope.
    sql(src,"CREATE TABLE dbo.bg_df_variant(n int NULL CONSTRAINT DF_bg_df_variant DEFAULT (2));")
    sql(dst,"CREATE TABLE dbo.bg_df_variant(n int NULL CONSTRAINT DF_bg_df_variant DEFAULT (1));")
    api.compare("ddl");assert_preview_refused(row("DF_bg_df_variant"));api.close()
