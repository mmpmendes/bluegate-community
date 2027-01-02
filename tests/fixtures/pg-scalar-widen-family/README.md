# PostgreSQL scalar widening continuation (closed native qualification)

Existing VARCHAR/integer candidate remains frozen and the public Apply gate stays closed. This separate candidate adds six representative native PostgreSQL 17.12 cases already tested as direct native references: numeric(10,2) → (14,4), numeric(4,-2) → (8,1), numeric(3,5) → (5,6), and time/timestamp/timestamptz precision 3 → 6. No claims of arbitrary type conversions or execution outside the closed ordinary-heap scope.

The provider binds actual catalog OID, typmod, type/column definitions, original and desired shape, dependencies, scope, permissions, row/array/heap identities and pinned built-in native send routine. Numeric finite wire digits decode exactly as base 10000 with no CLR decimal, float, locale conversion or rounding; normalize coefficient and scale solely for typed equality; native declaration separately bound. Temporal exact binary microseconds become finite canonical Gregorian values; timezone-aware values use the UTC native instant, never local conversion. NaN/infinity, timestamps outside years 1–9999, native 24:00, malformed or out-of-bound values reject. Existing special table/storage/default/ACL/custom collation restrictions retained; no new TOAST path.

The longstanding physical descriptor identifies numeric scale changes as RewriteMayBeRequired. In this closed continuation we conservatively require explicit rewrite confirmation and an actually changed heap file when scale changes. An unexpected physical result aborts rather than pretending no rewrite. The chosen temporal precision cases require native file retention. File identity is an observation, not proof that no pages were rewritten. Independent native oracle computes old values in desired type, preserves all tuple association, duplicates and NULLs.

Offline focused:

    dotnet tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll --scalar-widen-offline

Actual closed qualification with exclusive labelled disposable slot, exact build and candidate:

    BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_SCALAR_WIDEN_NATIVE_ONLY=1 \
     DB_SECURITY_DOTNET=/m_data/db-compare-work/tools/dotnet10/dotnet \
     PYTHONDONTWRITEBYTECODE=1 python3 -B -u tests/security/pg_scalar_widen_family_typed_native.py \
     --candidate "$PWD" --src "$(git rev-parse HEAD:src)"

No repeat of the two prior VARCHAR/integer cases; optional repeated --case filters only the six new native fixtures. Actual driver proof covers independent restored backup, consent and single-use review, inadequate reader rejection, rollback, fresh commit and re-comparison, actual storage and source/unselected preservation. The wrapper separately observes native desired declaration and exact same desired type value bytes. Unexecuted tests are not evidence of application support; do not activate any Web gate based on this source patch alone.
