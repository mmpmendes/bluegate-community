#!/usr/bin/env python3
"""F1-02 SQL Server 3–5 column typed table; actual normal Web plus independent native oracle.

Closed mode verifies non-execution, NOT qualification. Admitted mode requires
the ordinary product gate; never changes any gate, privileges, or product SQL.
"""
import argparse
from contextlib import ExitStack
from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import urllib.request

from schema_composition_variable_native import OWNER, inventory
from table_compound_variable_writer_native import ProductTableLab, exact_candidate, sha
from table_compound_variable_normal_web import exact_build, sha_text
from sql_compound_identity_normal_web import entries, payload, physical

SELECTOR = 'BLUEGATE_SQL_VARIABLE_TABLE_WEB_ONLY'
NATIVE_SELECTOR = 'BLUEGATE_SQL_VARIABLE_TABLE_NATIVE_ONLY'


@dataclass(frozen=True)
class Case:
    name: str
    typ: str
    start: int
    step: int
    columns: int
    default: int = -3
    check: int = -7


CASES = (
    Case('bg_vtbl_three', 'smallint', -7, -2, 3),
    Case('bg_vtbl_five', 'bigint', -3, 2, 5),
)


def column_names(c):
    assert c in CASES
    return ('id', 'n', 'code') + (('aux', 'extra') if c.columns == 5 else ())


def index_columns(c):
    assert c in CASES
    return ('n', 'aux' if c.columns == 5 else 'id')


def logical_members(c):
    """Includes distinct logical rows for constraint-backed indexes."""
    assert c in CASES
    return {('Table', c.name), *(('Column', n) for n in column_names(c)),
            *(('Constraint', p + '_' + c.name) for p in ('df', 'ck', 'pk', 'uq')),
            *(('Index', p + '_' + c.name) for p in ('pk', 'uq', 'ix'))}


