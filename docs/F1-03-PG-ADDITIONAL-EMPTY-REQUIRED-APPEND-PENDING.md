# Additional PostgreSQL empty-table required append — closed native candidate

The existing native additional scalar append scope has a separate, explicit lab-only empty-required mode; ordinary nullable Web and native callers leave it false. There is no Web caller or public admission. The mode binds a distinct review/draft digest, admits only the complete ordered additional suffix with every new column NOT NULL without DEFAULT, and only an exact canonical zero-row binary witness (not merely a zero counter). Actual owner rows are read independently before review, again immediately before dispatch and under ACCESS EXCLUSIVE before any ALTER; any actual row, including a late row committed during the lock wait, rejects before DDL. Entire native old shape/ordinal/attribute versions, relation/heap/TOAST, raw catalog/permissions, source identity and independent owner/reader identities remain bound. Exact empty data, expected catalog and physical/metadata state are read back on rollback/commit. Native terminal success codes are `pg_additional_empty_required_append_rollback_verified` and `pg_additional_empty_required_append_commit_verified`. No admission is asserted.

Run the frozen candidate with existing disposable exclusive resource guards:

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
export DB_SECURITY_DOTNET=/path/to/dotnet
export DB_SECURITY_TMP=/path/to/disposable-lab-root
BLUEGATE_PG_ADDITIONAL_EMPTY_REQUIRED_APPEND_ONLY=1 \
python3 -B tests/security/pg_additional_empty_required_append_native.py \
 --candidate "$PWD" --src "$(git rev-parse HEAD:src)"
```

Require two independent positive fixtures (fixed-length additional tail, then mixed common/additional tail creating TOAST), nine driver PASS lines each; actual nonempty target rejection before dispatch, two PASS lines; real observed pending AccessExclusiveLock with a committed late row, four PASS lines. Independent Python oracle must verify all old attribute raw data including actual `xmin`/`ctid`, ACLs, physical main heap, exact catalog/ordinal, zero target (or retained negative row), no persisted probe, independent actual restore and source data, and inventory cleanup. Only then consider a separate normal Web review/dispatch and independent Web qualification. Do not enable the existing nullable or common-only gates to bypass this scope. Offline tests extend `--additional-append-offline`.

Mixed suffix support is a distinct composition problem, not an ordinary independent ADD: ordered suffix containing both nullable and required columns, or default-bearing and non-default columns; integer/common/additional DEFAULT qualifiers currently use different literal/witness/effect/native paths and coverage-marker prediction. They are not opened by this required-only candidate. A mixed DEFAULT admission needs a single exact whole ordered suffix plan, a per-column native default/missing-value descriptor and consented historical effect, full mixed binary tuple projection, one locked transaction, and independent rollback/commit/source/restore metadata. A dedicated native/normal Web matrix must cover mixed family and mixed nullability, populated/empty, defaults and no-default tails, stale/reorder/partial/writer-denial negatives. F1-04 future-only SET DEFAULT remains independent and deferred.
