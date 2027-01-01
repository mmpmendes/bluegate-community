# PostgreSQL UNIQUE (F1): logical prerequisite and physical clustering

This is a separate PostgreSQL-native operation, not the SQL Server maintained
clustered index. PostgreSQL `CLUSTER` performs one physical reorganization;
new writes do not maintain that order. `ALTER TABLE ... CLUSTER ON` is metadata
only. Neither operation provides query ordering without `ORDER BY`.

Two distinct logical states are reviewed:

* **Target UNIQUE missing:** the selected source key is a named, immediate,
  constraint-owned ordinary unique B-tree on one existing NOT NULL int4
  column. The destination relation and column must already match, have no
  constraints/indexes, and the namespace must be free. Where the source has
  independently validated ordinary (unclustered) reference proof, the
  existing exact UNIQUE Apply path can be used; no changed or extended SQL is
  accepted through it. After logical creation, recompare and obtain a new
  native physical review.
* **Target UNIQUE already equivalent:** no logical CREATE or recreate is
  generated. The exact source and destination key, backing index and table
  owner are checked. Preference and one-time rewrite are separately reviewed
  against fresh native observations.

Ordinary reference evidence deliberately excludes a clustered source. Its
absence does not prove a cluster marker, and is never replaced with synthetic
evidence. The clustered-source/missing-key case must instead use a distinct,
independently observed typed logical creation draft and independently
validated normal writer. It must not enable the legacy key path by relaxing
its ordinary restrictions.

The initial contract excludes PRIMARY KEY conversion, NULLS NOT DISTINCT,
deferrable UNIQUE, nullable columns, other keys/indexes, custom tablespaces,
partitioned heaps, and changed ownership/ACL or dependency context. It requires
one selected matching heap and ordinary int4 column, independently observed
catalog/environment and exact constraint/index ownership and namespace proof.
The logical classifier makes no assertion about native marker or physical
ordering. Additional identity, transaction, row and metadata preservation
proof is necessary for any physical application.

The focused offline cases are auxiliary to the shared product contract; they do not certify its active execution path. Real native and normal Web proofs of the separately qualified shared path are documented in [native scope and evidence](POSTGRESQL-CLUSTER-PREFERENCE.md).
