"""Exact normal Web Apply acceptance for the independently qualified SQL Server 2022 graph.

Deliberately separate from rollback-only qualification. Never enables a product gate.
Only freshly created labelled lab databases; only pre-provisioned ordinary identities.
Run on the exact separately admitted and built candidate, with an explicit source tree
hash. A closed/non-eligible product fails before any Apply request.
"""
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
SELECTOR = "BLUEGATE_SQL_COMPOSITION_NORMAL_APPLY_ONLY"
SCHEMA = "bg_compose"
COMMANDS = (
    "CREATE SCHEMA [bg_compose] AUTHORIZATION [dbo];",
    "CREATE TABLE [bg_compose].[parent] ([id] int NOT NULL, [code] int NOT NULL);",
    "CREATE TABLE [bg_compose].[child] ([id] int NOT NULL, [parent_id] int NULL);",
    "ALTER TABLE [bg_compose].[parent] ADD CONSTRAINT [PK_bg_compose_parent] PRIMARY KEY NONCLUSTERED ([id] ASC);",
    "ALTER TABLE [bg_compose].[parent] ADD CONSTRAINT [UQ_bg_compose_parent] UNIQUE NONCLUSTERED ([code] ASC);",
    "CREATE NONCLUSTERED INDEX [IX_bg_compose_child_parent] ON [bg_compose].[child] ([parent_id] ASC);",
    "ALTER TABLE [bg_compose].[child] WITH CHECK ADD CONSTRAINT [FK_bg_compose_child_parent] FOREIGN KEY ([parent_id]) REFERENCES [bg_compose].[parent] ([id]) ON DELETE NO ACTION ON UPDATE NO ACTION;",
)
EXPECTED_KEYS = {
    ("Schema", "bg_compose", None),
    ("Table", "parent", None), ("Table", "child", None),
    ("Column", "id", "parent"), ("Column", "code", "parent"),
    ("Column", "id", "child"), ("Column", "parent_id", "child"),
    ("Constraint", "PK_bg_compose_parent", "parent"),
    ("Constraint", "UQ_bg_compose_parent", "parent"),
    ("Constraint", "FK_bg_compose_child_parent", "child"),
    ("Index", "PK_bg_compose_parent", "parent"),
    ("Index", "UQ_bg_compose_parent", "parent"),
    ("Index", "IX_bg_compose_child_parent", "child"),
}


def source_tree():
    return subprocess.check_output(["git", "rev-parse", "HEAD:src"], cwd=ROOT, text=True).strip()


def file_sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def valid_batches(plan, ddl):
    batches = ddl["sql"].splitlines()
    if len(batches) != 7 or set(batches) != set(COMMANDS):
        return False
    # Exact displayed actions must match exact ordered native batches. A
    # commented review may have only explanatory comments around those actions.
    shown = []
    for line in plan["script"].splitlines():
        if line in COMMANDS:
            shown.append(line)
        elif line.startswith("-- ") and line[3:] in COMMANDS:
            shown.append(line[3:])
        elif line.strip() and not line.startswith("--"):
            return False
    return (shown == batches and batches[0] == COMMANDS[0]
            and set(batches[1:3]) == set(COMMANDS[1:3])
            and set(batches[3:5]) == set(COMMANDS[3:5])
            and batches[5:] == list(COMMANDS[5:]))


