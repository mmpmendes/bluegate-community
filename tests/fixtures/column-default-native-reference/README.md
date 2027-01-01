# F1-03 — native literal DEFAULT family reference

Independent native reference, not typed executor or ordinary Web admission. No production access, data repair, arbitrary SQL, reconstruction, product gate change or weakening. Six fixed literal families per engine: bit/boolean, GUID/UUID, Unicode/text, binary, high precision numeric (38,6 SQL Server; 40,6 PostgreSQL), timezone-aware temporal.

Fresh ordinary writers and read-only readers, explicit table/column grants, independent restored target and unrelated indexed witness. Native omission in a source with the final declarations provides independent typed literal bytes. Target starts with three old tuples including duplicate and NULL old values. The oracle interprets no arbitrary SQL, copies no source rows and never uses CLR decimal.

Per case:
1. Reject insufficient reader and a required column without DEFAULT on nonempty table (no invented value).
2. Required ADD DEFAULT trial/rollback; a later duplicate-column native failure also rolls back the entire first ALTER; commit and verify exact historical literal appended, old tuple values and ACL preserved.
3. Nullable ADD without DEFAULT leaves old rows NULL. SET DEFAULT separately affects only future omission: trial/rollback, commit, old NULLs still NULL.
4. SQL Server has a distinct explicit nullable ADD DEFAULT WITH VALUES trial/rollback/commit. PostgreSQL records the native catalog difference: existing rows may use attmissingval after ADD DEFAULT while a separately applied SET DEFAULT has current pg_attrdef but no historical missing value. Source created with DEFAULT has no existing-row missing-value marker.
5. Native final declaration compared against source, exact omission probe rolled back, old values preserved; selected native relation identity and storage observations, unrelated objects/index, ACL/roles, marker, independent source/restored target unchanged.

Only representative native literals; no claim of exhaustive types, no claim of no heap rewrite from unchanged identifiers. Unexecuted tests are not proof.

Offline:
```sh
PYTHONDONTWRITEBYTECODE=1 python3 -B -m unittest discover -s tests/security -p test_column_default_native_reference.py
python3 -B tests/security/column_default_native_reference.py --engine SqlServer --manifest
python3 -B tests/security/column_default_native_reference.py --engine PostgreSql --manifest
```

After exclusive labelled disposable Docker slot, frozen candidate and resource verification:
```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_COLUMN_DEFAULT_NATIVE_ONLY=1 \
 DB_SECURITY_DOTNET=/m_data/db-compare-work/tools/dotnet10/dotnet \
 PYTHONDONTWRITEBYTECODE=1 python3 -B -u tests/security/column_default_native_reference.py \
 --engine SqlServer --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```
Use PostgreSql and BLUEGATE_PG_COLUMN_DEFAULT_NATIVE_ONLY for PG. Optional repeated --case filters the fixed manifest without rerunning passed cases. Receipt records exact product source, fixture hash, native observations, counts and full restored Docker inventory. No connection secrets.
