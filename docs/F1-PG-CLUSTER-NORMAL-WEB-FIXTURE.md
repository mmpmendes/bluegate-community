# PostgreSQL native clustering — normal product acceptance fixture

The native-only 67-check fixture establishes PostgreSQL semantics; the normal Web adapters below passed 106/106 existing-key and 140/140 missing-key checks on their respective frozen development candidates. See [native scope and evidence](POSTGRESQL-CLUSTER-PREFERENCE.md). These results are not a claim of maintained physical equivalence. The runner requires the dedicated admissions before starting any disposable container, a clean exact Release build, distinct target backup restored before each operation and the corresponding independent typed revision. It never uses generic Apply or native SQL as a substitute for product application.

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

## Existing-key physical Web adapter

The exact physical execution contract has a test-only adapter. Run only on a
candidate with independent physical Apply admission and its matching Release
build:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_CLUSTER_NORMAL_PHYSICAL_APPLY_ONLY=1 \
  DB_SECURITY_DOTNET=/path/to/dotnet \
  python3 -B -u tests/security/pg_cluster_normal_physical_apply.py
```

This selector runs only the existing-key PK and UNIQUE cases. It checks the
separate `/review-execution` and `/apply` routes, validates required flags,
refuses closed admission before starting a lab, and confirms exact wrong-writer,
stale-review, commit and consumed-revision outcomes. Missing-key execution
uses its separate selector; no result from this selector certifies logical key creation.
Offline tests: `python3 -B -m unittest discover -s tests/security -p 'test_pg_cluster_normal*.py' -v`.

## Missing-key logical followed by physical Web adapter

For a candidate independently admitted for both logical-key creation and the
physical native operations, run the two missing-key cases only:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_CLUSTER_NORMAL_LOGICAL_APPLY_ONLY=1 \
  DB_SECURITY_DOTNET=/path/to/dotnet \
  python3 -B -u tests/security/pg_cluster_normal_logical_apply.py
```

This tests the dedicated `/review-key-execution` and `/apply-key` routes,
rejects missing PK replica-identity acknowledgement and attempts to reuse a
logical revision in the physical route, requires the precise stale/wrong-writer
and commit/replay reports, then verifies separate fresh calls for preference
and rewrite using the existing physical adapter. For UNIQUE, acknowledgement
is false and the independent oracle must confirm that the operation has not
created a PRIMARY KEY or changed the replica identity. The three operations
all require a distinct restored backup snapshot and fresh review. The selector
has no fallback to generic DDL application. Actual results are not inferred
from the offline adapter tests.
