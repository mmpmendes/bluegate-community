"""Typed transaction *test driver* in the existing labelled disposable lab.

This never uses the product apply endpoint or changes its disabled capability.
The ordinary synthetic writer is provisioned by this fixture, not the product.
"""
import secrets
import urllib.parse
from sql_existing_default import SETUP, TABLE_STATE, DEFAULT_STATE, ROWS, OTHER_CATALOG

EXPECTED_DRIVER = (
    "distinct physical endpoints and matching fresh fixture markers",
    "reader cannot be reused as writer",
    "source cannot be destination writer",
    "exact typed review and nonselectable product row",
    "serializable writer lock contention and after-lock observations before DROP",
    "rollback after DROP preserves native identities, rows and catalog",
    "typed ADD after locked revalidation and in-transaction postconditions",
    "rollback after ADD preserves native identities, rows and catalog",
    "typed commit after locked revalidation and in-transaction postconditions",
    "independent post-commit observation preserves source, rows and unselected catalog",
    "old review rejected after reacquiring lock with no further mutation",
)


def run(*, api_url, api_type, src, dst, source_connection, target_connection, dbcmd, check, driver):
    def sql(node, statement, query=False):
        return dbcmd("SqlServer", node, statement, query=query)

    def snapshot(node):
        return (sql(node, TABLE_STATE, True), sql(node, DEFAULT_STATE, True), sql(node, ROWS, True),
                sql(node, OTHER_CATALOG, True), sql(node, "SET NOCOUNT ON; SELECT n FROM dbo.bg_df_sentinel;", True))

    nonce = secrets.token_hex(24)
    for node, literal, side in ((src, 2, "source"), (dst, 1, "target")):
        sql(node, SETUP.format(literal=literal))
        # Hex nonce and fixed suffix, generated only after run.py creates its
        # own labelled container; a standalone invocation cannot target an
        # arbitrary existing database accidentally.
        sql(node, "CREATE TABLE dbo.bg_df_typed_lab(marker varchar(64) NOT NULL); "
                  f"INSERT dbo.bg_df_typed_lab(marker) VALUES ('{nonce}:{side}');")
    # Native writer preprovisioning is confined to this own synthetic database;
    # no per-object ACL on the reviewed table, no role switch or grant in product.
    sql(dst, "GRANT ALTER TO dbcmp_writer;")
    source_before, target_before = snapshot(src), snapshot(dst)
    check(target_before[1].split("|")[2:4] == ["DF_bg_df_gate", "((1))"] and
          source_before[1].split("|")[2:4] == ["DF_bg_df_gate", "((2))"] and
          source_before[2] == target_before[2] == "2|1|1" and target_before[4] == source_before[4] == "77",
          "typed DEFAULT native initial fixture association and rows")
    api = api_type(api_url)
    api.connect("SqlServer", source_connection, target_connection)
    api.compare("ddl")

    def row():
        status, page = api.req("ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search=" + urllib.parse.quote("DF_bg_df_gate"))
        if status != 200: raise AssertionError("DDL page unavailable")
        found = [x["row"] for x in page["rows"] if x["row"]["key"]["name"] == "DF_bg_df_gate"]
        if len(found) != 1: raise AssertionError("fixture constraint not unique")
        return found[0]

    current = row()
    check(current["state"] == "Different" and not current["selectable"] and current["differenceId"],
          "typed DEFAULT product remains nonselectable before test driver")
    status, _ = api.req("preview", {"mode": "ddl", "selected": [current["differenceId"]],
                                     "includeDependencies": False, "allowDestructive": False})
    check(status == 202, "typed DEFAULT blocked product preview request accepted for validation")
    outcome = api.wait()
    check(outcome["state"] == "blocked" and "unsupported_difference" in outcome["message"] and not outcome["hasPreview"],
          "typed DEFAULT product preview remains blocked")
    check(snapshot(src) == source_before and snapshot(dst) == target_before, "blocked product request mutates neither synthetic database")

    output = driver(nonce)
    lines = tuple(line.removeprefix("PASS typed-default ") for line in output.splitlines())
    check(lines == EXPECTED_DRIVER, "typed DEFAULT test driver produced exact ordered evidence")
    for label in EXPECTED_DRIVER:
        check(True, "typed test: " + label)

    after = snapshot(dst)
    old, new = target_before[1].split("|"), after[1].split("|")
    check(len(old) == len(new) == 7 and old[0] != new[0] and new[2:4] == ["DF_bg_df_gate", "((2))"] and
          old[4:] == new[4:] and after[0] == target_before[0], "typed DEFAULT independent administrative observation of new constraint and preserved table")
    check(after[2:] == target_before[2:] and snapshot(src) == source_before, "typed DEFAULT independent source, rows and unselected catalog proof")
    inserted = sql(dst, "SET NOCOUNT ON; BEGIN TRANSACTION; INSERT dbo.bg_df_gate DEFAULT VALUES; "
                   "SELECT COUNT(*) FROM dbo.bg_df_gate WHERE n=2; ROLLBACK TRANSACTION;", True)
    check(inserted == "1" and snapshot(dst) == after, "typed DEFAULT future INSERT uses new value, insertion rolled back")
    api.compare("ddl")
    equal = row()
    check(equal["state"] == "Equal" and not equal["selectable"] and not equal.get("differenceId"),
          "typed DEFAULT after commit independently recomputed equal by read-only product comparison")
    api.close()
