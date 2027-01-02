# F1-03 — PostgreSQL native-to-common scalar link (closed)

This link uses the separately delivered native widening/nullability descriptors
and common Core scalar/value contracts. It introduces no product caller,
SQL generation or Apply permission.

Both the native descriptor and common shape validity/containment must agree.
Native collation evidence is not collapsed into only the common collation
name: provider, encoding, locale/CType, version, native metadata and ACL/
dependency scope remain independently validated by the respective native
descriptor. The common text byte witness is limited to observed UTF8, with
no normalization or trailing-space truncation.

Typed values must originate from independent, complete provider observations.
For direct nullability, the common row count must match the native complete
count; fill is explicitly excluded from the direct value comparison.
For widening, typed value comparison may span native-width changes without
pretending raw physical bytes or files are equivalent. Exact numeric uses
canonical signed coefficients and scale; temporal canonical precision and
timezone tokens preserve value semantics, not formatting. Values outside
the bounded common witness (e.g. PG NaN or infinite/BC datetimes) remain
unsupported until independent native value evidence exists.

Before native execution ever becomes eligible, separately demonstrate complete
native row acquisition under legitimate transaction/lock context and full
raw catalogue, collation, permissions, physical identities, dependencies,
rollback, concurrent alterations and fresh committed observations. These
focused tests prove the bridge only.

Offline selector: `--native-scalar-link-offline`. The separately delivered
Core and D/E native descriptors are compilation overlays locally and are
excluded from this patch.
