# Mixed finite/additional SQL Server ordered append: closed

An ordinary table with both finite and additional native scalar additions is not covered by the independently tested finite multi-DEFAULT append, single additional DEFAULT append, or additional-only plain nullable append contracts. In particular:

* `SqlServerMultiDefaultAppend.Project` and `Read` use `NativeScalarColumn`/`NativeScalarValue` for every selected and old column. Its graph and complete typed row witness have no representation for real, float(53), money, smallmoney, legacy datetime/smalldatetime or MAX. Altering the kind allowlist cannot make its codec cover them.
* `SqlServerAdditionalDefaultNative.Describe` and `Observation` deliberately bind one added column, one named DEFAULT, and one bigint seed. It cannot certify an arbitrary old tuple or ordered mixed suffix with multiple DEFAULT identities. `SqlServerAdditionalNullableAppendNative` projects full byte tuples but requires additional-only plain suffix and no new native components.
* MAX may cause a physical allocation change in an atomic mixed statement. Separate single-column reference effects (including direct/fill) do not establish the compound effect. A finite required VARCHAR trailing space is independently known to lose its historical trailing byte; it stays explicitly refused, not normalized. No new gate is opened.

The independent `sql_mixed_additional_suffix_reference.py` runs fixed reference-only SQL with three cases, separate from product Apply: finite + fixed-storage additional with required DEFAULT, nullable DEFAULT and plain append; finite + all three MAX families (plain, nullable default and required default respectively); mixed plain finite/additional. Each has a complete old `(id,n)` tuple, duplicate rows, NULLs, independent restored backup and different source/target identities. It takes actual serializable `TABLOCKX,HOLDLOCK`, records native identities, every original/new column and named DEFAULT association and definition bytes (including collation/codepage), all tuple DATALENGTH and full bytes, all allocation unit identities and owning containers/filegroups, selected/unrelated stats, other native objects/rows, ACL, roles and allocator. It rolls back and independently re-observes the exact original state. A separate actual commit trial is optional and attempted only if complete expected bytes/metadata/ACL and heap/partition are exact; it records actual post-commit allocation identities and independent readback as observations, not admitted physical effects. Omitted, explicit DEFAULT, explicit values and NULL future probes are checked with independent native conversion oracle and rollback. No product writer is called.

Run exclusively on the frozen candidate with fresh Release binaries, approved lab terms and standard resource/inventory requirements:

```sh
BLUEGATE_SQL_MIXED_ADDITIONAL_SUFFIX_REFERENCE_ONLY=1 python3 -B -u tests/security/sql_mixed_additional_suffix_reference.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_mixed_extra_scalar --verify-commit-reference
```

Repeat with `bg_mixed_extra_max`, `bg_mixed_extra_plain`. A reference result is not native product qualification. Next implementation must build a separate discriminated schema and literal union, preserving finite exact parser and additional native representation (IEEE bits, scaled money, legacy chronons, complete MAX bytes) independently. Bind native metadata to every selected suffix member including named DEFAULT parent/column ID and actual codepage. Preserve exact existing-column definitions, old tuples and multiplicity, all unrelated physical/ACL/ordinal facts. Bind every historical value/NULL effect and any separately proved physical allocation change to a fresh digest and exact transaction-observed identity; require the applicable consent and independent rollback/commit readback. Test wrong selection (middle/gap), mixed expression/unsafe literal, modified codepage/value/default/ACL/layout, stale evidence, wrong consent/writer, and normal Web route before admission. Do not fall back to sequential singleton writes or presume mixed semantics from independent cases.

## Closed native contract and fixture prepared (runtime pending)

`SqlServerMixedAdditionalSuffix` and `SqlServerMixedAdditionalSuffixNative` are independent of all admitted product writers. Initial scope: whole contiguous mixed suffix of two to eight additions after an ordinary two-column finite `int NOT NULL, int NULL` independent heap, no prior DEFAULT/identity/index/constraint, complete named literal associations, no incident dependency/ACL and no MAX. The finite lane is int/smallint/bit/varchar(8) UTF8 as applicable; six additional fixed-storage families (real, float(53), money, smallmoney, datetime, smalldatetime) use their native typed getters and independent literal codec. No expression/default coercion, required VARCHAR trailing space, or compound MAX physical effect.

Full ordered row witnesses bind the lane's exact typed representation and actual native metadata to each column, preserve duplicates and tuple association across lanes, reject wrong lane/value/null or omitted/added row, and compare the old prefix plus reviewed nullable NULL/required literal in one atomic ADD. Native graph validates complete ordinals, each named DEFAULT parent/column ID and definition, actual codepage, all old columns, heap/partition/HoBT/allocation identity, statistics, ACL/counters and unrelated allocation/statistics, with independent native literal probes. Source and target are independently observed; writer requires legitimate ALTER/SELECT and UPDATE when historical required literals are filled. Explicit effect, exact row and required-cell count, maintenance/backup/review are bound; writer re-observes under serializable table lock before and immediately at dispatch, verifies native typed postcondition before commit and independently re-observes after rollback/commit. For finite/fixed additional scope any allocation change is refused; stable identifiers are not proof of no rewrite.

Run exclusively with the standard terms/resource/inventory guards and frozen Release build (no current Web or Apply route, and no gate opened):

```sh
SRC=$(git rev-parse HEAD:src)
BLUEGATE_LAB_TERMS_ACCEPTED=1 BLUEGATE_SQL_MIXED_ADDITIONAL_SUFFIX_NATIVE_ONLY=1 \
  python3 -B -u tests/security/sql_mixed_additional_suffix_native.py --candidate "$PWD" --src "$SRC" --case bg_mixed_extra_scalar
```

