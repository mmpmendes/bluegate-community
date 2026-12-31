# SQL Server: alteração direta de nullability com ACL explícita (candidato)

This is a **separate typed execution candidate**, not a relaxation of the
ordinary nullability classifier. Two ordinary real application-path tests
passed in disposable SQL Server 2022 databases; integration and full
regression remain pending.

Scope: SQL Server 2022, one ordinary dbo-owned independent heap with one
ordinary int column. The only change is NULL / NOT NULL. The target contains
at least one explicit GRANT on the selected schema, table or column, limited
to schema ALTER, table UPDATE and column SELECT. Other applicable ACL states
or kinds are not supported. Native effective writer authorization is checked
separately; grants are never created, revoked, replayed or impersonated.

The target read connection must be the actual database owner (dbo identity
and login SID matches the database owner, non-sysadmin). The writer is a
separate non-admin login, with established native DDL/data authorization and
effective metadata visibility. Database-wide role/user and security
visibility plus selected schema/object definition visibility are required.
The reviewed raw database permissions, database principals and role
memberships are fingerprinted; this is narrow observed equality, not general
permission completeness. Native scope and exact identity are checked again
under the normal exclusive writer lock, with an independent owner reference
before mutation. The ordinary DDL trigger and transaction guards remain.

Maximum target rows: 10,000. The sorted multiset of integer values (including
duplicates) is bound to the review. Tightening rejects NULL values without
filling them. The exact selected SQL, physical table identity and column
ordinal, unselected catalog, observed permissions and data must match
before and after the one typed ALTER. Any precommit failure rolls back.
After commit a fresh independent owner observation must also match; a failed
postcommit observation is treated as unknown, never as proof of rollback.

Real disposable SQL Server 2022 application-path validation passed for both
directions with the qualified existing writer/owner profile. Both commits
recompared equal, with data, physical identity, observed ACL and catalog
preserved. No broader scope is claimed. The normal ordinary export
classifier still reports applicable explicit ACL as unqualified; this
separate candidate requires its own observations. Full regression and CI
remain pending. See [testing](TESTING.md#alteração-direta-de-nullability-com-acl-explícita).
