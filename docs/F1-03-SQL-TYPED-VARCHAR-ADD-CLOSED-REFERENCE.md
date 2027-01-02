# F1-03 finite required VARCHAR ADD DEFAULT diagnostic and independent reference

On candidate `20504fd`, 21 ordinary typed ADD DEFAULT positives passed before
`bg_td_vc_req` was rejected at the original aggregate
`typed_default_native_postcondition` predicate (after its first two driver
PASS lines, inside the actual transaction before rollback). The original
receipt confirmed container inventory/source/build unchanged but did not
identify which native condition failed. Do not infer either a physical
layout change or loss of literal bytes from that generic failure.

The separate diagnostic candidate retains the original complete native
`After`, `Same` and row-witness predicates, adds fixed stage-specific
categories for bound native statistics/shape/DEFAULT definition, catalog,
codepage, old tuple prefix vs appended native value, ACL/counters and
physical object identities. The driver logs only its exact fixed PASS
sequence and fixed failure codes. An independent failure reader now records
exact complete target rollback, source and restored-backup state equality
and digests, even when the native trial rejects. No product gate changes.

The independent reference-only fixture pins the two synthetic required
VARCHAR(8) literal cases at native CP1252 and UTF8 collation, with literal
`'ASCII '` containing a trailing ASCII space. It runs the exact known
native source shape and exact native ALTER ADD command in an ordinary
writer exclusive serializable transaction, no product driver or Web
route. It independently observes actual native selected column metadata,
codepage and ansi padding, exact new named DEFAULT ID/association and
native UTF-16 definition bytes, complete native value lengths and all
bytes of every historical duplicate seed row, original heap/partition/
allocation IDs, selected and other statistics, all unrelated native
metadata/ACL/roles/counters and unrelated rows. Explicit rollback must
restore the original facts exactly and source/restored backup remain exact.
The receipt distinguishes the reviewed literal hex from actual observed
synthetic historical value bytes (a missing trailing space cannot compare
equal), original seed identity, source native values, new raw definition
identity and native shape. The optional actual commit/re-observe reference
is allowed only after exact rollback, metadata, native layout and byte
expectations all pass. Mismatches remain observed, never admitted or
normalized.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_TYPED_DEFAULT_NATIVE_ONLY=1 python3 -B -u tests/security/sql_typed_default_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_td_vc_req --batch-snapshots
BLUEGATE_SQL_TYPED_VARCHAR_ADD_REFERENCE_ONLY=1 python3 -B -u tests/security/sql_typed_varchar_add_default_reference.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_td_vc_req --verify-commit-reference
```

The optional second exact pinned reference is `--case bg_td_utf8_req`.
Retain the actual receipts and exclusive disposable lab disk/RAM guards.
No product fix or admission is justified until actual native evidence is
observed. Neither native nor Web lab ran on the preparation branch.
