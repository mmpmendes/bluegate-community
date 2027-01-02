# F1-03 remaining finite SQL Server existing DEFAULT NULL fill

The previous broad typed Web gate covers the original eleven native-proven
families. The remaining five kinds (VARCHAR, CHAR, NCHAR, BINARY and NUMERIC)
are not added to `SqlServerTypedNullFill.WebQualified` in this candidate.
Single ADD DEFAULT, mixed append, direct NULL/NOT NULL, legacy and signed
integer paths, and MAX ROW_OVERFLOW physical confirmation remain unchanged.

The new isolated remaining cohort exercises seven positive cases: VARCHAR
and CHAR on independent CP1252 and UTF8 collation profiles, NCHAR with an
exact supplementary-character literal and actual native right padding
of short historical data, fixed BINARY with zero-padded historical data, and
exact scaled NUMERIC. Each existing named non-NULL literal already fits
exactly; fixed values requiring implicit padding as DEFAULT, numeric rounding,
and unsupported non-ASCII nonnational DEFAULT remain rejected (five
negative cases). Historical explicit values may be non-ASCII in the native
column codepage; full native bytes, lengths, duplicate whole tuple
multiplicity, original named DEFAULT association and codepage, CHECK where
the native typed fixture has one, ACL, complete heap/partition/allocation
identities, unrelated objects, counters, source and independent restored
backup are checked. Expected filled data is constructed from the entire
original row multiset and the exact native same-type literal reference,
without data predicates that manufacture unrelated statistics. Independent
future omission, explicit DEFAULT, explicit value and rejected explicit NULL
probes retain exact committed graph and data. A separate complete global
statistics inventory preserves all unrelated native statistic identities,
allows only the existing precisely selected automatic-statistic profile
after commit and leaves source/backup unchanged; the existing product
transaction witness (unchanged) verifies the exact optimizer statistic
identity at UPDATE and permitted rollback residue.

The prior broad native fixture used to require the entire global typed gate
false, which is no longer accurate for the already proven families. The
disposable driver remains pinned to known names, principals, endpoints,
exact typed literal and effect digest and opaque non-executable proposal;
it does not call normal Web Apply. It now supports rerunning proven families
as well as the new exact cohort. The original broad native/Web default
cohorts stay unchanged. New Web `--scope broad-remaining` checks the plain
ordinary shape and required historical consent, separate writer and known
rollback/commit result; an unexpected MAX physical consent is refused
before dispatch. Both fixtures support explicit per-case selection and
optional proven read-only snapshot batching.

## Exclusive disposable qualification

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_TYPED_NULL_FILL_ONLY=1 python3 -B -u tests/security/sql_broad_existing_default_fill_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --scope remaining --batch-snapshots
BLUEGATE_F1_EXISTING_DEFAULT_FILL_WEB_ONLY=1 python3 -B -u tests/security/column_existing_default_fill_normal_web.py --engine SqlServer --scope broad-remaining --mode closed --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
```

The same Web command with `--mode admitted` is reserved for a separately
reviewed gate candidate after all remaining families' exact native proofs.
Repeat `--case <manifest-name>` for isolated trials if necessary. Retain
exact native and Web receipts. Respect exclusive lab, disk and RAM guards.
No native or Web lab was run on the preparation branch and no product
admission or unrelated operation was changed.