Repeat separately for `bg_mixed_extra_plain`, `bg_mixed_extra_max` (intentional closed negative), and `--case bg_mixed_extra_scalar --gap-negative` (partial selection refused). The fixture uses explicit fixed table/column/type/literal manifest, independent native byte/ordinal/default/layout oracle and an actual restored backup. It verifies all future omission/DEFAULT/explicit/NULL probes after synthetic commit, with rollback. If the engine yields different native evidence, keep the counterexample; don't weaken the scope. Runtime proof not yet run. Normal Web binding and admission, existing additional/finite mixed old-prefix variants, MAX compound layout and explicit historical WITH VALUES composition are separate recuts, not established by this preparation.

## Normal Web binding prepared, admissions still closed

The independent mixed-native review owns the entire recognized mixed
finite/additional suffix, including an unqualified mixed MAX shape. Only
the exact whole non-MAX proposal can generate the application-only guarded
artifact; a table/constraint-only selection, singleton, gap, altered
historical intent, or unsupported MAX group cannot reach the generic
writer. The separate Web route recaptures source/target native evidence,
seals the complete proposal/selection and row/cell effect, and exposes
each historical literal/NULL and future DEFAULT in its normal review.
The opaque execution spec binds the independent native evidence digest,
effect SHA-256, exact row/required-cell counts and typed per-column effects.
Required literals demand explicit confirmation; the plain nullable group
must echo its exact count/digest but reject false historical-fill
acknowledgment. Old finite-only and additional-only writers retain their
own scopes and consent fields.

The writer requires separate legitimate credentials, backup/maintenance,
unchanged physical endpoints and metadata, fresh identical native
evidence, and single-use review. The native witness is checked under its
actual serializable writer lock and again immediately at the command
boundary. The ordinary transaction observes exact native postconditions
before commit and independently re-observes the target after commit or
rollback; missing rollback evidence gives unknown, never success.

Dedicated disposable normal Web fixture (same terms, pinned Release build,
resource/inventory guards as native; no live proof in this preparation):

```sh
BLUEGATE_F1_SQL_MIXED_ADDITIONAL_SUFFIX_WEB_ONLY=1 python3 -B -u tests/security/sql_mixed_additional_suffix_normal_web.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --mode closed
```

Only after both corresponding native proofs and an isolated candidate with
both native and Web scope flags enabled, run `--mode admitted`. It expects
commits from `bg_mixed_extra_scalar` and `bg_mixed_extra_plain`, always
blocks `bg_mixed_extra_max` and partial/gapped selections, and checks
backup/maintenance/reader, exact historical digest/count/effect and replay
controls. Native values, default associations, all old tuple multiplicity,
ACL/statistics/original allocations and source/restored backup are verified
independently, as are future omission/DEFAULT/explicit/NULL probes with
rollback. Use `--case bg_mixed_extra_scalar --gap-negative` to isolate gap
refusal, and `--mode admitted --case bg_mixed_extra_scalar --late-negative`
for a real intervening existing-row update after review; it must reject
with zero changes and preserve the legitimate late row. No native or Web
gate is opened by this preparation; no claims for mixed MAX or new
historical WITH VALUES composition.

### Independent compound MAX large-byte reference (not an admission)

The `bg_mixed_extra_max_large` profile is **reference-only** and is deliberately absent from the `CASES` manifest consumed by native product and normal Web fixtures. It uses the same atomic mixed finite / MAX suffix (nullable `varchar(max)` named DEFAULT, plain nullable `nvarchar(max)`, required `varbinary(max)` named DEFAULT and finite columns), but actual source fixtures contain two distinct >8,000-byte strings/byte arrays in **all three MAX families** (including duplicate complete source tuples), with explicit independent Python byte values. Source and future explicit/nullable-null probes reconstruct actual native payloads by numbered complete tuple, column ordinal, DATALENGTH, each consecutive 100-byte chunk and exact trailing length; no selected data predicates, prefix sampling or hash-only substitution. The bounded SQL output uses at most 200 hex characters per chunk. The receipt includes complete source/historical tuple bytes and actual/expected future probe bytes, required NULL rejection and independent rollback. Existing short-reference and closed product negative cases are unchanged.

For the compound physical effect the reference records original/result allocation unit IDs, actual type, container, filegroup, original heap/partition and native `lob_data_space_id`. The only eligible reference commit classifications for the large case are (1) exactly one fresh LOB type2 unit or (2) exactly one fresh LOB type2 and one fresh ROW_OVERFLOW type3 unit, in the same original heap/partition/filegroup, all original units intact, no other allocation change and complete logical/ACL/statistics checks exact. These are **possible reference classifications**, not claims of observed behavior or a product rule. Other outcomes remain recorded as rollback-only counterexamples. A separate actual commit trial must reproduce the observed class, bind its own actual fresh IDs and independently re-observe those exact IDs and every byte, with source/restored backup untouched.

```sh
BLUEGATE_SQL_MIXED_ADDITIONAL_SUFFIX_REFERENCE_ONLY=1 python3 -B -u tests/security/sql_mixed_additional_suffix_reference.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_mixed_extra_max_large --verify-commit-reference
```

Run only with the approved disposable lab terms and exclusive Docker resource/inventory requirements. No product gate, native writer or Web dispatch is enabled by this fixture. Actual evidence remains required before designing a narrowly reviewed compound MAX physical effect.
