# F1-03 additional SQL Server direct MAX nullability reference only

The closed additional direct native driver on `0848ece` passed the twelve
non-MAX scalar direction cases; its first MAX tighten case
`bg_adn_vmax_tight` rejected `additional_direct_postcondition` and independently
verified exact reverted target and container inventory. This does not
establish which native predicate or physical effect failed. The new
sanitized direct postcondition diagnostics distinguish source, selected
metadata, heap/statistics observation, actual allocation layout, partition,
graph, ACL, counters, rows and physical identities. The original complete
Post, Same, rollback and commit predicates and closed gate remain unchanged.

The independent disposable reference performs **only direct ALTER** (no
UPDATE, no DEFAULT, no product driver, no Web route) for VARCHAR(MAX),
NVARCHAR(MAX) and VARBINARY(MAX), both nullable -> NOT NULL and NOT NULL ->
nullable. It observes exact original physical table, heap/partition and
allocation IDs/type/container/filegroup, complete original selected data
bytes including duplicate large (>8000) values and exact short value,
catalogue declarations/codepage/nullability, complete unrelated rows,
native object/column/allocation/statistics inventory, absent named DEFAULT,
ACL/roles and allocators before and after the ALTER under a native exclusive
writer transaction. Explicit rollback must restore the exact original
data and physical identities. Independent source and restored target are
also checked. Direct selected statistics must remain empty; the historical
fill optimizer residue rule is **not** reused or normalized.

The receipt records actual native observations and physical classes
rather than assuming any identical behavior to MAX historical NULL fill.
It can report unchanged allocation identity or the independently observed
precisely single type-2 LOB replacement or type-3 ROW_OVERFLOW addition or
removal in the original heap, partition and filegroup with all other
allocation IDs intact. An optional actual disposable commit reference is
performed only if the rigorous rollback/common predicates and one such
narrow physical classification pass; exact actual new IDs must then be
observed again after commit. Other transitions remain observed but
unadmitted. No product guard or gate is opened by this reference.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_ADDITIONAL_DIRECT_MAX_LAYOUT_REFERENCE_ONLY=1 python3 -B -u tests/security/sql_additional_max_direct_layout_reference.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_adn_vmax_tight --verify-commit-reference
```

Run the six pinned names independently (`bg_adn_vmax_tight`,
`bg_adn_vmax_relax`, `bg_adn_nvmax_tight`, `bg_adn_nvmax_relax`,
`bg_adn_bmax_tight`, `bg_adn_bmax_relax`) or omit `--case` for the
entire cohort on the exact candidate. Keep exclusive Docker, disk and
RAM guards. If necessary re-run the original closed native driver with
the fixed diagnostic (`BLUEGATE_SQL_ADDITIONAL_DIRECT_NATIVE_ONLY=1`,
`tests/security/sql_additional_direct_null_typed_native.py`, exact
`--candidate`, `--src`, `--case bg_adn_vmax_tight`, optionally
`--batch-snapshots`). No native/Web lab ran in this preparation branch.

## Independently observed result and subsequent closed product candidate

The exact direct-only independent reference at `20504fd` passed all six
directions, 192 checks, including actual independently observed commit
readbacks (receipt SHA-256
`15eff63ec3b0bbc15087e0897899ef4dc04feb0b1c3bd661ddfc8cdb6df6b2cc`).
All three MAX tighten cases added exactly one type-3 ROW_OVERFLOW in the
original HOBT and filegroup, original IN_ROW/LOB IDs unchanged; all three
relax cases retained the entire original allocation inventory, no added
or removed unit. All old bytes, unrelated metadata/security/allocations,
statistics-free selected tables and rollback physical identities were
exact. These are distinct from the existing historical fill evidence, and
involve no UPDATE or DEFAULT.

The separate direct product candidate binds the precise MAX-tighten-only
effect into its review digest (original allocation SHA, actual partition,
HOBT and filegroup; operation-specific physical effect kind); the reviewed
target must contain exactly the original two compression-free type 1/2
units. The native transaction must add only the exact independently
observed type 3 in that same original HOBT and filegroup, and hold the
actual new allocation ID in its one-use writer witness. Independent
commit readback must match that exact witnessed identity; rollback must
restore the entire original layout. No arbitrary normalization, selected
statistics residue or unrelated layout/statistics change. MAX relax and
all other additional scalar directions retain their strict original
allocation equality. The Web review exposes the MAX-tighten-only physical
allocation warning and separate explicit checkbox; it never creates
historical DEFAULT consent or changes the existing fill/widening routes.
All exact writer, metadata, ACL, row, engine and backup checks remain
mandatory. The previous non-MAX Web gate is unchanged and MAX remains
closed until separate actual native and normal Web proofs on this
candidate.

Native gate proof after this reference candidate:
```sh
BLUEGATE_SQL_ADDITIONAL_DIRECT_NATIVE_ONLY=1 python3 -B -u tests/security/sql_additional_direct_null_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
BLUEGATE_F1_SQL_ADDITIONAL_DIRECT_WEB_ONLY=1 python3 -B -u tests/security/sql_additional_direct_null_normal_web.py --mode closed --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_adn_vmax_tight --case bg_adn_vmax_relax --case bg_adn_nvmax_tight --case bg_adn_nvmax_relax --case bg_adn_bmax_tight --case bg_adn_bmax_relax --batch-snapshots
```
Only after the native proof and separately reviewed MAX Web admission
candidate, run the exact same Web fixture with `--mode admitted`. It
rejects omitted physical consent for MAX tightening and unexpected
physical consent on MAX relaxation/non-MAX, exact source/target/catalog
and native full byte/state checks remain compulsory.
