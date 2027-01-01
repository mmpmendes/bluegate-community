# F1-03 — PostgreSQL native nullability descriptor (closed)

This pure first recorte is independent of the already qualified integer
nullability and existing NULL fill routes. It does not emit or execute SQL,
introduce a product caller, alter gates, grant permissions or imply native
qualification. The common native scalar vocabulary can map these exact native
descriptors; native catalogue and ACL observations remain provider-specific.

| Axis | Initial descriptor |
|---|---|
| Type shape | int2/int4/int8, bool, uuid, text, finite and unbounded varchar, finite bpchar. Exact built-in native OID, namespace, name, canonical format_type, typmod, fixed/variable storage and deterministic built-in default collation including database encoding/locale/version. |
| Direct tightening | Source has NOT NULL, target is nullable, complete destination value witness has zero NULLs. Existing default may remain, but no change of definition, dependency or other column/table metadata is admitted. |
| Direct relaxing | Source nullable, target NOT NULL with complete non-NULL destination witness; expected native effect only attnotnull. |
| Incompatible NULLs | Classifies as requires separate reviewed fill; no replacement expression, automatic consent or fill permission. It cannot reuse the direct postcondition. |
| Native mandatory non-null | Primary-key membership, identity, generated, inherited/partitioned, missing values or sequence ownership remain outside this first independent scope. No attempt to remove PK/identity requirements. |
| Permissions | Legitimate explicit ACLs supported by descriptor, including schema, table, column and PUBLIC privileges, NULL vs explicitly empty ACL; no invented grantable ALTER. Actual direct ownership or inherited owner-role usage must be observed with complete membership graph. Distinct metadata reader/writer enforcement and independent engine proof required before dispatch. |

PostgreSQL ALTER rights are inherent in ownership and may be inherited;
ordinary table/column privileges alone do not confer ALTER. A role that can
SET ROLE but has no immediately inherited owner usage is not silently switched.
The native writer must prove current_user/session_user and owner-role
`pg_has_role(...,'USAGE')`, schema USAGE and sufficient SELECT for complete
preflight. This descriptor rejects superuser/role-creation/database-creation/
replication/BYPASSRLS writer profiles. UPDATE is recorded independently for
future reviewed fill. No permission escalation.

## Capture and native proof — pending

In a disposable 17.12 native trial, collect source and target catalogue
snapshots and an independent restored target baseline. Lock and re-observe
under legitimate writer credentials before any mutation. A complete observation
must supply:

- catalogue-backed type/attribute identities, exact relation/namespace,
  database and system IDs, physical file and attribute generation. Canonical
  format type under `search_path=pg_catalog`; full default expression/dependency
  identity if present; raw selected-column row excluding **only** attnotnull and
  native attribute generation. The logical shape hash must be cross-endpoint
  normalized; the unselected raw metadata hash is same-target exact, including
  every other column, constraint, type and dependency. Never substitute digest
  of reconstructed DDL. No active event triggers, table triggers, RLS,
  partitions, inheritance or hidden dependency coverage.
- raw native ACL arrays for database, schema, table and every table column
  (contiguous ordinary attribute positions in this first recorte), each bound
  to physical owner/object ID; explicit grants enumerated by `aclexplode` of
  the actual array, retaining raw array NULL vs empty. Do not expand a NULL ACL
  into synthetic granted rows. Include grantor/grantee OIDs (PUBLIC 0),
  privilege/grant-option, all roles and membership grantor/options, raw role
  and default-ACL metadata. Keep permission-only native digest independent
  of the selected attribute's attnotnull/generation; revalidate unchanged
  before/after. The role graph must include every member/role/grantor, not
  merely principals visible through one role's explicit grants. Native
  `pg_has_role` USAGE and privileges must corroborate these rows.
- complete native value witness, including NULL count and multiplicity.
  No sampling, lossy type conversion, or treating an inaccessible row as
  absent. Validate ordinary table with multiple columns, sentinel rows and
  unrelated ACLs; prove no write to the values for direct alteration.

Positive matrix: both directions for int2/int4/int8, bool, uuid, varchar/text
and bpchar with boundary values, Unicode/trailing space, NULL/duplicate values;
direct owner and inherited owner-role, explicit grants to distinct roles
and columns while preserving grantor and grantable flags. Native postcondition:
only requested attnotnull and attribute version/raw witness change, unchanged
relation file, other raw catalogues, ACLs, roles and row digest. Use rollback
then independent actual commit and fresh native recompare.

Negative matrix: actual PK/identity relaxation rejected, incompatible NULLs
require separate reviewed fill with explicit replacement value and impact,
grant-only UPDATE/SELECT writer denied ALTER, inherited membership unavailable
or SET-only, prior explicit ACL/role/default changes, unknown grantor/metadata,
changed collation or type/default, table-trigger/active event-trigger/RLS,
unselected dependencies/concurrency, rollback, missing consent, consumed
review and ambiguous transaction. Keep unrelated metadata/data exact.

References: [Privileges](https://www.postgresql.org/docs/17/ddl-priv.html),
[GRANT](https://www.postgresql.org/docs/17/sql-grant.html),
[pg_has_role and access privilege inquiries](https://www.postgresql.org/docs/17/functions-info.html),
[Identity columns](https://www.postgresql.org/docs/17/ddl-identity-columns.html),
[ALTER TABLE](https://www.postgresql.org/docs/17/sql-altertable.html).

Offline focused selector: `--native-nullability-offline`. Pure synthetic
descriptor checks are not native engine or normal Web evidence.
