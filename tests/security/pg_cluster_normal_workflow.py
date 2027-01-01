"""Normal Web acceptance workflow, independent of still-pending typed Apply wire.

The eventual protocol adapter must use only the admitted dedicated PostgreSQL
cluster endpoints, not generic Apply, native SQL or a test hook. No Docker
or writes are started by this module itself. The native owner is used only
for synthetic setup/drift and rollback of a future insertion, not for applying
the reviewed product operations.
"""
import re
import urllib.parse

from pg_cluster_normal_fixture import SCHEMA, CASES, check_created, check_marked, check_rewritten, rows, index

ACTIONS = ('CreateLogicalKey','MarkPreference','RewriteHeapOnce')


def expected_command(case, action):
    table,key,type_sql,_=case
    name=f'"{SCHEMA}"."{table}"';key_name=f'"{key}"'
    if action=='CreateLogicalKey':return f"SET LOCAL default_tablespace = '';\nALTER TABLE ONLY {name} ADD CONSTRAINT {key_name} {type_sql} (\"id\");"
    if action=='MarkPreference':return f'ALTER TABLE {name} CLUSTER ON {key_name};'
    if action=='RewriteHeapOnce':return f'CLUSTER {name} USING {key_name};'
    raise AssertionError('one exact native CLUSTER action is required')


def assert_preview(preview, case, action, source_count, target_count):
    """Check the known public review fields, separate from approval envelope.

    No raw observed rows, credentials or executable SQL supplied by callers.
    """
    table,key,_,kind=case
    assert preview['mode']==('postgresql_cluster_logical_key' if action=='CreateLogicalKey' else 'postgresql_cluster') and preview['action']==action
    assert preview['keyKind']==('PrimaryKey' if kind=='p' else 'UniqueConstraint')
    assert preview['constraint']=={'kind':'Constraint','schema':SCHEMA,'parent':table,'name':key}
    assert preview['command']==expected_command(case,action),'review exactly one fixed typed operation'
    assert re.fullmatch('[0-9a-f]{64}',preview['reviewSha256'])
    assert type(preview['sourceRows']) is int and preview['sourceRows']==source_count
    assert type(preview['targetRows']) is int and preview['targetRows']==target_count
    assert preview['canApply'] is True and preview['canExport'] is False
    assert isinstance(preview['warnings'],list) and preview['warnings'], 'native semantics and operation warnings required'


class ClusterReadWeb:
    """Known exact current comparison/preview read contract, no Apply method."""
    prefix='ddl/postgresql-cluster/'
    def __init__(self,api):self.api=api

    def require_admitted(self):
        code,capability=self.api.req(self.prefix+'capability')
        assert code==200 and capability['mode']=='postgresql_cluster'
        if (capability['canPreview'] is not True or capability['canApply'] is not True or capability.get('canPreviewLogicalKey') is not True
            or capability.get('logicalKeyAction')!='CreateLogicalKey' or set(capability['actions'])!=set(ACTIONS[1:])):
            raise RuntimeError('Normal PostgreSQL cluster Apply not admitted; no lab mutation is allowed')
        assert capability['canExport'] is False

    def read_preview(self,row,action):
        if action=='CreateLogicalKey':
            path=self.prefix+'preview-key'; body={'catalogId':row['id']}
        elif action in ACTIONS[1:]:
            path=self.prefix+'preview'; body={'catalogId':row['id'],'action':action}
        else:raise AssertionError('unknown fixed native action')
        assert self.api.req(path,body)[0]==202
        assert self.api.wait()['state']=='complete'
        code,envelope=self.api.req(self.prefix+'preview');assert code==200
        return envelope

    def row(self,case,expected_state):
        self.api.compare('ddl')
        table,key,*_=case
        code,result=self.api.req('ddl/page?filter=All&offset=0&limit=100&objectKind=Constraint&search='+urllib.parse.quote(key))
        assert code==200
        matches=[v['row'] for v in result['rows'] if v['row']['key']=={'kind':'Constraint','schema':SCHEMA,'parent':table,'name':key}]
        assert len(matches)==1 and matches[0]['state']==expected_state,'exact selected logical row and state'
        assert isinstance(matches[0]['id'],str) and matches[0]['id'].startswith('Constraint:')
        return matches[0]


