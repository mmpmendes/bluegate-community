# F1-03 — broad PostgreSQL NULL fill then NOT NULL

Independent closed extension of the signed/zero int4 fill candidate. Reuses
the broad native literal/attribute history contract and pinned binary send
type model. The existing int4 and direct/ADD/SET DEFAULT routes are untouched;
no normal Web Apply gate activated.

One ordinary independent multi-column heap with a selected existing nullable
column, whose desired source is NOT NULL and whose actual typed current
DEFAULT is identical on source and destination. Current DEFAULT is observed
as native attrdef OID, primitive native CONST AST, deparse and independently
measured binary-send bytes from a separately generated typed constant. Original
expression is never executed as arbitrary SQL. Native historical missing
array is decoded independently, may differ from current DEFAULT and must
remain byte-for-byte unchanged across the operation.

The shared complete binary-send tuple witness computes exact destination NULL
count and expected tuples replacing only selected NULLs by observed current
DEFAULT binary bytes; all non-NULLs, old historical values, sibling cells
and duplicates preserved. Zero NULLs are direct tightening, not fill.
No default or mismatched default blocks. Existing int4 route remains
separate; broad literal unsupported shapes cannot be inferred. The writer
generates precisely UPDATE ONLY selected table SET column = DEFAULT WHERE
column IS NULL and ALTER TABLE ONLY selected column SET NOT NULL, within one
transaction after explicit reviewed count/hash confirmation, backup and
maintenance. Actual update count must equal reviewed native NULL count.
Legitimate ordinary owner, distinct metadata readers, actual schema/SELECT/
UPDATE rights, native role/ACL inventory, independent restored target
logical before-image, source and target identity, complete dependencies,
physical heap/TOAST and raw catalogue ledger are part of native qualification.
Verified rollback and independent committed readback; no retry on ambiguous
transaction result.

## Native qualification fixtures — prepared, not executed

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_NULL_FILL_ONLY=1 \
python3 -B tests/security/pg_broad_null_fill_typed_native.py \
  --candidate /absolute/frozen/checkout --src FULL_SRC_TREE_SHA \
  --case bg_broad_fill_bool --case bg_broad_fill_uuid
```

Nine fixed representative cases: bool, uuid, text, bytes, numeric, date,
time, stamp and tz (prefix `bg_broad_fill_`). Each uses fresh owned disposable
source/target/restore PostgreSQL 17.12 clusters, three columns including
selected final ordinal originally added nullable with historical default,
then changed to a distinct current default. Five destination rows, two NULLs,
duplicate historical rows, nullable sibling cells. Distinct source rows and
read-only explicit table/column SELECT grants to metadata reader. Native
restore may materialize missing history: compare restored logical full
values independently, retain its own raw original observation. Negative
tables test no default, zero NULL count and mismatched current default.
Eleven driver PASS lines required: effect/count/history, actual ACL, restore,
negatives, explicit historical data confirmation, separate backup consent,
reader denied, rollback, commit, replay rejection, fresh normal comparison.

Independent oracle reads actual server binary send as hex for every tuple,
computes expected only-NULL replacement, validates pinned raw missing array
payload and attrdef association unchanged, exact unaffected data/ACL/file.
Future omitted literal/explicit NULL failure tested after product result in
separate rolled-back transaction. Unsupported actual literal AST, native
TOAST effects or any proof mismatch remain unqualified.

Focused offline selector `--broad-null-fill-effect-offline`; actual Docker/
engine use and normal Web admission are still pending.
