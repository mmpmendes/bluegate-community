# F1-03 SQL Server additional scalar nullable suffix (closed model)

No public application route, native writer or Apply gate is enabled by this
proposal. The previously qualified finite append path is unchanged.
Only an exact first contiguous plain nullable suffix of the additional
native family is described. The old prefix uses its existing finite type
contract. Existing identity, constraints, indexes and unaffected objects
must remain equivalent. An independent observed native selected suffix
must bind exact SQL Server 2022 metadata/codepage and the reviewed digest.
Historical old tuples must remain exact (order-independent duplicate-
preserving projection), with every new cell NULL including MAX. No
DEFAULT, implicit conversion, table reconstruction, or permission change.

Offline:
```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --additional-nullable-append-offline
```

Native qualification still required: preserve native physical IDs and
allocator observation across review/locks, use full independent row
witnesses, source and target identities and appropriate existing writer,
verify exact selected mixed 9-column suffix in forced rollback and fresh
commit, prove historical NULL independently, then insert typed finite
edges, NULL/empty and >8000 MAX data in a disposable new target witness
transaction. Account for nontransactional allocator effects if identity
exists; use a separate plain target for insert probes. Compare source and
independent restored target unchanged; prove stale/collision, reordered
metadata and insufficient writer refusal. The read-only additional-type
native reference is not evidence of successful ADD or normal Web Apply.

## Closed executable native candidate (not run)

With an exclusive disposable SQL Server 2022 Docker slot and a Release
build from the intended frozen checkout:

```sh
BLUEGATE_SQL_ADDITIONAL_NULLABLE_APPEND_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1 \
  python3 -u tests/security/sql_additional_nullable_append_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

The native executor uses the separately closed proposal and immutable review:
complete source rows and target historical rows, actual ordered native
shape/codepages, independent before/after physical table/index/partition
and constraint IDs, allocator and catalogue/ACL equivalence. Existing
ordinary table rights (ALTER plus SELECT and metadata) are required; no
rights are added by the executor. It acquires the target exclusive table
lock before revalidating the review, dispatches the exact bound SQL once,
then verifies source and target full tuples, all new historical NULL,
unchanged old graph, and the expected catalogue. The test driver additionally
uses existing database identity/principal, trigger and transaction guard
facilities, actual rollback, fresh review, commit, independent readback and
normal comparison. No public path is linked.

Select individual `--case bg_additional_append` (old identity + PK/index)
or `--case bg_additional_append_plain` (duplicate old data), or the negative
`bg_extra_append_middle` and `bg_extra_append_highwater`; omit for all four.
Positives expect seven driver PASS lines, negatives three. A separate
ordinary reader without ALTER must be rejected before dispatch. The wrapper
checks actual independent restored target and source unchanged (including
full SQL-side SHA2-256 native bytes, lengths, ordinals and duplicate rows),
unselected metadata and ACLs, selected live identity allocator and table/
index physical IDs. Only the plain positive also performs an independent
typed post-ADD insert/rollback probe (native finite limits and full MAX
payloads >8000 bytes) against the source oracle, avoiding nontransactional
identity side effects. This is callable native qualification only, not
evidence that it has passed or that normal Web Apply is supported.

## Normal Web closed review bridge

The adapter identifies the exact complete additional nullable suffix
independently of the already admitted finite append and other DEFAULT
append routes. The comparison labels it
`Catalog-verified SQL Server additional nullable append (application-only review)`.
Select every missing additional column; partial selections, gaps and other
operations cannot enter this route. The review displays the exact ALTER but
the preview script is application-only and cannot execute independently.
The native gate is still false, so current public Apply is not eligible.

Once separately qualified, the normal review will bind
`sqlAdditionalAppendEvidenceSha256`, reflecting exact source/target native
physical graphs, selected metadata/codepage and complete row witnesses; the
qualified label is `Independently reviewed SQL Server additional nullable append`.
No historical data-change approval is appropriate: every appended cell
must remain NULL for all historical destination rows. Existing ordinary
review, backup, exclusive maintenance and distinct writer confirmations
are required; native scope/permission/data and identity are revalidated
after locks and immediately before one exact command, then before commit
and on independent destination readback. No finite/default route or gate
is modified.

Offline selectors:
```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --additional-nullable-append-offline
dotnet run --project tests/DbCompare.Web.SchemaReview.Tests -c Release -- --additional-append-web-policy
```
