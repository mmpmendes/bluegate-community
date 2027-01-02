# F1-03 SQL Server — named integer DEFAULT (closed draft)

**Not executed against a database.** The new `SqlServerIntegerDefaultContract`
is a pure structural/catalog and bounded historical-row contract, not a
provider execution capability. Existing admitted paths and their gates have
not changed. Its synthetic selector is:

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --integer-default-contract-offline
```

## Native reference plan

Use the pinned SQL Server 2022 disposable laboratory, a distinct source and
target with independent endpoint identities, a separately restored target
backup, unique markers and a normal non-admin reader/writer. Freeze the product
tree and test assembly digests. Use only freshly created labelled disposable
containers; no production data, elevated product writer, weakened guard,
unbound execution hook, or mutation of a public gate.

Allocate an independent ordinary dbo-owned heap per case. Use explicitly named
constraints, native built-in int or bigint columns and no index, trigger,
computed column, incomplete catalogue, foreign key, external dependency,
explicit ACL/owner change or identity allocation. Appending a column starts
from one ordinary bigint NOT NULL seed column; adding an existing-column default
starts from one equivalent existing int/bigint column with no default on
target. Include duplicate values to disprove a mere set/count check.

| Case family | Source literal examples | Target before | Expected old-row values |
|---|---|---|---|
| Existing nullable int | 0, -7, -2147483648, 2147483647 | NULL, 9, 9, -1 | exactly the same, including NULL |
| Existing required bigint | 0, -2147483649, -9223372036854775808, 9223372036854775807 | 9, 9, -1 | exactly the same |
| Append nullable int / bigint | 0, -7, per-type minimum/maximum | seeds 9, 9, -1 | NULL in the new column on all old rows |
| Append required int / bigint | 0, -7, per-type minimum/maximum | seeds 9, 9, -1 | exact literal in the new column on all old rows |
| Native comparator ONLY, append nullable WITH VALUES | 0, -7 | seeds 9, 9, -1 | exact literal in all old rows; **not** equivalent to nullable append without WITH VALUES |

Use separately provisioned declarations; do not construct a source
`defaultDefinition` by guessing parenthesization or replacing source bytes.
Inspect independent `sys.default_constraints`, `sys.columns`,
`sys.types`, `sys.objects`, schema and dependency records. Capture exact
native deparser text, column ordinal, nullability, native data type, constraint
identity/ownership (not system-named) and source/target table identities.
Bind source/target snapshots and exact selected column (append) or constraint
(existing column). Catalog-only matching never proves hidden dependencies,
physical permissions or native continuity.

Run for each signed/zero/boundary literal:

1. Record native independently observed expression and typed requested
   literal. Verify ScriptDom validates only a single signed integral literal
   AST (including integral trailing-dot deparser form for values larger than
   int.MaxValue); reject arithmetic, functions, casts, fractional/exponent
   forms, overflow, arbitrary SQL, and mismatched catalogue type/default.
   Render typed SQL, never concatenate arbitrary source definition. Record the
   actual raw definition after execution. If exact source/destination
   definitions do not match, roll back and leave that literal unqualified.
2. Use explicit `SERIALIZABLE`, exclusive maintenance window, actual target
   writer and same transaction lock, with stale-plan, trigger, physical
   identity and writer checks before the operation. Read a complete bounded
   multiset inside the target lock (max 10,000 rows) and prove duplicates
   retained. Native direct reference alone is not normal Bluegate qualification.
3. Roll back the actual generated ADD command; independently verify selected
   table, constraint absence, old row multiset, source, unrelated target objects
   and restored backup. Repeat with forced late failure after the ADD; then
   apply and commit only after exact native readback and fresh review.
4. Confirm no extra catalogue objects or writes: expected selected table,
   appended/existing column and named constraint only; exact unrelated
   catalogue, rows and ACL/owner retained. A historical required append has
   explicit data-effect confirmation even for zero/empty initial rows; do not
   infer row backfill from DEFAULT metadata. No `WITH VALUES` is emitted.
5. Independently check future inserts using omitted value and explicit DEFAULT;
   both use the exact literal. Explicit typed 3 remains 3. Explicit NULL is
   accepted only on nullable columns, and produces SQL Server error 515 on
   required columns. Keep these future-row probes in *separate* rolled-back
   native transactions; verify original historical rows unchanged after each.
   Test smallint/tinyint, decimal, text, function forms only as excluded
   controls for this initial int/bigint draft, not as qualified ranges.
6. Negative native and product cases: old default already present, wrong type,
   target constraint namespace collision (including alias), source/target
   identity mismatch, metadata unavailable, external dependencies, trigger,
   writer lacks ALTER/SELECT, missing confirmation for required append, stale
   fingerprint, replaced target after review, row witness >10,000, duplicate
   row multiset changed despite equal count, and selected/other table writes.
   Require exact original selected and unrelated catalogue/rows after rejection
   or rollback; consumed revision cannot be reused after dispatch.

## Admission sequence (future)

First independently prove each actual native range/type/shape/effect and
record exact fixture receipts. Only then integrate a separately closed
provider candidate with the actual transactional observer and writer, rerun
the native tests and normal Web review/preview/application with the exact
approved command/effect, negative permissions and stale-review cases. Keep
ordinary current product routes unchanged by this draft. A raw SQL reference,
pure tests, preview or gate-closed review does not qualify normal Apply.
Historical physical effects for nullable `WITH VALUES`, other scalar
families and nonordinary shapes remain separate tasks.

## Closed native driver and wrapper prepared

The isolated `--integer-default-native-lab` executable and Python wrapper
now implement the native staged check (not executed by this change; not
normal Web admission). Build the frozen Release test driver, then in a
dedicated authorized disposable slot:

```sh
BLUEGATE_SQL_INTEGER_DEFAULT_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1 \
python3 -u tests/security/sql_integer_default_typed_native.py \
  --candidate /path/to/frozen/checkout --src "$(git -C /path/to/frozen/checkout rev-parse HEAD:src)" \
  --case bg_df_req_int_zero --case bg_df_req_int_min
```

Omit case selectors for all fixed cases (ten positive scopes plus collision
and expression negatives). The wrapper creates one labelled SQL Server
triple, source markers/target markers, independently restored actual backup,
ordinary reader/writer with database-level UPDATE initially provisioned,
duplicate historical rows and an unrelated previously allocated identity
counter. Required append, nullable append, existing-column ADD, and named
same-type DROP/ADD replacement remain distinct. Replacement preserves all
historical values and changes future DEFAULT only; it is not historical
NULL fill. It records exact native old/new constraint association and
rejects replacement without a distinct observed new constraint ID.

The native review checks signed canonical literal/raw deparser identity,
actual column system/user type IDs, length/precision/scale/nullability and
column high-water ordinal; exact logical and physical table identity,
empty stats, ACL/roles/principals/counters, bounded old-row multiset and
separate required historical-effect consent. No arbitrary input SQL.
For each positive case the fixture requires six PASS lines: independently
captured native review, incorrect/missing consent refusal, actual rollback
with independent full postcondition, fresh identical review, commit with
independent full postcondition, fresh actual recompare. Negative scopes
require three PASS lines and no dispatch. The wrapper independently
verifies named constraint/column native declaration, selected table ID,
historical values and duplicate multiplicity, independent restored backup,
source, unrelated physical objects/rows/security/identity counters; then
tests future omitted, explicit DEFAULT, explicit value and NULL in
separate rolled-back probe transactions. Every fixture result remains
unqualified until actual native execution and independent receipts exist.
