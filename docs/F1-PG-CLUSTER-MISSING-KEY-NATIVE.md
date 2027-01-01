# PostgreSQL missing key clustering native reference

PostgreSQL 17.12 supports adding an ordinary logical PRIMARY KEY or UNIQUE
constraint and marking its owned index as the future clustering preference.
`ALTER TABLE ... CLUSTER ON` changes metadata alone; `CLUSTER ... USING` is
an independently approved one-time rewrite and does not maintain physical
row order as future rows are written. These are distinct capabilities, not a
maintained physical equivalent of SQL Server clustered rowstore.

The standalone native-only fixture, using the existing pinned disposable
PostgreSQL harness, is invoked from the repository root:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_CLUSTER_MISSING_KEY_NATIVE_ONLY=1 \
  python3 -B -u tests/security/pg_cluster_missing_key_native.py
```

It starts two new randomly labelled containers using the locally available
pinned image, creates ordinary distinct source and destination data, and
uses authenticated non-admin table owners directly. No existing databases,
containers or privileges are modified. Exact Docker inventory is checked on
cleanup. The fixture does not start the product Web app or pass any product
mutation gate.

Expected: 67 native assertions. Source constraints own already-marked B-tree
indexes; destination has ordinary, populated, non-null integer heaps with
no keys. Creation rolls back and then commits, preserving every preexisting
recorded catalog field, ACL and row location. Preference is a separate
metadata-only transaction; a one-time rewrite independently rolls back and
then commits, preserving physical identity except selected files and row
locations. Inserting a lower key after rewriting demonstrates that the marker
does not enforce physical order (the insert rolls back). Independent admin
snapshots verify source, unselected objects and destination data throughout.
The test uses one ordinary nondeferrable single-column NOT NULL integer case
for each key, not composite/nullable or arbitrary table eligibility. It does
not establish complete catalog visibility, concurrency safety, or normal
Bluegate Apply support; those require separate product-specific evidence.
