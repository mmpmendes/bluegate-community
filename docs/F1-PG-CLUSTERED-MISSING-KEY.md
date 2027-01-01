# PostgreSQL native clustered constraint: missing logical key

PostgreSQL 17 does **not** maintain SQL Server-style clustered physical order on future writes. The native `CLUSTER` preference and a one-time heap rewrite are separate operations. Neither is implicit in creating a logical constraint.

This isolated contract covers a marked source index owned by exactly one ordinary PRIMARY KEY or UNIQUE constraint, where the analogous destination table is already present and has no key/index. It only accepts ordinary permanent independent one-column integer (`int4 NOT NULL`) heaps, distinct direct authenticated ordinary readers, a direct authenticated owner writer, verified nonlogical WAL, no publications or active event triggers, default heap/index tablespace, default replication identity, observed ownership and dependency closure, no collision, and a complete destination row set of at most 4,096 unique values. Source values and destination values are observed separately.

## Review and qualification

1. Observe the source's actual constraint-owned index and marker. Do not synthesize ordinary unclustered creation evidence for the marked source.
2. Independently observe the missing-key destination relation, including namespace absence, identity and bounded sorted values.
3. Predict the exact logical catalog change: selected constraint, one implicit index and namespace evidence. Retain every unrelated destination catalog object and row.
4. Bind the exact endpoint, native identities, report fingerprints, source and destination value digests, and projected catalog to the typed review. The operator confirms backup and maintenance; PRIMARY KEY additionally requires explicit acknowledgment that the effective DEFAULT replica identity becomes the primary key.
5. Under the ordinary owner transaction, obtain the selected heap's actual ACCESS EXCLUSIVE lock; repeat the destination and source observations. Execute only the regenerated reviewed logical command.
6. Observe the new actual constraint and owned index OIDs; require the unmarked postcondition, unchanged heap OID/file and exact destination values, and exact projected catalog. The initial local lab always rolls back; a separate native execution lab proves both commit and rollback. Independently re-observe both databases.

A separate new comparison is required before the operator reviews preference marking or one-time physical rewrite. No generic DDL policy or ordinary existing-PK/UNIQUE proof is relaxed. An unqualified result must not be called automatic support. No standalone executable export is admitted. See the [qualified product pathway](POSTGRESQL-CLUSTER-PREFERENCE.md) and [normal Web selectors](F1-PG-CLUSTER-NORMAL-WEB-FIXTURE.md).

## Running the typed rollback lab

The fixture requires pinned PostgreSQL 17.12 images, the locked Release build, and a coordinated isolated Docker window. See `TESTING.md`; run only the disposable selector:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 \
BLUEGATE_PG_CLUSTER_MISSING_KEY_ROLLBACK_ONLY=1 \
python3 -B -u tests/security/pg_cluster_missing_key_rollback_lab.py
```

The fixture runs PK and UNIQUE independently using a nonce-marked source, destination and physically independent restored backup, actual direct ordinary owner, bounded local synthetic data, and independent native raw snapshots. It never accepts a production connection or commits the typed qualification operation. The initial offline tests use the PostgreSQL test project's `--cluster-primary-missing-offline` selector.
