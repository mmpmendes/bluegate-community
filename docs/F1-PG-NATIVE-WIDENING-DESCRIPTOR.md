# F1-03 — PostgreSQL native widening descriptor (closed)

The descriptor classifies a **value domain**, not an executable migration.
Source means the desired type, target the existing type. No route, SQL
emission, writer or admission switch is introduced. Existing VARCHAR
admission remains unchanged. Qualification is still required per native
operation and physical effect, even when a pure domain rule holds.

| Old → new native type | Closed classification |
|---|---|
| Finite VARCHAR(n) → VARCHAR(m), m > n | Same native type and collation, trial must independently determine heap rewrite; no implicit text/unlimited conversion. |
| NUMERIC(p,s) → NUMERIC(P,S), S ≥ s and P−S ≥ p−s; at least one strict difference | Finite representation containment; separate same-scale and changed-scale trials. Negative scale and scale > precision are valid PostgreSQL declarations, not clamped. |
| TIME(p), TIMESTAMP(p), TIMESTAMP(p) WITH TIME ZONE → same exact type with larger explicit precision, 0–6 | No change of timezone interpretation. Trial must independently establish unchanged rows and file identity. |
| SMALLINT → INTEGER/BIGINT or INTEGER → BIGINT | Separate width-changing/rewrite route; no same-physical-file assumption. |

The descriptor validates raw built-in type namespace/name/OID, typmod,
canonical `format_type`, declared length, by-value/storage metadata, and
attribute collation. It initially accepts only the observed deterministic
built-in default collation with identical libc database locale/encoding
and current collation versions. Explicit named/ICU collations, unbounded
VARCHAR/NUMERIC, implicit temporal precision, domain/alias/type changes,
and simultaneous column-policy changes require their own proof.

## Native qualification design — not executed by this change

Run on disposable pinned PostgreSQL 17.12 independent source, target, and
independently restored target. Each ordinary synthetic heap has an isolated
candidate column (subsequent table scope work may widen this), unrelated
sentinel data and physical inventory, and legitimate non-superuser ownership.
Read accounts are distinct from the writer and lack alteration privileges.

1. Capture the exact row in `pg_attribute`, `pg_type` and `pg_namespace`:
   attnum, attnotnull, typmod, type OID/namespace/name, `format_type(atttypid,
   atttypmod)` under `search_path=pg_catalog`, typlen, typbyval, typstorage,
   typcollation, attstorage, attcompression, attstatistics/attoptions,
   attlocal, attinhcount, flags for generated/identity/default/missing
   values; the precise native collation row and database locale, encoding,
   provider, recorded/actual versions. Capture relation and attribute
   generations, catalogue raw rows, complete dependencies and owner/ACL
   against an unselected metadata ledger. Do not manufacture evidence
   from a text type declaration.
2. Compare all rows, including NULL/duplicates, old width extremes,
   multibyte characters and trailing spaces for VARCHAR; numeric values
   exactly at representable boundaries, negative-scale rounded values,
   scales greater than precision, NaN; temporal fractional values and
   infinities where legal, timezone settings fixed for representation
   but comparison on native values; signed integer boundary values.
   Use exact server-side values, not lossy float or language datetime
   conversions. Include cases requiring preservation of unchanged bytes
   versus changed encoding across physical rewrite.
3. Produce a typed reviewed operation only after provider-specific
   selection, environment, full catalogue/incident dependency coverage,
   exact DDL, locks, initial complete bounded row witness, and legitimate
   writer identity are demonstrated. The descriptor itself generates no
   SQL. Under writer's serializable transaction revalidate immediately
   before operation, preserve complete unselected inventory and values,
   observe native postcondition including relfilenode and rowtype identity.
4. Run a rollback trial first, prove entire before-image restored; then
   confirm safe commit on independent restored baseline and fresh compare.
   Compare values natively on the exact old/new types (not on lossy
   string conversions), preserve multiplicity and NULL. For integer
   widening verify file rewrite on actual native engine; for same type
   never claim no rewrite before observing native file identity.
5. Negative controls: length/precision shrink, scale loss despite higher
   precision, timezone-kind change, collation mismatch/changed version,
   domains/aliases, dependent indexes/constraints/defaults/generated/
   identity/missing-value metadata, competing catalogue change, insufficient
   writer, changed reviewed SQL and absent consent, late execution failure,
   rollback, consumed revision, and ambiguous outcome. All must leave
   unrelated state intact or report uncertainty conservatively.

Public engine references:
- [Numeric types](https://www.postgresql.org/docs/17/datatype-numeric.html)
- [Character types](https://www.postgresql.org/docs/17/datatype-character.html)
- [Date/time types](https://www.postgresql.org/docs/17/datatype-datetime.html)
- [ALTER TABLE](https://www.postgresql.org/docs/17/sql-altertable.html)

Offline selector `--native-widening-offline` proves descriptor rules only;
it is not native engine evidence or permission to apply.
