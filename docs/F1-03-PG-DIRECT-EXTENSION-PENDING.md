# PostgreSQL direct nullability remaining broad families (closed)

The remaining selected types `smallint`, `character(n)`, unlimited `character varying`, and implicit precision `time`, `timestamp`, `timestamptz` use the existing stronger broad native binary-send observer, including stable selected logical `pg_attver`, changed actual selected attribute `xmin`/`ctid`, unchanged sibling native revisions, exact raw metadata, physical heap/TOAST and ACLs. The extension has a separate false `DirectNullExtensionWebQualified` gate. The selected smallint routes through broad rather than basic evidence; other basic/broad/admitted types are unchanged. Existing siblings and complete rows are not converted. The fixture proves exact canonical declaration, including distinction between implicit precision and explicit `(6)`.

Run the closed native candidate with the existing exclusive disposable lab restrictions and a frozen Release build:

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
export DB_SECURITY_DOTNET=/path/to/dotnet
export DB_SECURITY_TMP=/path/to/disposable-lab-root
BLUEGATE_PG_BROAD_DIRECT_NULL_NATIVE_ONLY=1 \
python3 -B tests/security/pg_broad_direct_null_typed_native.py \
  --candidate "$PWD" --src "$(git rev-parse HEAD:src)" \
  --case bg_broad_null_smallint_set --case bg_broad_null_smallint_drop \
  --case bg_broad_null_char_set --case bg_broad_null_char_drop \
  --case bg_broad_null_varchar_unbounded_set --case bg_broad_null_varchar_unbounded_drop \
  --case bg_broad_null_time_implicit_set --case bg_broad_null_time_implicit_drop \
  --case bg_broad_null_stamp_implicit_set --case bg_broad_null_stamp_implicit_drop \
  --case bg_broad_null_tz_implicit_set --case bg_broad_null_tz_implicit_drop
```

Require ten driver PASS lines for each of the 12 cases and independent native readback, ACL, physical, sibling revision, source/restore and inventory checks. On an independently prepared Web trial candidate after native success, enable only the extension Web gate and validate the assertions for its newly admitted scope. Run:

```sh
BLUEGATE_F1_DIRECT_NULL_WEB_ONLY=1 \
python3 -B tests/security/column_direct_null_normal_web.py \
 --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" \
 --engine PostgreSql --scope pg-direct-extension
```

Require all 12 selected positive cases and all 3 incompatible/PK/identity negatives, terminal `pg_broad_direct_commit_verified`, complete row/ACL/physical/revision/source/restore checks, and exact inventory cleanup. Existing `--scope families` continues to mean the original 18-case broad cohort, not this extension. No native or Web admission asserted here; the extension gate remains false. Typmod range is supported by existing native type parser, but concrete `character(12)` is the fixture. The additional empty-required append and mixed default suffix paths require their own checks; this does not change those gates.
