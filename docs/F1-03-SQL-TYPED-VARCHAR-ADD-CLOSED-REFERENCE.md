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

## Observed SQL Server 16 mismatch and narrow refusal

Exact diagnostic on `ac01960`: `typed_default_native_after_target_appended_native_value`.
Independent reference receipt
`3a41706c1d625cba28679304f69019fa2f47e5523224430c0f25713e3342baf6`
showed native source literal bytes `415343494920` (ASCII followed by one
space), but all three historical target rows after actual required ADD
had `4153434949`. The native named DEFAULT association and raw definition,
column type, original seed multiset, heap/partition/all allocations,
permissions, counters and unrelated native state were unchanged as
reviewed. Actual rollback restored the exact original target; reference
commit was not attempted because exact reviewed expectation failed.

The exact contract now refuses only finite **VARCHAR required append with
DEFAULT** whose parsed native byte token ends in ASCII `0x20`. No
trim, padding inference, substitute rendered literal or changed
historical expectation. This refusal also applies to a required member
in a mixed atomic suffix and explicitly appears as the unsupported
reason in the comparison. The literal parser retains every original
byte; nullable append (future-only DEFAULT), existing-column DEFAULT,
fixed CHAR/NCHAR, NVARCHAR, VARBINARY, other types and explicit
separately closed nullable WITH VALUES operation are not inferred to
share this observed failure. An empty target is not an implicit override
of this exact required ADD contract. A different historical/future
effect, if explicitly requested and independently established, would
need a separate reviewed contract binding both distinct native byte
values and the exact affected history; no such product change here.

The original `bg_td_vc_req` and `bg_td_utf8_req` literal cases are now
pinned negative no-dispatch fixtures. Their positive nontrailing
counterparts are `bg_td_vc_req_exact` and `bg_td_utf8_req_exact`, with
an internal ASCII space preserved. `bg_td_vc_null` and new
`bg_td_utf8_vc_null` retain trailing spaces in future-only named DEFAULTs;
their historical rows must remain NULL and future omission/DEFAULT probes
must return exact original bytes. Mixed negative
`bg_multi_default_varchar_trailing` refuses the atomic suffix, not an
independent partial change. Actual native and normal Web confirmation
remain required on this candidate before any gate changes.

```sh
BLUEGATE_SQL_TYPED_DEFAULT_NATIVE_ONLY=1 python3 -B -u tests/security/sql_typed_default_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_td_vc_req --case bg_td_utf8_req --case bg_td_vc_req_exact --case bg_td_utf8_req_exact --case bg_td_vc_null --case bg_td_utf8_vc_null --batch-snapshots
BLUEGATE_SQL_MULTI_DEFAULT_APPEND_NATIVE_ONLY=1 python3 -B -u tests/security/sql_multi_default_append_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_multi_default_varchar_trailing --batch-snapshots
```

The same pinned negative/positive selections can be reviewed with the
respective normal Web selectors in closed mode, or on a separate
native-proven admission candidate in admitted mode. The old reference-only
fixture remains available with the original synthetic trailing literal
names to reproduce the engine behavior, not to dispatch product Apply.
