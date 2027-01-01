# SQL Server required empty suffix: closed native qualification

No public Web admission. Use disposable SQL Server 2022 (major 16, database compatibility 160, ordinary dbo heap, default PRIMARY), existing ColumnLab marker, independent source/target/restore, isolated reader/writer and backup. No Docker invoked by implementation. Never point the test-only selector at a user database.

Create only these fixed tables, with old prefix `id int NOT NULL, keep int NULL` (no identity, no explicit ACL, no DEFAULT, no triggers; existing independently named old nonclustered indexes may be tested in a separate fixture). Source always has one row with distinct id 99 and explicit tail values; target is initially empty except `bg_req_empty_nonempty` (one row 17,NULL). Source/target must have exactly equivalent old prefix; source ends with required tail(s):

- `bg_req_empty_one`, `bg_req_empty_nonempty`, `bg_req_empty_late`: `tail_int int NOT NULL`.
- `bg_req_empty_many`: `tail_unicode nvarchar(17) COLLATE Latin1_General_100_CI_AS_SC NOT NULL, tail_bytes varbinary(12) NOT NULL, tail_decimal decimal(18,4) NOT NULL, tail_offset datetimeoffset(3) NOT NULL, tail_guid uniqueidentifier NOT NULL, tail_bit bit NOT NULL`.

Use existing native backup/restore and full row/catalog/graph oracle. Source row values distinct from target; prove backup restored full *original* target before dispatch. Record complete source rows, all unrelated tables, selected native old prefix, IDs and permissions. Writer originally provisioned as separate ordinary login with effective ALTER, SELECT, INSERT and complete metadata, no owner or sysadmin. No changes to writer rights during tests. Request original user constraints, synthetic literal values only.

Driver reads one JSON input (case-insensitive properties): source,target,writer connection strings (loopback mapped ports dbcmp_reader/dbcmp_writer, database dbcmp); table, columns, sourceMarker,targetMarker (distinct synthetic hex markers); expectRejected true only for nonempty and late. Exact candidate build:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_REQUIRED_EMPTY_NATIVE_ONLY=1 \
  dotnet run --project tests/DbCompare.SqlServer.Tests -c Release --no-build -- --required-empty-append-native-lab
```

- one/many: 8 PASS each: exact independent markers; complete native zero-row review; actual ALTER + independent rollback; same fresh review; actual commit; independent exact recompare; omitted value rejected (SQL 515) and explicit valid values observed before rollback; independent source catalogue unchanged. Harness separately verifies source row bytes, target zero rows after commit/future probes, all source/target unrelated state and original restore, raw column bits/ordinals, absence of DEFAULT or identity, no extra commands, inventory cleanup and candidate/build hash.
- nonempty: 4 PASS; exact count one, refusal at review, independent unchanged physical catalogue and source. Harness checks one unchanged row and no added column.
- late: 5 PASS; first review while empty; fixed synthetic row committed by separate writer before original attempt; lock-first COUNT_BIG refuses, physical catalogue unchanged. Harness checks exact one late row, not discarded, no selected write, no source/unrelated change. This demonstrates deterministic pre-lock change, not concurrent network failure. Optional independent session blocked trying INSERT after writer TABLOCKX may be separately qualified, without timing assumptions.

The read-only row count is COUNT_BIG over the actual table, not a metadata estimate. The writer repeats it using TABLOCKX/HOLDLOCK in serializable transaction before native revalidation and exact dispatch. Existing data never filled. Any nonzero or missing count, ordinal gap, partial suffix, default/identity/generation, foreign/unknown dependency, incompatible local component or incomplete native observations remain closed.