class VariableLab(ProductTableLab):
    def __init__(self, h):
        super().__init__(h, 'SqlServer')
        self.cases = CASES

    def create(self, c):
        n = self.name(c)
        cols = [f'id {c.typ} IDENTITY({c.start},{c.step}) NOT NULL',
                f'n int NOT NULL CONSTRAINT df_{c.name} DEFAULT({c.default}) CONSTRAINT ck_{c.name} CHECK(n>={c.check})',
                'code int NOT NULL']
        if c.columns == 5:
            cols += ['aux smallint NULL', 'extra int NOT NULL']
        cols += [f'CONSTRAINT pk_{c.name} PRIMARY KEY NONCLUSTERED(id ASC)',
                 f'CONSTRAINT uq_{c.name} UNIQUE NONCLUSTERED(code ASC)']
        keys = ','.join(x + ' ASC' for x in index_columns(c))
        return f'CREATE TABLE {n} ({",".join(cols)}); CREATE NONCLUSTERED INDEX ix_{c.name} ON {n} ({keys});\nGO\n'

    def insert(self, c, code=17):
        assert isinstance(code, int) and c in CASES
        cols, values = ('code,extra', f'{code},41') if c.columns == 5 else ('code', str(code))
        return f'INSERT INTO {self.name(c)}({cols}) OUTPUT inserted.id,inserted.n VALUES ({values});\nGO\n'

    def declaration(self, node, c):
        # Native exact logical declarations independent of provider metadata
        # projection. Never compare cross-database object_id or partition IDs.
        n = self.name(c)
        return self.admin(node, f"""
DECLARE @id int=OBJECT_ID(N'{n}',N'U');
IF @id IS NULL THROW 51000,N'fixture table absent',1;
SELECT t.name,s.name,USER_NAME(COALESCE(t.principal_id,s.principal_id)),t.temporal_type,t.is_memory_optimized,t.lock_escalation_desc
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.object_id=@id;
SELECT column_id,name,TYPE_NAME(system_type_id),TYPE_NAME(user_type_id),is_nullable,is_identity,max_length,precision,scale,is_computed
FROM sys.columns WHERE object_id=@id ORDER BY column_id;
SELECT column_id,TYPE_NAME(system_type_id),CONVERT(varchar(40),seed_value),CONVERT(varchar(40),increment_value),is_not_for_replication
FROM sys.identity_columns WHERE object_id=@id ORDER BY column_id;
SELECT name,parent_column_id,definition,is_system_named FROM sys.default_constraints WHERE parent_object_id=@id ORDER BY name;
SELECT name,parent_column_id,definition,is_disabled,is_not_trusted,is_not_for_replication,uses_database_collation,is_system_named
FROM sys.check_constraints WHERE parent_object_id=@id ORDER BY name;
SELECT k.name,k.type,k.is_system_named,i.name FROM sys.key_constraints k JOIN sys.indexes i
ON i.object_id=k.parent_object_id AND i.index_id=k.unique_index_id WHERE k.parent_object_id=@id ORDER BY k.name;
SELECT i.name,i.type_desc,i.is_unique,i.is_primary_key,i.is_unique_constraint,i.is_disabled,i.has_filter,i.filter_definition,
i.fill_factor,i.is_padded,i.ignore_dup_key,i.allow_row_locks,i.allow_page_locks,i.optimize_for_sequential_key,ds.name,
s.no_recompute,s.is_incremental
FROM sys.indexes i LEFT JOIN sys.data_spaces ds ON ds.data_space_id=i.data_space_id
LEFT JOIN sys.stats s ON s.object_id=i.object_id AND s.stats_id=i.index_id WHERE i.object_id=@id ORDER BY i.name;
SELECT i.name,ic.key_ordinal,c.name,ic.is_descending_key,ic.is_included_column,ic.partition_ordinal
FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.object_id=@id
ORDER BY i.name,ic.key_ordinal,ic.index_column_id;
SELECT i.name,p.partition_number,p.data_compression_desc FROM sys.indexes i JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id WHERE i.object_id=@id ORDER BY i.name,p.partition_number;
SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=@id OR referenced_object_id=@id;
SELECT COUNT(*) FROM sys.triggers WHERE parent_id=@id;
SELECT COUNT(*) FROM sys.database_permissions WHERE class=1 AND major_id=@id;
""")

    def unrelated_inventory(self, node, created=()):
        # Screen every non-system logical object and physical table/index
        # identity outside precisely selected tables. Source/backup use their
        # own exact snapshots; never compare cross-server IDs.
        assert all(c in CASES for c in created)
        ids = ','.join(f"OBJECT_ID(N'{self.name(c)}')" for c in created) or '-1'
        return self.admin(node, f"""
SELECT schema_id,name,principal_id FROM sys.schemas ORDER BY schema_id;
SELECT o.object_id,o.schema_id,o.name,o.type,o.parent_object_id,o.principal_id,
CONVERT(varchar(33),o.create_date,126),CONVERT(varchar(33),o.modify_date,126)
FROM sys.objects o WHERE o.is_ms_shipped=0 AND o.object_id NOT IN ({ids})
AND o.parent_object_id NOT IN ({ids}) ORDER BY o.object_id;
SELECT i.object_id,i.index_id,i.name,i.type_desc,i.is_unique,p.partition_id,p.hobt_id
FROM sys.indexes i JOIN sys.tables t ON t.object_id=i.object_id JOIN sys.partitions p ON p.object_id=i.object_id AND p.index_id=i.index_id
WHERE t.is_ms_shipped=0 AND i.object_id NOT IN ({ids}) ORDER BY i.object_id,i.index_id,p.partition_number;
""")

    def first_value_rollback(self, node, c):
        # Check before touching allocator. SQL Server consumes generated
        # identity values even on rollback; retain that new test-only counter
        # in the subsequent baseline, never reseed and never infer from rows.
        if self.count(node, c) != 0 or self.allocator(node, c) != 'NULL':
            return False
        output = self.tx(node, self.insert(c), 'ROLLBACK').replace('|', ' ').split()
        return (output == [str(c.start), str(c.default)] and self.count(node, c) == 0
                and self.allocator(node, c) == str(c.start))


    def constraint_rejections(self, node, c):
        # Only a freshly created disposable destination table, immediately
        # after first_value_rollback. Never probe the source, restore or a
        # prior target table. Explicit duplicate ID is scoped to a separate
        # native test session with a rollback even if the constraint is absent.
        assert node == self.names[1] and c in CASES
        self.h.assert_own(node)
        h = self.h
        initial = self.allocator(node, c)
        assert self.count(node, c) == 0 and initial == str(c.start)
        declared, raw = self.declaration(node, c), physical(self, node, c.name)
        name = self.name(c)
        cols, vals = ('code,extra', '17,41') if c.columns == 5 else ('code', '17')
        second = '18,41' if c.columns == 5 else '18'
        check_sql = f"INSERT INTO {name}(n,{cols}) VALUES ({c.check - 1},{vals});\nGO\n"
        unique_sql = f"INSERT INTO {name}({cols}) VALUES ({vals}); INSERT INTO {name}({cols}) VALUES ({vals});\nGO\n"
        primary_sql = (
            f"DECLARE @generated decimal(38,0); INSERT INTO {name}({cols}) VALUES ({vals}); "
            "SET @generated=SCOPE_IDENTITY(); "
            f"SET IDENTITY_INSERT {name} ON; INSERT INTO {name}(id,{cols}) VALUES (@generated,{second}); "
            f"SET IDENTITY_INSERT {name} OFF;\nGO\n"
        )
        # Each probe has its own rollback. SQLCMD -b/XACT_ABORT closes the
        # failed transaction; if the expected error is absent the explicit
        # ROLLBACK still executes, and the test fails. Require engine-specific
        # error number AND the named intended constraint (not generic failure).
        prior = int(initial)
        for kind, number, statement in (('ck', 547, check_sql), ('uq', 2627, unique_sql), ('pk', 2627, primary_sql)):
            expected = kind + '_' + c.name
            try:
                # Use the isolated native administrative oracle, not a product
                # writer privilege assumption: IDENTITY_INSERT requires ALTER.
                # No grants are changed and SQLCMD's own session is discarded.
                self.admin(node, 'SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; BEGIN TRANSACTION;\nGO\n'
                           + statement + 'ROLLBACK;\nGO\n')
            except RuntimeError as exc:
                error = str(exc)
                h.check(re.search(r'\bMsg\s+' + str(number) + r'\b', error, re.IGNORECASE) is not None and
                        re.search(r'(?<![A-Za-z0-9_])' + re.escape(expected) + r'(?![A-Za-z0-9_])', error, re.IGNORECASE) is not None,
                        f'native {kind.upper()} rejects via SQL {number} and exact named constraint')
            else:
                raise AssertionError(f'native {kind.upper()} unexpectedly accepted')
            # Identity allocation is intentionally not transactional. Capture
            # the actual post-failure value; do not expect a failed INSERT to
            # consume an identity, and never reset the counter.
            observed = int(self.allocator(node, c))
            h.check((observed - prior) * c.step >= 0 and
                    (kind == 'ck' or observed != prior) and self.count(node, c) == 0 and
                    self.declaration(node, c) == declared and physical(self, node, c.name) == raw,
                    f'{kind.upper()} rollback leaves zero rows and exact native table; allocator observed independently')
            prior = observed
        return prior


