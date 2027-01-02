# PostgreSQL additional scalar nullability — closed normal Web qualification

Two separate closed Web paths bind the additional scalar native direct nullability and historical fill candidates to the existing normal review and apply APIs. Each has its own false `AdditionalDirectNullProductWebQualified` / `AdditionalFillProductWebQualified` flag. Neither opens the basic or broad family gate for an additional scalar, and recognized but unsupported additional shapes cannot fall through to generic export. The additional DEFAULT operation and F1-04 future-only SET DEFAULT are independent.

The direct cohort is `real`, `double precision`, `time with time zone`, `time(3) with time zone`, `interval`, `interval day to second(3)`, both directions with no existing DEFAULT. Historical fill is the four unrestricted variants, tightening with the same deterministic, existing native DEFAULT. Exact selected column delta, ordered parent catalog, target and source identities, independent metadata reader, writer actual owner, current SQL, and sealed review are bound. Fill additionally binds the literal, exact number of existing NULL rows and the review-time binary whole-table digest, backup/effect consent and native locked replay. Default, missing-value history, raw catalog, physical state and actual tuple revisions are independently checked in the native execution and Web fixture.

Prerequisites: independently passing respective closed native fixture from the existing direct/fill pending notes, frozen Release build on a disposable exclusive lab, and existing security/environment guards. First validate refusal with `--mode closed`; in a separate candidate qualify only the corresponding Web flag after native qualification. Use `--mode admitted` to verify the exact candidate. Do not treat successful offline tests as admission.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
export DB_SECURITY_DOTNET=/path/to/dotnet
export DB_SECURITY_TMP=/path/to/disposable-lab-root
BLUEGATE_F1_DIRECT_NULL_WEB_ONLY=1 \
python3 -B tests/security/column_direct_null_normal_web.py \
  --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" \
  --engine PostgreSql --scope pg-additional
BLUEGATE_F1_EXISTING_DEFAULT_FILL_WEB_ONLY=1 \
python3 -B tests/security/column_existing_default_fill_normal_web.py \
  --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" \
  --engine PostgreSql --scope pg-additional
```

Require all 12 direct and all 4 historical-fill positive cases, all three negative cases per fixture, terminal `pg_additional_direct_commit_verified` / `pg_additional_fill_commit_verified`, complete independent before/after raw and binary invariants (including unselected attribute revisions), backup/restore and inventory receipts. No new native or Web admission is asserted by these changes. Offline selector: `--additional-null-product-web-offline`.
