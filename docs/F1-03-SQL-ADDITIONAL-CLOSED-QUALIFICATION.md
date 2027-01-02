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
