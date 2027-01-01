# PostgreSQL native clustering — normal product acceptance fixture

Work in progress: the native-only 67-check fixture documents actual PostgreSQL
semantics, while this test-only scaffold targets the normal Web entry point.
The existing dedicated preview paths are `/api/ddl/postgresql-cluster/preview-key`
(logical creation only) and `/api/ddl/postgresql-cluster/preview` (preference or
one-time rewrite). Do not invoke the generic Apply path or substitute native
SQL for product application. The eventual dedicated, qualified wire adapter
must supply the exact server-issued revision, digest and confirmations and
verify the specific terminal/replay error codes. No Apply adapter is currently
included in this scaffold and **normal product results have not been measured**.

Only the final exact admitted wire adapter may invoke
`pg_cluster_normal_runner.run_normal()`, with selector
`BLUEGATE_PG_CLUSTER_NORMAL_APPLY_ONLY=1` and the explicit local lab terms flag.
The runner rejects closed/missing capability before creating any disposable
container; the admitted product source/build must be clean and exact. A
separate backup cluster with the same local-lab database name is restored
from the real target dump before each operation and independently verified.

Four synthetic cases are prepared: missing and existing one-column ordinary
PRIMARY KEY and UNIQUE keys. The source key is marked; the selected target
key is absent or unmarked. Data differ between origin and destination. The
workflow independently observes the whole fixture catalog, selected physical
identities and row multisets, unrelated public fixtures, actual ordinary reader
and writer roles, and restored backup. Wrong-owner and missing-consent
requests cannot dispatch writes; late target rows reject a stale review.
Every dispatched terminal rejection or confirmed commit must consume its
revision. After logical key creation the target still has no clustering mark;
mark-only changes only the preference; a separate rewrite changes the selected
file/tuple locations but nothing else. A future low-key insert is checked and
rolled back to prove no maintained physical equivalence is implied.

A real in-transaction rollback after dispatch must be qualified separately
through the internal writer qualification path if no deterministic legitimate
normal-Apply rollback can be induced without unsafe test hooks. The normal Web
fixture will not present a pre-dispatch rejection as a verified transaction
rollback.

Offline oracle checks (no Docker; runnable now):

```sh
python3 -B -m unittest discover -s tests/security -p test_pg_cluster_normal_fixture.py -v
```

Scope is the same narrow ordinary native case only. Broader supported schema,
ACL/dependency profiles, concurrent DDL and unknown commit outcomes are not
inferred from successful ordinary results.
