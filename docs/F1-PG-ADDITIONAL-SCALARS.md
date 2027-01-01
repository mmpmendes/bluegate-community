# F1-03 — additional PostgreSQL ordinary scalar descriptors

Pure, closed native PostgreSQL 17 scalar representation and exact tuple
witness, independent of existing common Core enum and approved routes.
No SQL generator, Apply gate, widening/cast equivalence or DEFAULT support
is introduced here. The additional native descriptor reuses the already
defined native base-type/send observation structure; the mixed table
witness also admits previously modelled pinned types through the existing
broad native declaration contract.

| Type | Native canonical identity and binary-send payload |
|---|---|
| REAL | Built-in OID 700, float4, typmod -1, 4-byte by-value, float4send, exact IEEE bit token. |
| DOUBLE PRECISION | Built-in OID 701, float8, typmod -1, 8-byte by-value on pinned native architecture, float8send, exact IEEE bit token. |
| TIME WITH TIME ZONE | OID 1266, timetz, exact implicit/-1 or explicit 0–6 fractional precision, 12-byte by-reference native send: int64 local microseconds and int32 seconds west of UTC. |
| INTERVAL | OID 1186, interval, 16-byte by-reference native send: int64 microseconds, int32 days and int32 months. Exact canonical typmod field mask and fractional precision. |

Float classification reads exponent/sign/fraction **without constructing**
a CLR float/double. Finite/subnormal, positive and negative zero, signed
infinities, quiet and signalling NaN bit patterns are distinct. The witness
retains whatever bits the actual native send produces. It does not promise a
NaN payload supplied by a client will survive SQL parsing or native storage
unchanged. No floating arithmetic or approximate equality is admitted.

Timetz keeps both actual local time (including legal 24:00) and native
signed seconds-west offset (strictly within ±16 hours); it never converts
to UTC-normalized time, a named timezone, or a date. Two different native
time/offset pairs remain distinct even if their UTC-equivalent time agrees.
Explicit precision is checked against native microsecond granularity.

Interval retains separate signed months, days and microseconds, including
mixed signs. It does not normalize 30 days to a month or 24 hours to a day.
Packed typmod exact range mask and precision are validated against
canonical format_type. Ordinary fields YEAR, MONTH, DAY, HOUR, MINUTE,
SECOND and all standard ranges plus full range are modelled. Fields
below the declared lowest field must be exactly representable; higher
components are not incorrectly forbidden (e.g. INTERVAL DAY can retain
months). All three native minimum/maximum values together encode the two
interval infinities and remain distinguishable from a finite extreme.
No interval arithmetic or rewrite/precision widening claim.

The mixed native tuple witness binds ordered column/namespace identities,
exact native type and send identity (including typmod), raw definition
digest and binary NULL/value tags. It retains duplicates, row associations,
signed-zero and NaN payloads, timezone displacement and interval component
bits; independent read order does not matter. It refuses malformed
additional tokens, non-bytes, cross-type comparisons, unknown send functions,
wrong native widths, NULL in a required column and explicit row/byte bound
overflow (no sampling/truncation). Equal typed bytes after a nullability-only
metadata change can be compared, but proof does not replace complete
native observation/lock/owner evidence or qualify any operation.

## Native reference plan (not yet executed)

Use pinned PostgreSQL 17.12 labeled disposable source/target/restore with
distinct ordinary writer and metadata reader. Independent native read-only
reference should obtain exact `pg_type`, `pg_attribute`, `pg_proc`,
`format_type`, native OID/typmod/width/by-value/storage/namespace,
send routine signature/identity, and version/physical attributes. Capture
`float4send`, `float8send`, `timetz_send`, `interval_send` as BYTEA,
not driver float/datetime/interval conversions. Query same complete tuple
using native hex output as independent oracle. Example **synthetic** probe:

```sql
SELECT pg_catalog.encode(pg_catalog.float4send('-0'::real),'hex'),
       pg_catalog.encode(pg_catalog.float8send('NaN'::double precision),'hex'),
       pg_catalog.encode(pg_catalog.timetz_send(TIME WITH TIME ZONE '24:00:00+15:59:59'),'hex'),
       pg_catalog.encode(pg_catalog.interval_send(INTERVAL '1 month -2 days 3.123456 seconds'),'hex');
```

Do not assume float zero/NaN bit preservation from input text: report
actual engine tokens and classify them. Verify float +/-zero, +/-infinity,
NaN, subnormal and ordinary finite values, both widths; native binary
receive inputs with differently signed/payload NaNs only in a separately
owned test harness if architecture permits, with raw measured send
rather than synthetic catalog manipulation. Include native timetz
24:00, positive/negative fractional offsets, both implicit and explicit
precisions, same UTC-equivalent local pairs. For interval show positive/
negative/mixed components, same approximate duration but distinct
month/day, explicit range/precision declarations, native +/-infinity and
values at legal extreme component boundaries.

For future ADD or direct nullability trials, bind the independent type and
complete row witness to actual before/after affected and unrelated metadata,
native table/TOAST/ACL/role identity, locks, exact source/destination and
restored before-image. Test explicit native creation/ALTER, rollback, commit,
readback, NULLs and duplicates, insufficiency/concurrent change. No current
native execution or gate inference.

Official references: [PG17 numeric types](https://www.postgresql.org/docs/17/datatype-numeric.html),
[date/time types](https://www.postgresql.org/docs/17/datatype-datetime.html),
[native type catalogue](https://raw.githubusercontent.com/postgres/postgres/REL_17_STABLE/src/include/catalog/pg_type.dat),
[float network sends](https://raw.githubusercontent.com/postgres/postgres/REL_17_STABLE/src/backend/libpq/pqformat.c),
[timetz binary receive/send](https://raw.githubusercontent.com/postgres/postgres/REL_17_STABLE/src/backend/utils/adt/date.c),
[interval binary and typmod implementation](https://raw.githubusercontent.com/postgres/postgres/REL_17_STABLE/src/backend/utils/adt/timestamp.c),
[field mask definitions](https://raw.githubusercontent.com/postgres/postgres/REL_17_STABLE/src/include/utils/datetime.h),
[interval and timezone native limits](https://raw.githubusercontent.com/postgres/postgres/REL_17_STABLE/src/include/datatype/timestamp.h).

Offline selector: `--additional-scalar-offline`.

### Native read-only qualification fixture

After the locked Release build, run the isolated disposable reference (exclusive Docker slot):
```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_ADDITIONAL_SCALAR_NATIVE_ONLY=1 \
python3 -B tests/security/pg_additional_scalar_typed_native.py --candidate <frozen-root> --src <HEAD:src>
```
This uses three separate PG17.12 clusters and independently restored target,
actual pinned catalogue/send metadata, full read-only tuple capture with
explicit count, independent native SQL hex oracle and five driver PASS
lines. Native inputs exercise signed zero, NaN, ±infinity, timetz offsets
(including 24:00), interval mixed fields, field precision and range,
duplicates and NULL associations. Negative malformed tokens and altered
row multiplicity are offline controls on those actual native observations.
No public operation gate is opened. No application of ADD or ALTER is
claimed. Native fixture execution remains pending until a reserved slot.