def reviewed_sql(sql, c):
    # This display-level check complements the actual native catalogue oracle;
    # it is not an SQL parser, proof of native scope or an eligibility decision.
    assert c in CASES
    s = re.sub(r'[\s\[\]"]+', '', sql.lower())
    n = c.name
    keys = ','.join(x + 'asc' for x in index_columns(c))
    required = (f'createtable dbo.{n}('.replace(' ', ''),
                f'id{c.typ}identity({c.start},{c.step})notnull', 'nintnotnull',
                f'constraintdf_{n}default', f'constraintck_{n}check',
                f'constraintpk_{n}primarykeynonclustered(idasc)',
                f'constraintuq_{n}uniquenonclustered(codeasc)',
                f'createnonclusteredindexix_{n}ondbo.{n}({keys})', 'codeintnotnull')
    return (all(x in s for x in required) and
            (c.columns == 3 or all(x in s for x in ('auxsmallintnull', 'extraintnotnull'))) and
            all(x not in s for x in ('dbcccheckident', 'setidentity_insert', 'insertinto', 'droptable')))


def review(api, lab, c, mode):
    h = lab.h
    api.compare('ddl')
    row, rows = entries(api, c.name)
    h.check(row['state'] == 'SourceOnly', 'new source table observed')
    if mode == 'closed' and not row['selectable']:
        h.check(True, 'unqualified table is not selectable in normal comparison')
        return None, set()
    assert row['selectable']
    ids = [row['differenceId']]
    r = api.review('ddl', ids)
    code, preview = api.req('preview')
    h.check(code == 200 and preview['requested'] == preview['included'] == ids and not preview['addedDependencies']
            and len(preview['changes']) == 1 and r['planHash'] == preview['planSha256']
            and sha_text(preview['script']) == preview['scriptSha256'], 'single selected table review and script hash binding')
    if mode == 'closed':
        h.check(r['eligible'] is False, 'unqualified selectable export remains non-executable')
        return r, {x['id'] for x in rows}
    h.check(r['eligible'] is True and not r['destructive'], 'normal typed table Apply explicitly admitted')
    h.check(reviewed_sql(preview['script'], c) and reviewed_sql(r['ddl']['sql'], c), 'review displays exact declaration and index commands')
    observed = {(x['key']['kind'], x['key']['name']) for x in rows}
    h.check(observed == logical_members(c) and len(rows) == len(observed) and
            not any(x['selectable'] for x in rows if x['key']['kind'] != 'Table'),
            'all ordered source members represented; no independently selectable children')
    return r, {x['id'] for x in rows}