# Separate normalized graph and raw identity/ACL observations. Never compare
# physical IDs across independent source and target (only against own baseline).
LOGICAL = """
SELECT s.name,USER_NAME(s.principal_id) FROM sys.schemas s WHERE s.name=N'bg_compose';
SELECT t.name,t.is_memory_optimized,t.temporal_type,t.is_filetable FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name=N'bg_compose' ORDER BY t.name;
SELECT t.name,c.name,c.column_id,c.system_type_id,c.user_type_id,c.is_nullable,c.max_length,c.precision,c.scale,
 c.is_identity,c.is_computed,c.is_sparse,c.default_object_id,c.rule_object_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
WHERE s.name=N'bg_compose' ORDER BY t.name,c.column_id;
SELECT t.name,COALESCE(i.name,N'-'),i.type,i.is_unique,i.is_primary_key,i.is_unique_constraint,
 i.is_disabled,i.has_filter,i.ignore_dup_key,i.fill_factor,i.allow_row_locks,i.allow_page_locks,i.is_padded,
 i.optimize_for_sequential_key,f.name,COALESCE(c.name,N'-'),COALESCE(ic.key_ordinal,0),COALESCE(ic.is_descending_key,0),COALESCE(ic.is_included_column,0)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.indexes i ON i.object_id=t.object_id
JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id AND i.index_id>0
LEFT JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE s.name=N'bg_compose' ORDER BY t.name,i.name,ic.index_column_id;
SELECT k.name,t.name,k.type,k.is_system_named,i.name
FROM sys.key_constraints k JOIN sys.tables t ON t.object_id=k.parent_object_id JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.indexes i ON i.object_id=t.object_id AND i.index_id=k.unique_index_id
WHERE s.name=N'bg_compose' ORDER BY k.name;
SELECT f.name,p.name,pc.name,r.name,rc.name,ri.name,fc.constraint_column_id,f.is_disabled,f.is_not_trusted,
 f.is_not_for_replication,f.delete_referential_action,f.update_referential_action,f.is_system_named
FROM sys.foreign_keys f JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=f.object_id
JOIN sys.tables p ON p.object_id=f.parent_object_id JOIN sys.schemas ps ON ps.schema_id=p.schema_id
JOIN sys.tables r ON r.object_id=f.referenced_object_id
JOIN sys.columns pc ON pc.object_id=p.object_id AND pc.column_id=fc.parent_column_id
JOIN sys.columns rc ON rc.object_id=r.object_id AND rc.column_id=fc.referenced_column_id
JOIN sys.indexes ri ON ri.object_id=r.object_id AND ri.index_id=f.key_index_id
WHERE ps.name=N'bg_compose' ORDER BY f.name,fc.constraint_column_id;
"""
# All user tables/objects in our fresh lab, filtered at comparison time. Include
# physical object identity, index/partition IDs, timestamps and column bindings.
RAW_DBO = """
SELECT s.name,s.schema_id,s.principal_id,o.name,o.object_id,o.type,o.parent_object_id,
 CONVERT(varchar(33),o.create_date,126),CONVERT(varchar(33),o.modify_date,126)
FROM sys.schemas s LEFT JOIN sys.objects o ON o.schema_id=s.schema_id AND o.is_ms_shipped=0
WHERE s.name=N'dbo' ORDER BY s.schema_id,o.object_id;
SELECT t.object_id,c.name,c.column_id,c.is_nullable,c.system_type_id,c.user_type_id,c.default_object_id,c.rule_object_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
WHERE s.name=N'dbo' ORDER BY t.object_id,c.column_id;
SELECT t.object_id,i.index_id,i.name,i.is_unique,i.is_primary_key,i.is_unique_constraint,p.partition_id,p.hobt_id,p.data_compression
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.indexes i ON i.object_id=t.object_id
JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id
WHERE s.name=N'dbo' ORDER BY t.object_id,i.index_id,p.partition_number;
"""
RAW_SELECTED = RAW_DBO.replace("N'dbo'", "N'bg_compose'")
SECURITY = """
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state
FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state;
SELECT principal_id,name,type,owning_principal_id,default_schema_name,CONVERT(varchar(256),sid,2),authentication_type,is_fixed_role
FROM sys.database_principals WHERE principal_id<>1 ORDER BY principal_id;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id;
"""
OWNER = """
SELECT name,principal_id,CONVERT(varchar(256),sid,2) FROM sys.database_principals WHERE principal_id=1;
SELECT CONVERT(varchar(256),owner_sid,2) FROM sys.databases WHERE database_id=DB_ID();
"""
SERVER_SECURITY = """
SELECT p.name,p.type,p.is_disabled,CONVERT(varchar(256),p.sid,2)
FROM sys.server_principals p WHERE p.name IN(N'dbcmp_reader',N'dbcmp_dbo_writer',N'dbcmp_wrong_writer') ORDER BY p.name;
SELECT m.name,r.name FROM sys.server_role_members x JOIN sys.server_principals m ON x.member_principal_id=m.principal_id
JOIN sys.server_principals r ON x.role_principal_id=r.principal_id
WHERE m.name IN(N'dbcmp_reader',N'dbcmp_dbo_writer',N'dbcmp_wrong_writer') ORDER BY m.name,r.name;
SELECT p.name,g.class,g.major_id,g.permission_name,g.state FROM sys.server_permissions g
JOIN sys.server_principals p ON p.principal_id=g.grantee_principal_id
WHERE p.name IN(N'dbcmp_reader',N'dbcmp_dbo_writer',N'dbcmp_wrong_writer') ORDER BY p.name,g.class,g.major_id,g.permission_name,g.state;
"""


