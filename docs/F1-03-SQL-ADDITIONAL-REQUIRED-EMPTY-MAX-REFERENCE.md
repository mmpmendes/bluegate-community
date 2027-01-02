# SQL Server required empty ADD — independent triple MAX allocation reference

Candidate `e00d1e4a8b8a5df07f7eee2556ccd27c5cddf66e`, product
`b104421e15ead2cd3e4abc179a5ff6588da672f4`: independent native reference
receipt SHA-256 `b58ed990fed0ad68aa68df83e213acba3deef2cb4a4b6f04d1f23fb5880e0daf`.
The actual locked DDL trial started with zero rows and one IN_ROW allocation,
added exactly a LOB (type 2) and ROW_OVERFLOW (type 3) allocation in the
original heap/partition/PRIMARY filegroup with original IN_ROW ID retained,
no removed units, correct native LOB filegroup transition 0→PRIMARY,
unchanged old catalog, ACL, unrelated objects and stats. The first
transaction rolled back exactly. A second native trial committed and an
independent readback confirmed the actual committed allocation identities and
zero rows. This disproved the original hypothesis of only one new LOB unit.
The later combined synthetic future-probe assertion failed after the
commit; the original receipt did not record individual hash comparisons or
post-probe allocation counters. This is a partial reference, not successful
native or normal Web product qualification.

The updated independent reference reports the future omission 515 rejection,
exact source and target native per-cell DATALENGTH/hash certificates
(lengths 4/4/9001/9006/9001) and complete tuple hash, exact committed logical
and physical identities and separately observed mutable page counters after
future synthetic INSERT rollback. DDL rollback and committed readback
remain exact, including page counters. Any future payload, row, catalogue,
ACL or allocation-unit identity mismatch still fails. Page-count changes
during a later synthetic DML rollback are reported independently, not
treated as allocation-unit identity changes or silently hidden.

The closed typed native candidate now expects exactly this independently
observed triple suffix: `varchar(max)` and `nvarchar(max)` with
`Latin1_General_100_CI_AS_SC` and actual codepage 1252, then
`varbinary(max)`, all NOT NULL with no DEFAULT after an existing int NOT
NULL/int NULL two-column independent heap. It checks the original single
IN_ROW unit and actual native LOB filegroup, exact new distinct LOB and
ROW_OVERFLOW IDs/containers and same original heap/partition/filegroup;
source native metadata and allocation shape are separately bound. No
singleton MAX, mixed finite/MAX, reordered, alternative collation, old
prefix or physical allocation effect is inferred. The prior finite
contract still preserves the exact original IN_ROW allocation. The native
and Web MAX flags remain closed; the normal review's physical effect ID
is `sql16_empty_required_add_lob_and_row_overflow_units_v2` and its
warning states the exact observed effect.

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_SQL_ADDITIONAL_REQUIRED_EMPTY_MAX_LAYOUT_REFERENCE_ONLY=1 \
  python3 -B -u tests/security/sql_additional_required_empty_max_layout_reference.py --candidate "$PWD" --src "$SRC" --verify-commit-reference
BLUEGATE_SQL_ADDITIONAL_REQUIRED_EMPTY_NATIVE_ONLY=1 \
  python3 -B -u tests/security/sql_additional_required_empty_native.py --candidate "$PWD" --src "$SRC" --case bg_extra_req_max
```

With the usual dedicated lab terms, frozen build and exclusive resource
guards. Only genuine native rollback/commit, future value and independent
physical/ACL/readback proof followed by the corresponding separate normal
Web trial can justify this narrow admission. No qualification is opened by
the reference or the present closed contract.
