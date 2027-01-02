# F1-03 — closed PostgreSQL direct nullability native candidate

The independently prepared native reader/executor remains separate from
existing Web Apply. `NativeDirectNullabilityGatePassed` is false. No fill,
DEFAULT replacement, generic SQL fallback, or permission change exists.

The native scope covers ordinary independent multi-column heaps with int4,
int8, boolean or text, native type/typmod and default collation identity.
Text includes the internal TOAST relation/index observation and expected
owned dependency, but remains unqualified until its own actual fixture
passes; no native proof is inferred from the integer cases. The reader
rejects PK/identity, missing/default/generated columns, external/inherited/
partitioned dependencies, RLS, rules, triggers and unknown native state.
First writer scope is an ordinary direct owner (separate from both reader
sessions); the existing pure descriptor also models inherited owner usage,
which needs independent native proof before extension. Actual table and
column ACL arrays and database/schema/role membership/default ACL metadata
are observed, not replaced by assumed privileges. No privilege is granted.

The source/target logical metadata agree except the selected nullability.
Native raw ledger retains every other column, raw ACL, graph, file and
unselected object. Only selected attnotnull and its independently parsed
pg_attver-only attribute options are normalized. An independently acquired
complete shared typed witness covers every value of every affected table
column and selected NULL count. Tightening requires zero actual NULLs;
relax leaves existing values unchanged. Source and independent restored
target are re-observed unchanged. Each reviewed operation binds its exact
typed SQL, physical endpoints, owner, affected row witness and backup
baseline. Lock first, fresh independent read after lock, revalidate before
and after direct ALTER, rollback or commit and independent readback. Missing
review/backup/maintenance consumes; no replay or uncertain retry.

## Native fixtures (not executed by this change)

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_DIRECT_NULL_NATIVE_ONLY=1 \
python3 -B tests/security/pg_direct_null_typed_native.py \
  --candidate /absolute/frozen/checkout --src FULL_SRC_TREE_SHA \
  --case bg_col_null_i4 --case bg_col_null_i8 --case bg_col_null_bool
```

Text/TOAST has its own fixture `--case bg_col_null_text` to execute
independently. Each case fresh labeled source/target/restore clusters;
target old rows differ from source. Explicit read-only table and column
SELECT grants to metadata reader remain intact. Four variant types: int4
tighten, int8 relax, bool tighten, text relax (including multibyte/trailing
space/TOAST-sized value). Sibling columns contain duplicate/NULL values.
Native negatives include incompatible NULL tightening, PK relaxation,
identity relaxation. The native driver requires ten PASS lines: typed
shape/rows, actual ACL, restore, negatives, consumed missing consent,
reader denied, rollback, commit, replay rejection, fresh compare. The
wrapper checks native raw affected and unrelated rows/ACLs and physical
identities, then separately verifies native NULL insertion behavior with
rollback. Source and actual restored baseline unchanged.

Only Release build, focused pure tests, selector denial and Python offline
syntax/import were performed during preparation. Real database execution and
normal Web admission remain pending.
