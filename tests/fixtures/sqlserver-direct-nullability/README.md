# F1-03 SQL Server direct NULL / NOT NULL — closed native qualification plan

**Not executed on a database.** The new direct descriptor is separate from
the existing qualified paths `SqlServerExplicitAclNullability` and
`SqlServerNullabilityExport`, from NULL fill/default evaluation, and from
table reconstruction. No existing gates or permission changes. The closed
structure uses the Core native scalar witness and the F1-03 SQL widening
shape recogniser for finite selected and unaffected ordinary scalar columns.

```sh
dotnet run --project tests/DbCompare.SqlServer.Tests -c Release -- --direct-nullability-contract-offline
```

Native lab plan: independent pinned SQL Server 2022 source/target/restored
backup with unique markers, a distinct actual writer, a separate genuine
owner reference where explicit assignments exist, and independent readers.
Do not grant rights within Bluegate; the lab provisions each test profile
before review. Use fresh labelled disposable databases only. Preserve exact
observed catalogue, permission and role inventory and physical identities.

- Start with a three-column existing ordinary dbo-owned table: id int NOT
  NULL with named nonclustered PK; selected ordinary finite scalar;
  payload int NULL with named simple CHECK; optionally a matching named
  literal DEFAULT on selected int. Source/target differ only in selected
  nullability. Verify every unrelated component unaffected, including PK
  backing index, CHECK state, same DEFAULT association, other column ordinals
  and exact definition; no drop/recreate, DEFAULT evaluation or SQL UPDATE.
- Test int/bigint, finite varchar/nvarchar/varbinary (same capacity/collation),
  exact decimal/numeric and temporal precision without simultaneous type
  changes. Include duplicate old rows, distinct ordered tuples, signed
  values/zero, byte strings including trailing spaces, exact high precision
  values and temporal offsets. Include NULL in *unselected* columns.
- Tighten only when the full selected before-values contain no NULL.
  With historical selected NULL, reject without mutation even when a DEFAULT
  exists. No fallback automatically invokes NULL fill/reconstruction.
  Relaxation changes only future nullability; it does not insert NULL into
  old rows. A separate future INSERT/ROLLBACK in the disposable table proves
  the expected postcondition (SQL Server rejects NULL on NOT NULL).
- Capture complete whole-row ordered typed tuples under actual locked
  SERIALIZABLE writer transaction, max 10000 rows / 8 MiB framed payload.
  Native bytes are obtained via native binary projection, numeric via
  SqlDecimal full precision, offset exact. Compare complete tuple multiset,
  not separately sorted columns, since cross-row swaps can preserve each
  individual column's multiset. Revalidate source/target/physical IDs,
  trigger/dependency/lock/permissions immediately before execution/commit.
- For explicit permissions, independently record complete named catalog and
  actual database-local numeric rows for schema/table/column permission
  assignments, security/principal/role catalogue hash, original login and
  true non-admin owner reference to target. Compare native rows and identities
  between *same* target owner and writer/after observations, not source vs
  target numeric IDs or row-position joins. No conclusion about effective
  permissions from a GRANT/DENY list alone. Verify existing effective ALTER
  and SELECT, plus UPDATE when native tightening needs it; no GRANT or
  privilege escalation. Preserve ACLs, roles, owners and unselected
  physical identities before and after operation.
- Reject selected identity/PK/index/CHECK dependencies, unsupported FK,
  unresolved modules, missing/mismatched named default, simultaneous shape
  changes, incomplete ACL visibility, object/column ACL ID mismatch,
  missing independent owner for explicit assignments, writer lacks effective
  access, reuse of reader/owner login, stale/replaced relations, row bounds
  and tuple drift. These are limitations of the closed proposed subset, not
  a universal claim that SQL Server forbids every other legitimate ALTER.
- Run exact reviewed ALTER in isolated native reference with rollback,
  forced later failure and commit; compare full target catalogue (all
  unrelated objects, permissions and rows), independent restored backup,
  source and physical table/index identities. Permit selected table
  modify-date changes only; any actual native physical layout/index rewrite
  needs additional qualified proof. Then separately qualify the server-held
  provider/normal Web review/approval/application route.

