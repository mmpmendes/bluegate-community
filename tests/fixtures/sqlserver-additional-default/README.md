# Closed additional scalar DEFAULT native gate
No product application gate enabled. The native fixture is disposable only.
Use SQL Server 2022 independent source/target/restore clusters. Each source
fixture is dbo.<table>(seed bigint NOT NULL,n <type> NULL|NOT NULL CONSTRAINT
DF_<table> DEFAULT (<literal>)); target has only the same local seed column.
Use actual reader dbcmp_reader and distinct ordinary dbcmp_writer, complete
metadata permissions, ALTER + SELECT and (required) UPDATE established before
fixtures, no explicit dbo/table ACL, no triggers/modules/synonyms/stats or
other dependencies. Both database names dbcmp, independent local loopback
relays, unique markers dbo.bg_identity_lab_marker (one marker row per DB).
Keep two source rows with non-default values and distinct target old rows
including duplicate seeds. Actual independent restored backup must remain
exact; check source values not copied, both positive rollback and commit,
selected literal effects and native type/precision/codepage, unrelated
physical/catalog/permissions and independent true allocator witnesses.

| Name suffix | Type | required literal | nullable literal |
|---|---|---|---|
| real | real | -1.25 | 16.5 |
| float | float(53) | 9007199254740992 | -1024.125 |
| money | money | -922337203685477.5808 | 0.0001 |
| smallmoney | smallmoney | 214748.3647 | -214748.3648 |
| datetime | datetime | '1753-01-01T00:00:00.010' | '2024-02-29T23:59:59.990' |
| smalldatetime | smalldatetime | '2079-06-06T23:59:00' | '1900-01-01T00:00:00' |
| vmax | varchar(max) COLLATE Latin1_General_100_CI_AS_SC | 'ASCII '') ' | '' |
| nvmax | nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC | N'Å漢𝄞 ' | N'尾' |
| bmax | varbinary(max) | 0x00AF | 0x |

Names exactly bg_ad_<suffix>_req and bg_ad_<suffix>_null. Additional negative
required fixtures bg_ad_round_real (real, 0.1), bg_ad_round_dt (datetime,
'2024-01-01T00:00:00.003'), bg_ad_expr (money, ABS(-7)) may be accepted by
the SQL Server engine but must be refused by the initial exact literal
scope. The literal's source catalog spelling is re-parsed; exact target
catalog deparser spelling is independently checked after mutation. Any
native difference is a rejection, not a proof of equivalence.

Driver:
BLUEGATE_SQL_ADDITIONAL_DEFAULT_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1
dotnet tests/DbCompare.SqlServer.Tests/bin/Release/net10.0/DbCompare.SqlServer.Tests.dll --additional-default-native-lab
One JSON line stdin: source, target, writer, table, sourceMarker,
targetMarker, expectRejected. Requires 6 PASS for each positive, 3 PASS
for each negative. Negative cases do not dispatch. Driver uses actual
native transaction, existing lab identity/permission/trigger locks and
independent readback; operator/harness must additionally provide restored
backup and further native independent row oracle.

First scope preserves exact binary-rational inputs without approximate
rounding, scaled money, datetime input exactly representable in 1/300
second units, smalldatetime whole-minute inputs and bounded complete MAX
payloads. Nonrepresentable literals and arbitrary expressions are separate
unqualified future scopes. MAX is not silently truncated to a short type or
prefix; per-cell DATALENGTH plus complete native bytes, joint bounded witness.
No claim that all legitimate native approximate conversions are impossible.
