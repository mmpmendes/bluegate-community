# PostgreSQL compound identity: closed observation cases

> **Historical qualification snapshot.** This document describes the earlier closed research stage, not current product eligibility. See the [current qualified scope and limitations](F1-PG-COMPOUND-CLOSED-REVIEW.md).

This research-only catalog reader and review admits the existing historical case and two fixed ordinary PostgreSQL 17.12 cases:

| mode | start | increment | min | max | cache | cycle | int4 default | int4 CHECK |
|---|---:|---:|---:|---:|---:|---|---:|---|
| ALWAYS | 10 | 2 | 1 | 100 | 1 | no | 7 | n >= 0 |
| BY DEFAULT | 9 | -2 | 1 | 99 | 1 | no | 5 | n >= 2 |

The native engine proof at commit `9163c8e` reported success and unchanged Docker inventory. Receipt SHA-256: `76feaca1a7d591db1c8d184b11e9f2bbcb32b10e72033bfed71efacd1c40a87c`. This is not a native proof of this catalog reader or a product execution proof. The observed scope remains constrained by its existing fixed AST, ownership, namespace, options, identity, dependency graph, absence and metadata checks. The review binds the exact typed catalog and generated SQL to its digest. An indeterminate or mismatched observation yields no review. This is not registered in selection, preview or Apply; `CompoundIdentityCreateNativeGatePassed` remains false. The historical writer-based test lab remains limited to its original case.

## Offline entry point

`dotnet run --project tests/DbCompare.PostgreSql.Tests -- --compound-identity-offline`

This exercises synthetic catalog and dependency graphs only. It cannot verify PostgreSQL's actual catalog representation.

## Prepared positive read-only selector (not executed here)

The coordinator must supply an already provisioned, separately authorized disposable source/target pair for **each** case, matching the existing `PgCompoundIdentityNativeLab` marker and reader conventions. The source must have schema `bg_id_scope`, ordinary owner, table `things`, identity column `id`, identity sequence `things_allocator`, integer column `n`, constraint `ck_things_n`, and the selected exact shape above; the target must satisfy the existing complete absence and matching environment checks. The two catalogs must otherwise match exactly. Both endpoints must use loopback, database `dbcmp`, user `dbcmp_reader`, and have the independently provisioned `public.bg_compound_marker` values `<nonce>:source` and `<nonce>:target`; nonce is 48 lowercase hex digits. The selector does not provision resources, create accounts, change grants, or write application data. Stop if these prerequisites are unavailable.

With the authorized disposable endpoints and nonce already supplied in `DB_SECURITY_SOURCE`, `DB_SECURITY_TARGET`, and `DB_SECURITY_COMPOUND_NONCE`, run once per independently prepared case:

```sh
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_COMPOUND_VARIANT_REVIEW_ONLY=1 DB_SECURITY_COMPOUND_CASE=always10 dotnet run --project tests/DbCompare.PostgreSql.Tests -- --compound-identity-variant-review-lab
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_PG_COMPOUND_VARIANT_REVIEW_ONLY=1 DB_SECURITY_COMPOUND_CASE=bydefault9 dotnet run --project tests/DbCompare.PostgreSql.Tests -- --compound-identity-variant-review-lab
```

Expected per run: exit zero and exactly three `PASS compound identity:` lines: product route unselectable; catalog/AST/dependencies and exact SQL; repeated digest and unchanged source/target fingerprints. Missing evidence, unsupported metadata or any mismatch stops the selector. A successful selector would demonstrate only the closed read-only observation under those specific conditions; native execution, concurrency and product qualification remain separate.
