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
