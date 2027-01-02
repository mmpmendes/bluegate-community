# F1-03 closed SQL Server widening contract — native evidence still required

**Offline draft only.** No current automatic path or existing manual export
has been modified. The closed proposal requires exact agreement with the
existing typed manual export, one ordinary independent dbo-owned heap with one
column, no dependency or applicable explicit ACL, equivalent observed schema,
exact top-level/child catalogue inventories, SQL Server 2022 context markers,
and unchanged nullability/collation. A review additionally binds the existing
complete empty-statistics/physical-object observation on both distinct sides.
These facts are not a privilege, lock, physical-continuity or Apply proof.

Run offline with the Core NativeScalarContract/NativeScalarWitness present:

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --closed-widening-offline
```

| Candidate type | Native reference boundaries | Witness |
|---|---|---|
| finite varchar, nvarchar, varbinary unchanged native type | 1→8→16 and upper limits 8000 bytes / 4000 UTF-16 declared units | native CONVERT(varbinary(8000), col); empty, NULL, trailing spaces, arbitrary binary bytes, Unicode supplementary units, duplicate rows |
| tinyint → smallint/int/bigint; smallint → int/bigint; int → bigint | old type min/max, zero, negative if signed, NULL if declared nullable | exact native byte/Int16/Int32/Int64 getter on each side |
| decimal → decimal, numeric → numeric | increasing p/s with nondecreasing integral digits; storage bands 5/9/13/17; p37/s0→p38/s1, signed values and zero | exact provider GetSqlDecimal; unsigned 4-word mantissa, sign, scale; never CLR decimal/double |
| time, datetime2, datetimeoffset same native type | precision 0→7, 2→3, 4→5 and same storage band precision increases | exact native TimeSpan, unspecified-kind DateTime or DateTimeOffset; seven digits; retain offset, not only instant |

Finite width is a **metadata-only candidate**, not a promise about engine
allocation, locking or rewriting. Integer/decimal/numeric/temporal changes
**may rewrite** even at the same storage byte band. The width flag refers to
`sys.columns.max_length`, not row DATALENGTH or physical page allocation.
Do not use raw native storage bytes for equality across numeric or temporal
shape changes: compare exact typed values, separately verify native shape
and physical changes allowed for that case.

For each candidate, provision a labelled disposable source, target and separately
restored target; include duplicate/extreme old values and unrelated sentinel
objects/rows. Independently capture actual native catalogue and statistics (do
not infer these from synthetic flags), exact provider read-back type/byte
projection, physical IDs/allocation, source and target identities and old
value multiset. Hold actual reviewed writer lock in SERIALIZABLE transaction,
prove permissions, trigger safety, dependency completeness and freshly
observed statistics before and after the bounded row read; reject if stats
were materialized. Scan complete values with the same transaction, bounded
10000 rows / 8 MiB framed payload; reject rather than sample or truncate.
Revalidate source/target and exact review immediately before DDL.

Run native reference rollback, forced late failure rollback, then commit
using exact typed command only. Prove native old data values and duplicates
remain exact; after each stage verify selected/unselected native catalogue,
physical object identity, allocator/page behavior (classify, don't infer),
permissions, source and restored backup unchanged. For any allowed rewrite,
prove the expected selected physical changes independently and preserve all
unselected objects. A failed native postcondition must leave the branch closed.

Negative controls: MAX, fixed-width conversion, type/alias/collation changes,
nullability change, narrowing, decimal integral/scale capacity loss, temporal
type change, missing metadata/stats, non-empty stats, ID mismatch, ACL,
dependencies, source/target replacement, low writer, locks, stale review and
row witness bound. Some negative shapes may be valid SQL but remain outside
the closed proposed scope. Only after native receipts and actual server-held
transactional protection are validated should each representative subset be
considered for normal Web Apply review, approval, execution and regression.