def negative(api, lab, c, writer, reader, source_before, restored, backup, cases):
    h = lab.h
    src, dst = lab.names
    target = lab.snapshot_exact(dst)
    r, _ = review(api, lab, c, 'admitted')
    body = payload(r, writer)
    for flag in ('reviewed', 'backupConfirmed', 'maintenanceConfirmed'):
        code, error = api.req('apply', {**body, flag: False})
        h.check(code == 409 and error.get('code') == 'confirmation_required', flag + ' required before any dispatch')
    h.check(lab.snapshot_exact(dst) == target, 'missing consent leaves exact target unchanged')
    code, error = api.req('apply', payload(r, reader))
    h.check(code == 409 and error.get('code') == 'separate_writer', 'comparison reader cannot be reused as writer before dispatch')
    h.check(lab.snapshot_exact(dst) == target, 'insufficient writer preserved exact target')
    # Pre-dispatch rejection must not consume the same review; reuse it
    # for the late-collision test instead of silently issuing a new approval.
    conflict = 'bg_variable_collision_guard'
    lab.tx(dst, f'CREATE TABLE dbo.{conflict}(n int NOT NULL CONSTRAINT df_{c.name} DEFAULT(991)); INSERT dbo.{conflict} DEFAULT VALUES;\nGO\n', 'COMMIT')
    drift = lab.snapshot_exact(dst)
    raw = physical(lab, dst, conflict)
    outcome = api.apply(r, writer, 'rejected')
    h.check(outcome.get('changes') == 0, 'late namespace collision rejected with no created components')
    api.assert_consumed(r, writer)
    h.check(lab.snapshot_exact(dst) == drift and physical(lab, dst, conflict) == raw and
            lab.admin(dst, f'SELECT n FROM dbo.{conflict};') == '991', 'late collision and its data not mutated')
    lab.tx(dst, f'DROP TABLE dbo.{conflict};\nGO\n', 'COMMIT')
    h.check(lab.snapshot_exact(dst) == target and lab.snapshot_exact(src, cases) == source_before and
            lab.snapshot_exact(backup) == restored, 'removed fixture collision; all three exact native baselines')


