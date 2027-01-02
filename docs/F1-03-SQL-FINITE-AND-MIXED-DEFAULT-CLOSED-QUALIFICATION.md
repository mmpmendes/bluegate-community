# F1-03 ordinary SQL Server finite and mixed named DEFAULT append

The single broad typed DEFAULT route is separate from signed INT/BIGINT and
additional/MAX scalar routes. Its native and normal-Web admission remain
closed. Its explicit operation allowlist permits only one finite typed
nullable append (all historical cells NULL) or required append (all historical
cells exact non-NULL reviewed literal), not an existing-column DEFAULT add,
replacement or removal, arbitrary expression, or widening. The original
metadata, codepage, complete row multiset, permissions, named DEFAULT
association, allocator and writer/transaction checks remain compulsory.
Plain nullable suffix members in the mixed route require no named DEFAULT;
each typed member has its own exact named DEFAULT. The closed mixed operation
allowlist requires at least two selected ordered suffix members and at least
one named literal DEFAULT, finite native shapes for all old/source/selected
columns, and no required NULL or untyped required column. No gates opened.

The pinned single fixture now covers both operations for every one of the
16 finite families in this route: tinyint, smallint, bit, uniqueidentifier,
char/varchar/nchar/nvarchar, binary/varbinary, decimal/numeric, date, time,
datetime2 and datetimeoffset. It includes fixed-width exact native padding,
UTF-16 supplementary characters, 1252 and UTF8 ASCII character data, signed
numeric extrema, temporal scales and offsets, literal NULL in a nullable
append, and negative collision/expression/rounding/padding/non-ASCII cases.
Complete old duplicate multiset history is verified without a column
predicate that could provoke automatic statistics. Independent native
association identity, heap identity and actual future omitted/default/explicit/
NULL probes are checked, including original rows and identities after rollback.
The mixed fixture extends the original three groups with two finite mixed
suffixes, including a distinct unselected later source suffix, all finite
type families across the cohort, named NULL versus plain nullable, historical
required-cell counts, exact per-column association, complete tuple bytes,
and independent omitted, explicit DEFAULT, explicit native data, nullable
NULL and rejected required NULL probes. Identity probes use a real restored
committed disposable clone, never advance the original live allocator.
The native and Web fixtures use the same pinned manifests. Web gate proof
requires both successful actual native evidence and independently admitted
normal Web candidate, not merely the offline tests.

## Exclusive disposable qualification commands

From the exact clean candidate, run with the repository's existing exclusive
Docker guard, actual disk/RAM guard and accepted disposable lab terms.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_TYPED_DEFAULT_NATIVE_ONLY=1 python3 -B -u tests/security/sql_typed_default_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
BLUEGATE_SQL_MULTI_DEFAULT_APPEND_NATIVE_ONLY=1 python3 -B -u tests/security/sql_multi_default_append_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
BLUEGATE_F1_SQL_TYPED_DEFAULT_WEB_ONLY=1 python3 -B -u tests/security/sql_typed_default_normal_web.py --mode closed --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
BLUEGATE_F1_SQL_MULTI_DEFAULT_APPEND_WEB_ONLY=1 python3 -B -u tests/security/sql_multi_default_append_normal_web.py --mode closed --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

All commands accept repeated `--case <manifest-name>` for isolated cohorts;
retain each exact receipt. No evidence is claimed for a case merely because
another case passed. The normal Web fixtures' `--mode admitted` may be run
only on the separately reviewed gate candidate after native evidence for
the corresponding scope. Retain all independent receipts and complete
regression before publication. No native or Web lab was executed on the
fixture-preparation branch.
