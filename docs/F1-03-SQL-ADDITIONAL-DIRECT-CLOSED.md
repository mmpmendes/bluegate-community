# F1-03 SQL Server additional direct nullability — closed preparation

An ordinary independent two-column dbo heap has a bigint NOT NULL seed and
one selected scalar. The proposed native command changes only that column's
nullability in the exact same type, collation, ordinal and native declaration.
No DEFAULT, fill, conversion, rebuild, incident graph, explicit table/schema
ACL, indexes or statistics is admitted. A pre-existing NULL on a tightening
is rejected before dispatch, never filled. The same-type native contract is
separate from existing finite direct-nullability gates and does not change
them. A dedicated closed normal Web review is prepared; neither public nor Web execution is admitted.

The native observer binds actual builtin system/user type IDs, length,
precision, scale, codepage, collation and nullable metadata. Real/float,
money/smallmoney and legacy temporal values are compared as exact native bytes,
not rounded CLR values or display text. MAX uses original DATALENGTH and full
VARBINARY(MAX) bytes rather than a prefix; 10,000 rows and 8 MiB complete
tuple witness are bounded fail-closed. The native graph and selected heap
partition/allocation identities, complete ACL/role and allocator observations,
actual database identities, selected native bytes and untouched source are
bound to the consumed review. The separate ordinary writer must have existing
SELECT/ALTER and legitimate metadata visibility, not database/server CONTROL.
Rollback and commit both require independent readback. The fixture separately
verifies original source, independently restored target backup, all rows,
MAX duplicate chunk multiplicity, original heap/layout and global ACL and
allocator, and future explicit NULL semantics without persisted probe data.

## Native matrix

`real`, `float(53)`, `money`, `smallmoney`, `datetime`, `smalldatetime`,
`varchar(max)`, `nvarchar(max)`, `varbinary(max)`, both directions (18 cases),
plus one incompatible NULL negative (`bg_adn_null`). The actual engine may
choose a native physical effect that is outside this exact preservation
recorte: in particular legacy or MAX changes must not be declared safe merely
because `ALTER COLUMN` syntax is accepted; a changed partition/allocation
identity is a genuine failed proof. Keep those shapes closed if native tests
cannot establish the exact effect.

Run only after current exclusive disposable labs finish, on the clean and
Release-built qualified candidate in the Bancada filesystem where existing
free-space, memory and exclusive-Docker requirements pass. Do not waive them.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_ADDITIONAL_DIRECT_NATIVE_ONLY=1 python3 -B -u tests/security/sql_additional_direct_null_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
```

`--case bg_adn_real_tight --case bg_adn_real_relax` runs only the pinned
subset. The receipt must contain actual commit/recompare and rollback checks
for every positive case, independent negative rejection, no mutation outside
the scope, and exact cleanup/build/source proof. No native run has occurred in
this preparation branch. The dedicated normal Web review is independently gated by
`SqlServerAdditionalDirectNullReview.WebQualified`. Existing direct and
historical fill labels and gates stay separate. A comparison recognizes
only the exact additional contract; planning has a guarded script and
opaque review digest. Web preparation, fresh comparison and dispatch require
the registered unconsumed plan, exact hashes/native database identities and
the same typed single-column operation. The writer principal is observed
and bound before execution, checked under the same held table lock immediately
before the command, and re-observed before commit. No generic fallback or
permission change is permitted. Independent destination reader readback
checks the committed result. The ordinary reviewed/backup/maintenance guards
and separate-writer authorization are unchanged.

The Web gate remains false. After independently passing native proofs, open
only the actually proved families/directions in an isolated Web trial and
run the dedicated ordinary Web API fixture. It reuses the full native
oracle, checks the exact guarded commands and consumed approval, denies
missing backup/maintenance, same reader and insufficient writer, validates
recomparison, independent backup, all row values including complete MAX
chunks and unchanged ACL/physical metadata, statistics and future NULL
behavior. The incompatible historical NULL case must not dispatch any write.
No Web test was executed from this preparation branch.

```sh
BLUEGATE_F1_SQL_ADDITIONAL_DIRECT_WEB_ONLY=1 python3 -B -u tests/security/sql_additional_direct_null_normal_web.py --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
```

Use `--mode closed` for a no-write qualification of closed presentation,
or exact pinned `--case` values to restrict the admitted matrix. Final Web
admission requires the matching complete successful receipt and full
integrated regression/CI; a native pass alone cannot confer public support.

## Widening boundary

This work does not infer a conversion policy. `real` to `float(53)` and
`smallmoney` to `money` may have plausible value-domain inclusion but change
the native type and representation; they require their own metadata, dependency,
conversion, historical-value and native-effect proof before any widening.
`datetime` to newer temporal families may require conversion/rounding and is
not a same-type widening; not admitted here. Finite varchar/nvarchar/varbinary
to MAX changes physical storage behavior and cannot reuse the finite widening
proof. MAX-to-MAX has no length widening within its own native type; MAX to
finite is a narrowing and may truncate. Do not invent a safe conversion from
this same-native-type direct observation. Existing qualified finite widening
routes remain unchanged; all unproved additional conversions stay closed.
