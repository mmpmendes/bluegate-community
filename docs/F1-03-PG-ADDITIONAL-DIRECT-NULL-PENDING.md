# PostgreSQL additional scalar direct nullability — closed qualification candidate

The four additional native scalar families (`real`, `double precision`, `timetz`, `interval`) now have a separate **closed** direct SET/DROP NOT NULL qualification path. This is not a product/Web admission, does not fill NULLs, does not alter DEFAULT and cannot be used for a generic fallback. A legitimate ordinary owner must be separately authenticated; source, target and actual independent restored target are reviewed, full binary-send tuple evidence is repeated under lock, only selected `attnotnull` and actual selected MVCC attribute revision may change. The stable native `pg_attver`, selected raw attribute except `attnotnull`, every sibling revision, heap/array/TOAST identity, role graph/ACL and raw unselected catalog state must remain exact. Existing shared ACL query is now reusable by actual relation OID and selected ordinal, with no synthetic common scalar mapping.

Offline selector: `--additional-direct-null-offline`. Native proof has twelve explicit fixture cases: `bg_extra_null_{real,double,timetz,timetz3,interval,interval3}_{set,drop}`. Both floating widths include signed zeros, infinities, observed NaN and duplicates; timetz includes native 24:00 and different offsets; interval includes mixed-sign components, infinities and declared range/precision. The independent Python harness captures actual native binary-send and physical/catalog/permission metadata, native sibling xmin/ctid and selected attnotnull/xmin/ctid; includes incompatible NULL, primary key and identity-bearing negative tables, rollback, commit, retained old data, no consent and insufficient writer controls, replay and fresh compare. It proves source and the actual independently restored target unchanged. Fixture defaults to all twelve cases; choose `--case` for explicit subsets.

```sh
export DB_SECURITY_DOTNET=/path/to/dotnet
export DB_SECURITY_TMP=/path/to/disposable-lab-root
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_PG_ADDITIONAL_DIRECT_NULL_NATIVE_ONLY=1 \
python3 -B tests/security/pg_additional_direct_null_typed_native.py \
 --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

Run only on a frozen locked Release candidate with the existing exclusive Docker/disk/memory guards. Ten driver PASS lines per positive case and every independent fixture check must pass; diagnose any genuine failure before admission. No real native fixture or normal Web execution has yet been performed for this path. After native qualification, a scoped normal Web review/dispatch and its actual Web fixture must be prepared and independently qualified; do not flip other gates. The data-changing historical DEFAULT fill operation and future-only SET DEFAULT are separately scoped — never infer them from direct no-fill qualification.
