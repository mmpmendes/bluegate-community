# Closed additional native existing DEFAULT fill gate

No product path enabled. Use SQL Server 2022 disposable source/target/restore
clusters only: dbcmp reader, separate ordinary dbcmp_writer provisioned with
effective ALTER/SELECT/UPDATE and complete metadata before table creation,
known distinct actual loopback DB markers dbo.bg_identity_lab_marker. No
explicit selected dbo/table/column ACL, no indexes, triggers, dependencies,
special table or other column properties. Keep unrelated tables, counters,
ACL, source rows and independent restored backup exact.

For each of the following, create dbo.bg_af_<suffix>(seed bigint NOT NULL,
n <type> NOT NULL or NULL CONSTRAINT DF_bg_af_<suffix> DEFAULT (<literal>)).
Source is NOT NULL, target is NULL, both have identical named default.
Seed duplicate values in target including 2 selected NULL rows, nonempty
non-NULL row values and duplicate tuples. Source rows intentionally distinct.
Use complete native wire values/row multisets and actual DATALENGTH for all
MAX values, independent native allocation/partition/default identity oracle,
row permissions, source and restore unchanged. Test rollback restores the old
default/object/rows and independent commit matches exact selected projection.

| suffix | type | existing literal |
|---|---|---|
| real | real | -1.25 |
| float | float(53) | 9007199254740992 |
| money | money | -922337203685477.5808 |
| smallmoney | smallmoney | 214748.3647 |
| datetime | datetime | '1753-01-01T00:00:00.010' |
| smalldatetime | smalldatetime | '2079-06-06T23:59:00' |
| vmax | varchar(max) COLLATE Latin1_General_100_CI_AS_SC | 'ASCII '') ' |
| nvmax | nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC | N'Å漢𝄞 ' |
| bmax | varbinary(max) | 0x00AF |

Negative cases bg_af_round_real (real DEFAULT 0.1), bg_af_round_dt (datetime
DEFAULT '2024-01-01T00:00:00.003'), bg_af_expr (money DEFAULT ABS(-7)),
bg_af_no_null (money DEFAULT 7, no actual NULL). For first three use normal
NULL rows; last zero NULLs. These inputs may be legal SQL Server operations
but are deliberately outside this exact deterministic fill scope. No
mutation dispatched. Independent harness verifies full native rows and restore.

Driver:
BLUEGATE_SQL_ADDITIONAL_FILL_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1
dotnet tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll --additional-existing-fill-lab

JSON single stdin line source, target, writer, table, sourceMarker,
targetMarker, expectedNulls (2 positive), expectRejected (negative true).
7 PASS each positive, 3 PASS each negative.
Consent binds exact full historical tuple multiset, count and typed literal,
backup/maintenance and review. Only UPDATE selected NULL to existing DEFAULT,
verify exact affected count and historical post UPDATE, then ALTER same
native type/declared collation NOT NULL. Revalidate original named physical
default association, all native catalog, ACL, counters and selected table
layout before, between, after and independent committed/rolled-back state.
For MAX use non-null LOB witnesses already in target. These closed predicates
require exact observed partition and allocation unit identity; if native
engine legitimately changes this identity or refuses ALTER, report failure
and rollback; no claim of support before independently qualified native proof.
No arbitrary rounding, default expression, direct nullability fallback,
reconstruction, privilege grant, or implicit historical conversion.
