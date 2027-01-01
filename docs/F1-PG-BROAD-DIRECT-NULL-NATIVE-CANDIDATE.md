# F1-03 — broad PostgreSQL direct nullability native candidate

Separate closed extension of the initial direct nullability recorte. The
original frozen candidate is not altered. No shared Web/DdlApply wiring,
fill, DEFAULT changes or new admission. The broad native gate remains false.

Reuses the existing broad native type declaration and pinned one-argument
PostgreSQL binary-send identity. Scope includes UUID, BYTEA, NUMERIC
(signed/negative declared scale or unbounded), DATE, TIME, TIMESTAMP with
and without time zone, finite VARCHAR and the other previously validated
type vocabulary. Both direct directions require exact same native type,
typmod, send identity, collation and unchanged logical metadata except selected
attnotnull. Direct tightening admits only a complete observed zero-NULL
destination. Unsupported dependencies, constraints, identity, defaults,
missing values, unknown ACLs or generated/inherited/partitioned attributes
remain outside this recorte.

Every affected table row, including siblings, duplicate/NULL cells and
out-of-CLR native values, is observed as pinned binary-send bytes
(`pg_pinned_binary_send_v1`). No conversion to CLR decimal/date or lossy
text. The common witness explicitly binds the native storage projection,
column shape and semantics. It is not a substitute for a legitimate locked
native acquisition. Complete affected/unselected raw metadata and explicit
ACL inventory is retained, including exact native TOAST heap/index
physical identity and known ownership/dependency edges. Only selected
attnotnull and independently parsed attribute version are permitted to
change. Distinct read/owner identities, actual owner rights, restored
backup logical shape/rows, reviewed SQL/backup/maintenance and consumed
review required. Lock first, re-observe before/after, transactional rollback
trial and confirmed commit followed by independent native readback.

## Native fixture plan and ready wrapper

Run only on isolated named disposable source/target/restore clusters with
pinned PostgreSQL 17.12, locked Release build, and exclusive test slot.
Each selected case has three columns (selected native type + integer and
boolean siblings), distinct source data, explicit table and column SELECT
grants, complete destination row witness, independent restore and native
nullability negatives. No external endpoints.

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_BROAD_DIRECT_NULL_NATIVE_ONLY=1 \
python3 -B tests/security/pg_broad_direct_null_typed_native.py \
 --candidate /absolute/frozen/checkout --src FULL_SRC_TREE_SHA \
 --case bg_broad_null_uuid_set --case bg_broad_null_uuid_drop
```

Fixed variations: `uuid`, `bytea`, `numeric` (8,-2),
`numeric_unbounded`, `date`, `time` (6), `stamp` (6), `tz` (3),
`varchar` (12), each with suffix `_set` or `_drop`.
Include bytea empty/zero/non-UTF8/large TOAST data, numeric NaN/infinity and
negative scale, temporal infinity/BC/24:00/fractional precision/zone,
UUID boundaries, Unicode and trailing spaces. The closed driver must report
ten PASS lines per case: native shape/all tuples, actual ACL, independent
restore, incompatible NULL/PK/identity negatives, consumed missing backup
consent, reader denied, rollback, commit, replay rejection, fresh compare.
The independent wrapper also queries actual binary-send values as hex,
native catalogue/ACL/file/TOAST identity and verifies native NULL insertion
semantics in a separate rolled-back transaction. Failed/inconclusive
cases cannot be counted as qualified.

Focused offline selector: `--broad-direct-null-offline`. No native engine
execution or normal Web admission has yet been demonstrated by this patch.
