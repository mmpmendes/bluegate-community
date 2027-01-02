# Closed multi-column DEFAULT append native qualification

This driver is not ordinary Web Apply. It must run only with independent, labelled
disposable SQL Server 2022 source, target and restored-backup clusters, a distinct
ordinary dbcmp_reader, a legitimate non-owner/non-sysadmin dbcmp_writer
with existing ALTER/SELECT/UPDATE (required-history cases) and complete metadata
visibility. Both sides use database dbcmp; compare reader and writer are distinct.
Do not grant rights to an existing user database. Restore the actual target backup
on a physically distinct disposable SQL Server instance before the trials.

    BLUEGATE_SQL_MULTI_DEFAULT_APPEND_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1 dotnet tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll --multi-default-append-native-lab

JSON on stdin: source, target, writer connection strings (only labelled local
relay endpoints), table, ordered columns, sourceMarker, targetMarker, expectedRows,
expectedRequiredCells, expectRejected. Each database has exactly one
dbo.bg_identity_lab_marker(marker varchar(64)) with a fresh distinct lowercase
hex marker. Never log credentials, endpoints or marker values. Freeze source and
driver hashes; exact inventory must persist.

## Fixed case matrix

| Table | Original columns and local graph | Selected source suffix | Expected effect (3 target rows) |
|---|---|---|---|
| bg_multi_default_mixed | id bigint IDENTITY(10,1) NOT NULL, n int NULL; named nonclustered PK(id), IX(n) | tail_default int NULL named DEFAULT(-7), tail_required_unicode nvarchar(12) COLLATE Latin1_General_100_CI_AS_SC NOT NULL named DEFAULT(N'Å漢 '), tail_required_big bigint NOT NULL named DEFAULT, literal -9223372036854775808; tail_plain varbinary(8) NULL. Source has later tail_later bit NULL named DEFAULT(1) unselected. | 3×2=6 required historical cells, other two new columns NULL; no creation of later column/default |
| bg_multi_default_nullable | id int NOT NULL, duplicate target tuples | tail_bytes varbinary(8) NULL named DEFAULT(0x00ff); tail_date date NULL named DEFAULT('20240229'); tail_bit bit NULL named DEFAULT(1) | 0 required cells, all 9 new historical cells NULL, future omitted values evaluate exact defaults |
| bg_multi_default_required | id int NOT NULL, n int NULL, duplicate whole tuples and old NULL in n | tail_decimal decimal(38,6) NOT NULL named DEFAULT(-99999999999999999999999999999999.999999); tail_offset datetimeoffset(7) NOT NULL named DEFAULT('2024-02-29T12:34:56.1234567+03:00'); tail_guid uniqueidentifier NOT NULL named DEFAULT('ffffffff-ffff-ffff-ffff-ffffffffffff') | 3×3=9 required historical cells, each typed literal exact, all old tuples and NULL preserved |
| bg_multi_default_gap | id bigint NOT NULL | source has tail_a int NOT NULL named DEFAULT(7), tail_b int NULL named DEFAULT(1), tail_c int NULL; request tail_b,tail_c (skips first ordinal) | rejected before dispatch |
| bg_multi_default_expression | id bigint NOT NULL | tail_a int NULL named DEFAULT(ABS(7)), tail_b int NULL named DEFAULT(1) | rejected before dispatch; expression not an admitted literal |

Source historical rows deliberately differ from target. Preserve old identity
allocator and local object physical IDs, partition/hobt, every original column's
native definition/ordinal, every old tuple including duplicates/NULL, exact ACL,
named new DEFAULT association and ordinal. Target expected parent projection keeps
unselected later source constraint absent. Verify selected SQL and one combined
effect hash binds the total old row count, historical required-cell count, per-column
typed literal digests, old and expected full tuple witnesses, and independent actual
native review digest. Reject incomplete/mismatched effect or reuse. Force rollback
after verified typed DDL, independently read exact baseline, capture fresh review,
commit, independently read exact projected target and prove recompare. A failed
native check remains unqualified; don't normalize away actual differences.

Positive driver expects 7 PASS lines; negative driver expects 3. Independent
oracles should query complete ordered tuple native bytes (not SQL text or isolated
column multisets), source and independent restored target, actual default
association by sys.default_constraints parent_column_id and sys.columns.default_object_id.
For each admitted new DEFAULT evaluate an omitted-value row in an independent
rolled-back transaction and compare exact native typed value; prove no persisted
probe and preserve existing allocator state (avoid sequence/identity advancing
probes on old IDENTITY fixtures unless a separate disposable clone is used).
No proof of no physical rewrite follows from partition/hobt identifiers alone.
