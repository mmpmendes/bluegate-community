# Required DEFAULT: independent locked catalog observation

The frozen native candidate 4aa2461 / src246a9073 failed before dispatch in
locked_preflight, after six closed driver checks. Its independent disposable
inventory and binaries were preserved; no application proof was obtained.
The generic stage did not identify the exact failed subcheck. The previous
qualified read-only diagnostic on PostgreSQL 17.12 (f8ada557 / srca2dde8)
observed the native deparser, global and literal catalog projections timing
out under ACCESS EXCLUSIVE and the unlocked controls completing. A raw
catalog replay passed while the original lock was held.

This correction keeps separate sanitized stage and SQLSTATE diagnostics and
uses the existing complete read-only catalog journal, captured in the same
target reader snapshot as the normal logical catalog and native observation.
The immutable closed review binds its digest. Under the writer lock, a fresh
authenticated target reader replays the previously captured normal catalog
query path using only fixed raw DEFAULT expression substitutions. It also
revalidates exact database/namespace/owner, relation OID, file, row/array type,
column count and unmodified raw ledger (including old attribute versions,
missing values, attrdef OIDs/raw trees, dependencies, ACL and unrelated
catalog metadata). The writer retains full locked logical/native/row
observations, independently rechecks source and restore, and both before-lock
and post-transaction readers retain the existing normal catalog checks.
The independent post-lock observation is not omitted. A mismatch, incomplete
journal or timeout rejects; no gate, permission or fallback change.

The marked disposable native fixture first verifies the reviewed table's
actual AccessExclusiveLock, independently demonstrates SQLSTATE 55P03 from
pg_get_expr on the selected existing DEFAULT, then verifies the full raw
journal/physical reader succeeds while the same writer lock remains held.
This pre-write diagnostic transaction rolls back. The existing consent,
reader denial, full rollback, commit/recomparison, consumed review and
historical fast-default proofs then run as before. The wrapper requires all
11 driver PASS lines and native independent harness checks.

Offline:

    dotnet tests/DbCompare.PostgreSql.Tests/bin/Release/net10.0/DbCompare.PostgreSql.Tests.dll --required-default-effect-offline

Native only with exclusive labelled disposable slot and exact frozen build:

    BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_REQUIRED_DEFAULT_NATIVE_ONLY=1 \
      DB_SECURITY_DOTNET=/m_data/db-compare-work/tools/dotnet10/dotnet \
      PYTHONDONTWRITEBYTECODE=1 python3 -B -u tests/security/pg_required_default_typed_native.py \
      --candidate "$PWD" --src "$(git rev-parse HEAD:src)"

No actual required DEFAULT qualification is claimed until the corrected
native receipt exists; the public gate remains closed.

## Closed Web counterpart

The product uses the same target journal capture and locked independent
replay in both its ordinary read-only preview and freshly reconstructed
Apply review. The metadata digest and review hash now bind the target
journal digest. Detached plans, absent journals and a different fresh
metadata digest cannot be used. This is not a new SQL route or a new
permission: the existing typed ordered signed/zero suffix, legitimate
distinct writer and existing-row effect confirmation remain unchanged.
Product backup consent is an operator attestation, not a claim of actual
backup contents; the native qualification still observes the independent
restore.

The existing normal Web fixture retains its fixed three-column ordered
suffix and source/target/restore witnesses. It additionally rejects
fixture credentials, connection strings and private journal data in
preview, review, status and history responses. Only the digests are
intended to be public; no connection secrets or raw journal entries
are returned. Server log copies redact the synthetic credentials,
nonce and marker strings. No Web admission claimed until real Web
qualification and a separate approved gate change.
