# F1-03 SQL Server additional scalar qualification — closed candidate

The existing required/nullable ADD DEFAULT native contract and normal Web
adapter recognize all nine additional families (real, float(53), money,
smallmoney, datetime, smalldatetime, varchar(max), nvarchar(max),
varbinary(max)) but their gates remain closed. They have separate historical
effects, exact typed literal parsing, whole native-value witnesses and
independent fixtures. Do not treat either operation's proof as the other's.

The existing-DEFAULT NULL fill additional path now also has a separately
closed candidate in the normal `SqlServerNativeFillReview` route. It is an
ordinary independent dbo heap with bigint seed and selected second column,
unchanged named non-NULL literal DEFAULT, no incidental dependencies or
explicit table/schema ACL, and no user/index statistics. A
single automatic statistic on the selected column may be created by the
engine during UPDATE, invalidated by ALTER, or retained after rollback only
if it is the exact witnessed automatic statistic. The freshly reviewed digest
includes actual retained statistics; unrelated stats/rows/default association,
physical allocation identities, permissions and native values are protected.
The ordinary ADD DEFAULT reader continues to require the old empty inventory.
No CREATE/DROP STATISTICS is issued. Neither proof path is activated here.

The fixture reads MAX chunks for every row and chooses a synthetic seed on
the test side, not by an optimizer predicate on an unrelated data column.
Independent full-length SHA-256, chunk/duplicate checks and native inventory
remain exact, rather than a prefix of MAX or a coerced CLR value. The new
normal Web additional-fill scope reuses the established native fixture and
checks reviewed two-command SQL, consumed consent including exact count and
effect hash, separate writer, insufficient permission rejection, independent
backup, every historical tuple, untouched native identity/default/counter and
future omission/explicit/NULL behavior. Native and normal-Web receipts are
still required before admission for any family.

## Exclusive disposable qualification commands

