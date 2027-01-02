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
