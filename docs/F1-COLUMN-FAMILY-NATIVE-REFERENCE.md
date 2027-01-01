# F1-03 column families: independent reference and proof plan

This test-only reference uses pinned, labelled disposable labs and the existing
ordinary fixture principals. It does not enable an Apply gate or qualify the
product. Run only when allocated the exclusive Docker slot.

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_COLUMN_APPEND_NATIVE_ONLY=1 \
  python3 -B -u tests/security/column_family_native_reference.py --engine SqlServer
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_COLUMN_APPEND_NATIVE_ONLY=1 \
  python3 -B -u tests/security/column_family_native_reference.py --engine PostgreSql
```

Optional repeated `--case <name>` selects only specific cases. The fixture
builds source and destination separately, restores the actual target to a third
independent cluster, and observes its own raw state. For the PostgreSQL
trailing-dropped-attribute case, the logical pg_dump restore intentionally does
not reproduce dropped physical attribute history. Visible ordinals and rows
are compared; the target's high-water mark and the restored copy's raw
baseline are independently observed rather than declared equivalent.

## First append scope

- SQL Server `bg_append_one`: nullable int suffix, duplicated old rows.
- SQL Server `bg_append_many`: nullable nvarchar, varbinary, decimal,
  datetimeoffset, GUID and bit; existing bigint IDENTITY, nonclustered PK and
  IX, differing live source/target counters and old target NULL/duplicates.
- Both engines `bg_col_append_ints`: exact smallint/int/bigint suffix.
- Separate `bg_col_append_other` native reference: remaining ordinary scalar
  families. These are not statements that all those variants already Apply.
- Three negative native references: middle ordinal, skipped first missing
  column, and dropped trailing column leaving an invisible high-water mark.
  Native ADD may be legal while the resulting ordinal differs from the source;
  native reference does not establish product rejection.

Positive proof: exact full suffix ordinals, native type attributes, old
physical table and index identity/counter preserved, old rows gain NULL,
independent source typed boundary data not copied, native boundary insert
and rollback where it cannot disturb a pre-existing allocator. Negative proof:
insufficient native writer, explicit rollback, failure of a later statement
rolling back the first change, native ordinal mismatch. Independent source,
restored target and unselected identities/rows/ACL/catalogue remain exact.
No privilege changes after any observations.

## Next selectors — not yet executable from this fixture

Print the planned native representative matrix without Docker:

```sh
python3 -B tests/security/column_family_native_reference.py --engine SqlServer --manifest
python3 -B tests/security/column_family_native_reference.py --engine PostgreSql --manifest
```

1. **Required/default ADD**: signed/zero integral and exact decimal constants,
   then text/Unicode, bytes, date, Boolean and UUID where admitted. Empty and
   populated targets; historical rows use the approved default, source history
   is not copied, future omitted insert same. SQL Server native WITH VALUES
   when necessary, PostgreSQL `atthasmissing/attmissingval` and explicitly
   differentiated rewrite semantics. Missing confirmation, inappropriate NULL,
   later failure and consumed revision.
2. **Widening**: exact existing scalar type transitions only when native
   semantics preserve the value. String/binary capacities, integer promotion,
   precision/scale and temporal precision representatives. Compare old value
   multiplicity and canonical bytes where semantically meaningful (fixed-width
   padding/offset behavior separately). Observe physical identity or native
   rewriter; never assume stable file means proof of no physical rewrite.
   Shrinking, insufficient integral digits, collation/timezone change and
   unsupported dependency rejected before any eligible write.
3. **Nullability**: direct change with data compatible, existing and late
   incompatible NULL, both directions; legitimate ACL and compatible dependency
   profile separately, missing effective right refused. Filling NULL from an
   existing default requires exact separate consent, only selected NULL values
   changed, and rollback. Reconstruction remains a distinct operation.

For each actual product recut, use a clean committed source and exact copied
provider hash in a gate-closed typed native driver first, followed by separately
admitted normal Web compare/review/apply/recompare; bind exact review, consume
after dispatch and reject replay. One combined full regression/CI before merge,
not one full regression per family. No changes to production or existing
user privileges, no generic SQL stand-in for Apply.
