# F1-03 broad typed DEFAULT — closed native append driver

**Prepared and tested offline, not executed on native engines.** This
independent driver depends on the closed finite literal/effect contract
(`SqlServerTypedLiteralDefault`). It does not modify the signed/zero
integer driver, generic adapter, Web execution or product gates. First
native scope: one finite typed column and explicitly named DEFAULT appended
after an existing ordinary bigint NOT NULL seed column in a one-column
dbo-owned independent heap. No old DEFAULT replacement, fill of historical
NULLs in existing columns, WITH VALUES, permission change or reconstruction.

Selectors (Release driver built from an exact clean frozen candidate):

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --typed-default-native-offline

BLUEGATE_SQL_TYPED_DEFAULT_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1 \
python3 -u tests/security/sql_typed_default_native.py \
  --candidate /path/to/frozen/checkout --src "$(git -C /path/to/frozen/checkout rev-parse HEAD:src)" \
  --case bg_td_bit_req --case bg_td_guid_req --case bg_td_nv_req
```

Omitting case filters runs all 17 fixed scopes. Required append cases:
`bg_td_bit_req`, `bg_td_guid_req`, `bg_td_nv_req`, `bg_td_bin_req`,
`bg_td_dec_req` (signed decimal(38,4) with 38 digits), `bg_td_date_req`,
`bg_td_time_req` (scale7), `bg_td_dt_req` (datetime2 scale3), and
`bg_td_dto_req` (explicit +05:30, scale6). Nullable append cases:
`bg_td_nv_null`, `bg_td_bin_null`, `bg_td_dec_null`,
`bg_td_guid_null`, `bg_td_bit_null`, `bg_td_date_null`.
Negative scopes: named constraint collision and expression DEFAULT
(`bg_td_collision`, `bg_td_expr`) must not dispatch any DDL.

The wrapper creates only labelled disposable SQL Server 2022 source,
target and independently restored actual target backup. Test writer has
ordinary database-level UPDATE/SELECT/ALTER rights **initially provisioned**
for native scope; no grants during review/execute. Distinct markers,
duplicate historical seed values, source explicit values different from
target and an unrelated identity counter already advanced. Native source
declaration is independently observed; never invent a deparser string.

The provider reuses existing independent heap/dependency/ACL/empty-stat
association observer, validates actual native system/user type IDs,
byte/declared-unit lengths, precision, scale, nullability, ordinal,
high-water and actual default identity/definition, collation and codepage.
The native observation uses exact SQL client getters (bit, Guid, date,
time, datetime2, datetimeoffset, SqlDecimal with all 38 digits); text and
binary use exact raw native varbinary projection, not decoded/normalized
strings. Capture complete old tuple multiset in locked SERIALIZABLE
writer transaction (10000 rows / 8 MiB bounded), preserve duplicate
multiplicity, ACL/roles/principals/counters. Required append binds exact
historical typed-literal effect and rejects missing or stale confirmation
even for zero rows; nullable append binds historical NULL and rejects
unrequested historical effect confirmation. Independent source/target
native re-observations before/after and guarded transaction, actual
rollback then fresh independent review and actual commit; independently
verify postconditions and fresh real comparison. Public gate remains false.

The wrapper additionally compares native selected columns/default
declaration, exact native default codepage, unchanged table identity,
historical seed multiplicity and same-type raw value bytes, source and
actual independent restore. It runs future omitted/DEFAULT/explicit/NULL
insertion probes in distinct rolled-back native transactions. For required
append old n values match the native typed literal exactly; nullable append
old n values must remain NULL. Requires six driver PASS lines per positive
case; three per closed negative; these expected counts are not results.

Unicode fixture collation is explicitly `Latin1_General_100_CI_AS_SC`,
and actual NVARCHAR default/value roundtrip is verified as UTF-16LE,
including supplementary and trailing units, not ASCII. Non-national
finite text in the typed-only observer remains first-scope ASCII with
native codepage 1252/65001 checks; this driver does not claim broader
varchar codepage qualification. Fixed-width padding remains separate, no
implicit conversions from arbitrary expressions. Later phases need
independent native proof for non-ASCII varchar and actual padding,
MAX/other scope, existing-column typed DEFAULT and same-type replacements.

Native receipt and subsequent separate normal Web approval/application
validation are required before marking any new family qualified.
