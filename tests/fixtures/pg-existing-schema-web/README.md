# PostgreSQL existing schema: normal Web Apply qualification fixture

Test-only selector prepared against integration `4c85680fc6a3db80e4720aabdd54dc55cb6b41f7`; the existing-schema provider is a separate candidate and is not included in that base. Run only on an exact subsequently integrated, independently qualified candidate with its unchanged Release Web build. The fixture never changes a gate, product, permissions on an existing endpoint, or calls native product methods as a shortcut. It inherits the ordinary dedicated Web route and actual restored backup from `schema_variable_normal_apply.py`.

Cases: existing empty namespace with two and three new int4 heaps, and existing namespace plus complete equivalent populated parent with a new related child referencing respectively the parent's PK and UNIQUE. A fresh labelled source, destination and independently restored destination backup are created for every case and every collision. The fixture creates its own lab principals using the inherited disposable setup; it does not use or alter pre-existing accounts. The source and target parent have different rows so data copying is observable.

For each positive case it captures the native source, target and restored catalogs/rows, requires the real Web capability for preview, execution review and Apply **before** dispatching any Apply, and validates the actual preview node/dependency/order coverage and review hashes. It tests missing consent, an insufficient authenticated reader as writer, consumed-review replay, then an ordinary owner commit. The oracle checks new tables are empty, recompare is equal, untouched schema/parent/constraints/backing-index OIDs, definitions, ACL and parent rows remain, and unselected raw catalog/security/sentinel, source and backup stay unchanged. `relhastriggers` is omitted only in the parent raw projection because new FK RI triggers legitimately change it; full graph and ordinary source/target logical catalog are compared separately. In a separate fresh lab for each case, a name collision is created after execution review; stale rejection and replay are checked along with the exact post-collision baseline, source and backup.

The fixture checks the SQL *received from the real review* and its digest/coverage; it does not invent an expected SQL string. Unknown outcomes, missing fields, unexpected codes, incomplete cleanup, changed candidate source or binaries are failures, not passes. Native rollback after induced failures is not separately exercised here. PostgreSQL engine/normal Web behavior, including the exact terminal codes, is unverified until the coordinator runs the fixture. The offline unit tests use mocks only.

Offline checks:

```sh
python3 -m py_compile tests/security/pg_existing_schema_normal_apply.py tests/security/test_pg_existing_schema_normal_apply.py
(cd tests/security && python3 -m unittest -v test_pg_existing_schema_normal_apply)
```

Only after the coordinator qualifies the provider, gates, local pinned image and resources, and builds the exact candidate normally, run:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_EXISTING_SCHEMA_NORMAL_APPLY_ONLY=1 DB_SECURITY_DOTNET=/m_data/db-compare-work/tools/dotnet10/dotnet python3 tests/security/pg_existing_schema_normal_apply.py --candidate /path/to/qualified/candidate --src 40_HEX_GIT_SRC_TREE
```

`--schema` may be repeated to restrict cases. The script requires exactly its selector, verifies source tree and Web binary hashes, at least 120 GiB free on the candidate filesystem, 35 GiB on root, 12 GiB available memory, no running Docker workloads and the harness's pinned PostgreSQL image. It records a receipt and inventory comparison under the candidate's parent. Four positive cases plus four separate late-collision labs run by default; there is no claimed native/Web pass count before execution. With gates false the capability check aborts before any Apply request, produces no passing receipt, and cleans up its own labels. It does not activate or ask to activate gates.
