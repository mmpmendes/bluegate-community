# F1-03 — closed native PostgreSQL NULL fill then NOT NULL

This is a separate first int4 effect/qualification route. It neither enables
normal Web Apply nor modifies the existing direct NULL/NOT NULL, ADD DEFAULT,
SET DEFAULT or legacy fill routes. The new gate remains false.

One ordinary independent multi-column heap, selected existing nullable int4
column with a matching native literal DEFAULT on source and target. The
native observer binds actual attrdef OID, exact signed/zero CONST AST and
deparsed expression, raw attribute generation, historical missing array,
complete dependency scope, other raw catalogue, role membership and exact
database/schema/table/all-column ACL inventory. No invented DEFAULT or
replacement value is admitted. The historical missing value may be different
from current default; preserve it and actual current attrdef association.

The pure effect uses a complete shared typed tuple witness (no source row
import). It computes the precise destination NULL count and every expected
tuple, replacing only NULL cells in the selected column by the observed
current default. All non-NULL cells, other values, NULLs in sibling columns
and duplicates survive. Zero NULLs are a separate direct tightening case,
not a fill. Missing default or mismatched source/target default is rejected.

The closed writer requires separate read/owner identities, actual owner
rights, complete ACLs and explicit column UPDATE right, independent restored
target logical baseline, complete original rows, reviewed SQL/effect hash,
existing-row confirmation, backup and maintenance. Locks before native
writer snapshot, revalidates independent source/target/restore, and generates
only two typed commands: UPDATE ONLY selected table SET selected column =
DEFAULT WHERE selected column IS NULL, then ALTER TABLE ONLY selected
column SET NOT NULL. Both in one transaction; actual updated count must
match reviewed count. Before commit and again after committed readback verify
exact typed expected rows, unchanged existing DEFAULT and historical missing
state, unselected native metadata, physical heap and ACL, source and restore.
Rollback checks exact original raw/native metadata and rows. No replay or
retry on uncertain commit.

## Disposable fixture, pending native execution

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_NATIVE_NULL_FILL_ONLY=1 \
python3 -B tests/security/pg_native_null_fill_typed.py \
  --candidate /absolute/frozen/checkout --src FULL_SRC_TREE_SHA \
  --case bg_col_fill_zero --case bg_col_fill_signed
```

Both cases use two existing int4 prefix columns and a selected third nullable
column formerly added as DEFAULT 8, then changed to current DEFAULT zero or
-7. Existing native missing history 8 persists; five target rows include two
NULLs, duplicate old values and sibling NULLs. Source rows differ, explicit
read-only table/column grants persist. Restore may materialize missing values
but is compared logically and its own original raw history retained. Negative
tables test absent DEFAULT, zero NULL count, and mismatched defaults. Driver
expects eleven PASS lines per case including exact NULL effect, actual ACL,
independent restore, negatives, historical effect consent, separate backup
consent, reader denial, rollback, commit, replay and fresh normal compare.
Independent wrapper checks all native rows, actual precise historical effect,
default OID/tree/missing history, ACL and unselected metadata. Future omission
and explicit NULL rejection are tested natively only after the product result
with rollback. No Web admission by these tests.

Focused offline selector: `--native-null-fill-effect-offline` (signed/zero,
int4 extremes, duplicates, history, unrelated values and exact consent).
Build/syntax only; actual engine validation remains pending.
