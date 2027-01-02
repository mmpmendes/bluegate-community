# Mixed finite/additional SQL Server ordered append: closed

> **Nota de estado do candidato local:** SQL sufixo misto finito/adicional não-MAX (198/198 Web); MAX misto com referência independente corrigida 32/32 (rollback/commit e igualdade integral), executor tipado real qualificado no recorte preciso (34/34) e Apply Web normal provado 191/191 na configuração de cinco colunas e origem de bytes grandes; outros mistos MAX continuam fora. O conteúdo abaixo regista a preparação histórica dos contratos/fixtures antes da qualificação; não é a situação dos gates atualmente admitidos. Consultar [provas e limites](F1-03-COLUMN-OPERATIONS-EVIDENCE.md) e [restrições](CAPABILITY-RESTRICTIONS.md). A regressão integral e a CI continuam pendentes; não há publicação.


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

### Closed MAX profile domain preparation (no writer/normal Web entry)

`SqlServerMixedAdditionalSuffix.ProjectMax` is an isolated descriptor for the exact `bg_mixed_extra_max_large` profile: two ordinary int prefix columns; in native ordinal order five additions (required smallint DEFAULT -7, nullable varchar(max) UTF8 DEFAULT 'A SCI', nullable nvarchar(max) CP1252 plain, required varbinary(max) DEFAULT 0x00AF00FF, nullable bit plain). It requires the complete ordered suffix, named DEFAULT metadata and existing exact dependency/ACL restrictions, and has a separate MAX digest scope. `Project` and the existing mixed non-MAX native/Web path do not call `ProjectMax`. The adapter still owns and blocks the complete MAX group, including singleton fallback.

`SqlServerMixedMaxSuffixClosed` prepares pure profile/native metadata and complete-row byte contracts: actual UTF8 codepage 65001 and national collation codepage 1252, independent original target metadata, bound full MAX bytes up to existing 8 MiB aggregate witness; native `DATALENGTH` must match every observed byte, NULL is distinct from empty and odd UTF-16 byte lengths fail. The prior independent scalar witness verifies entire ordered tuples and multiplicity, exact small required historical literals and nullable historical NULL; source bytes are never copied. Offline tests explicitly exercise all three >8000 values, altered trailing byte, truncated payload, duplicate rows and wrong codepage/metadata.

Separate `Layout`/`Transition` classify original type1 IN_ROW plus exactly one fresh LOB type2, or one LOB type2 and one ROW_OVERFLOW type3, with exact original identity/heap/partition/filegroup, native LOB filegroup, original units and actual unit IDs/containers. The two classifications are not interchangeable. `QualifiedReference` remains absent and both `NativeGatePassed` and `WebGatePassed` false. Consequently no synthetic reference/digest, observed layout, payload or consent can prepare/dispatch the operation. The prepared physical review binds the profile, full source/historical witness, independent endpoint identities, original layouts, and the eventual *single* qualified reference pattern/digest; separate historical and physical confirmation are required. The pure observed witness would bind actual new unit IDs to the reviewed effect and demand exact independent committed or rollback layout. This is not a live transaction witness or an admission.

Required before wiring a live candidate:

1. Run the independent large MAX reference and preserve the exact receipt. If logical/ACL/statistics/rollback/commit or future full byte proof fails, leave the profile closed; if a different physical pattern occurs, do not choose either hypothetical classification or normalize the difference.
2. Implement a separate native `Read`/writer path (do not loosen non-MAX `ReadLayout`, `GetCell`, or current `Admitted`): actual `sys.tables.lob_data_space_id`, heap/partition/FG and every allocation unit, complete associated `sys.default_constraints` ID/table/column/definition bytes, exact old native metadata/default IDs, raw `DATALENGTH` on original MAX plus bounded `CONVERT(varbinary(max),...)`, explicit complete-byte reader before materialization, unselected objects/ACL/counters/statistics/other allocations. Observe original read-only source/target and exact original target again under serializable ordinary writer `TABLOCKX,HOLDLOCK`; re-bind before a single reviewed atomic ADD, ensure no source/target mutation before dispatch and preserve non-selected facts after ALTER. Bind actual newly observed allocation identities to the same writer transaction and then independent readback; on rollback require exact original IDs/bytes. A source-read/actual writer/transaction capability, one-use boundary and terminal readback remain necessary; the pure contract does not fabricate those.
3. Add a dedicated actual native fixture selector for this exact MAX profile, distinct from the existing MAX negative product fixture. Require full source/target/future >8KB bytes, codepages/default associations, exact selected and unrelated physical layouts, ordinary writer, rollback, actual commit, stale/wrong consent and independent restore. Only the exact receipt-backed observed pattern can become the native closed proof flag after that succeeds.
4. Add a distinct guarded normal Web review route and serialized physical effect flag/field, explicit user checkbox and actual physical warning describing the exact observed allocation units (not full rewrite or metadata-only). Bind the same canonical ordered selection, endpoints, old/new row counts, literal/physical digests and fresh one-use execution; require exact separate historical/physical consent, backup/maintenance, existing authorized writer, actual final native verification and independent rollback. Verify wrong physical consent/digest, wrong writer, stale read/large trailing bytes and existing non-MAX paths. Only then consider the separate Web gate. Preserve the larger unsupported mixed combinations and explicit historical WITH VALUES composition as separate gaps.
