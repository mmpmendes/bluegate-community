# Closed PostgreSQL ADD ordinary NOT NULL suffix with no DEFAULT

No normal Web/product admission. Uses the same PostgreSQL 17.12 ordinary
heap, native attribute-version/send/collation, TOAST and raw dependency
observations as the independently qualified broad nullable append.
No engine or user settings are changed to obtain evidence.

Create disposable dbcmp source, target and actual independently restored
backup in three distinct clusters via owner lab roles. Same direct ordinary
owner dbcmp_writer (same fixture credential in the three clusters); separate
dbcmp_reader permitted complete catalog visibility but not writer
ownership. Schema bg_id_scope owned by dbcmp_writer, ordinary unindexed heap
(no ACL override, triggers, dependencies, default, identity, generated,
inheritance, partition, ACL or storage customization). Markers
public.bg_compound_marker with unique 48 lowercase hex nonce + ':source'
or ':target'; restored marker is target. Native observed attribute versions
are required just as in the existing broad native fixture.

Each target table starts as (id integer NOT NULL) with **zero visible rows**,
except the nonempty control. Source has the same prefix and every additional
column declared NOT NULL without DEFAULT. Source should hold two distinct
complete values, not NULL, and must remain unchanged. Preserve unselected
tables, sequences, rows, native ACL and raw ledger independently in harness.

| table | ordered required suffix, no DEFAULT | target |
|---|---|---|
| bg_empty_req_broad | tail_numeric numeric(18,4), tail_char char(4), tail_varchar varchar(12), tail_bytes bytea, tail_date date, tail_time time(6), tail_stamp timestamp(6), tail_tz timestamptz(6), tail_uuid uuid, tail_bool boolean | empty, no initial TOAST; expected newly created ordinary TOAST/index |
| bg_empty_req_ints | tail_small smallint, tail_big bigint | empty/no TOAST |
| bg_empty_req_nonempty | tail_small smallint, tail_big bigint | one or more actual rows |
| bg_empty_req_late | tail_small smallint, tail_big bigint | initially empty; driver creates one late row under an uncommitted concurrent owner transaction, waits for actual writer AccessExclusiveLock WAIT, then commits it |

For nonempty, driver proves actual owner zero-row review is rejected.
For late, if the precise lock wait cannot be observed the experiment is
inconclusive, cancels the pending candidate and releases the synthetic
transaction; never accepts timeout as race proof. If observed, commits the
late row, then demands native pre-dispatch rejected/locked_preflight,
physical and logical old schema, exact inserted value 777 and intact
independent backup. Actual DDL dispatch or rollback instead of that rejection
does not qualify the intended guard.

For positives, review selected entire native contiguous suffix (request order
may differ) binds exact actual owner zero-row witness, both readers, physical
scope, raw ledger, backup/maintenance consent. Locks before first writer
snapshot and proves exact zero rows again under ACCESS EXCLUSIVE. Canonical
commands ALTER TABLE ... ADD COLUMN ... <observed typed declaration> NOT NULL.
Rollback must return complete original metadata/empty row state, commit must
return exact selected/unselected logical catalog and native heap identity,
with expected new TOAST if source requires it. Fresh independent owner
proof verifies target empty, source actual values unchanged. Native future
omitted fields must reject SQLSTATE 23502; explicit complete typed value
insert must succeed and be fully rolled back; post-probe native scope and
zero rows unchanged. No source rows or default expressions are copied.

Driver:
BLUEGATE_PG_EMPTY_REQUIRED_APPEND_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1
dotnet tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll --empty-required-append-native-lab

Read one JSON line stdin with source,target,restore,owner,nonce,table:
loopback port connections only, dbcmp, separate source/target/restore
ports, owner target port. Positive 10 PASS, nonempty 3 PASS, late 4 PASS.
The outer fixture should additionally observe actual TOAST ownership/index
dependencies, exact native ACL, original/source/restore all rows and
unselected counter/certificate state with an independent oracle.
No database setup or engine execution was performed by this patch.
