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