def run_cases(api, lab, cases, mode, writer, reader, backup, restored, source_before, target_before):
    h = lab.h
    src, dst = lab.names
    sentinels = {n: physical(lab, dst, n) for n in ('bg_keep', 'bg_identity_lab_marker')}
    unrelated = lab.unrelated_inventory(dst)
    if mode == 'admitted':
        negative(api, lab, cases[0], writer, reader, source_before, restored, backup, cases)
    created, results = [], []
    for c in cases:
        n0 = h.N
        before = lab.snapshot_exact(dst, created)
        prior = {x.name: (physical(lab, dst, x.name), lab.declaration(dst, x)) for x in created}
        r, ids = review(api, lab, c, mode)
        if mode == 'closed':
            if r is not None:
                api.apply(r, writer, 'export-only')
            h.check(lab.snapshot_exact(dst, created) == before, 'closed normal route makes no mutation')
            status = 'closed-only'
        else:
            outcome = api.apply(r, writer, 'committed')
            h.check(outcome.get('changes') == 1, 'one actual atomic table committed through Web API')
            api.assert_consumed(r, writer)
            api.compare('ddl')
            row, rows = entries(api, c.name)
            h.check(all(x['state'] == 'Equal' for x in rows) and {x['id'] for x in rows} == ids,
                    'fresh comparison: exact selected table and all child definitions equal')
            native = lab.declaration(src, c)
            h.check(native == lab.declaration(dst, c) and lab.count(dst, c) == 0 and lab.allocator(dst, c) == 'NULL',
                    'native ordered column/identity/default/check/key/backing/index/ownership/security graph exact; empty unused allocator')
            h.check(lab.first_value_rollback(dst, c), 'first generated ID and DEFAULT tested only in separate rolled-back native transaction')
            lab.constraint_rejections(dst, c)
            h.check(lab.declaration(dst, c) == native and lab.snapshot_exact(dst, created)[0][3] == before[0][3] and
                    all((physical(lab, dst, x.name), lab.declaration(dst, x)) == prior[x.name] for x in created),
                    'all previous target objects, live allocators, native declarations and rows exact; new table still matches')
            created.append(c)
            status = 'admitted-committed'
        h.check(lab.snapshot_exact(src, cases) == source_before and lab.snapshot_exact(backup) == restored and
                lab.snapshot_exact(dst, created)[0][1:3] == target_before[0][1:3] and lab.marker(dst) == target_before[1] and
                lab.unrelated_inventory(dst, created) == unrelated and
                all(physical(lab, dst, n) == v for n, v in sentinels.items()),
                'source/restore complete native states, target unrelated grants/sentinel/marker unchanged')
        results.append({'case': c.name, 'status': status, 'checks': h.N - n0})
    return results


def native_cases(lab, cases, driver, root, out, source_reader, target_reader, writer,
                 backup, restored, source_before, target_before):
    """Direct native writer test driver, never evidence of normal Web qualification."""
    h = lab.h
    src, dst = lab.names
    unrelated = lab.unrelated_inventory(dst)
    sentinels = {n: physical(lab, dst, n) for n in ('bg_keep', 'bg_identity_lab_marker')}
    created, results = [], []
    for c in cases:
        n0 = h.N
        before = lab.snapshot_exact(dst, created)
        prior = {x.name: (physical(lab, dst, x.name), lab.declaration(dst, x)) for x in created}
        inputs = {'source': source_reader, 'target': target_reader, 'writer': writer,
                  'table': c.name, 'sourceMarker': lab.markers[0], 'targetMarker': lab.markers[1]}
        result = subprocess.run([str(h.DOTNET), str(driver), '--variable-table-native-lab'],
                                input=json.dumps(inputs) + '\n', cwd=root, text=True, capture_output=True, timeout=240)
        safe = result.stdout + '\n' + result.stderr
        for secret in (h.READ, h.WRITE, h.PASSWORD, *lab.markers):
            safe = safe.replace(secret, '[redacted]')
        log = out / (c.name + '-native-driver.log')
        log.write_text(safe)
        count = sum(line.startswith('PASS ') for line in safe.splitlines())
        h.check(result.returncode == 0 and count == 6, 'actual closed-gate native writer driver completed six exact checks')
        native = lab.declaration(src, c)
        h.check(native == lab.declaration(dst, c) and lab.count(dst, c) == 0 and lab.allocator(dst, c) == 'NULL',
                'independent native catalog equality, target empty, allocator unused')
        h.check(lab.first_value_rollback(dst, c), 'first generated value only inside separate rolled-back transaction')
        lab.constraint_rejections(dst, c)
        h.check(lab.declaration(dst, c) == native and lab.snapshot_exact(dst, created)[0][3] == before[0][3] and
                all((physical(lab, dst, x.name), lab.declaration(dst, x)) == prior[x.name] for x in created),
                'previous target physical identities, data and live allocators exact')
        created.append(c)
        h.check(lab.snapshot_exact(src, cases) == source_before and lab.snapshot_exact(backup) == restored and
                lab.snapshot_exact(dst, created)[0][1:3] == target_before[0][1:3] and lab.marker(dst) == target_before[1] and
                lab.unrelated_inventory(dst, created) == unrelated and
                all(physical(lab, dst, n) == v for n, v in sentinels.items()),
                'source/backup exact and all unrelated target identities, ACLs and sentinels preserved')
        results.append({'case': c.name, 'status': 'native-driver-committed', 'checks': h.N - n0,
                        'driverPassLines': count, 'driverLogSha256': sha(log)})
    return results


