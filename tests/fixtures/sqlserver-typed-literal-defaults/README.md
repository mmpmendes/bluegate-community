# F1-03 SQL Server finite typed DEFAULT literal/effect families

**Closed structural contract; no native or Web execution performed.** This
is independent of the signed/zero int/bigint native driver and does not
change a gate, existing SQL exporter, provider selection or Web executor.
The parser accepts one native ScriptDom literal AST (parenthesized, with at
most one unary sign for a numeric token). No arbitrary SQL, function,
CAST/CONVERT, arithmetic, subquery, implicit type conversion or rounding.
The observed definition hash and canonical *typed* rendering are separate:
exact actual source/target catalogue deparser, type and dependency evidence
are required before application. F1-04 expression support must independently
prove the native expression AST, result type/value, determinism and
dependencies; it may reuse this contract for literal leaves, not bypass it.

Offline selector:

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --typed-literal-default-offline
```

## Phased native reference cases

Use pinned SQL Server 2022 labelled disposable source and target, different
markers and independently restored target backup. Capture actual native
column type/schema/system and user type IDs, length (bytes vs declared
Unicode code units), precision/scale, collation including codepage/encoding
and relevant native collation semantics, exact named DEFAULT association
and raw native expression (do not guess parenthesization). Verify an
independent actual writer, complete metadata, unchanged security/roles,
dependencies, trigger safety, exclusive maintenance and same transaction
locks. Source/target equal existing column type/ordinal/nullability and
all unselected objects. No grants by product, no substitute owner or
arbitrary input SQL.

| Family | Proposed first native literal reference cases | Negative / next-phase boundaries |
|---|---|---|
| tinyint | 0, 255 | -1, 256 |
| smallint | -32768, zero, 32767 | -32769, 32768 |
| int / bigint | signed, zero, min/max; canonical integral numeric deparser form | overflow, casts/functions (current native integer driver remains separate) |
| bit | 0, 1 | -1, 2, string truthiness conversion |
| uniqueidentifier | all-zero, all-F, one mixed hexadecimal canonical string | shortened, braces, malformed or extra trailing characters (no SQL conversion truncation) |
| varchar | finite ASCII empty, apostrophe, trailing spaces, exact length; ordinary known collation | non-ASCII and national string conversion not yet in this first proof scope |
| nvarchar | genuine N-prefixed Unicode, empty, Å/漢, supplementary scalar, apostrophe, trailing spaces, code-unit boundary | lone surrogate, capacity exceeded, non-national literal |
| char / nchar | already exact declared width including explicit trailing spaces, genuine Unicode where national | shorter value requiring implicit padding remains a separate phase |
| varbinary | 0x, 0x00, 0x00AF, exact finite length | odd hex, overflow or string-to-binary conversion |
| binary | exact declared bytes | shorter/padded or truncated bytes not inferred |
| decimal / numeric | signed 0, -0.0001, max precision 38, exact integral and fractional digits, trailing zero reduction without value loss | excess nonzero fractional digits, precision overflow, exponent, approximate/CLR decimal conversion |
| date | 0001-01-01, 2024-02-29, 9999-12-31 with canonical invariant date rendering | invalid leap/date, language-dependent strings |
| time | scale 0 and 7, 00:00:00, 23:59:59.9999999 | rounding, 24:00:00 |
| datetime2 | precision 0/3/7, local ISO date/time including exact fractional precision, extrema | timezone coercion, rounding, language-dependent forms |
| datetimeoffset | precision 0/3/6/7, same local time and explicit offset, positive/negative offsets and ±14-hour boundary | implicit timezone, changed offset even if same UTC instant, invalid offset/UTC range |
| typed NULL | nullable only, distinct from empty string/bytes/zero | NOT NULL DEFAULT NULL not qualified here |

ASCII-only varchar/char, already exact fixed-width literals and finite
non-MAX forms are **first proof limits**, not claims that SQL Server
cannot represent other legal defaults. Later phase should observe actual
database/column codepage and collation, construct typed text literal with
native bytes, and prove exact byte roundtrip and semantic/length behaviour
in that native context; then qualify non-ASCII varchar. Qualify
char/nchar/binary padding/truncation separately through exact native byte
postconditions (reject lossy truncation). Unicode N-prefixed nchar/nvarchar
already uses actual UTF-16LE units, not ASCII or code-point approximation.
Control characters, invalid Unicode and implicit national/non-national
conversions remain out of this first scope.

Repeat each representable family across the *separate* effects:

1. Add a named DEFAULT on an equivalent existing column with no prior
   default: all historical values and NULL preserved; default only affects
   omitted/future DEFAULT values.
2. Replace an existing same-type named DEFAULT with a different exact
   literal: explicit DROP/ADD sequence under one transaction, preserve all
   old values and NULL, prove the exact new constraint identity/association.
3. Append nullable column with named DEFAULT: all historical new-column
   values are NULL, regardless of literal; no WITH VALUES inferred.
4. Append required column with named non-NULL DEFAULT: every old row
   exposes the exact declared typed literal; bind specific historical-effect
   confirmation to complete pre-write row witness and row count; reject
   missing or stale consent even for empty tables.

For each case, populate source/target with different historical data,
including duplicates and distinguishable multi-column tuples. Before,
after and independent rollback/committed observations use complete
ordered row tuples, max 10,000 rows / 8 MiB framed payload, native typed
value formats (not per-column independent sets): exact raw variable/fixed
native text/binary bytes, exact signed integral value, bit, GUID, full
unscaled numeric coefficient plus scale, invariant date/time or local
timestamp including original datetimeoffset offset. Confirm explicit,
omitted and DEFAULT future inserts in separate rolled-back native
transactions, preserving old rows. Explicit NULL stays NULL only where
nullable; required rejects it. Reject if any selected or unrelated
catalogue/data/ACL, native type/shape or expected value differs, preserve
independent backup and source, and verify rollback. Document source/target
deparser differences rather than infer lexical equality from typed value.

An actual locked native writer, independent logical/native/physical
readback, effect acknowledgement in the normal Web approval route and
real regression evidence are still needed per representative subset.
Offline parsing, canonical values and row-witness tests are not native
catalogue completeness, transaction validation or Apply eligibility.