Use a clean Release-built candidate on the Bancada filesystem having the
existing fixture's free-space/RAM requirements. Do not execute two of these
labs concurrently. The native qualifier remains closed; keep only the stated
selector active. `DB_SECURITY_DOTNET` and `DB_SECURITY_TMP` must point to
existing approved SDK and disposable lab directory. Pin the exact source
hash (`git rev-parse HEAD:src`) independently for every trial. No fixture
resource guard is waived.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_ADDITIONAL_DEFAULT_NATIVE_ONLY=1 python3 -B -u tests/security/sql_additional_literal_default_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
BLUEGATE_SQL_ADDITIONAL_FILL_NATIVE_ONLY=1 python3 -B -u tests/security/sql_additional_existing_default_fill_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
```

After native evidence on the exact candidate (21 cases ADD, 13 fill), turn
on **only the independently proven operation/family set** in an isolated Web
trial (the ADD gates are `SqlServerAdditionalDefaultReview.RequiredWebQualified`
and `.NullableWebQualified`; the fill gate is
`SqlServerAdditionalExistingDefaultFill.WebQualified`). Keep the native
qualifiers themselves closed. For an incomplete matrix, do not admit an
unproven family. Run the normal UI/API Web fixtures using the same build:

```sh
BLUEGATE_F1_SQL_ADDITIONAL_DEFAULT_WEB_ONLY=1 python3 -B -u tests/security/sql_additional_literal_default_normal_web.py --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
BLUEGATE_F1_EXISTING_DEFAULT_FILL_WEB_ONLY=1 python3 -B -u tests/security/column_existing_default_fill_normal_web.py --engine SqlServer --scope additional --mode admitted --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --batch-snapshots
```

The `--case` option restricts either fixture to an exact pinned subset.
Receipts must verify all expected successful and negative outcomes, code/build
and Docker inventory unchanged. Merge the Web admission change only after a
complete passing receipt; full integrated regression and CI still required.
No native or Web lab was run from this isolated preparation clone.

## MAX-fill diagnostic follow-up

Integrated closed native candidate `80b65bbd3097269f6d205b1fdbd1870ddddab18e`
passed real, float(53), money, smallmoney, datetime and smalldatetime. The
first varchar(max) target `bg_af_vmax` rejected at the shared
`additional_fill_boundary`; independent readback of the complete target,
source, restored target and Docker inventory showed no persisted mutation.
That code was shared by preflight, after UPDATE and after ALTER, so the
receipt does not establish whether the failed check was a physical/runtime
native effect or observation issue. Do not normalize allocation identities
or weaken the row/ACL proof based on this evidence.

The diagnostic-only candidate uses fixed stage/field codes such as
`additional_fill_before_target_unobserved_statistics`,
`additional_fill_after_update_target_complete_rows`, and
`additional_fill_after_alter_target_allocation_layout`. Codes separate native
observation failure (including actual DEFAULT probe, stats, metadata, complete
row observation), source drift, target catalogue/association, exact allocation,
column shape, permissions/counters, rows and global physical inventory. No
catalogue contents, values or credentials are logged. The three original
complete boundary predicates remain mandatory. Re-run the exact previously
failed case only on the exclusive disposable lab before trying to qualify
any MAX family or widening scope:

```sh
BLUEGATE_SQL_ADDITIONAL_FILL_NATIVE_ONLY=1 python3 -B -u tests/security/sql_additional_existing_default_fill_typed_native.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_af_vmax --batch-snapshots
```

### Independent reference of observed MAX allocation effect

The isolated diagnostic trial `dae5a90793fa7cc60ca4cd549d4de997ef537fe7`
identified the first VARCHAR(MAX) failure as
`additional_fill_after_alter_target_allocation_layout`. Its full target,
source, restored target and Docker inventory readback were unchanged after
rollback. This establishes the failing physical predicate, not what native
allocation transition happened inside ALTER. A new **reference-only**
fixture therefore observes the exact phase boundary on the same independent
synthetic shape using only its ordinary writer. It runs the actual fixed
UPDATE and ALTER in one exclusive serializable transaction and takes
native observations before UPDATE, after UPDATE, after ALTER and after
explicit rollback. Every selected tuple's entire byte sequence (including
all duplicate MAX chunks and actual byte count) is independently compared
with the fixed synthetic data, the exact selected native nullability and
DEFAULT association are checked, and ACL, role/allocator, unrelated native
objects/columns/partitions/allocations, all other rows, source and physically
restored backup are independently checked. No product executor or Web path
is called. The receipt is explicitly not qualification or admission.

```sh
export BLUEGATE_LAB_TERMS_ACCEPTED=1
BLUEGATE_SQL_ADDITIONAL_MAX_LAYOUT_REFERENCE_ONLY=1 python3 -B -u tests/security/sql_additional_max_fill_layout_reference.py --candidate "$PWD" --src "$(git rev-parse HEAD:src)" --case bg_af_vmax
```

The default pinned cohort includes VARCHAR, NVARCHAR and VARBINARY MAX; each
can run separately with `--case bg_af_vmax`, `--case bg_af_nvmax`, or
`--case bg_af_bmax`. The optional `--verify-commit-reference` performs an
additional actual disposable commit and independent committed readback only
when rollback was exact and the initial classification is either unchanged
allocation identity or a single exact LOB-only replacement. Do not waive
disk, RAM or exclusive-Docker guards. The script records the raw synthetic
allocation IDs/type/container/data space and partition/heap IDs at every
stage, with complete data and native inventory hashes. It classifies—but
does not admit—a single old LOB allocation type 2 removed and one new LOB
allocation type 2 created in the exact same original partition/container and
filegroup, with identical table/heap/non-LOB allocation identities, no UPDATE
allocation change, and exact original allocation inventory after rollback.
Any broader layout change remains observed but unproved as an admissible
operation. No native run has happened in this preparation branch.

If the actual reference demonstrates a repeatable, strictly bounded native
LOB-only allocation replacement and independent commit readback, a future
product trial could bind the original allocation identity and precise
reviewed physical effect (separate explicit confirmation if physical rewrite
is required, not historical NULL-fill consent alone), enforce unchanged
layout at UPDATE, accept only the exact independently proven selected LOB
unit transition at ALTER, and retain every other physical, ACL, native
metadata and full-byte data predicate. The new allocation ID is not predicted;
it must be independently observed under the same writer lock, bound to the
transaction witness and re-observed exactly after commit. Rollback must
restore the original identities, and later review must be freshly bound.
If a different partition, heap, allocation class or unrelated object changes,
do not normalize away the mismatch or enable the MAX path. Independent
native and normal Web proofs on the exact trial remain mandatory.

The actual first independent reference (candidate `8a1b1de03e37bd57efecdaefadf83076c6ab6249`)
demonstrated a different narrow effect: the original IN_ROW (type 1) and LOB
(type 2) identities, filegroup, original table, partition and HOBT remained
unchanged; ALTER added exactly one previously absent ROW_OVERFLOW (type 3)
allocation in the original HOBT and same filegroup. Rollback removed it and
restored the exact original layout. Complete selected row and unrelated data
witnesses and all unrelated native hashes except the aggregate statistics
hash were unchanged/restored. That hash was empty at B/A, non-empty at U/R;
the initial reference rejected it before independent commit. The revised
reference separately captures exact selected statistic identity/name (native
name bytes), selected column ordinal/name, auto/user/index-backed/filter/
no-recompute flags and object identity; no selected statistic is inferred
from missing metadata. UPDATE may create precisely one native selected auto
statistic; ALTER may invalidate only that same statistic; rollback may
retain only the same actual UPDATE identity or restore the original one.
All unrelated statistics still have a complete exact native inventory hash.
An independent commit now starts from the actual rollback state, including
any witnessed optimizer residue. A new overflow-only classification requires
the original allocation inventory to contain exactly one type 1 and one
type 2, both unchanged, with only one additional new type 3 in the same
original HOBT and filegroup, and no other physical change. This classification
permits an independent disposable commit replay/readback with
`--verify-commit-reference`, not product admission. New allocation identity
must be actually observed after ALTER and re-observed independently after
commit. Any wider native effect remains unadmitted.

Independent reference results at `57d1200`: all three pinned MAX families
passed 42 checks each (126 total) including actual commit/readback. Each
exhibited just the single new ROW_OVERFLOW above, original IN_ROW/LOB and
heap identities intact, exact original physical rollback and the narrowly
witnessed selected optimizer statistic rule. A separate closed product
candidate binds the new physical effect into the historical fill review
digest with the exact original native allocation inventory, heap,
partition, and filegroup. MAX without that exact original shape is refused.
The actual newly allocated ID is observed under the original writer
transaction, retained in its one-use witness, and independently required
unchanged after commit. Source, all unrelated native partition/allocation
and statistic inventories, original DEFAULT association, ACL, counters,
full selected row bytes and non-MAX unchanged-layout predicates remain
strict. MAX requires an additional explicitly reviewed physical
allocation confirmation; the checkbox wording describes creation of
ROW_OVERFLOW, not a full table rewrite. Non-MAX and other routes do not
accept that confirmation. Native and normal-Web admission remain closed;
use the pinned independent native and Web fixtures on this candidate
before any gate changes. No unsupported widening is inferred.
