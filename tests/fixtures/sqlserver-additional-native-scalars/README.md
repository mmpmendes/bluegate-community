# F1-03.1 remaining SQL Server ordinary native scalar descriptors

**Closed provider-local model; no native tests executed, no new Apply
gate, no changes to Core, common adapters or existing scalar writers.**
The SQL-only vocabulary deliberately does not equate SQL IEEE/legacy
types to PostgreSQL equivalents. MAX uses the existing typed Core
unbounded scalar shape, with independent SQL native storage/codepage and
actual length evidence.

Offline selector:

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --additional-scalar-offline
```

## First native reference plan

Use pinned SQL Server 2022, distinct labelled disposable source/target
and independently restored actual target backup, fresh markers and
ordinary distinct reader/writer. Capture actual sys.columns system and
user type IDs, native column ordinal, max_length, precision, scale,
nullable, exact collation/codepage and raw provider catalogue definition;
reject metadata absence, aliases/user-defined types, special/nonordinary
columns or simultaneous incompatible changes. Provider must separately
prove physical scope, native dependencies, permissions and exact
transactional observations before any future admission.

| Native storage profile | First descriptor scope | Representative native input/readback probes |
|---|---|---|
| REAL / FLOAT(53) | canonical observed real (4 bytes, precision 24), float (8 bytes, precision 53), scale 0 | actual metadata for REAL and FLOAT(1/24/25/53); negative/positive zero, positive/negative finite values, representable adjacent IEEE bits, small/subnormal and boundary magnitudes **as actually accepted and observed**; rejected nonfinite inputs not inferred as supported |
| MONEY / SMALLMONEY | exact native 4-decimal scale; money signed 64-bit scaled domain, smallmoney signed 32-bit scaled domain | money -922337203685477.5808 / 922337203685477.5807, smallmoney -214748.3648 / 214748.3647, signed unit 0.0001, zero; observe native input rounding/overflow separately, no rounding in witness |
| DATETIME | native 8-byte storage profile, precision 23/scale 3; actual stored signed days since 1900 and ticks of 1/300 second | actual 1753-01-01 lower date, end-of-day 9999-12-31 last native tick, input fractions around 0.001/0.002/0.004/0.005/0.007 seconds and end-of-day rollover; record actual native representation, do not derive stored ticks by rounding a CLR millisecond getter |
| SMALLDATETIME | native 4-byte profile, precision 16/scale 0; actual unsigned days 0..65535, minutes 0..1439 | 1900-01-01, 2079-06-06 boundaries; input seconds around 29.998/29.999 and rollover, record actual native rounding, do not assume input string minute precision |
| VARCHAR(MAX) | observed max_length=-1, collation/codepage, native byte domain ≤2,147,483,647 | empty, NULL, trailing spaces, 8,001+ bytes, two values with same 8,000-byte prefix and different final byte, native codepage 1252 vs UTF-8 representative bytes; codepage-specific input/roundtrip proof required |
| NVARCHAR(MAX) | observed max_length=-1, collation/codepage, actual even byte domain ≤2,147,483,646 (1,073,741,823 UTF-16 units) | empty, NULL, genuine Unicode and supplementary characters, trailing spaces, data beyond 4,000 units, raw UTF-16 units preserved; invalid/unpaired native units, if observed, stay raw bytes, never silently normalize |
| VARBINARY(MAX) | observed max_length=-1, no collation/codepage, actual byte domain ≤2,147,483,647 | empty, NULL, zero bytes, 8,001+ bytes, >8 MiB actual value deliberately rejected by initial witness bound rather than truncated |

REAL/FLOAT(n) declarations can undergo native normalization. Verify the
actual sys.types/sys.columns IDs and precision for all representative
declared n; only these explicitly observed canonical profiles are
represented, and do not infer exact authored n from storage precision.
Neither approximate numeric width changes nor monetary/legacy temporal
conversions are admitted by this descriptor. There is no implication
that REAL equals PostgreSQL real, MONEY equals decimal, DATETIME equals
datetime2, or same raw byte length implies common semantics.

## Native witness modes and exactness

Use explicit version/type/projection identity bound to each native
observation, equality only within the exact same declared shape,
projection, SQL native metadata and codepage. Independent proof of native
projection identity must precede use of its digest.

- **Opaque native storage:** actual complete native binary projection,
  fixed expected width, not assumed byte ordering/layout across native
  SQL versions. No inferred interpretation of opaque binary.
- **IEEE typed observation:** native GetFloat / GetDouble on verified
  actual type; canonical big-endian bits from the getter, preserving
  sign-of-zero and adjacent representable bits that were actually stored;
  initial finite domain only. Do not confuse these typed bits with the
  engine's CONVERT(varbinary, value) representation, even if bytes
  happen to be identical.
- **Exact native money:** actual GetSqlMoney four-decimal value into
  signed unscaled 64/32-bit integer, no approximate or rounded
  conversion. Native getter precision/scale/type and actual raw
  representation separately verified if using native storage mode.
- **Legacy stored chronons:** independently observed native day and
  1/300-second ticks (datetime) or minute units (smalldatetime), validated
  day/unit bounds. Qualify native storage decoding/projection before
  providing these units; never reconstruct from a rounded CLR DateTime
  millisecond observation. Input-to-stored rounding is a separate native
  experiment. Raw mode may separately compare complete opaque bytes.
- **Complete MAX native bytes:** independently observe actual
  DATALENGTH(col) (64-bit) and native CONVERT(varbinary(max),col).
  Do not use varbinary(8000), a string getter/text decoding, checksum/prefix,
  or sample. Read via bounded sequential native byte stream, verify
  complete exact observed length and stop before allocation/read if over
  allowed byte budget. NULL has independent marker; empty is zero-length
  non-NULL. Actual SQL MAX domain does not imply the product witness can
  store all native lengths. Initial explicit bound is 10,000 complete
  rows and 8 MiB framed total; excess rejected, never truncated, shortened
  or falsely equal. Unicode native byte equality checks even length and
  exact units; nonnational text retains actual native codepage/collation
  identity, then independently qualify input/byte roundtrip before broader
  text operations.

Compare complete ordered row tuples preserving duplicates and NULL vs
empty; include rows with identical independent column multisets but
swapped values, tail drift beyond 8,000 bytes, wrong projection identity,
wrong type ID/collation/codepage, short read with larger DATALENGTH,
legacy adjacent native ticks, changed IEEE bits and scaled money unit.
Capture before/after under actual reviewed lock for any future operation,
confirm original source, unrelated objects, ACL/owner/roles and restored
backup unchanged. Prove each operation independently (creation, append,
nullability, defaults, exact native widening if any), including rollback,
native postcondition and normal Web review/confirmation; this scalar
descriptor and same-shape witness do not activate those operations.

## Isolated executable native reference (not yet executed)

After Release build and reservation of exclusive disposable Docker resources:

```sh
BLUEGATE_SQL_ADDITIONAL_SCALAR_NATIVE_ONLY=1 BLUEGATE_LAB_TERMS_ACCEPTED=1 \
  python3 -u tests/security/sql_additional_scalar_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

The wrapper provisions fresh source/target and physically independent
backup restore, with the same ordinary explicit object owner and distinct
read-only login. The test driver binds actual provider catalog and independent
sys.columns/codepage metadata, records typed IEEE, money and legacy temporal
observations separately from complete raw binary projections, and compares
all projections across three endpoints. SQL independently hashes each full
cell and its DATALENGTH and then each ordered tuple; the driver reproduces
the independent oracle from received bytes. Duplicate rows, NULL, empty MAX,
and payloads >8000 bytes are included, with explicit truncation/count controls.
No product gate or mutation path is enabled. The fixture is pinned to SQL
Server 2022; the native test must pass on a reserved bench before any
qualification statement.
