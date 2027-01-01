# F1-03 SQL Server broad existing DEFAULT NULL fill (closed)

**Offline/native boundary draft, not executed on a native engine.**
Separate from the existing signed-int/bigint fill and from direct
NULL/NOT NULL, ADD DEFAULT and reconstruction. New opt-in
`AnalyzeForTypedFill` / `BindForTypedFill` retains existing direct and
signed-int call paths. No gate, writer grants, Web application or arbitrary
expression evaluation. A recognized same named ordinary non-NULL literal
DEFAULT must be present and unchanged on **both** actual source and target;
no default => no fill, changed default => separate review, zero historical
NULL rows => direct tightening instead, expression/NULL DEFAULT => excluded.

Offline:

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --typed-null-fill-offline
```

## Native reference plan

Use labelled disposable SQL Server 2022 source / target / actual
independently restored target backup, distinct physical identities and
markers, ordinary nonadmin reader/writer. Where explicit ACL is present,
independent true owner reference with complete native visible assignment
inventory; no privilege changes during application. Only native effective
ALTER/SELECT/UPDATE permissions already established before review.
Keep the signed-int driver frozen; broad new driver consumes only
`SqlServerTypedNullFill` closed review/transaction boundary.

Suggested selected payload families and named DEFAULT declarations:

| Native type | Existing named DEFAULT | Explicit historical non-NULL controls |
|---|---|---|
| bit | 1 | 0 |
| uniqueidentifier | 'ffffffff-ffff-ffff-ffff-ffffffffffff' | all-zero GUID |
| nvarchar(8) COLLATE Latin1_General_100_CI_AS_SC | N'Å漢𝄞 ' | N'other', N'' |
| varbinary(8) | 0x00AF | 0xFF00, 0x |
| decimal(38,4) | -9999999999999999999999999999999999.9999 | 1.2500 |
| date | '20240229' | '20000101' |
| time(7) | '23:59:59.9999999' | '00:00:00.0000000' |
| datetime2(3) | '2024-02-29T12:30:41.123' | '2000-01-02T00:00:00.000' |
| datetimeoffset(6) | '2024-02-29T12:30:41.123456+05:30' | '2024-02-29T07:00:41.123456+00:00' (same instant, different original offset) |
| tinyint / smallint | 255 / -32768 | 0 / 13 |

Create ordinary existing multi-column table with a bigint seed/unselected
data and payload nullable on target, equivalent payload NOT NULL source
and exact same DEFAULT association on both sides. Populate target with
duplicate NULL-containing tuples, explicit nonnull payload values and
distinguishable unrelated values; populate source with different data
to prove no source copy. Include unrelated table and live identity
allocator. Independently record all native columns/default object IDs,
parent table/ordinal, default create/modify timestamps, exact raw native
expression, collation and native codepage. Do not normalize observed
native definitions or infer native expression semantics from preview.
For the first nonnational text scope retain ASCII literals under actual
codepage 1252/65001; future codepage-specific value roundtrip qualification
extends this. Unicode uses native UTF-16LE, including trailing and
supplementary units. Fixed widths require exact native bytes; no implicit
padding inferred.

- Bind exact report and native source/target identity/ACL/physical scope,
  named DEFAULT association, source/target counters, complete ordered
  typed native tuple witness (10,000 rows / 8 MiB framed payload), exact
  historical NULL count and typed literal digest. Explicit confirmation
  binds digest and affected count; reviewed/backup/maintenance/historical
  effect flags all required. Wrong or missing confirmation refuses before
  dispatch; accepted review one-use consumed before mutation.
- Under actual SERIALIZABLE writer lock re-observe before native
  `UPDATE <table> SET <selected> = DEFAULT WHERE <selected> IS NULL;`.
  Require affected row count exactly equals reviewed NULL count, and
  full post-UPDATE tuple multiset equals expected replacement of *only*
  those selected NULL cells. All historical nonnull selected payloads
  and all unselected values exact, not merely equal individual column
  sets; raw bytes, 38-digit exact numeric semantics and original temporal
  offset preserved. Recheck association, source, security and counters.
  Only then run exact `ALTER COLUMN ... NOT NULL`; reobserve all target
  and native physical/ACL/row postconditions, preserve association ID.
- Run both commands in one transaction, force rollback after UPDATE or
  after completed ALTER in separate trials, verify complete exact old rows,
  ACL, counters and original DEFAULT identity, source and restored backup.
  Then fresh separate review and commit; independent actual reader/owner
  reread must prove the selected final definition/values, unrelated
  objects, data/ACL and counters unchanged. Fresh normal Web admission and
  regression are separate future tasks.
- Negative controls: missing/changed/NULL/unsupported expression DEFAULT,
  no actual NULL rows, stale expected count or confirmation, insufficient
  native writer permissions, changed native constraint/table identity,
  hidden dependency/trigger, codepage/shape mismatch, role/ACL change,
  oversized tuple witness, same count with changed duplicate multiplicity
  or nonnull historical payload, selected PK/identity/index/check dependency,
  rollback after native failure. Do not choose another DEFAULT/fill value,
  drop/recreate, or grant permissions to make a failed probe pass.

Unchanged supported integer scope remains the previous signed-int driver;
this extension is still closed and no new native family has been qualified.

## Prepared closed native driver and independent wrapper

The separate executable test entry point is now prepared:
`--typed-existing-default-fill-lab`. Build the exact frozen Release
candidate, then execute only on the authorized dedicated disposable slot:

```sh
BLUEGATE_SQL_TYPED_NULL_FILL_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1 \
python3 -u tests/security/sql_broad_existing_default_fill_native.py \
  --candidate /path/to/frozen/checkout --src "$(git -C /path/to/frozen/checkout rev-parse HEAD:src)" \
  --case bg_tf_bit --case bg_tf_guid --case bg_tf_nv
```

Omit filters for the fixed eleven positive literal families and four
negative cases `bg_tf_missing`, `bg_tf_expr`, `bg_tf_changed`,
`bg_tf_no_null`. Positives include `bg_tf_bin`, `bg_tf_dec`,
`bg_tf_time`, `bg_tf_date`, `bg_tf_dt`, `bg_tf_dto`,
`bg_tf_tiny`, `bg_tf_small`. Unicode case uses explicit ordinary ACL
assignments and independent actual owner. The wrapper provisions a
legitimate ordinary writer from inception, restores an actual independent
target backup, captures full same-type native tuple bytes, computes exact
historical NULL count from that complete tuple inventory (not a separate
optimizer-statistic predicate), independently computes typed expected
historical tuples and verifies named DEFAULT/CHECK, column type/codepage,
original native allocation/identity/security/roles, unrelated live
identity allocator, source and backup. Future omitted default and
required NULL rejection are probed in separate rollback transactions.

Each positive direct driver case expects 7 PASS lines (native review,
exact independent historical consent, full UPDATE+ALTER rollback and
fresh review/commit, independently re-observed state and fresh comparison);
negative scopes require 3 PASS lines and no dispatch. These counts are
expected, not actual results. The actual broad native queue and normal
Web qualification remain to be executed.
