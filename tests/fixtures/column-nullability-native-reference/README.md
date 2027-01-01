# F1-03 — direct native nullability family reference

Test-only, representative native semantics, **not** qualification of the Bluegate typed executor or normal Web application. No data fill, default inference, table rebuild, mutation gate change or production access.

Seven SQL Server 2022 cases (GUID, BIT, Unicode, binary, NUMERIC(38,6), DATETIMEOFFSET(7), empty INT heap), six PostgreSQL 17 cases (UUID, TEXT, BYTEA, NUMERIC(4,-2), TIMESTAMPTZ(6), empty INTEGER heap). Both directions on each case, same exact native type and parameters. Existing populated rows include duplicate complete tuples and boundary literals. Source rows deliberately differ from target rows. The empty case has no rows inserted before its first ALTER.

Each fresh labelled disposable database has a legitimate ordinary writer and SELECT-only reader, explicit selected table/column ACLs, unrelated indexed witness table and distinct restored target. The fixture validates reader rejection, a late NULL causing the entire native transaction to roll back, successful direct native ALTER/rollback, NOT NULL commit and rejection of NULL, reverse ALTER/rollback and nullable commit, and a standalone rolled-back NULL probe. Full bounded tuple witness uses explicit NULL marker and exact same-native-type bytes, preserving duplicates and association. Physical identifiers, allocation/TOAST observations and explicit ACL are recorded separately; unchanged identifiers do **not** prove no physical rewrite. A failure remains a failure, not support evidence.

Offline:
```sh
PYTHONDONTWRITEBYTECODE=1 python3 -B -m unittest discover -s tests/security -p test_column_nullability_native_reference.py
python3 -B tests/security/column_nullability_native_reference.py --engine SqlServer --manifest
python3 -B tests/security/column_nullability_native_reference.py --engine PostgreSql --manifest
```

Only after exclusive disposable Docker slot and resource check; no other running containers:
```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_COLUMN_NULLABILITY_NATIVE_ONLY=1 \
 DB_SECURITY_DOTNET=/m_data/db-compare-work/tools/dotnet10/dotnet \
 PYTHONDONTWRITEBYTECODE=1 python3 -B -u tests/security/column_nullability_native_reference.py \
 --engine SqlServer --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```
Use PostgreSql and selector BLUEGATE_PG_COLUMN_NULLABILITY_NATIVE_ONLY for PG. Optional fixed --case may be repeated to run remaining probes without repeating passed cases. Receipts record actual commit/source tree, selected cases, checks, fixture hash and exact initial Docker inventory restored; no connection secrets. Unexecuted cases remain unqualified.