def main():
    active = {k for k, v in os.environ.items() if k.startswith('BLUEGATE_') and k.endswith('_ONLY') and v == '1'}
    p = argparse.ArgumentParser()
    p.add_argument('--mode', choices=('closed', 'admitted', 'native-driver'), required=True)
    p.add_argument('--candidate', type=Path, required=True)
    p.add_argument('--src', required=True)
    p.add_argument('--case', choices=tuple(c.name for c in CASES), action='append')
    a = p.parse_args()
    if not __debug__ or active != {NATIVE_SELECTOR if a.mode == 'native-driver' else SELECTOR} or os.environ.get('BLUEGATE_LAB_TERMS_ACCEPTED') != '1':
        raise SystemExit('Dedicated SQL variable table fixture selector required')
    root = a.candidate.resolve()
    def freeze():
        if a.mode == 'native-driver':
            head, driver, driver_hash, provider_hash = exact_candidate(root, a.src, 'SqlServer')
            return head, driver, {'driverSha256': driver_hash, 'providerSha256': provider_hash}
        return exact_build(root, a.src)
    frozen = freeze()
    cases = tuple(c for c in CASES if not a.case or c.name in a.case)
    assert cases and (not a.case or len(cases) == len(a.case))
    assert shutil.disk_usage(root).free >= 120 * 2**30 and shutil.disk_usage('/').free >= 35 * 2**30
    assert next(int(x.split()[1]) for x in Path('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:')) >= 12 * 1024**2
    assert not subprocess.check_output(['docker', 'ps', '-q'], text=True).strip()
    import run as h
    h.cmd(['docker', 'image', 'inspect', h.SQL_IMAGE])
    inventory_before = inventory(h)
    h.LAB = 'bluegate-sec-' + secrets.token_hex(5)
    h.LABEL = 'bluegate.security=' + h.LAB
    h.NETS = [h.LAB + '-net', h.LAB + '-alias']
    lab = VariableLab(h)
    src, dst = lab.names
    made, results = False, []
    failure = None
    out = Path(tempfile.mkdtemp(prefix='sql-variable-table-web-evidence.', dir=root.parent))
    print('Evidence:', out, flush=True)
    log = out / 'web.log'
    try:
        h.cmd(['docker', 'network', 'create', '--label', h.LABEL, h.NETS[0]])
        made = True
        for i, node in enumerate(lab.names):
            actual, _ = h.launch('SqlServer', ('src', 'dst')[i])
            assert actual == node
            lab.initialize(node, i == 0)
        for c in cases:
            lab.tx(src, lab.create(c), 'COMMIT')
            h.check(lab.omitted(src, c, 17) == [str(c.start), str(c.default)] and
                    lab.omitted(src, c, 18) == [str(c.start + c.step), str(c.default)] and
                    lab.count(src, c) == 2 and lab.allocator(src, c) == str(c.start + c.step),
                    'source two populated rows and advanced allocator ' + c.name)
        source_before, target_before = lab.snapshot_exact(src, cases), lab.snapshot_exact(dst)
        backup, db, _ = lab.backup(dst)
        restored = lab.snapshot_exact(backup)
        h.check(db == 'dbcmp' and backup not in (src, dst) and lab.marker(dst) == lab.marker(backup) and
                lab.marker(src) != lab.marker(dst), 'actual independent backup restore matches target, distinct source marker')
        with ExitStack() as stack:
            sp, tp, bp = (stack.enter_context(h.relay_endpoint('SqlServer', node, h.NETS[0])) for node in (src, dst, backup))
            assert len({sp, tp, bp}) == 3
            writer = h.connection('SqlServer', tp, OWNER, h.WRITE)
            reader = h.connection('SqlServer', tp, 'dbcmp_reader', h.READ)
            if a.mode == 'native-driver':
                results = native_cases(lab, cases, frozen[1], root, out,
                                       h.connection('SqlServer', sp, 'dbcmp_reader', h.READ), reader, writer,
                                       backup, restored, source_before, target_before)
            else:
                port = h.freeport()
                work = stack.enter_context(tempfile.TemporaryDirectory(prefix='web-', dir=out))
                env = {**os.environ, 'DBCOMPARE_WEB_PORT': str(port), 'DBCOMPARE_WEB_CONTAINER': '0',
                       'DBCOMPARE_WEB_LOCAL_LAB': '1', 'DBCOMPARE_REVIEW_SECONDS': '120', 'DBCOMPARE_WEB_WORK': work}
                with log.open('w') as stream:
                    proc = subprocess.Popen([str(h.DOTNET), str(frozen[1])], cwd=root/'src/DbCompare.Web', env=env, stdout=stream, stderr=stream)
                    try:
                        url = f'http://127.0.0.1:{port}'
                        h.waitfor(lambda: urllib.request.urlopen(url, timeout=2).status == 200, 30)
                        api = h.Api(url)
                        try:
                            api.connect('SqlServer', h.connection('SqlServer', sp, 'dbcmp_reader', h.READ), reader)
                            results = run_cases(api, lab, cases, a.mode, writer, reader, backup, restored, source_before, target_before)
                        finally:
                            api.close()
                    finally:
                        if proc.poll() is None:
                            proc.terminate()
                        try:
                            proc.wait(timeout=10)
                        except subprocess.TimeoutExpired:
                            proc.kill()
                            proc.wait(timeout=5)
    except Exception as e:
        failure = type(e).__name__
        # Avoid storing driver exception text or connection strings.
        print('Normal SQL variable table fixture failed:', failure, flush=True)
    finally:
        if log.exists():
            log.write_text(log.read_text(errors='replace').replace(h.READ, '[redacted]').replace(h.WRITE, '[redacted]').replace(h.PASSWORD, '[redacted]'))
        for node in (*lab.names, lab.restore_name):
            h.cleanup_container(node)
        if made:
            assert h.cmd(['docker', 'network', 'inspect', h.NETS[0], '--format', '{{index .Labels "bluegate.security"}}']) == h.LAB
            h.cmd(['docker', 'network', 'rm', h.NETS[0]])
    unchanged = inventory(h) == inventory_before
    immutable = freeze() == frozen
    passed = failure is None and unchanged and immutable and len(results) == len(cases)
    receipt = {'candidateCommit': frozen[0], 'src': a.src, 'build': frozen[2], 'mode': a.mode,
               'fixtureSha256': sha(Path(__file__)), 'results': results, 'checks': h.N,
               'inventoryUnchanged': unchanged, 'sourceAndBuildUnchanged': immutable, 'passed': passed,
               'qualifiedNormalApply': passed and a.mode == 'admitted' and all(r['status'] == 'admitted-committed' for r in results),
               'qualifiedNativeDriver': passed and a.mode == 'native-driver' and all(r['status'] == 'native-driver-committed' for r in results),
               'scope': 'Independent native catalog and restored backup; closed mode proves non-execution only; direct native driver mode does not qualify Web.'}
    if log.exists():
        receipt['webLogSha256'] = sha(log)
    f = out / 'receipt.json'
    f.write_text(json.dumps(receipt, indent=2) + '\n')
    print('Receipt SHA256:', sha(f), flush=True)
    assert passed


if __name__ == '__main__':
    main()