def main():
    if not __debug__ or os.environ.get("BLUEGATE_LAB_TERMS_ACCEPTED") != "1" or {
        k for k, v in os.environ.items() if k.startswith("BLUEGATE_") and k.endswith("_ONLY") and v == "1"
    } != {SELECTOR}:
        raise SystemExit("Explicit isolated normal Apply selector and lab terms required; do not run with Python -O.")
    tree = source_tree()
    if os.environ.get("BLUEGATE_SQL_COMPOSITION_ADMITTED_SRC") != tree or not re.fullmatch(r"[0-9a-f]{40}", tree):
        raise SystemExit("Supply the exact separately admitted source tree hash; no inferred admission.")
    if subprocess.run(["git", "diff", "--quiet", "HEAD", "--", "src"], cwd=ROOT).returncode or subprocess.check_output(
        ["git", "ls-files", "--others", "--exclude-standard", "src"], cwd=ROOT, text=True
    ).strip():
        raise SystemExit("Product source tree must match the exact committed candidate.")
    lab = ROOT.parent
    assert shutil.disk_usage(lab).free >= 120 * 2**30 and shutil.disk_usage("/").free >= 35 * 2**30
    assert next(int(x.split()[1]) for x in Path("/proc/meminfo").read_text().splitlines() if x.startswith("MemAvailable:")) >= 12 * 1024**2
    assert not subprocess.check_output(["docker", "ps", "-q"], text=True).strip()
    app = (ROOT / "src/DbCompare.Web/bin/Release/net10.0/DbCompare.Web.dll").resolve()
    provider = app.parent / "DbCompare.SqlServer.dll"
    assert app.is_file() and provider.is_file() and Path(os.environ.get("DB_SECURITY_APP", str(app))).resolve() == app
    import run as h
    assert h.APP == app
    h.cmd(["docker", "image", "inspect", h.SQL_IMAGE])

    def inventory():
        return {k: sorted(h.cmd(["docker", *v]).splitlines()) for k, v in {
            "containers": ["ps", "-aq", "--no-trunc"], "networks": ["network", "ls", "-q", "--no-trunc"],
            "volumes": ["volume", "ls", "-q"], "images": ["image", "ls", "-aq", "--no-trunc"],
        }.items()}

    before = inventory()
    binaries = {"webSha256": file_sha(app), "providerSha256": file_sha(provider)}
    out = Path(tempfile.mkdtemp(prefix="schema-normal-web-evidence.", dir=lab))
    print("Evidence:", out, flush=True)
    results = []
    failure = None

    def safe(message):
        for secret in (h.READ, h.WRITE, h.PASSWORD):
            message = str(message).replace(secret, "[redacted]")
        return message

    def sql(node, statement, query=False, database="dbcmp"):
        h.assert_own(node)
        return h.dbcmd("SqlServer", node, ("SET NOCOUNT ON;\n" if query else "") + statement, query=query, database=database)

    def snapshot(node, selected_case, database="dbcmp"):
        raw = tuple(sql(node, q, True, database) for q in (RAW_DBO, RAW_SELECTED, SECURITY, OWNER, LOGICAL))
        keep = sql(node, "SELECT n FROM dbo.bg_keep ORDER BY n;", True, database)
        if selected_case == "composed":
            rows = sql(node, "SELECT id,code FROM bg_compose.parent ORDER BY id; SELECT id,parent_id FROM bg_compose.child ORDER BY id;", True, database)
        elif selected_case == "collision":
            rows = sql(node, "SELECT n FROM bg_compose.collision_guard ORDER BY n;", True, database)
        else:
            rows = ""
        return raw + (keep, rows)

    def initial(node, is_source):
        sql(node, f"""CREATE DATABASE dbcmp;
GO
CREATE LOGIN dbcmp_reader WITH PASSWORD='{h.READ}',CHECK_POLICY=OFF;
GRANT VIEW ANY DEFINITION TO dbcmp_reader;
GO
USE dbcmp;
CREATE USER dbcmp_reader FOR LOGIN dbcmp_reader;
GRANT SELECT,VIEW DEFINITION TO dbcmp_reader;
CREATE TABLE dbo.bg_keep(n int NOT NULL);
INSERT dbo.bg_keep VALUES(17),(29);
GO
""", database="master")
        if is_source:
            # Exact valid graph and nonempty source data. Target Apply must
            # create only schema/structures, never copy these rows.
            sql(node, COMMANDS[0] + "\nGO\n" + "\n".join(COMMANDS[1:]) +
                "\nINSERT bg_compose.parent VALUES(1,10),(2,20);\nINSERT bg_compose.child VALUES(7,1),(8,NULL);\nGO\n")
        else:
            # Fresh legitimate owner and distinct ordinary non-owner, never
            # sysadmin or CONTROL SERVER. Initial lab setup only.
            sql(node, f"""CREATE LOGIN dbcmp_dbo_writer WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;
CREATE LOGIN dbcmp_wrong_writer WITH PASSWORD='{h.WRITE}',CHECK_POLICY=OFF;
GRANT VIEW ANY DEFINITION TO dbcmp_dbo_writer,dbcmp_wrong_writer;
ALTER AUTHORIZATION ON DATABASE::dbcmp TO dbcmp_dbo_writer;
GO
USE dbcmp;
CREATE USER dbcmp_wrong_writer FOR LOGIN dbcmp_wrong_writer;
GRANT SELECT,VIEW DEFINITION,CREATE SCHEMA,CREATE TABLE TO dbcmp_wrong_writer;
GO
""", database="master")

    def review(api, source, target, source_before, destination_before):
        api.compare("ddl")
        status, page = api.req("ddl/page?filter=All&offset=0&limit=100&search=bg_compose")
        h.check(status == 200 and page["total"] == len(page["rows"]), "complete selected graph page")
        rows = [x["row"] for x in page["rows"] if x["row"]["key"]["schema"] == SCHEMA]
        keys = {(r["key"]["kind"], r["key"]["name"], r["key"].get("parent")) for r in rows}
        h.check(keys == EXPECTED_KEYS and len(rows) == len(EXPECTED_KEYS), "exact 13 source-only native graph objects")
        schema = next(r for r in rows if r["key"]["kind"] == "Schema")
        h.check(schema["state"] == "SourceOnly" and schema["selectable"] and schema.get("differenceId"), "normal composed schema single selection available")
        picked = [schema["differenceId"]]
        h.check(api.req("preview", {"mode": "ddl", "selected": picked, "includeDependencies": False, "allowDestructive": False})[0] == 202, "normal independent preview accepted")
        h.check(api.wait()["state"] == "complete", "normal independent preview complete")
        status, approval = api.req("review")
        code, plan = api.req("preview")
        if not approval.get("eligible"):
            print("Ordinary review refused:", safe(approval.get("reason") or "no reason")[:400], flush=True)
            raise RuntimeError("normal review not eligible; no Apply sent")
        ddl = approval["ddl"]
        digest = ddl.get("schemaCompositionEvidenceSha256", "")
        h.check(status == code == 200 and plan["requested"] == plan["included"] == picked and not plan["addedDependencies"] and
                not approval["destructive"] and len(plan["changes"]) == 1 and ddl["requiredDatabasePrincipal"] == "dbo" and ddl["tables"] == [],
                "one exact non-destructive schema review and legitimate dbo principal")
        h.check(valid_batches(plan, ddl), "seven exact displayed and typed dependency-ordered native batches")
        h.check(len(ddl["expectedDefinitions"]) == len(EXPECTED_KEYS) and
                {o["id"] for o in ddl["expectedDefinitions"]} == {r["id"] for r in rows} and
                re.fullmatch(r"[0-9a-f]{64}", digest or "") is not None,
                "complete expected catalog closure and digest bound to review")
        h.check(approval["planHash"] == plan["planSha256"] and plan["scriptSha256"] == hashlib.sha256(plan["script"].encode()).hexdigest(),
                "exact approved plan and script hash")
        h.check(snapshot(source, "composed") == source_before and snapshot(target, "absent") == destination_before,
                "read-only review leaves source and target exactly unchanged")
        return approval

    for case in ("positive", "collision"):
        h.N = 0
        h.LAB = "bluegate-sec-" + secrets.token_hex(5)
        h.LABEL = "bluegate.security=" + h.LAB
        h.NETS = [h.LAB + "-net", h.LAB + "-alias"]
        names = [h.LAB + "-sqlserver-" + side for side in ("src", "dst")]
        made = False
        p = out / (case + "-web.log")
        try:
            h.cmd(["docker", "network", "create", "--label", h.LABEL, h.NETS[0]])
            made = True
            for name, side in zip(names, ("src", "dst")):
                actual, _ = h.launch("SqlServer", side)
                assert actual == name
                initial(name, side == "src")
            src, dst = names
            h.check(all(sql(n, "SELECT CONVERT(int,SERVERPROPERTY('ProductMajorVersion'));", True) == "16" for n in names),
                    "two fresh labelled SQL Server 2022 databases")
            h.check(sql(dst, "SELECT SUSER_SNAME(owner_sid) FROM sys.databases WHERE database_id=DB_ID();", True) == "dbcmp_dbo_writer" and
                    sql(dst, "SELECT IS_SRVROLEMEMBER('sysadmin','dbcmp_dbo_writer');", True, "master") == "0" and
                    sql(dst, "SELECT IS_SRVROLEMEMBER('sysadmin','dbcmp_wrong_writer');", True, "master") == "0",
                    "genuine non-sysadmin database owner and distinct wrong writer pre-provisioned")
            source_before, target_before = snapshot(src, "composed"), snapshot(dst, "absent")
            server_before = tuple(sql(n, SERVER_SECURITY, True, "master") for n in names)
            h.check(sql(src, "SELECT COUNT_BIG(*) FROM bg_compose.parent; SELECT COUNT_BIG(*) FROM bg_compose.child;", True) == "2\n2" and
                    sql(dst, "SELECT COUNT(*) FROM sys.schemas WHERE name=N'bg_compose';", True) == "0" and
                    source_before[5] == target_before[5] == "17\n29",
                    "source rows, target namespace absence and independent sentinels verified")
            # Actual target backup in its own container; no supplied user backup.
            sql(dst, """BACKUP DATABASE dbcmp TO DISK=N'/var/opt/mssql/data/bg_composition_backup.bak' WITH INIT,CHECKSUM;
RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/bg_composition_backup.bak' WITH CHECKSUM;
RESTORE DATABASE bg_composition_verify FROM DISK=N'/var/opt/mssql/data/bg_composition_backup.bak'
WITH MOVE N'dbcmp' TO N'/var/opt/mssql/data/bg_composition_verify.mdf',
 MOVE N'dbcmp_log' TO N'/var/opt/mssql/data/bg_composition_verify_log.ldf',CHECKSUM;
""", database="master")
            backup_before = snapshot(dst, "absent", "bg_composition_verify")
            # Restore may change physical layout or restored dbo owner. Verify
            # logical structure, data and raw ACL/role baseline; then preserve
            # the actual restored copy, including its own physical identity.
            h.check(backup_before[1:3] == target_before[1:3] and backup_before[4:] == target_before[4:] and
                    sql(dst, "SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID(N'dbo') AND name=N'bg_keep';", True, "bg_composition_verify") == "1" and
                    sql(dst, "SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.bg_keep') AND name=N'n' AND column_id=1 AND system_type_id=56 AND is_nullable=0;", True, "bg_composition_verify") == "1",
                    "actual restored target backup verified before approval")
            with h.relay_endpoint("SqlServer", src, h.NETS[0]) as sr, h.relay_endpoint("SqlServer", dst, h.NETS[0]) as dr, tempfile.TemporaryDirectory(prefix="composition-web-", dir=out) as work:
                port = h.freeport()
                env = {**os.environ, "DBCOMPARE_WEB_PORT": str(port), "DBCOMPARE_WEB_CONTAINER": "0",
                       "DBCOMPARE_WEB_LOCAL_LAB": "1", "DBCOMPARE_REVIEW_SECONDS": "120", "DBCOMPARE_WEB_WORK": work}
                with p.open("w+") as log:
                    proc = subprocess.Popen([str(h.DOTNET), str(app)], cwd=ROOT / "src/DbCompare.Web", env=env, stdout=log, stderr=log)
                    try:
                        url = f"http://127.0.0.1:{port}"
                        h.waitfor(lambda: urllib.request.urlopen(url, timeout=2).status == 200, 20)
                        api = h.Api(url)
                        try:
                            api.connect("SqlServer", h.connection("SqlServer", sr, "dbcmp_reader", h.READ), h.connection("SqlServer", dr, "dbcmp_reader", h.READ))
                            owner = h.connection("SqlServer", dr, "dbcmp_dbo_writer", h.WRITE)
                            approval = review(api, src, dst, source_before, target_before)
                            if case == "positive":
                                wrong = h.connection("SqlServer", dr, "dbcmp_wrong_writer", h.WRITE)
                                rejected = api.apply(approval, wrong, "rejected")
                                api.assert_consumed(approval, wrong)
                                h.check(rejected.get("changes") == 0 and ("schema_owner" in rejected.get("code", "") or
                                    "composition_writer_owner" in rejected.get("code", "")) and
                                    snapshot(src, "composed") == source_before and snapshot(dst, "absent") == target_before,
                                    "legitimate ordinary non-owner rejected before dispatch; no rows/catalog changed")
                                approval = review(api, src, dst, source_before, target_before)
                                result = api.apply(approval, owner, "committed")
                                h.check(result.get("changes") == 1, "one exact composed schema revision committed")
                                api.assert_consumed(approval, owner)
                                api.compare("ddl")
                                status, page = api.req("ddl/page?filter=All&offset=0&limit=100&search=bg_compose")
                                rows = [x["row"] for x in page["rows"] if x["row"]["key"]["schema"] == SCHEMA]
                                h.check(status == 200 and page["total"] == len(page["rows"]) and len(rows) == len(EXPECTED_KEYS) and
                                    {(r["key"]["kind"], r["key"]["name"], r["key"].get("parent")) for r in rows} == EXPECTED_KEYS and
                                    all(r["state"] == "Equal" for r in rows),
                                    "fresh normal comparison equal across schema, two tables, columns, keys, FK and indexes")
                                after = snapshot(dst, "composed")
                                h.check(after[4] == source_before[4], "independent normalized native graph matches exact source structure")
                                h.check(sql(dst, "SELECT COUNT_BIG(*) FROM bg_compose.parent; SELECT COUNT_BIG(*) FROM bg_compose.child;", True) == "0\n0",
                                        "new target tables empty; no source data copied")
                                h.check(after[0] == target_before[0] and after[2:4] == target_before[2:4] and after[5] == target_before[5],
                                        "unselected native objects, physical IDs, ACL, principals, roles, owner and sentinel unchanged")
                            else:
                                # Independent test actor creates a late collision
                                # after a valid review. No product mutation may
                                # replace it or append reviewed objects to it.
                                sql(dst, "CREATE SCHEMA [bg_compose] AUTHORIZATION [dbo];\nGO\nCREATE TABLE bg_compose.collision_guard(n int NOT NULL); INSERT bg_compose.collision_guard VALUES(991);\nGO\n")
                                collision = snapshot(dst, "collision")
                                rejected = api.apply(approval, owner, "rejected")
                                api.assert_consumed(approval, owner)
                                h.check(rejected.get("changes") == 0 and snapshot(dst, "collision") == collision and
                                        sql(dst, "SELECT COUNT(*) FROM sys.tables WHERE schema_id=SCHEMA_ID(N'bg_compose'); SELECT n FROM bg_compose.collision_guard;", True) == "1\n991",
                                        "late namespace collision rejected before dispatch; existing native collision and data intact")
                                h.check(collision[0] == target_before[0] and collision[2:4] == target_before[2:4] and collision[5] == target_before[5],
                                        "unselected catalog, ACL, principals, roles, owner and sentinel preserved in negative case")
                        finally:
                            api.close()
                    finally:
                        if proc.poll() is None:
                            proc.terminate()
                        try:
                            proc.wait(timeout=10)
                        except subprocess.TimeoutExpired:
                            proc.kill()
                            proc.wait(timeout=5)
                p.write_text(safe(p.read_text(errors="replace")))
            h.check(snapshot(src, "composed") == source_before, "source raw physical graph, ACL and all rows unchanged")
            h.check(snapshot(dst, "absent", "bg_composition_verify") == backup_before, "actual restored backup unchanged")
            h.check(tuple(sql(n, SERVER_SECURITY, True, "master") for n in names) == server_before, "server principals, roles and grants unchanged")
            results.append({"case": case, "checks": h.N, "webLogSha256": file_sha(p), "state": "passed"})
        except Exception as e:
            failure = safe(str(e))[:400] or type(e).__name__
            print("Fixture failed:", case, failure, flush=True)
            results.append({"case": case, "checks": h.N, "state": "failed", "reason": failure})
        finally:
            if p.exists():
                p.write_text(safe(p.read_text(errors="replace")))
            for name in names:
                h.cleanup_container(name)
            if made:
                assert h.cmd(["docker", "network", "inspect", h.NETS[0], "--format", '{{index .Labels "bluegate.security"}}']) == h.LAB
                h.cmd(["docker", "network", "rm", h.NETS[0]])
            assert not h.cmd(["docker", "ps", "-a", "--filter", "label=" + h.LABEL, "--format", "{{.Names}}"])
            assert not h.cmd(["docker", "network", "ls", "--filter", "label=" + h.LABEL, "--format", "{{.Name}}"])
        if failure is not None:
            break

    unchanged = inventory() == before
    build_unchanged = source_tree() == tree and binaries == {"webSha256": file_sha(app), "providerSha256": file_sha(provider)}
    receipt = {
        "sourceCommit": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "src": tree, **binaries, "buildUnchanged": build_unchanged, "inventoryUnchanged": unchanged,
        "results": results, "scope": "ordinary exact two-table SQL2022 normal Web Apply; wrong owner and late namespace collision negative; real restored synthetic backup",
    }
    receipt_path = out / "receipt.json"
    receipt_path.write_text(json.dumps(receipt, indent=2) + "\n")
    print("Inventory unchanged:", unchanged, "receipt SHA256:", file_sha(receipt_path), flush=True)
    assert unchanged and build_unchanged and failure is None and len(results) == 2 and all(r["state"] == "passed" for r in results)


if __name__ == "__main__":
    main()
