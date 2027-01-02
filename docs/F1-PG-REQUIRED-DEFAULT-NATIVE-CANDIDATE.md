# Closed PostgreSQL required DEFAULT native qualification candidate

This isolated candidate adds a native observer and closed maker/checker
driver for the first int4 required-default suffix recorte. It does not
enable normal Web Apply and does not alter any prior generic ADD/SET DEFAULT
route. `RequiredDefaultNativeGatePassed` remains false.

The native observer extends the independent heap relation/type scope with
the exact `pg_attrdef` auto dependency to its own column. It captures typed
signed int4 CONST AST and exact missing-value array/attribute version.
No extra incoming or outgoing dependency, trigger, default ACL, custom
storage or inherited object is admitted. The raw before/after ledger
excludes only the selected relation's relnatts and independently observed
new suffix attributes/attribute-default rows and their own dependency
edges. Every old raw attribute and default history remains in the ledger.

The typed review binds selected complete suffix, source and target physical
endpoints, destination owner and full row effect; separate independent
restore and current owner readback are part of the review. Writer uses the
same explicit owner, source/target readers must be distinct from writer,
and locks the table before its native snapshot. Independent fresh readers
revalidate the original source and target identities after lock acquisition.
Actual commands consist solely of generated typed integer ADD COLUMN
NOT NULL DEFAULT operations. Populated destination needs explicit historical
row effect acknowledgement in addition to backup and maintenance consent.
A missing/failed review is consumed; no retry on an unconfirmed outcome.
Typed full row equivalence and all original raw metadata are verified
inside the write transaction and again on independent committed readback.
Rollback proves the complete original baseline.

## Disposable native fixture

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_REQUIRED_DEFAULT_NATIVE_ONLY=1 \
python3 -B tests/security/pg_required_default_typed_native.py \
  --candidate /absolute/path/to/frozen/checkout --src FULL_SRC_TREE_SHA
```

Requires the project's locked Release build of PostgreSQL test driver and
provider. The wrapper checks exact Git source tree, driver/provider hashes,
isolated labeled Docker inventory and pinned native engine. Fixed synthetic
table `bg_id_scope.bg_col_required_int4`: old target column b originally
added NOT NULL DEFAULT 8 then SET DEFAULT 9, retaining historical value 8;
source declared current default 9. Three new ordered columns default 0,
-7, int4 minimum. Source values deliberately differ. Target existing
duplicates/NULLs/multi-column tuples are preserved, every new logical
historical value derives from the reviewed current default, and native
file and old missing history remain unchanged. Independently restored
target logical values/metadata must match, but pg_dump may materialize
fast-default values; its own raw history is preserved independently.
The wrapper includes a separate native reference demonstrating SET DEFAULT
only changes future values and does not rewrite historical missing values.

Ten driver PASS lines expected: exact effect, independent restore, partial
suffix rejection, missing historical effect consent, separate backup
consent, metadata reader rejection, rollback, commit, replay rejection,
fresh normal compare. Separate wrapper native oracle verifies actual
attributes/defaults, missing history, old tuples, unrelated metadata and
source/restore. It exercises future omission only in a rolled-back test
transaction after product commit proof.

Build and syntax validation are offline only. Native execution and normal
Web admission still require separate actual qualification; no gate is
changed by this candidate.