def run_case(lab, protocol):
    """Requires an admitted, exact typed review/Apply protocol adapter.

    `protocol` must expose require_admitted, row, review(row,action,backup),
    apply(review,writer,consented=True,expected=...), and replay(review,writer). The
    adapter verifies the server's revision/consent/hash envelope and exact
    terminal/replay error codes. Returns only fixed status categories; a
    network error or absent status is never treated as a verified result.
    """
    h=lab.h; src,dst=lab.names; case=lab.case; table,key,*_=case
    sp,tp=lab.ports; writer=lab.conn(tp,True); wrong=lab.conn(tp)
    protocol.require_admitted()
    protocol.api.connect('PostgreSql',lab.conn(sp),lab.conn(tp))
    source=lab.snapshot(src); baseline=lab.snapshot(dst)
    public={n:lab.public(n) for n in (src,dst)}
    assert rows(source,table)==[9,1,5] and rows(baseline,table)==[8,2,6] and index(source,key)['indisclustered'] is True
    if lab.existing:assert index(baseline,key)['indisclustered'] is False
    else:assert not any(i['relname']==key for i in baseline['indexes'])
    def unchanged(expected):
        assert lab.snapshot(src)==source and lab.snapshot(dst)==expected and all(lab.public(n)==public[n] for n in (src,dst))
    checked_wrong_writer=False
    checked_stale=False
    for action in (ACTIONS[1:] if lab.existing else ACTIONS):
        expected_state='SourceOnly' if action=='CreateLogicalKey' else 'Equal'
        before=lab.snapshot(dst)
        with lab.restored() as (backup,node,native,pub):
            def review():
                selected=protocol.row(case,expected_state)
                envelope=protocol.review(selected,action,backup)
                assert_preview(envelope['preview'],case,action,len(rows(source,table)),len(rows(before,table)))
                unchanged(before)
                h.check(True,action+' exact current comparison, typed preview, native state and approval envelope')
                return envelope
            reviewed=review()
            blocked=protocol.apply(reviewed,writer,consented=False)
            h.check(blocked=='not_dispatched','missing specific operation consent refused before dispatch')
            unchanged(before)
            if not checked_wrong_writer:
                reviewed=review()
                outcome=protocol.apply(reviewed,wrong,expected='wrong_writer')
                h.check(outcome in ('rejected','not_dispatched'),'read-only account cannot apply native operation')
                unchanged(before)
                if outcome=='rejected':
                    protocol.replay(reviewed,wrong)
                    h.check(True,'dispatched rejected review consumed')
                checked_wrong_writer=True
            if not checked_stale:
                reviewed=review()
                # A legitimate unrelated client changes the reviewed synthetic
                # target row set before dispatch. Do not alter product guards.
                lab.actual_owner(dst,f'INSERT INTO {SCHEMA}.{table} VALUES (12);')
                stale=lab.snapshot(dst)
                assert rows(stale,table)==rows(before,table)+[12]
                try:
                    outcome=protocol.apply(reviewed,writer,expected='stale')
                    h.check(outcome=='rejected','late target row change rejected by native review')
                    unchanged(stale);protocol.replay(reviewed,writer)
                    h.check(True,'late-change rejection leaves rows and catalog intact; review consumed')
                finally:lab.actual_owner(dst,f'DELETE FROM {SCHEMA}.{table} WHERE id=12;')
                unchanged(before);checked_stale=True
            reviewed=review()
            outcome=protocol.apply(reviewed,writer,expected='committed')
            h.check(outcome=='committed','normal product '+action+' committed')
            protocol.replay(reviewed,writer)
            h.check(True,'normal product '+action+' revision consumed')
            actual=lab.snapshot(dst)
            if action=='CreateLogicalKey':check_created(source,before,actual,case)
            elif action=='MarkPreference':check_marked(before,actual,case)
            else:check_rewritten(before,actual,case)
            unchanged(actual)
            h.check(True,'independent native catalog, ACL, data and selected physical effect verified after '+action)
            protocol.row(case,'Equal')
            unchanged(actual)
            h.check(True,'fresh normal logical recompare equal; no extra writes')
    # Distinguish point-in-time CLUSTER from maintained physical order.
    final=lab.snapshot(dst)
    observed=lab.actual_owner(dst,f'''BEGIN;
      INSERT INTO {SCHEMA}.{table} VALUES (1);
      SELECT jsonb_agg(id ORDER BY ctid)::text FROM {SCHEMA}.{table};
      ROLLBACK;''')
    import json
    h.check(json.loads(observed)==[2,6,8,1] and index(final,key)['indisclustered'],'subsequent native insertion is not physically maintained despite clustering marker')
    unchanged(final)
    h.check(True,'future insertion rolled back without changing verified product result')
