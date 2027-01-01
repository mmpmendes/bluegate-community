# SQL Server schema composition: offline graph

> **Historical qualification snapshot.** This document describes the earlier closed research stage, not current product eligibility. See the [current qualified scope and limitations](CAPABILITY-RESTRICTIONS.md#criar-schema-composto-sql-server).

This is an isolated catalog-only proposal. `SqlServerSchemaCompositionGraph.Build` is not connected to comparison, export, review, routes, Apply, or a writer. It returns typed nodes and a digest; it does not produce SQL. `NativeQualified` is always false. The existing stopped draft and execution guards remain unchanged.

The input is two SQL Server 16 catalog snapshots and a new dbo-owned schema. The proposal requires a collision-free observed destination namespace, matching embedded and separately inventoried source children, and exact consumption of all objects in the selected schema. Unknown objects, observed external dependencies and incomplete metadata fail closed. Snapshot fingerprints, each node's definition hash, sorted closure and ordered dependencies are bound into the review digest. This is inventory consistency, **not** proof that the catalog was completely visible or that the physical destination is absent.

The narrow catalog shapes are ordinary integer-column heaps; named nonclustered PK/UNIQUE constraints with their exact backing indexes; standalone simple nonclustered indexes as restricted by the existing predicate (the composed standalone UNIQUE subset is one int key); and enabled, trusted, NO ACTION FKs within the group. FK columns must match the exact referenced key order and compatible captured type metadata. FK targets can be a selected PK/UNIQUE constraint or an included eligible standalone UNIQUE index. Self-FKs, external references, unknown children, non-default index options, and other metadata shapes are refused. Constraint-backed index nodes are evidence attached to their key, not separate creation actions.

Node order is schema, tables, columns, keys with backing indexes, standalone indexes, then FKs. Ordering within a stage is deterministic. A graph is not an executable plan: no permission, lock, transaction, serialization, identity, rollback, object-preservation or native SQL semantics are proven here. The physical namespace, metadata visibility, owner and legitimate writer authority, source and destination identity, concurrent drift, exact postconditions and untouched objects need independent evidence under the existing safeguards before any future execution work. No support is claimed from synthetic tests.

Run the focused selector using a .NET 10 SDK and the repository's already-restored packages:

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests/DbCompare.SqlServer.Tests.csproj --no-restore -- --schema-composition-graph-offline
```

Run the existing offline regression separately with `dotnet run --project tests/DbCompare.SqlServer.Tests/DbCompare.SqlServer.Tests.csproj --no-build --no-restore`. Neither command requires a database. Native engine proof must use a separately authorized disposable laboratory and is not included here.