This draft permits selected int with a named ordinary literal DEFAULT only
when the same exact association is present on both sides and no backfill is
proposed. Other DEFAULT expressions, selected CHECK/key/index, any identity
column in the ordinary tuple, clustered/unsupported constraints, unknown
permission scopes, nonordinary tables and all data-changing fill/rebuild
operations remain separately scoped and unqualified.

## Multi-column normal Web review with compatible components and explicit ACL

The independently modeled direct scope includes unchanged named DEFAULT,
unaffected compatible CHECK, PK/UQ backing index and standalone compatible
index components. The selected column cannot be an indexed key, dependent
CHECK expression, identity or an incompatible change. DEFAULT is retained
without evaluation; direct tightening rejects existing NULL values before
any statement is sent. Source and destination catalogs, complete row tuple
proof, original physical table/component IDs and allocations, and actual
native security/permission inventory remain enforced. Component and explicit
ACL gates are distinct and remain false independently of the previous narrow
ordinary gate. Legacy one-column integer and owner-reviewed ACL routes
remain separate.

For the existing `bg_sql_null_acl` fixture in
`tests/security/sql_direct_nullability_typed_native.py`, use the same
three-endpoint isolated laboratory with the actual source reader and
destination **owner reference as the comparison target connection**.
The normal Connect request is:

* Source: original `dbcmp_reader` on source (full metadata/security
  visibility and table SELECT).
* Target: original `dbcmp_owner` on destination, the actual non-sysadmin
  database owner (owner SID = SUSER_SID(ORIGINAL_LOGIN()), effective
  database principal dbo, no impersonation) with full metadata, security
  and row visibility. Merely granting VIEW DEFINITION/VIEW SECURITY
  DEFINITION, or being a db_owner role member, does not establish the
  required independent actual owner reference.
* Writer: distinct named `dbcmp_writer` on that same destination, not
  the source reader, target owner, sysadmin or db_owner. Existing effective
  table ALTER and SELECT and, for tightening, UPDATE are required, plus
  complete VIEW DEFINITION / VIEW SECURITY DEFINITION and relevant catalog
  SELECT access. No CONTROL SERVER, database CONTROL, impersonation, new
  grant, role switch, ownership change or permission elevation.

The fixture's pre-existing GRANT on payload, DENY on unrelated keep column
for the independent probe, and actual writer grant are ordinary native
assignments. They must be observed and retained exactly; the probe's DENY
must not be mistaken for the actual writer's effective access. Run ordinary
component-only `bg_sql_null_tighten` and `bg_sql_null_relax`, and explicit
`bg_sql_null_acl` with these genuine principals; preserve source, independent
restored target, all data tuples, native physical identities, and original
DEFAULT/CHECK/key/index definitions and ACL inventory. Use distinct
disposable target data containing NULL for the incompatible case and require
pre-dispatch rejection (no update or fill). Try explicit target case with
the original ordinary `dbcmp_reader` instead of owner: the review must
remain application-only, not qualify. Try same target owner as writer and
writer lacking effective ALTER/SELECT (or UPDATE for NOT NULL): reject.
No actual rights are changed to force eligibility.

Normal review labels are unchanged:
`Catalog-verified native direct nullability (application-only review)`
and (only after proper qualification)
`Independently reviewed SQL Server native direct nullability`.
The existing `sqlNativeNullabilityEvidenceSha256` binds the native
review. The draft warning explicitly names the independent true owner
profile when destination ACL is explicit.

### Separate compatible DEFAULT overlap

A supported ordinary table with an unchanged named selected DEFAULT can
have two different operations. A comparison-only, read-only full native
fill observation may expose the **separate explicit historical fill draft**
when actual destination NULL rows have been proven, without granting any
execution capability. The fill binds the exact NULL count, typed effect
hash, and explicit confirmation; Apply never converts a direct operation
into fill. If no NULLs exist or no positive independent observation is
available, the direct draft remains direct. A direct plan cannot be
intercepted by a historical fill recognizer, and a generic relabel cannot
bypass either opaque review. Existing positive single-column legacy fill
and owner-reviewed ACL pathways remain unchanged. Actual normal Web probes
for these distinctions are still pending.
