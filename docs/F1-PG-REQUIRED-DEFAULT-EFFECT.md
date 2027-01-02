# F1-03 — PostgreSQL required ADD DEFAULT effect descriptor (closed)

This is a typed, pure, first int4 native effect contract. It uses the shared
`NativeScalarContract` and complete `NativeScalarWitness` tuple hashing.
There is no SQL emitter, automatic application, gate modification, or native
qualifying claim. Existing ADD DEFAULT and SET DEFAULT routes remain untouched.

## Model

- One ordinary independent PostgreSQL 17.12 heap, several existing int4
  columns, and a complete ordered new suffix of required int4 columns.
  Reject missing/extra/interleaved selection, changed prior logical column
  definitions, generated/identity/sequence/dropped attributes, unknown
  native metadata or event triggers. The existing columns' current defaults
  may be absent or typed signed int4; each new column must have one closed
  integer literal default.
- Each current default binds OID, deparser, raw int4 CONST tree and native
  evidence, including zero, signed values and int4 endpoints. Every
  historical `atthasmissing/attmissingval` is decoded independently as an
  exact native singleton integer array or absence. Current default and
  historical missing value are not interchangeable.
- Compare prior source/target columns logically; physical IDs, raw history
  and destination rows are independently observed and may differ. Source
  data and source's historical missing literal are never copied to target.
  The reviewed effect on pre-existing destination rows is the current
  desired default of each appended column, repeated over every old row.
- The bounded shared typed row witness preserves complete multi-column
  tuples, multiplicity and NULLs. Produce both old destination witness
  and expected expanded destination witness. Project post-change rows
  independently onto the old prefix and compare both witnesses. Do not
  equate only per-column sums/counts or sample data.
- A populated destination requires explicit acknowledgement of historical
  row effect; zero rows is distinct, not inferred. Existing SET DEFAULT
  is a separate descriptor: affects only future insertions and preserves
  the existing target historical missing-value metadata. It does not
  implicitly populate previously stored NULLs or replace historical values.

## Native qualification design — pending

1. Capture exact `pg_class` relation/file, row and array type identities,
   owner/security metadata, native version, independent source/target
   endpoints, complete dependency and attribute ledger. From `pg_attribute`
   capture contiguous ordinals, type OID/typmod, generated/identity flags,
   `atthasmissing`, `attmissingval::text`, raw attribute version and full
   raw metadata. Bind `pg_attrdef.oid`, `pg_get_expr(adbin, adrelid, true)`
   and `adbin::text` to that exact attribute. Signed deparser shape and
   CONST encoding must be confirmed on actual engine. Logical
   `NativeScalarColumn.NativeDefinitionSha256` excludes physical identity
   and historical missing data but includes the actual logical definition
   including current default. Target permission and unselected raw ledgers
   must remain exact.
2. Disposable actual source, target, restored target, distinct read and
   legitimate write credentials. Test natural source history: creation
   with default, prior ADD fast default, changed SET DEFAULT retaining old
   missing literal, no missing-value after rewrite. Prior target history
   may differ and must be preserved.
3. Whole suffix cases: signed MIN/int4, -7, 0, MAX; 1 and 2–3 columns,
   multiple existing nullable/nonnullable int4 columns, duplicates and
   NULLs in old rows. Empty and nonempty destination distinct. Capture
   all old rows and expected complete expanded tuples in typed native
   representation. No source row import.
4. With exact reviewed operation and explicit effect consent, under
   legitimate writer transaction lock and re-observe before mutation.
   First verify rollback; then native commit on restored baseline and
   independent recompare. This first fast-default recorte expects
   unchanged physical heap, raw old attribute rows/history/versions,
   exact new ordinal and default, new missing value equal reviewed
   destination effect, complete values and unrelated catalogue unchanged.
   Do not claim this behavior before the real test. Negative controls:
   absent consent, inaccessible metadata/rows, invalid raw AST/default,
   stale prefix/history, concurrent column collision, late failure,
   rollback, replay and uncertain commit.
5. Separate ordinary existing SET DEFAULT test: prior int4 missing
   history and rows remain byte/logically exact, future omission adopts
   changed default. A NULL historical fill needs its own replacement
   policy/effect/confirmation and transaction proof; never reuse future-only
   or required ADD evidence.

Offline selector: `--required-default-effect-offline`. Depends on the
separate common Core scalar/witness change. The local overlay of those Core
files is excluded from this patch.
