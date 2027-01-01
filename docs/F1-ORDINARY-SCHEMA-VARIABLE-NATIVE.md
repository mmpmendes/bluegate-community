# Native reference — variable ordinary schema composition

This fixture is native reference evidence, **not** Bluegate writer or normal Web Apply qualification. It starts only random labelled containers from the repository's pinned PostgreSQL 17.12/SQL Server 2022 images; no external endpoint or input credentials. The independent source, destination and actually restored target copy are observed directly.

Five shapes per engine: 1, 2 and 3 independent ordinary `int` heaps (nullable and NOT NULL), and chains of 2 and 4 tables with explicit named PK, UNIQUE, index and NO ACTION FK. DDL intentionally creates tables in reverse order, then keys, then dependent FKs. The writer is an ordinary directly authenticated non-admin owner, legitimately granted schema/table creation in initial disposable provisioning (SQL Server non-dbo owner). A distinct reader lacks creation permission. No privilege change occurs after observation.

For each graph: insufficient-reader rejection, explicit rollback, actual late invalid FK rollback, committed native graph equality, new target tables empty, raw catalogue/ACL/roles/data unchanged outside selected schema, namespace collision refusal, exact independent source and restored backup snapshots unchanged. The restored backup is a third independent PostgreSQL cluster or a distinct SQL Server database actually restored from a checked backup. The before/after Docker inventories must be identical. Physical IDs are compared on the same database only; normalized logical catalogue across source/destination is independent of those IDs.

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SCHEMA_VARIABLE_NATIVE_ONLY=1 \
  python3 -B -u tests/security/schema_composition_variable_native.py --engine PostgreSql
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SCHEMA_VARIABLE_NATIVE_ONLY=1 \
  python3 -B -u tests/security/schema_composition_variable_native.py --engine SqlServer
```

Native results on main product tree `9ebf2fd645f0c86b1ffb0a2bce9dda84038ade0e`: **54/54 PostgreSQL and 53/53 SQL Server (107/107)**; source tree untouched. Exact native fixture/log SHA256:

| Engine | Fixture | Log |
|---|---|---|
| PostgreSQL | `d4617742c811e73afbb68f218af5ac1727e50580093b4e2457b2ddaad4e10965` | `082a809a7edb740655129694ebe3b1f81158c1700a60b9ce9e584aaa5dabbe60` |
| SQL Server | `c7baea31a29bccf7bfcdf818d4cc7dbe708146369edb31e933b9c92d6c002ca3` | `765b928cd7abe3ed9e1a88572ccf33b24514ff68814603c9df77d075c60cf96c` |

The SQL-only fixture correction treats the concatenation of two empty catalogue query responses as absence. The PostgreSQL result precedes this correction; its product source and semantics were unchanged.

The separate `sql_schema_variable_writer_native.py` fixture can qualify an explicitly supplied, clean, exact built provider and test-driver candidate. It requires a dedicated selector, two authentic independent readers/writer in synthetic databases, independent graph and rollback/commit results, exact restored target, and matching provider/build/source and Docker inventory. Do not infer normal Web Apply or broaden existing product guards from native reference results.

### Independent SQL Server restored endpoint for writer qualification

The historical native reference used a separate database on the target server. The
writer-existing-schema and normal Web Apply fixtures instead require a third
owned SQL Server cluster with its database named `dbcmp`: the application's
existing restricted local lab policy accepts that exact database name. The fixture
creates only synthetic logins on this fresh cluster, with SIDs copied from the
synthetic target before restoring its verified CHECKSUM backup. Transfer is via
an isolated temporary file, removed before review. The restore uses a distinct
loopback relay; the source, target and backup never share endpoints. Native
server identity, nonadmin reader authentication, logical sentinel catalogue and
rows are checked; restored raw snapshots and exact Docker inventories must remain
unchanged. No product endpoint-policy or permission change is required.
